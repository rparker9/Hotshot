using UnityEngine;
using Hotshot.Combat;
using Hotshot.Core;
using Hotshot.World;

namespace Hotshot.Characters
{
    /// <summary>
    /// What a shot's shove does to a character (IShotShove; the weapon's Character Impulse, falling off with range).
    /// The SERVER decides; a standing character climbs a ladder:
    ///   1. flinch: every hit (CharacterHitReaction, cosmetic);
    ///   2. stagger: shoves adding up past Stagger Speed: slid back along the shot with little control for Stagger Time
    ///      (CharacterMovement.ServerShove: the owner moves, so there's no lag on your own body);
    ///   3. knockdown: past Knock Over Speed (CharacterRagdoll.Body.cs), launched along the shot.
    /// Shoves add up for about half a second (PushMeter, shared with other pushes), so a stagger then another hit drops
    /// them. Where it hits matters for the knockdown: legs and feet count more (a sweep), arms, hands and the head less.
    /// Down or dead: the physics skeleton is shoved at the point. Seated or getting up: nothing.
    /// </summary>
    public sealed partial class CharacterRagdoll : IShotShove
    {
        [Header("Shot reactions (standing)")]
        [Tooltip("Shot shoves adding up to this (m/s, within about half a second) stagger a standing character. Higher = " +
                 "only big hits stagger.")]
        [Unit("m/s")][SerializeField, Min(0f)] private float staggerSpeed = 1f;
        [Tooltip("How long (s) a stagger takes control away. Also the least time between two staggers.")]
        [Unit("s")][SerializeField, Min(0f)] private float staggerTime = 0.4f;
        [Tooltip("How much a hit to the legs or feet counts toward a knockdown (1 = like the body). Higher = easier to sweep.")]
        [SerializeField, Min(0f)] private float legKnock = 1.5f;
        [Tooltip("How much a hit to the arms or hands counts toward a knockdown.")]
        [SerializeField, Min(0f)] private float armKnock = 0.6f;
        [Tooltip("How much a headshot counts toward a knockdown.")]
        [SerializeField, Min(0f)] private float headKnock = 0.75f;

        private Vector3 _shotShove;        // this step's shot shoves, standing (m/s): a stagger slides by it
        private float _staggerReadyAt;

        // Debug: the last shot shove
        private float _lastShoveSpeed, _lastShoveTime = -1f;
        private Hitbox.BodyPart _lastShovePart;
        private string _lastShoveResult = "";

        /// <summary>SERVER: a shot shoved us at this hitbox (N·s, along the shot).</summary>
        public void ServerShotShove(Hitbox hitbox, Vector3 impulse, Vector3 point)
        {
            if (!_ready || !RequireServer() || hitbox == null) return;

            Vector3 speed = impulse / Mathf.Max(Mass, 1f);
            _lastShoveSpeed = speed.magnitude;
            _lastShovePart = hitbox.Part;
            _lastShoveTime = Time.time;

            switch (_phase)
            {
                case Phase.Down:
                case Phase.Dead:
                    JointedPush.Push(_phys, impulse, point, ForceMode.Impulse);
                    _lastShoveResult = "body shoved";
                    break;

                case Phase.Up when !_player.IsSeated:
                    Vector3 lately = _pushed.Add(speed * KnockShare(hitbox.Part));
                    if (lately.magnitude >= knockOverSpeed)
                    {
                        _pushed.Reset();
                        _shotShove = Vector3.zero;
                        _lastShoveResult = "knocked down";
                        ServerKnockDown(lately, point, lately);
                        break;
                    }
                    _shotShove += speed;   // a stagger, if it comes to one, on the next physics step (all pellets in)
                    _lastShoveResult = "flinch";
                    break;

                default:
                    _lastShoveResult = _player.IsSeated ? "seated: nothing" : "getting up: nothing";
                    break;
            }
        }

        /// <summary>SERVER, every physics step while up: this step's shoves, added up with recent ones, stagger us.</summary>
        private void ServerStaggerFromShots()
        {
            if (_shotShove == Vector3.zero) return;
            Vector3 shove = _shotShove;
            _shotShove = Vector3.zero;

            if (_player.IsSeated || _player.Movement == null) return;
            if (_pushed.Add(Vector3.zero).magnitude < staggerSpeed || Time.time < _staggerReadyAt) return;

            _staggerReadyAt = Time.time + staggerTime;
            _lastShoveResult = "staggered";
            _player.Movement.ServerShove(Vector3.ProjectOnPlane(shove, Vector3.up), staggerTime);
        }

        private float KnockShare(Hitbox.BodyPart part) => part switch
        {
            Hitbox.BodyPart.Leg or Hitbox.BodyPart.Foot => legKnock,
            Hitbox.BodyPart.Arm or Hitbox.BodyPart.Hand => armKnock,
            Hitbox.BodyPart.Head => headKnock,
            _ => 1f,
        };

        /// <summary>Debug: the last shot shove, on the server.</summary>
        private void DebugShotRow(DebugSheet sheet)
        {
            if (!IsServer || _lastShoveTime < 0f) return;
            float ago = Time.time - _lastShoveTime;
            sheet.Row("Shot shove", $"{_lastShoveSpeed:0.00} m/s ({_lastShovePart}): {_lastShoveResult}, {ago:0.0}s ago",
                      ago < 2f ? DebugStyle.Warn : (Color?)null);
        }
    }
}
