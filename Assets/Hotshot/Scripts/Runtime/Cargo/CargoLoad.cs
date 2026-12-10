using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Cargo
{
    public enum CargoState { Strapped, Held, Loose, Stolen }

    /// <summary>
    /// The cargo. It's always somewhere: strapped in its spot on the vehicle, held by someone (who places it,
    /// with PlaceAt), or loose in the air on its way back to its spot. No physics in any of them.
    ///
    /// Written as if there were one machine: every machine places its own copy, beside its own copy of the
    /// vehicle, and Decide (CargoLoad.Net.cs) makes only the server's changes of state count.
    /// </summary>
    [DefaultExecutionOrder(-50)]   // LateUpdate: in place before anything reaches for it
    [DisallowMultipleComponent]
    public sealed partial class CargoLoad : NetBehaviour
    {
        private const int MaxStraps = 8;
        private const float LiftTime = 0.4f;   // s to go from where it was into someone's hands

        [Tooltip("Where it's strapped: an empty object on the vehicle, at the middle of the cargo.")]
        [SerializeField] private Transform spot;
        [Tooltip("Its size. Hands reach for points on a box this big.")]
        [Unit("m")][SerializeField] private Vector3 size = new(0.8f, 0.5f, 1f);
        [Tooltip("What holds it down (8 at most). Each comes off when it has been pulled loose.")]
        [SerializeField] private GameObject[] straps = new GameObject[0];

        [Header("Dropped")]
        [Tooltip("How long it takes to land back in its spot.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float returnTime = 0.8f;
        [Unit("m")][SerializeField, Min(0f)] private float returnHeight = 1.5f;

        private float _stateTime;
        private Vector3 _place;            // where it is now, in the spot's space
        private Quaternion _turn = Quaternion.identity;
        private Vector3 _fromPlace;        // where it was when this state began
        private Quaternion _fromTurn = Quaternion.identity;
        private float _lurch;              // 1 = just jolted, fades to 0
        private Renderer[] _looks;         // everything you can see of it
        private float[] _undone;           // per strap: 0 = tight, 1 = off
        private Vector3[] _strapRest;      // where each strap sits when it's tight

        public CargoState State { get; private set; }
        /// <summary>Where it's strapped, on the vehicle.</summary>
        public Transform Spot => spot;
        /// <summary>The vehicle it belongs on: whatever its spot is part of.</summary>
        public Transform Vehicle
        {
            get
            {
                if (_vehicle == null && spot != null)
                {
                    Rigidbody body = spot.GetComponentInParent<Rigidbody>();
                    if (body != null) _vehicle = body.transform;
                }
                return _vehicle;
            }
        }
        private Transform _vehicle;
        public int StrapCount => straps.Length;
        public bool IsFastened(int strap) => State == CargoState.Strapped && _undone[strap] < 1f;
        public bool AnyFastened
        {
            get
            {
                for (int i = 0; i < straps.Length; i++)
                    if (IsFastened(i)) return true;
                return false;
            }
        }

        private void Awake()
        {
            if (straps.Length == 0)
                Debug.LogWarning($"[CargoLoad] {name}: no Straps, so it can be picked straight up.", this);
            if (straps.Length > MaxStraps)
                Debug.LogError($"[CargoLoad] {name}: {straps.Length} straps, but only {MaxStraps} can be synced.", this);

            _looks = GetComponentsInChildren<Renderer>(true);
            _undone = new float[straps.Length];
            _strapRest = new Vector3[straps.Length];
            for (int i = 0; i < straps.Length; i++)
            {
                if (straps[i] != null) _strapRest[i] = straps[i].transform.localPosition;
                else Debug.LogError($"[CargoLoad] {name}: Straps element {i} is empty.", this);
            }
        }

        /// <summary>Start a state. Everything it needs is set up here, whatever came before.</summary>
        private void Enter(CargoState state)
        {
            State = state;
            _stateTime = 0f;
            _fromPlace = _place;
            _fromTurn = _turn;

            foreach (Renderer look in _looks) look.enabled = state != CargoState.Stolen;

            if (state == CargoState.Strapped)
            {
                System.Array.Clear(_undone, 0, _undone.Length);
                _lurch = 1f;
            }
        }

        private void LateUpdate()
        {
            if (!IsSpawned || spot == null) return;   // reported in OnNetworkSpawn
            float dt = Time.deltaTime;
            _stateTime += dt;
            NetTick();

            if (State == CargoState.Strapped) RestOnSpot(dt);
            else if (State == CargoState.Loose) FlyBack();   // held: whoever holds it places it
            ShowStraps();
        }

        /// <summary>In its spot. It leans more as straps come off, and jolts when one goes.</summary>
        private void RestOnSpot(float dt)
        {
            _lurch *= Mathf.Exp(-4f * dt);
            float loose = 0f;
            foreach (float undone in _undone) loose += undone / _undone.Length;
            Quaternion lean = Quaternion.Euler(
                0f,
                4f * _lurch * Mathf.Sin(Time.time * 23f),
                5f * loose + 8f * _lurch * Mathf.Cos(Time.time * 19f));
            MoveTo(spot.position, spot.rotation * lean);
        }

        /// <summary>Tumbles in an arc back to its spot, worked out beside the vehicle so it can't miss.</summary>
        private void FlyBack()
        {
            float t = Mathf.Clamp01(_stateTime / returnTime);
            Vector3 position = spot.TransformPoint(Vector3.Lerp(_fromPlace, Vector3.zero, t))
                             + Vector3.up * (Mathf.Sin(Mathf.PI * t) * returnHeight);
            Quaternion turn = Quaternion.Slerp(_fromTurn, Quaternion.identity, t) * Quaternion.Euler(360f * t, 0f, 0f);
            MoveTo(position, spot.rotation * turn);
            if (t >= 1f) Decide(CargoState.Strapped);
        }

        /// <summary>Each strap rides up and shakes as it comes loose, then goes.</summary>
        private void ShowStraps()
        {
            for (int i = 0; i < straps.Length; i++)
            {
                if (straps[i] == null) continue;   // reported in Awake
                bool on = IsFastened(i);
                if (straps[i].activeSelf && !on && State == CargoState.Strapped) _lurch = 1f;
                if (straps[i].activeSelf != on) straps[i].SetActive(on);

                float shake = 0.015f * _undone[i] * Mathf.Sin(Time.time * 40f + i);
                straps[i].transform.localPosition = _strapRest[i] + new Vector3(0f, 0.08f * _undone[i], shake);
            }
        }

        // ============================================================
        // FOR WHOEVER WANTS IT
        // ============================================================

        /// <summary>A point on the cargo (world). Each axis runs from -0.5 to 0.5 of its size.</summary>
        public Vector3 PointOn(Vector3 fraction) =>
            transform.position + transform.rotation * Vector3.Scale(fraction, size);

        /// <summary>Every machine, every frame, from whoever holds it. It's lifted there, not snapped.</summary>
        public void PlaceAt(Vector3 position, Quaternion rotation)
        {
            if (State != CargoState.Held) return;
            float t = Mathf.SmoothStep(0f, 1f, _stateTime / LiftTime);
            MoveTo(Vector3.Lerp(spot.TransformPoint(_fromPlace), position, t),
                   Quaternion.Slerp(spot.rotation * _fromTurn, rotation, t));
        }

        private void MoveTo(Vector3 position, Quaternion rotation)
        {
            transform.SetPositionAndRotation(position, rotation);
            _place = spot.InverseTransformPoint(position);
            _turn = Quaternion.Inverse(spot.rotation) * rotation;
        }

        /// <summary>Where to pull at a strap (world): the top edge, on the side nearest to whoever is pulling.</summary>
        public Vector3 StrapPoint(int strap, Vector3 from)
        {
            float along = _strapRest[strap].z;
            Vector3 right = transform.TransformPoint(new Vector3(0.5f * size.x, 0.4f * size.y, along));
            Vector3 left = transform.TransformPoint(new Vector3(-0.5f * size.x, 0.4f * size.y, along));
            return (right - from).sqrMagnitude < (left - from).sqrMagnitude ? right : left;
        }

        /// <summary>SERVER: pull at a strap. 1 in total takes it off.</summary>
        public void ServerLoosen(int strap, float amount)
        {
            if (!RequireServer()) return;
            if (IsFastened(strap)) _undone[strap] = Mathf.Min(1f, _undone[strap] + amount);
        }

        /// <summary>SERVER: pick it up.</summary>
        public void ServerTake()
        {
            if (!RequireServer()) return;
            Decide(CargoState.Held);
        }

        /// <summary>SERVER: whoever holds it has got away with it. It's gone for good.</summary>
        public void ServerSteal()
        {
            if (!RequireServer()) return;
            if (State == CargoState.Held) Decide(CargoState.Stolen);
        }

        /// <summary>SERVER: let go of it. For now it always finds its way back to its spot.</summary>
        public void ServerDrop()
        {
            if (!RequireServer()) return;
            if (State == CargoState.Held) Decide(CargoState.Loose);
        }
    }
}