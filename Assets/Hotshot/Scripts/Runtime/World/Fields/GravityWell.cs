using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using Hotshot.Core;

namespace Hotshot.World
{
    /// <summary>
    /// A gravity well (the Gravity Well form's): for a while, everything loose in a sphere is pulled to its middle and
    /// clumps there in a tumbling pile, whatever it weighs: a crate, a claimant, a ragdoll, the truck. Then it lets go and
    /// it all drops. What comes in late is caught too; what gets out stops being pulled.
    ///
    /// The SERVER simulates it, every physics step, through IWorldBody alone, so it doesn't know a crate from a truck:
    ///   - inside means its Center is in the sphere;
    ///   - its velocity is eased toward the middle, faster the further out it is (up to Max Pull Speed), slower near the
    ///     middle so things clump instead of flying through; gravity is cancelled (ServerPush, as an acceleration, so
    ///     mass doesn't matter);
    ///   - it's kept stunned (ServerStun): characters go limp and tumble in; for Stun After once it's out or the well ends;
    ///   - it gets a slow random spin once, as it's caught.
    /// Fields don't add up (FieldClaims): each body is moved by one field each step.
    ///
    /// Origin: where the shell landed; the middle is Lift above it, so things come off the ground into a ball. The others
    /// see things move through their own sync; only the well coming and going is synced. Looks: GravityWellView.
    /// Needs: a NetworkObject (in the NetworkManager's prefab list), a Material and a Spark Material.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    public sealed class GravityWell : NetBehaviour
    {
        [Header("Sphere")]
        [Tooltip("How far it reaches from its middle (m). Higher = catches more.")]
        [Unit("m")][SerializeField, Min(0.5f)] private float radius = 4f;
        [Tooltip("How far above where the shell landed its middle is (m), so things lift off the ground into a ball.")]
        [Unit("m")][SerializeField, Min(0f)] private float lift = 1.5f;
        [Tooltip("How long it pulls (s).")]
        [Unit("s")][SerializeField, Min(0.1f)] private float duration = 3f;

        [Header("Pull")]
        [Tooltip("How fast (m/s) things are pulled toward the middle per metre away from it. Higher = a faster rush in; " +
                 "near the middle it's always slow, so things clump.")]
        [Unit("1/s")][SerializeField, Min(0f)] private float pullPerMetre = 3f;
        [Tooltip("The fastest anything is pulled (m/s), however far out.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float maxPullSpeed = 12f;
        [Tooltip("How quickly things take on that motion (per second). Higher = they swerve in sharply; lower = fast things " +
                 "swing around the middle before settling.")]
        [Unit("1/s")][SerializeField, Min(0.1f)] private float catchRate = 4f;
        [Tooltip("How fast things turn over as they're caught (rad/s). 0 = they keep the way they were facing.")]
        [Unit("rad/s")][SerializeField, Min(0f)] private float tumble = 1f;
        [Tooltip("How long things stay stunned once they're out, or the well has ended (s). Higher = they can't save " +
                 "themselves as they drop.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float stunAfter = 1f;

        [Header("Looks")]
        [Tooltip("The ring, dark centre, haze and warp: a material with the Hotshot/Gravity Well shader. Colours and amounts are on it.")]
        [SerializeField] private Material material;
        [Tooltip("The streaks, glints and sparks: a material with the Hotshot/Gravity Well Spark shader.")]
        [SerializeField] private Material sparkMaterial;
        [Tooltip("How long each pulse takes to rush in (s), adjusted a little so whole pulses fill the Duration. Higher = fewer, slower ones.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float pulseTime = 0.4f;
        [Tooltip("Streaks flying in with each pulse. Higher = denser.")]
        [SerializeField, Range(0, 300)] private int streaksPerPulse = 90;
        [Tooltip("How long the look takes to thin out after it lets go (s). Looks only: things drop at once.")]
        [Unit("s")][SerializeField, Min(0.05f)] private float fadeOutTime = 0.4f;

        // Server
        private static Collider[] _overlap = new Collider[128];
        private HashSet<IWorldBody> _inside = new(), _before = new();
        private float _left;

        private GravityWellView _view;
        private GravityWellDebugSubject _debug;

        public float Radius => radius;
        /// <summary>The point everything is pulled to (world).</summary>
        public Vector3 Middle => transform.position + Vector3.up * lift;
        /// <summary>SERVER: seconds left.</summary>
        public float Left => _left;
        /// <summary>SERVER: how many bodies it has hold of.</summary>
        public int Holding => _inside.Count;

        public override void OnNetworkSpawn()
        {
            _left = duration;
            _view = GravityWellView.Create(this, lift, duration, material, sparkMaterial, pulseTime, streaksPerPulse, fadeOutTime);
            _debug = new GravityWellDebugSubject(this);
            DebugSubjects.Add(this, _debug);   // the debug overlay (F3)
        }

        public override void OnNetworkDespawn()
        {
            if (_view != null) _view.Release();   // it fades out by itself
            base.OnNetworkDespawn();
        }

        // ============================================================
        // SERVER: PULLING
        // ============================================================

        private void FixedUpdate()
        {
            if (!IsSpawned || !IsServer) return;

            _left -= Time.fixedDeltaTime;
            if (_left <= 0f)
            {
                NetworkObject.Despawn(true);   // everything in it drops, stunned a little longer (Stun After)
                return;
            }

            (_before, _inside) = (_inside, _before);
            _inside.Clear();

            Vector3 middle = Middle;
            int count;
            while ((count = Physics.OverlapSphereNonAlloc(middle, radius, _overlap, ~0, QueryTriggerInteraction.Ignore)) == _overlap.Length)
                _overlap = new Collider[_overlap.Length * 2];   // full: there may be more

            for (int i = 0; i < count; i++)
            {
                IWorldBody body = WorldBodies.Of(_overlap[i]);
                if (body == null || _inside.Contains(body)) continue;   // the world, or done already (several colliders)
                if ((body.Center - middle).sqrMagnitude > radius * radius || !FieldClaims.Claim(body)) continue;
                Pull(body, middle);
            }
        }

        private void Pull(IWorldBody body, Vector3 middle)
        {
            body.ServerStun(stunAfter);

            Vector3 toMiddle = middle - body.Center;
            Vector3 want = Vector3.ClampMagnitude(toMiddle * pullPerMetre, maxPullSpeed);
            Vector3 ease = (want - body.Velocity) * catchRate;
            body.ServerPush(ease - Physics.gravity, body.Center, ForceMode.Acceleration);

            if (!_before.Contains(body) && tumble > 0f) body.ServerSpin(Random.onUnitSphere * tumble);   // just caught
            _inside.Add(body);
        }
    }
}
