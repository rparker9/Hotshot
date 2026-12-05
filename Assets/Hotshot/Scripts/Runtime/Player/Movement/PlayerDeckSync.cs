using System;
using Unity.Netcode;
using UnityEngine;

namespace Hotshot.Player
{
    /// <summary>
    /// Keeps a player who stands on a moving vehicle (a truck bed) glued to that vehicle on every machine.
    ///
    /// The owner's PlayerMovement reports where it is ON the deck (the vehicle's local space), and other machines place
    /// the player at that spot on THEIR copy of the vehicle, every frame after it moves. Without this, the world
    /// position the NetworkTransform sends is from the owner's view of the truck a moment ago: at speed, other players
    /// see the rider metres behind the truck.
    ///
    /// Off the deck it does nothing and the NetworkTransform moves the player as usual. Stepping off blends from the
    /// deck spot to the NetworkTransform's spot over Leave Blend, so it doesn't pop.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerDeckSync : NetworkBehaviour
    {
        [Tooltip("How quickly other machines follow the rider's spot on the deck (per second). Higher = tighter, but " +
                 "shows the network's 30 Hz steps.")]
        [SerializeField, Min(1f)] private float followRate = 20f;

        [Tooltip("Seconds to blend from the deck spot back to the network position after stepping off.")]
        [SerializeField, Min(0f)] private float leaveBlend = 0.25f;

        public struct DeckState : INetworkSerializable, IEquatable<DeckState>
        {
            public NetworkObjectReference Deck;   // the vehicle; default = not on a deck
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

        private readonly NetworkVariable<DeckState> _state =
            new(writePerm: NetworkVariableWritePermission.Owner);

        // Other machines
        private Transform _deck;
        private Vector3 _shownLocal;
        private bool _showing;
        private Vector3 _leaveOffset;     // deck spot minus network spot, at the moment of stepping off
        private float _leaveTimer;
        private Vector3 _netPos, _written;  // the NetworkTransform's latest position, and what we last drew

        /// <summary>OWNER: standing on (or jumping above) this vehicle, at this spot in its local space.</summary>
        public void OwnerSet(NetworkObject deck, Vector3 local)
        {
            if (!IsOwner || !IsSpawned) return;
            // Centimetre steps, so standing still doesn't resend every tick.
            local = new Vector3(Mathf.Round(local.x * 100f), Mathf.Round(local.y * 100f), Mathf.Round(local.z * 100f)) / 100f;
            var next = new DeckState { OnDeck = true, Deck = deck, Local = local };
            if (!next.Equals(_state.Value)) _state.Value = next;
        }

        /// <summary>OWNER: off the deck.</summary>
        public void OwnerClear()
        {
            if (!IsOwner || !IsSpawned || !_state.Value.OnDeck) return;
            _state.Value = default;
        }

        /// <summary>Per-frame presentation. PlayerRoot calls this, in its frame order.</summary>
        internal void LateTick()
        {
            if (!IsSpawned || IsOwner) return;

            // Whatever the NetworkTransform put there this frame (if it didn't move us, keep its last value).
            if (transform.position != _written) _netPos = transform.position;

            DeckState state = _state.Value;
            Transform deck = null;
            if (state.OnDeck && state.Deck.TryGet(out NetworkObject deckObject)) deck = deckObject.transform;

            if (deck != null)
            {
                if (!_showing || deck != _deck)
                {
                    _deck = deck;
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
                Vector3 last = _deck != null ? _deck.TransformPoint(_shownLocal) : _netPos;
                _leaveOffset = last - _netPos;
                _leaveTimer = leaveBlend;
                _showing = false;
                _deck = null;
            }

            if (_leaveTimer > 0f)
            {
                _leaveTimer -= Time.deltaTime;
                float k = leaveBlend > 0f ? Mathf.Clamp01(_leaveTimer / leaveBlend) : 0f;
                _written = transform.position = _netPos + _leaveOffset * k;
            }
        }
    }
}
