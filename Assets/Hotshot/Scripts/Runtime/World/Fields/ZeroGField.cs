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
    /// Origin: the ground in the middle of the column. Needs: a NetworkObject, and a Material for the column's wall.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class ZeroGField : NetBehaviour
    {
        private const float Below = 2f;          // m the column goes under its origin, for slopes and dips
        private const float TumbleDelay = 0.7f;  // s inside before it gets its spin: off the ground by then
        private const float FadeInTime = 0.25f;  // s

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
        [Tooltip("The column's wall: a material with the Hotshot/Zero-G Field shader.")]
        [SerializeField] private Material material;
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
        private static readonly HashSet<IWorldBody> Moved = new();   // by any field, this physics step
        private static float _movedAt = -1f;
        private Dictionary<IWorldBody, Caught> _inside = new(), _before = new();
        private float _left;

        // Looks
        private static readonly int FadeId = Shader.PropertyToID("_Fade");
        private Material _wall;
        private Mesh _mesh;
        private float _fade;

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
            BuildWall();
            _debug = new ZeroGDebugSubject(this);
            DebugSubjects.Add(this, _debug);   // the debug overlay (F3)

            if (IsServer && height < riseSpeed * duration)
                Debug.LogWarning($"[ZeroGField] {name}: things rise {riseSpeed * duration:0.#} m in its {duration:0.#} s, out of the top " +
                                 $"of its {height:0.#} m. Raise Height, or they'll fall early.", this);
        }

        public override void OnDestroy()
        {
            if (_wall != null) Destroy(_wall);
            if (_mesh != null) Destroy(_mesh);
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

            if (_movedAt != Time.fixedTime)   // the first field this step
            {
                _movedAt = Time.fixedTime;
                Moved.Clear();
            }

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
                if (body == null || !Contains(body.Center) || !Moved.Add(body)) continue;   // the world, outside, or done already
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
            if (_wall == null) return;
            _fade = Mathf.MoveTowards(_fade, _ending.Value ? 0f : 1f, Time.deltaTime / (_ending.Value ? fadeOutTime : FadeInTime));
            _wall.SetFloat(FadeId, _fade);
        }

        /// <summary>The column's wall: an open tube the size of the field, so what you see is what it catches.</summary>
        private void BuildWall()
        {
            if (material == null)
            {
                Debug.LogError($"[ZeroGField] {name}: no Material, so the field is invisible. Make one with the Hotshot/Zero-G Field " +
                               "shader and assign it on the prefab.", this);
                return;
            }
            if (!material.HasProperty(FadeId))
                Debug.LogWarning($"[ZeroGField] {name}: '{material.name}' has no _Fade, so the column won't fade in or out. Use the " +
                                 "Hotshot/Zero-G Field shader.", this);

            const int sides = 64;
            var points = new Vector3[(sides + 1) * 2];
            var normals = new Vector3[points.Length];
            var uvs = new Vector2[points.Length];
            var triangles = new int[sides * 6];
            for (int i = 0; i <= sides; i++)
            {
                float turn = i * 2f * Mathf.PI / sides;
                var way = new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn));
                int at = i * 2;
                points[at] = way * radius + Vector3.down * Below;
                points[at + 1] = way * radius + Vector3.up * height;
                normals[at] = normals[at + 1] = way;
                uvs[at] = new Vector2(i / (float)sides, 0f);
                uvs[at + 1] = new Vector2(i / (float)sides, 1f);
                if (i == sides) break;
                int t = i * 6;
                triangles[t] = at; triangles[t + 1] = at + 1; triangles[t + 2] = at + 2;
                triangles[t + 3] = at + 2; triangles[t + 4] = at + 1; triangles[t + 5] = at + 3;
            }
            _mesh = new Mesh { name = "Zero-G column", vertices = points, normals = normals, uv = uvs, triangles = triangles };
            _mesh.RecalculateBounds();

            _wall = new Material(material);   // its own copy: each field fades by itself
            _wall.SetFloat(FadeId, 0f);
            var view = new GameObject("Wall");
            view.transform.SetParent(transform, false);
            view.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var shown = view.AddComponent<MeshRenderer>();
            shown.sharedMaterial = _wall;
            shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            shown.receiveShadows = false;
        }

        // With domain reload off, statics survive between plays.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Moved.Clear();
            _movedAt = -1f;
        }
    }
}
