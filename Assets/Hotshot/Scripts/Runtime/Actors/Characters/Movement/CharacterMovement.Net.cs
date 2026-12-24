using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Characters
{
    /// <summary>
    /// Deck sync: keeps a character who stands on a moving vehicle (a truck bed) glued to it on every machine.
    ///
    /// The owner reports where it is ON the deck (the vehicle's local space), and other machines place the character at
    /// that spot on THEIR copy of the vehicle, every frame after it moves. Without this, the world position the
    /// NetworkTransform sends is from the owner's view of the truck a moment ago: at speed, other machines see the
    /// rider metres behind the truck.
    ///
    /// Off the deck it does nothing and the NetworkTransform moves the character as usual. Stepping off blends from the
    /// deck spot to the NetworkTransform's spot over Leave Blend, so it doesn't pop.
    /// </summary>
    public sealed partial class CharacterMovement
    {
        [Header("Remote copies on a deck")]
        [Tooltip("How quickly other machines follow a rider's spot on the deck (per second). Higher = tighter, but " +
                 "shows the network's 30 Hz steps.")]
        [SerializeField, Min(1f)] private float followRate = 20f;

        [Tooltip("Seconds to blend from the deck spot back to the network position after stepping off.")]
        [SerializeField, Min(0f)] private float leaveBlend = 0.25f;

        public struct DeckState : INetworkSerializable, IEquatable<DeckState>
        {
            public NetworkObjectReference Deck;   // the vehicle
            public Vector3 Local;                 // where on it, in its local space
            public bool OnDeck;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref OnDeck);
                if (!OnDeck) return;
                serializer.SerializeValue(ref Deck);
                serializer.SerializeValue(ref Local);
            }

            public bool Equals(DeckState other) =>
                OnDeck == other.OnDeck && (!OnDeck || (Deck.Equals(other.Deck) && Local == other.Local));
            public override bool Equals(object obj) => obj is DeckState other && Equals(other);
            public override int GetHashCode() => OnDeck ? HashCode.Combine(Deck, Local) : 0;
        }

        private readonly NetworkVariable<DeckState> _deck =
            new(writePerm: NetworkVariableWritePermission.Owner);

        // Other machines
        private Transform _remoteDeck;
        private Vector3 _shownLocal;
        private bool _showing;
        private Vector3 _leaveOffset;       // deck spot minus network spot, at the moment of stepping off
        private float _leaveTimer;
        private Vector3 _netPos, _written;  // the NetworkTransform's latest position, and what we last drew

        /// <summary>
        /// Every machine: the vehicle this character stands on, from the synced deck state (null when not on one). The
        /// owner's own controller has it first-hand as Platform; this is how the server knows for everyone else.
        /// </summary>
        public Rigidbody SyncedDeck =>
            _deck.Value.OnDeck && _deck.Value.Deck.TryGet(out NetworkObject deck) ? deck.GetComponent<Rigidbody>() : null;

        /// <summary>OWNER: standing on (or jumping above) this vehicle, at this spot in its local space.</summary>
        private void OwnerSetDeck(NetworkObject deck, Vector3 local)
        {
            if (!IsOwner || !IsSpawned) return;
            // Centimetre steps, so standing still doesn't resend every tick.
            local = new Vector3(Mathf.Round(local.x * 100f), Mathf.Round(local.y * 100f), Mathf.Round(local.z * 100f)) / 100f;
            var next = new DeckState { OnDeck = true, Deck = deck, Local = local };
            if (!next.Equals(_deck.Value)) _deck.Value = next;
        }

        /// <summary>OWNER: off the deck.</summary>
        private void OwnerClearDeck()
        {
            if (!IsOwner || !IsSpawned || !_deck.Value.OnDeck) return;
            _deck.Value = default;
        }

        /// <summary>Other machines, every frame: put this character on its spot on our copy of the deck.</summary>
        private void RemoteDeckTick()
        {
            if (!IsSpawned) return;

            // Whatever the NetworkTransform put there this frame (if it didn't move us, keep its last value).
            if (transform.position != _written) _netPos = transform.position;

            DeckState state = _deck.Value;
            Transform deck = null;
            if (state.OnDeck && state.Deck.TryGet(out NetworkObject deckObject)) deck = deckObject.transform;

            if (deck != null)
            {
                if (!_showing || deck != _remoteDeck)
                {
                    _remoteDeck = deck;
                    _shownLocal = state.Local;
                    _showing = true;
                }
                else
                {
                    _shownLocal = Vector3.Lerp(_shownLocal, state.Local, 1f - Mathf.Exp(-followRate * Time.deltaTime));
                }
                _written = transform.position = deck.TransformPoint(_shownLocal);
                return;
            }

            if (_showing)
            {
                // Just stepped off: start from where we were drawn and ease into the network position.
                Vector3 last = _remoteDeck != null ? _remoteDeck.TransformPoint(_shownLocal) : _netPos;
                _leaveOffset = last - _netPos;
                _leaveTimer = leaveBlend;
                _showing = false;
                _remoteDeck = null;
            }

            if (_leaveTimer > 0f)
            {
                _leaveTimer -= Time.deltaTime;
                float k = leaveBlend > 0f ? Mathf.Clamp01(_leaveTimer / leaveBlend) : 0f;
                _written = transform.position = _netPos + _leaveOffset * k;
            }
        }

        // ============================================================
        // STAGGERED (a shot's shove: CharacterRagdoll decides, the owner moves)
        // ============================================================

        /// <summary>Owner: staggered: little control (Stagger Control), the shove sliding out (Stagger Decel).</summary>
        public bool IsStaggered => Time.time < _staggerUntil;

        /// <summary>
        /// SERVER: shove this character (m/s, flat) and stagger it for this long. Movement is the owner's, so it's sent
        /// there (or applied here for the host's own player and NPCs).
        /// </summary>
        public void ServerShove(Vector3 velocity, float seconds)
        {
            if (!IsServer)
            {
                Debug.LogError($"[CharacterMovement] {name}: ServerShove is server-only.", this);
                return;
            }
            if (IsOwner) OwnerShove(velocity, seconds);
            else ShoveOwnerRpc(velocity, seconds);
        }

        [Rpc(SendTo.Owner)]
        private void ShoveOwnerRpc(Vector3 velocity, float seconds)
        {
            if (!(velocity.sqrMagnitude < 2500f) || !(seconds >= 0f && seconds < 5f)) return;   // over 50 m/s, or NaN
            OwnerShove(velocity, seconds);
        }

        /// <summary>
        /// OWNER: a gun's kick: thrown along this way (length 1), as fast as it takes to rise Height straight up against
        /// gravity. Added on the next physics step if we're in the air then (on the ground it's dropped), with full
        /// control (it isn't a stagger).
        /// </summary>
        public void OwnerLaunch(Vector3 way, float height)
        {
            if (!IsOwner || settings == null) return;
            _launch += way.normalized * Mathf.Sqrt(2f * Mathf.Abs(settings.gravity) * height);
        }

        private void OwnerShove(Vector3 velocity, float seconds)
        {
            if (!IsActive) return;   // down or seated by the time it arrived
            _shove += velocity;
            _staggerUntil = Mathf.Max(_staggerUntil, Time.time + seconds);
        }
    }
}
