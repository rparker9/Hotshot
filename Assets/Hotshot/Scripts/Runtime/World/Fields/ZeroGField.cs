using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// A zero-g field (the Zero-G Shell's): for a while, everything loose in a tall column loses control of itself and
    /// floats gently up, whatever it weighs, slowly tumbling. Then it all drops. What comes in late is caught too; what
    /// gets out falls.
    ///
    /// The SERVER simulates it, every physics step, through IWorldBody alone, so it doesn't know a crate from a truck:
    ///   - inside means its Center is in the column;
    ///   - its speed is eased to Rise Speed straight up, with gravity cancelled (ServerPush, as an acceleration);
    ///   - it's kept stunned (ServerStun), and for Stun After once it's out or the field has ended;
    ///   - once it's clear of the ground it gets a slow random spin (ServerSpin).
    /// Two fields in one place don't add up: each body is moved by one of them.
    ///
    /// The others see things float through their own sync. Only the field itself and its fading out are synced here.
    /// Looks (every machine, nothing sent): the column itself is invisible. Cyan rings rush outward over the surfaces
    /// around where it landed (the first a bright burst), with a faint ring where it ends, and particles rise inside.
    /// Origin: the ground in the middle of the column. Needs: a NetworkObject, a Material and a Mote Material.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class ZeroGField : NetBehaviour
    {
        private const float Below = 2f;          // m the column goes under its origin, for slopes and dips
        private const float TumbleDelay = 0.7f;  // s inside before it gets its spin: off the ground by then

        [Header("Column")]
        [Tooltip("How far it reaches from its middle (m). Higher = catches more.")]
        [Unit("m")][SerializeField, Min(0.5f)] private float radius = 6f;
        [Tooltip("How tall it is (m). Keep it well above Rise Speed × Duration, so only the time ends the ride. Higher = " +
                 "catches things flying over, too.")]
        [Unit("m")][SerializeField, Min(1f)] private float height = 30f;
        [Tooltip("How long it lasts (s). Higher = things get higher, and fall further.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float duration = 5f;

        [Header("Floating")]
        [Tooltip("How fast everything rises (m/s). Higher = higher by the end, and a harder fall.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float riseSpeed = 1.5f;
        [Tooltip("How quickly things take on that motion (per second). Higher = they lift off sharply and stop dead when they " +
                 "fly in; lower = a softer start, and fast things coast through and out.")]
        [Unit("1/s")][SerializeField, Min(0.1f)] private float catchRate = 2.5f;
        [Tooltip("How fast things slowly turn over as they float (rad/s; 1 = a full turn in about 6 s). 0 = they rise as they were.")]
        [Unit("rad/s")][SerializeField, Min(0f)] private float tumble = 0.5f;
        [Tooltip("How long things stay stunned once they're out, or the field has ended (s). Higher = they can't save " +
                 "themselves on the way down.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float stunAfter = 1f;

        [Header("Looks")]
        [Tooltip("The rings over the ground: a material with the Hotshot/Zero-G Field shader. Colour, spacing and speeds are on it.")]
        [SerializeField] private Material material;
        [Tooltip("The particles rising inside: a material with the Hotshot/Gravity Well Spark shader (cyan).")]
        [SerializeField] private Material moteMaterial;
        [Tooltip("Particles rising inside, per second. Higher = denser.")]
        [Unit("1/s")][SerializeField, Min(0f)] private float motesPerSecond = 60f;
        [Tooltip("How long it takes to fade at the end (s): the warning that everything is about to drop.")]
        [Unit("s")][SerializeField, Min(0.05f)] private float fadeOutTime = 0.6f;

        private struct Caught
        {
            public float Since;   // Time.time
            public bool Spun;
        }

        private readonly NetworkVariable<bool> _ending = new(false);

        // Server
        private static Collider[] _overlap = new Collider[128];
        private Dictionary<IWorldBody, Caught> _inside = new(), _before = new();
        private float _left;

        // Looks
        private static readonly int FadeId = Shader.PropertyToID("_Fade");
        private static readonly int RadiusId = Shader.PropertyToID("_Radius");
        private static readonly int HeightId = Shader.PropertyToID("_Height");
        private static readonly int BelowId = Shader.PropertyToID("_Below");
        private static readonly int AgeId = Shader.PropertyToID("_Age");
        private Material _rings;
        private ParticleSystem _motes;
        private float _fade = 1f, _age, _moteDue;   // full from the start: the burst is its brightest moment

        private ZeroGDebugSubject _debug;

        public float Radius => radius;
        public float Height => height;
        /// <summary>SERVER: seconds left.</summary>
        public float Left => _left;
        /// <summary>SERVER: how many bodies it has hold of.</summary>
        public int Holding => _inside.Count;
        /// <summary>Every machine: fading out, about to let go.</summary>
        public bool IsEnding => _ending.Value;

        public override void OnNetworkSpawn()
        {
            _left = duration;
            BuildLooks();
            _debug = new ZeroGDebugSubject(this);
            DebugSubjects.Add(this, _debug);   // the debug overlay (F3)

            if (IsServer && height < riseSpeed * duration)
                Debug.LogWarning($"[ZeroGField] {name}: things rise {riseSpeed * duration:0.#} m in its {duration:0.#} s, out of the top " +
                                 $"of its {height:0.#} m. Raise Height, or they'll fall early.", this);
        }

        public override void OnDestroy()
        {
            if (_rings != null) Destroy(_rings);
            base.OnDestroy();
        }

        // ============================================================
        // SERVER: FLOATING
        // ============================================================

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;

            _left -= Time.fixedDeltaTime;
            if (_left <= 0f)
            {
                NetworkObject.Despawn(true);   // everything in it falls, stunned a little longer (Stun After)
                return;
            }
            if (_left <= fadeOutTime && !_ending.Value) _ending.Value = true;

            (_before, _inside) = (_inside, _before);
            _inside.Clear();

            Vector3 middle = transform.position + Vector3.up * ((height - Below) * 0.5f);
            var half = new Vector3(radius, (height + Below) * 0.5f, radius);
            int count;
            while ((count = Physics.OverlapBoxNonAlloc(middle, half, _overlap, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)) == _overlap.Length)
                _overlap = new Collider[_overlap.Length * 2];   // full: there may be more

            for (int i = 0; i < count; i++)
            {
                IWorldBody body = WorldBodies.Of(_overlap[i]);
                if (body == null || !Contains(body.Center) || !FieldClaims.Claim(body)) continue;   // the world, outside, or done already
                Float(body);
            }
        }

        private bool Contains(Vector3 point)
        {
            Vector3 from = point - transform.position;
            return from.y >= -Below && from.y <= height && from.x * from.x + from.z * from.z <= radius * radius;
        }

        private void Float(IWorldBody body)
        {
            if (!_before.TryGetValue(body, out Caught caught)) caught = new Caught { Since = Time.time };

            body.ServerStun(stunAfter);
            Vector3 ease = (Vector3.up * riseSpeed - body.Velocity) * catchRate;
            body.ServerPush(ease - Physics.gravity, body.Center, ForceMode.Acceleration);

            if (!caught.Spun && Time.time - caught.Since >= TumbleDelay)
            {
                caught.Spun = true;
                if (tumble > 0f) body.ServerSpin(Random.onUnitSphere * tumble);
            }
            _inside[body] = caught;
        }

        // ============================================================
        // LOOKS (every machine)
        // ============================================================

        private void Update()
        {
            _age += Time.deltaTime;
            if (_ending.Value) _fade = Mathf.MoveTowards(_fade, 0f, Time.deltaTime / fadeOutTime);
            if (_rings != null)
            {
                _rings.SetFloat(AgeId, _age);
                _rings.SetFloat(FadeId, _fade);
            }
            if (_motes != null && !_ending.Value) Rise();
        }

        /// <summary>Particles rising through the column, up to a little above where the things in it have got to.</summary>
        private void Rise()
        {
            _moteDue += motesPerSecond * Time.deltaTime;
            float top = Mathf.Min(height, riseSpeed * _age + 3f);
            for (; _moteDue >= 1f; _moteDue -= 1f)
            {
                Vector2 flat = Random.insideUnitCircle * radius;
                var at = new Vector3(flat.x, Random.Range(0f, top), flat.y);
                FieldParticles.Emit(_motes, transform.position + at, Vector3.up * (riseSpeed * Random.Range(1f, 2.5f)),
                                    Random.Range(1.5f, 3f), Random.Range(0.03f, 0.08f));
            }
        }

        private void BuildLooks()
        {
            if (moteMaterial == null)
                Debug.LogError($"[ZeroGField] {name}: no Mote Material, so nothing rises inside it. Make one with the Hotshot/Gravity " +
                               "Well Spark shader (cyan) and assign it on the prefab.", this);
            else
                _motes = FieldParticles.Make(transform, "Motes", moteMaterial, gravity: 0f);

            if (material == null || !material.HasProperty(AgeId))
            {
                string wrong = material == null ? "is empty" : $"('{material.name}') isn't a Hotshot/Zero-G Field one";
                Debug.LogError($"[ZeroGField] {name}: Material {wrong}, so it has no rings. Make one with the Hotshot/Zero-G Field " +
                               "shader and assign it on the prefab.", this);
                return;
            }
            // A box around the column, from Below under the ground to Height over it: the shader works out where the ground
            // is from the box, so its shape, _Height and _Below must agree.
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "Rings";
            DestroyImmediate(box.GetComponent<Collider>());   // looks only: nothing may hit it, not even this step
            box.transform.SetParent(transform, false);
            box.transform.localPosition = Vector3.up * ((height - Below) * 0.5f);
            box.transform.localScale = new Vector3(radius * 2f, height + Below, radius * 2f);

            _rings = new Material(material);   // its own copy: each field fades by itself
            _rings.SetFloat(RadiusId, radius);
            _rings.SetFloat(HeightId, height);
            _rings.SetFloat(BelowId, Below);
            _rings.SetFloat(FadeId, _fade);
            var shown = box.GetComponent<MeshRenderer>();
            shown.sharedMaterial = _rings;
            shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            shown.receiveShadows = false;
        }
    }
}
