using System;
using Unity.Netcode;
using UnityEngine;
using Random = UnityEngine.Random;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.Characters
{
    /// <summary>
    /// The character's gun in hand: the mod gun family CharacterLoadout says is in hand (on its current form), or
    /// none. Lives on the character root; its brain's intent comes in through CharacterControl.
    ///
    /// What a shot is (rays, projectiles, a wave) is the form's shot type (WeaponDefinition.shot, Combat/Shots); this
    /// does what every shot has, the same for every type:
    /// Owner:  trigger -> predicted ammo/cooldown -> the shot type traces or spawns locally (instant feedback)
    ///         -> FireServerRpc with its ShotPayload.
    /// Server: the shot type checks the message, then sender and mode here, ShotValidator origin and fire rate, and
    ///         the pool -> the shot type applies it -> ShotClientsRpc so everyone else sees it.
    /// Every machine raises Fired; CharacterWeaponFx and CharacterWeaponPose turn it into a flash, a gunshot and kick. The
    /// shot type shows the rest (tracers, impacts, a wave, projectiles).
    ///
    /// Shooting is on foot only for now (CharacterMode.CanShoot: seated, the gun is put away). It fires from the
    /// hip or aimed down sights; from the hip the spread is wider (the shot's Hip Spread Multiplier), and while
    /// the gun is still coming up to aim it doesn't fire at all.
    /// While seated, every cast ignores the vehicle you're in, since your eye is inside it.
    ///
    /// Guns that charge fire when the trigger is let go: CharacterShooting.Charge.cs.
    ///
    /// No magazines and no reloading: each shot takes its round (more for a charged one) from the family's pool (CharacterLoadout). The
    /// server spends it when it accepts the shot, so the synced pool is the truth; the owner shows the synced pool
    /// minus its own shots the server hasn't counted yet, so the number drops the moment you fire.
    ///
    /// The server checks each family's shots with its own ShotValidator (origin, fire rate), rebuilt when
    /// the family's Serial changes (a new form). Switching families, or morphing the one in hand to another form,
    /// puts the old form away before drawing the new one.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterRoot), typeof(CharacterLoadout))]
    public sealed partial class CharacterShooting : NetworkBehaviour
    {
        private const float MaxCatchUp = 0.25f;      // s, cap on projectile fast-forward
        private const float UncountedTimeout = 1f;   // s after our last shot: any shot not yet counted never will be

        [Header("References")]
        [Tooltip("Shot origin: the EyePoint (CharacterSightline keeps it on the body's eyes, on every machine).")]
        [SerializeField] private EyePoint eye;

        [Header("Layers")]
        [Tooltip("What shots can hit: world + Hitbox layer")]
        [SerializeField] private LayerMask hitMask = ~0;
        [Tooltip("Static world only, NOT the Hitbox layer. The server rejects hits that pass through these.")]
        [SerializeField] private LayerMask lineOfSightBlockers = 1;

        [Header("Server Validation")]
        [Tooltip("Allowed gap between the reported origin and the server's view of the eye. " +
                 "Needs headroom for riding a moving vehicle (15 m/s * ~0.15 s ≈ 2.3 m).")]
        [Unit("m")][SerializeField, Min(0f)] private float originTolerance = 3f;
        [Tooltip("Allowed gap between a claimed hit point and the hitbox's position on the server")]
        [Unit("m")][SerializeField, Min(0f)] private float hitTolerance = 1.5f;
        [Tooltip("Extra shots let through at once, for packets that arrive bunched together")]
        [SerializeField, Min(0)] private int burstAllowance = 2;

        // ---- All machines ----
        private CharacterRoot _player;
        private CharacterLoadout _loadout;
        private CharacterRiding _riding;
        private CharacterWeaponFx _fx;   // optional: without it, shots work but show no flash or gunshot, and start at the eye
        private CharacterAim _aim;          // owner: recoil kicks it
        private ICharacterView _camera;  // a person's: shots aim at what's under its crosshair (null for an NPC)

        private readonly BarrelSpin _spin = new();   // this machine's, from the shots it sees; paces the owner's
        private int _spinHand = CharacterLoadout.Holstered;

        // ---- Owner (predicted) ----
        private readonly int[] _uncounted = new int[CharacterLoadout.FamilyCount];   // per family: shots fired the synced pool doesn't show yet
        private readonly int[] _seenAmmo = new int[CharacterLoadout.FamilyCount];    // per family: the synced pool, last frame
        private int _seenHand = CharacterLoadout.Holstered;
        private ushort _seenHandSerial;
        private WeaponDefinition _seenWeapon;
        private float _nextFireTime;
        private float _lastShotTime = float.NegativeInfinity;
        private bool _triggerHeld;
        private bool _semiAutoLatched;
        private int _burstLeft;                 // rounds of the current burst still to fire
        private float _nextBurstRoundTime;
        private WeaponDefinition _burstWeapon;  // a burst stops if the gun in hand changes
        private int _burstHand;
        private float _aimStartTime = float.NegativeInfinity;
        private bool _wasArmed;
        private float _drawEndTime = float.NegativeInfinity;
        private float _holsterEndTime;

        // ---- Events (for presentation: CharacterWeaponFx, CharacterUpperBodyAnimation, CharacterWeaponPose) ----

        /// <summary>A shot was fired (once per shot, not per pellet): on the owner when it fires,
        /// on everyone else when the server relays it.</summary>
        public event Action Fired;

        /// <summary>
        /// The last shot's left/right, -1..1 (as a share of Recoil Yaw and Kick Yaw), set just before Fired. The
        /// owner's camera recoil uses the same roll; other machines roll their own (looks only, not synced).
        /// </summary>
        public float ShotSide { get; private set; }

        // ---- For the HUD (owner) ----
        /// <summary>The weapon in hand, or null (holstered). Every machine.</summary>
        public WeaponDefinition Weapon => _loadout.InHandWeapon;
        /// <summary>OWNER: rounds left in the pool of the family in hand (0 when holstered).</summary>
        public int Ammo => AmmoIn(_loadout.InHand);
        /// <summary>
        /// OWNER: rounds left in a family's pool: the synced pool minus our shots the server hasn't counted yet.
        /// Elsewhere it's just the synced pool.
        /// </summary>
        public int AmmoIn(int family) =>
            family >= 0 && family < CharacterLoadout.FamilyCount ? Mathf.Max(0, _loadout.Ammo(family) - _uncounted[family]) : 0;

        /// <summary>OWNER: still raising the gun to aim (blocks firing). Lasts the weapon's ADS Time.</summary>
        public bool IsRaisingToAim => _aiming.Value && Weapon != null && Time.time < _aimStartTime + Weapon.handling.adsTime;

        /// <summary>
        /// OWNER: putting a gun away and/or bringing one up (blocks firing and aiming). When switching, this
        /// covers both: the old gun goes away, then the new one comes up.
        /// </summary>
        public bool IsDrawing => Time.time < _drawEndTime;

        // ---- For presentation (all machines) ----
        /// <summary>How fast the barrel is spinning, 0 to 1 (always 1 for a gun without Spin Up, or none).</summary>
        public float Spin => Weapon != null ? _spin.At(Weapon.firing, Time.time) : 1f;
        /// <summary>How long after its last shot the gun still counts as firing (s).</summary>
        public float FiringLasts => Weapon != null ? Weapon.firing.Lasting(Spin) : 0f;
        /// <summary>Aiming down sights (synced).</summary>
        public bool IsAiming => _aiming.Value;

        /// <summary>The character's mode (on foot, driver, passenger). Seats are server-written, so this works everywhere.</summary>
        private CharacterMode Mode => _riding != null ? _riding.Mode : CharacterMode.OnFoot;

        /// <summary>Gun out: has a weapon, hands free, and a mode that allows shooting. Works on every machine.</summary>
        public bool IsArmed
        {
            get
            {
                if (Weapon == null) return false;
                if (_player.IsHolding) return false;
                if (!Mode.CanShoot()) return false;
                return true;
            }
        }

        // ============================================================
        // LIFECYCLE
        // ============================================================

        private void Awake()
        {
            _player = GetComponent<CharacterRoot>();
            _loadout = GetComponent<CharacterLoadout>();
            _riding = GetComponent<CharacterRiding>();
            _fx = GetComponent<CharacterWeaponFx>();
            if (_fx == null)
                Debug.LogWarning($"{name}: no CharacterWeaponFx; shots will have no muzzle flash or gunshot, and tracers and projectiles start at the eye.", this);
            _aim = GetComponent<CharacterAim>();
            _camera = GetComponent<ICharacterView>();
            if (eye == null)
                Debug.LogError($"{name}: CharacterShooting has no EyePoint assigned.", this);
        }

        private void Update()
        {
            if (IsServer) ServerTrackGuns();
            TrackSpin();
            TrackCharge();
            if (!IsOwner) return;

            TrackGuns();
            PublishViewState();
            bool charging = TickCharge();
            if (Weapon == null)
            {
                _wasArmed = false;
                _burstLeft = 0;
                return;
            }
            int hand = _loadout.InHand;

            bool armed = IsArmed;
            if (armed && !_wasArmed) BeginDraw(Time.time, Weapon);   // hands free again, or drawn from holstered
            else if (!armed && _wasArmed) BeginHolster(Weapon);      // picked something up, took the wheel...
            _wasArmed = armed;

            if (charging) return;
            if (_burstLeft > 0) TickBurst(hand, armed);   // a burst finishes whether or not the trigger is still held

            if (!_triggerHeld)
            {
                _semiAutoLatched = false;
                return;
            }

            // From the hip or aimed down sights, but not mid-raise (the gun is moving between the two).
            if (!armed || IsRaisingToAim || _semiAutoLatched || IsDrawing || _burstLeft > 0 || Time.time < _nextFireTime)
                return;

            if (AmmoIn(hand) < Weapon.firing.RoundsAt(0f))
            {
                _semiAutoLatched = true;   // one dry click per pull
                return;
            }

            if (Weapon.shot == null)
            {
                _semiAutoLatched = true;   // one error per pull
                Debug.LogError($"[CharacterShooting] {name}: {Weapon.name} has no Shot, so it can't fire. " +
                               "Pick a shot type in that WeaponDefinition's Shot dropdown.", Weapon);
                return;
            }

            if (Weapon.firing.Charges)
            {
                BeginCharge(hand);   // fires when the trigger is let go
                return;
            }

            if (!Weapon.firing.automatic) _semiAutoLatched = true;
            // Shots only leave on a frame. One that came due since the last frame counts from when it was due, not from now, or
            // every shot would round up to a whole frame and the rate of fire would drop with the frame rate.
            bool dueThisFrame = Time.time - _nextFireTime < Time.deltaTime;
            _nextFireTime = (dueThisFrame ? _nextFireTime : Time.time) + Weapon.firing.IntervalAt(_spin.IfFired(Weapon.firing, Time.time));
            _burstLeft = Weapon.firing.burstCount - 1;
            _nextBurstRoundTime = Time.time + Weapon.firing.burstInterval;
            _burstWeapon = Weapon;
            _burstHand = hand;
            FireRound(hand);
        }

        /// <summary>Every machine: the barrel stops when the gun is put away or swapped for another family's, or its holder goes
        /// down. Another form of the same family keeps it spinning.</summary>
        private void TrackSpin()
        {
            int hand = _loadout.InHand;
            bool down = _player.Ragdoll != null && _player.Ragdoll.IsDownSynced;
            if (hand == _spinHand && IsArmed && !down) return;
            _spinHand = hand;
            _spin.Reset();
            _serverSpin.Reset();
        }

        /// <summary>OWNER: the rest of a burst, Burst Interval apart. Stops if the gun changes, is put away or runs dry.</summary>
        private void TickBurst(int hand, bool armed)
        {
            if (Weapon != _burstWeapon || hand != _burstHand || !armed || IsDrawing || AmmoIn(hand) < Weapon.firing.RoundsAt(0f))
            {
                _burstLeft = 0;
                return;
            }
            if (Time.time < _nextBurstRoundTime) return;

            _burstLeft--;
            _nextBurstRoundTime += Weapon.firing.burstInterval;
            FireRound(hand);
        }

        /// <summary>OWNER: one shot: its rounds counted against the pool at once, then fired (or gone off in the hands).</summary>
        private void FireRound(int hand, float charge = 1f, bool overloads = false)
        {
            ShotCharge = charge;
            _uncounted[hand] += Weapon.firing.RoundsAt(charge);
            _lastShotTime = Time.time;
            _spin.Fired(Weapon.firing, Time.time);
            FireLocal(overloads);
        }

        // ============================================================
        // INPUT (owner, called by CharacterControl)
        // ============================================================

        public void SetTrigger(bool held) => _triggerHeld = held;

        /// <summary>Aim down sights (only while armed).</summary>
        public void SetAiming(bool aiming)
        {
            if (!IsOwner) 
                return;
            bool value = aiming && IsArmed && !IsDrawing;

            if (_aiming.Value == value) 
                return;
            if (value) 
                _aimStartTime = Time.time;
            _aiming.Value = value;
        }

        // ============================================================
        // GUNS (what's carried and in hand)
        // ============================================================

        /// <summary>
        /// OWNER: when the synced pool drops, the server has counted that many of our shots. A different family in
        /// hand, or the one in hand morphing to another form, drops the aim, and if the old form was out it's put
        /// away first; the new one is drawn once it's gone (from holstered, Update's usual draw covers it). Each
        /// takes that form's Draw Time.
        /// </summary>
        private void TrackGuns()
        {
            if (!_loadout.IsReady) return;
            for (int f = 0; f < CharacterLoadout.FamilyCount; f++)
            {
                int synced = _loadout.Ammo(f);
                if (synced < _seenAmmo[f]) _uncounted[f] = Mathf.Max(0, _uncounted[f] - (_seenAmmo[f] - synced));
                _seenAmmo[f] = synced;
                // A shot the server dropped is never counted: long after our last shot, trust the synced pool.
                if (Time.time > _lastShotTime + UncountedTimeout) _uncounted[f] = 0;
            }

            int hand = _loadout.InHand;
            ushort handSerial = hand == CharacterLoadout.Holstered ? (ushort)0 : _loadout.Family(hand).Serial;
            if (hand == _seenHand && handSerial == _seenHandSerial) return;

            WeaponDefinition before = _seenWeapon, now = Weapon;
            _seenHand = hand;
            _seenHandSerial = handSerial;
            _seenWeapon = now;

            if (_aiming.Value) _aiming.Value = false;

            if (before == null || !_wasArmed) return;   // nothing was out to put away
            BeginHolster(before);
            if (now != null) BeginDraw(_holsterEndTime, now);
        }

        private void BeginDraw(float start, WeaponDefinition gun)
        {
            _drawEndTime = start + gun.handling.drawTime;
        }

        private void BeginHolster(WeaponDefinition gun)
        {
            _holsterEndTime = Time.time + gun.handling.drawTime;
        }

        // ============================================================
        // FIRING (owner)
        // ============================================================

        private void FireLocal(bool overloads)
        {
            Vector3 origin = EyePosition;
            Vector3 baseDir = (GetAimPoint() - origin).normalized;

            // The shot type traces or spawns locally and shows it at once; the server checks it and tells the rest.
            // Gone off in the hands: nothing flies, the server does it all.
            ShotPayload shot = overloads ? new ShotPayload { Origin = origin, Way = baseDir, Overloaded = true }
                                         : Weapon.shot.OwnerFire(Weapon, this, origin, baseDir);
            shot.Charge = ShotCharge;
            FireServerRpc(shot);

            // One roll for this shot's left/right: the camera recoil and the held gun's kick go the same way.
            ShotSide = Random.Range(-1f, 1f);
            Fired?.Invoke();
            OwnerKick(baseDir);

            if (_aim != null)
                _aim.AddRecoil(-Weapon.recoil.pitch * ShotStrength, Weapon.recoil.yaw * ShotSide * ShotStrength, Weapon.recoil.returnSpeed);
        }

        /// <summary>
        /// The point under the crosshair. Shots go from the eye to this point, so they still land
        /// on the crosshair if the camera is ever offset from the eye. The camera's jolt doesn't count (AimView).
        /// </summary>
        private Vector3 GetAimPoint()
        {
            Pose view;
            if (_camera != null && _camera.ViewTransform != null)
                view = _camera.AimView;
            else
            {
                Transform from = eye != null ? eye.transform : transform;
                view = new Pose(from.position, from.rotation);
            }
            Vector3 forward = view.forward;

            if (ShotQuery.Cast(view.position, forward, 0f, Weapon.damage.range, hitMask, transform, SeatedVehicle(), out RaycastHit hit) &&
                Vector3.Dot(hit.point - EyePosition, forward) > 0.5f)   // ignore anything between the camera and the eye
                return hit.point;

            return view.position + forward * Weapon.damage.range;
        }

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>Where shots visually start on this machine (the muzzle you see), for projectile visuals.</summary>
        public Vector3 MuzzlePosition => _fx != null ? _fx.MuzzlePosition : EyePosition;

        /// <summary>Where shots start: the eye. Exists on every machine (the view uses it to aim the body's gun).</summary>
        public Vector3 EyePosition => eye.Position;

        /// <summary>The vehicle we're seated in, or null. Seats are server-written, so this works everywhere.</summary>
        private Transform SeatedVehicle()
        {
            return _player.TryGetVehicle(out NetworkObject vehicle) ? vehicle.transform : null;
        }
    }
}