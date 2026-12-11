using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Netcode;
using Hotshot.Cargo;
using Hotshot.Claimants;
using Hotshot.Vehicles;

namespace Hotshot.Spikes
{
    /// <summary>
    /// SPIKE, THROWAWAY: keys for ClaimantPhysicsSpike. Starts itself in the editor and debug builds (no scene
    /// setup). Host only: the truck is only a physics body on the server.
    ///   F8  on the truck's roof        F9  beside the truck, at its speed (can it catch on?)
    ///   F10 ahead of the truck, still (run it over)      F11 remove all      F12 climb to the cargo, on/off
    /// Delete the Spikes folder when the spike is done.
    /// </summary>
    public sealed class ClaimantPhysicsSpikeSpawner : MonoBehaviour
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("[Spike] Claimant physics");
            DontDestroyOnLoad(go);
            go.AddComponent<ClaimantPhysicsSpikeSpawner>();
        }
#endif

        private bool _climb;

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            if (kb.f11Key.wasPressedThisFrame)
            {
                foreach (ClaimantPhysicsSpike s in ClaimantPhysicsSpike.All.ToArray()) Destroy(s.gameObject);
                return;
            }
            if (kb.f12Key.wasPressedThisFrame)
            {
                _climb = !_climb;
                foreach (ClaimantPhysicsSpike s in ClaimantPhysicsSpike.All) s.climb = _climb;
                Debug.Log($"[ClaimantPhysicsSpike] Climbing to the cargo: {(_climb ? "on" : "off")}");
            }

            bool roof = kb.f8Key.wasPressedThisFrame, beside = kb.f9Key.wasPressedThisFrame, ahead = kb.f10Key.wasPressedThisFrame;
            if (!roof && !beside && !ahead) return;

            NetworkManager net = NetworkManager.Singleton;
            if (net == null || !net.IsServer)
            {
                Debug.LogWarning("[ClaimantPhysicsSpike] Host only: start as host (the truck is only physics on the server).");
                return;
            }

            Vehicle vehicle = NearestVehicle();
            if (vehicle == null || vehicle.Body == null)
            {
                Debug.LogError("[ClaimantPhysicsSpike] No vehicle with a Rigidbody in the scene.");
                return;
            }

            Rigidbody truck = vehicle.Body;
            Bounds box = VehicleBounds(vehicle);
            Vector3 velocity = truck.linearVelocity;
            Vector3 position;
            if (roof)
            {
                position = box.center + Vector3.up * (box.extents.y + 0.6f);
            }
            else if (beside)
            {
                Vector3 side = Vector3.Cross(Vector3.up, truck.transform.forward).normalized;
                position = box.center + side * (box.extents.magnitude * 0.6f + 1.2f);
            }
            else
            {
                float lead = Mathf.Max(25f, velocity.magnitude * 2f);
                position = truck.position + truck.transform.forward * lead + Vector3.up * 3f;
                if (Physics.Raycast(position, Vector3.down, out RaycastHit hit, 20f, ~0, QueryTriggerInteraction.Ignore))
                    position = hit.point + Vector3.up * 0.5f;
                velocity = Vector3.zero;
            }

            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);   // its SphereCollider is the body's
            go.name = "[Spike] Claimant body";
            go.transform.position = position;
            var spike = go.AddComponent<ClaimantPhysicsSpike>();
            spike.climb = _climb;
            CargoLoad cargo = FindAnyObjectByType<CargoLoad>();
            if (cargo == null) Debug.LogWarning("[ClaimantPhysicsSpike] No CargoLoad in the scene: climbing aims at the truck.");

            // The look comes from the old claimant's Profile (it may be switched off; that's fine).
            ClaimantMotor old = FindAnyObjectByType<ClaimantMotor>(FindObjectsInactive.Include);
            spike.Init(old != null ? old.Profile : null, truck, cargo != null ? cargo.transform : null);
            go.GetComponent<Rigidbody>().linearVelocity = velocity;
        }

        private static Vehicle NearestVehicle()
        {
            Camera cam = Camera.main;
            Vector3 from = cam != null ? cam.transform.position : Vector3.zero;
            Vehicle best = null;
            float bestDist = float.MaxValue;
            foreach (Vehicle v in FindObjectsByType<Vehicle>(FindObjectsSortMode.None))
            {
                float d = (v.transform.position - from).sqrMagnitude;
                if (d < bestDist) { best = v; bestDist = d; }
            }
            return best;
        }

        private static Bounds VehicleBounds(Vehicle vehicle)
        {
            Bounds b = new(vehicle.transform.position, Vector3.zero);
            foreach (Collider c in vehicle.GetComponentsInChildren<Collider>())
                if (!c.isTrigger && c.enabled) b.Encapsulate(c.bounds);
            return b;
        }

        // ---- Readout ----
        private void OnGUI()
        {
            if (ClaimantPhysicsSpike.All.Count == 0) return;
            float y = Screen.height - 24f * (ClaimantPhysicsSpike.All.Count + 1) - 10f;
            GUI.Label(new Rect(10, y, 700, 22), $"SPIKE  F8 roof  F9 beside  F10 ahead  F11 clear  F12 climb ({(_climb ? "on" : "off")})");
            foreach (ClaimantPhysicsSpike s in ClaimantPhysicsSpike.All)
            {
                y += 24f;
                Rigidbody rb = s.GetComponent<Rigidbody>();
                float rel = s.vehicle != null ? (rb.linearVelocity - s.vehicle.linearVelocity).magnitude : 0f;
                GUI.Label(new Rect(10, y, 700, 22),
                    $"holds {s.Holds}/{s.ArmCount}   moving {s.Moving}   worst arm {s.WorstLoad * 100f:0}%   slips {s.Slips}   vs truck {rel:0.0} m/s");
            }
        }
    }
}
