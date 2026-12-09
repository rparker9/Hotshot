using UnityEngine;
using Hotshot.Core;

namespace Hotshot.Cargo
{
    public enum CargoState { Strapped, Held, Loose }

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
        [Tooltip("Where it's strapped: an empty object on the vehicle, at the middle of the cargo.")]
        [SerializeField] private Transform spot;
        [Tooltip("Its size. Hands reach for points on a box this big.")]
        [Unit("m")][SerializeField] private Vector3 size = new(0.8f, 0.5f, 1f);
        [Tooltip("What holds it down. They come off one by one, in this order.")]
        [SerializeField] private GameObject[] straps = new GameObject[0];

        [Header("Dropped")]
        [Tooltip("How long it takes to land back in its spot.")]
        [Unit("s")][SerializeField, Min(0.1f)] private float returnTime = 0.8f;
        [Unit("m")][SerializeField, Min(0f)] private float returnHeight = 1.5f;

        private float _stateTime;
        private Vector3 _looseFrom;        // in the spot's space
        private Quaternion _looseTurn;
        private float _lurch;              // 1 = just jolted, fades to 0
        private int _strapsOn;

        public CargoState State { get; private set; }
        /// <summary>0 = strapped down tight, 1 = free to take.</summary>
        public float Undone { get; private set; }

        /// <summary>Start a state. Everything it needs is set up here, whatever came before.</summary>
        private void Enter(CargoState state)
        {
            State = state;
            _stateTime = 0f;

            switch (state)
            {
                case CargoState.Strapped:
                    Undone = 0f;
                    _lurch = 1f;
                    break;
                case CargoState.Loose:
                    _looseFrom = spot.InverseTransformPoint(transform.position);
                    _looseTurn = Quaternion.Inverse(spot.rotation) * transform.rotation;
                    break;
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
            Quaternion lean = Quaternion.Euler(
                0f,
                4f * _lurch * Mathf.Sin(Time.time * 23f),
                5f * Undone + 8f * _lurch * Mathf.Cos(Time.time * 19f));
            transform.SetPositionAndRotation(spot.position, spot.rotation * lean);
        }

        /// <summary>Tumbles in an arc back to its spot, worked out beside the vehicle so it can't miss.</summary>
        private void FlyBack()
        {
            float t = Mathf.Clamp01(_stateTime / returnTime);
            Vector3 position = spot.TransformPoint(Vector3.Lerp(_looseFrom, Vector3.zero, t))
                             + Vector3.up * (Mathf.Sin(Mathf.PI * t) * returnHeight);
            Quaternion turn = Quaternion.Slerp(_looseTurn, Quaternion.identity, t) * Quaternion.Euler(360f * t, 0f, 0f);
            transform.SetPositionAndRotation(position, spot.rotation * turn);
            if (t >= 1f) Decide(CargoState.Strapped);
        }

        private void ShowStraps()
        {
            int on = State == CargoState.Strapped
                ? straps.Length - Mathf.FloorToInt(Undone * straps.Length + 0.001f)
                : 0;
            if (on < _strapsOn) _lurch = 1f;
            _strapsOn = on;

            // Off in order: the first one goes first.
            for (int i = 0; i < straps.Length; i++)
                if (straps[i] != null) straps[i].SetActive(i >= straps.Length - on);
        }

        // ============================================================
        // FOR WHOEVER WANTS IT
        // ============================================================

        /// <summary>A point on the cargo (world). Each axis runs from -0.5 to 0.5 of its size.</summary>
        public Vector3 PointOn(Vector3 fraction) =>
            transform.position + transform.rotation * Vector3.Scale(fraction, size);

        /// <summary>Every machine, every frame, from whoever holds it.</summary>
        public void PlaceAt(Vector3 position, Quaternion rotation)
        {
            if (State == CargoState.Held) transform.SetPositionAndRotation(position, rotation);
        }

        /// <summary>SERVER: work at the straps. 1 in total frees it.</summary>
        public void ServerUndo(float amount)
        {
            if (!RequireServer()) return;
            if (State == CargoState.Strapped) Undone = Mathf.Min(1f, Undone + amount);
        }

        /// <summary>SERVER: pick it up.</summary>
        public void ServerTake()
        {
            if (!RequireServer()) return;
            Decide(CargoState.Held);
        }

        /// <summary>SERVER: let go of it. For now it always finds its way back to its spot.</summary>
        public void ServerDrop()
        {
            if (!RequireServer()) return;
            if (State == CargoState.Held) Decide(CargoState.Loose);
        }
    }
}