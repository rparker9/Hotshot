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
    /// Owner:  trigger -> predicted ammo/cooldown -> trace or spawn locally (instant feedback) -> RPC to server.
    /// Server: checks sender and seat here, then ShotValidator checks origin, fire rate, ammo and hits
    ///         -> applies damage -> RPC to others so they see the shot.
    /// Every machine raises the events below; CharacterWeaponFx and CharacterWeaponPose turn them into flashes, tracers and kick.
    ///
    /// Hitscan is "client-reported, server-validated", the same idea as CharacterInteraction's reach check:
    /// the shooter says what it hit and the server checks the claim is plausible (near the hitbox,
    /// no wall in the way). It trusts clients more than a competitive shooter would, which is fine for co-op.
    ///
    /// Shooting is on foot only for now (CharacterMode.CanShoot: seated, the gun is put away), and only aimed down
    /// sights: the trigger does nothing from the hip.
    /// While seated, every cast ignores the vehicle you're in, since your eye is inside it.
    ///
    /// Each family keeps its own magazine: predicted per family on the owner, and checked per family on the
    /// server (one ShotValidator per family, rebuilt when the family's Serial changes: a new form, or a refill).
    /// Switching families, or morphing the one in hand to another form, drops a reload in progress and puts the
    /// old form away before drawing the new one.
    ///
    /// Reloading takes rounds from the family's own pool (CharacterLoadout). The owner decides how many when the
    /// reload starts (all it needs, or what's left); the server takes them from the pool when its own copy of the
    /// reload finishes.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterRoot), typeof(CharacterLoadout))]
    public sealed partial class CharacterShooting : NetworkBehaviour
    {
        private const float MaxCatchUp = 0.25f;      // s, cap on projectile fast-forward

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
        private CharacterWeaponFx _fx;   // optional: without it, shots work but show no flash/tracer/impact
        private CharacterAim _aim;          // owner: recoil kicks it
        private ICharacterView _camera;  // a person's: shots aim at what's under its crosshair (null for an NPC)

        // ---- Owner (predicted) ----
        private readonly int[] _ammo = new int[CharacterLoadout.FamilyCount];   // per family
        private readonly ushort[] _seenSerial = new ushort[CharacterLoadout.FamilyCount];
        private int _seenHand = CharacterLoadout.Holstered;
        private ushort _seenHandSerial;
        private WeaponDefinition _seenWeapon;
        private float _nextFireTime;
        private float _reloadEndTime = -1f;
        private float _reloadSeenTime;        // all machines: when this machine saw the current reload start
        private int _reloadFill;              // owner: rounds the current reload will load
        private bool _triggerHeld;
        private bool _semiAutoLatched;
        private float _aimStartTime = float.NegativeInfinity;
        private bool _wasArmed;
        private float _drawEndTime = float.NegativeInfinity;
        private float _holsterEndTime;

        // ---- Events (for presentation: CharacterWeaponFx, CharacterUpperBodyAnimation, CharacterWeaponPose) ----

        /// <summary>A shot was fired (once per shot, not per pellet): on the owner when it fires,
        /// on everyone else when the server relays it.</summary>
        public event Action Fired;

        /// <summary>A hitscan shot's results, for tracers and impacts. Raised alongside Fired (before it).</summary>
        public event Action<ShotHit[]> HitscanShot;

        /// <summary>A reload started: on the owner when it's pressed, on everyone else when the synced
        /// reloading state arrives. (Like Fired.)</summary>
        public event Action ReloadStarted;

        // ---- For the HUD (owner) ----
        /// <summary>The weapon in hand, or null (holstered). Every machine.</summary>
        public WeaponDefinition Weapon => _loadout.InHandWeapon;
        /// <summary>OWNER: rounds in the magazine of the gun in hand.</summary>
        public int Ammo => _loadout.InHand == CharacterLoadout.Holstered ? 0 : _ammo[_loadout.InHand];
        /// <summary>OWNER: rounds in the magazine of this family, in hand or not.</summary>
        public int AmmoIn(int family) => family >= 0 && family < _ammo.Length ? _ammo[family] : 0;

        /// <summary>Rounds in the pool of the family in hand (not loaded). Synced from the server.</summary>
        public int Reserve => _loadout.InHand == CharacterLoadout.Holstered ? 0 : _loadout.Reserve(_loadout.InHand);
        public bool IsReloading => _reloadEndTime >= 0f;

        /// <summary>OWNER: still raising the gun to aim (blocks firing). Lasts the weapon's ADS Time.</summary>
        public bool IsRaisingToAim => _aiming.Value && Weapon != null && Time.time < _aimStartTime + Weapon.adsTime;

        /// <summary>
        /// OWNER: putting a gun away and/or bringing one up (blocks firing, aiming, reloading). When switching, this
        /// covers both: the old gun goes away, then the new one comes up.
        /// </summary>
        public bool IsDrawing => Time.time < _drawEndTime;

        /// <summary>OWNER: you can change what's in hand (switch or holster). Not mid-reload: finish it first.</summary>
        public bool CanSwitch => !IsReloading;

        // ---- For presentation (all machines) ----
        /// <summary>Aiming down sights (synced).</summary>
        public bool IsAiming => _aiming.Value;
        /// <summary>Reloading as everyone sees it: exact on the owner, synced for everyone else.</summary>
        public bool IsReloadingShown => IsOwner ? IsReloading : _reloading.Value;

        /// <summary>
        /// How far through the reload, 0..1, on every machine (counted from when this machine saw it start), and 1
        /// when not reloading. The one reload clock: both reload animations and the reload sounds follow it, so
        /// Reload Time is the only reload duration.
        /// </summary>
        public float ReloadProgress => IsReloadingShown && Weapon != null
            ? Mathf.Clamp01((Time.time - _reloadSeenTime) / Mathf.Max(Weapon.reloadTime, 0.01f))
            : 1f;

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
            _loadout.ServerLoadedRounds = family => _validators[family] != null ? _validators[family].Ammo : -1;
            _riding = GetComponent<CharacterRiding>();
            _fx = GetComponent<CharacterWeaponFx>();
            if (_fx == null)
                Debug.LogWarning($"{name}: no CharacterWeaponFx; shots will have no flash, tracers or impacts.", this);
            _aim = GetComponent<CharacterAim>();
            _camera = GetComponent<ICharacterView>();
            if (eye == null)
                Debug.LogError($"{name}: CharacterShooting has no EyePoint assigned.", this);
        }

        private void Update()
        {
            if (IsServer) ServerTrackGuns();
            if (!IsOwner) return;

            TrackGuns();
            PublishViewState();
            if (Weapon == null)
            {
                _wasArmed = false;
                return;
            }
            int hand = _loadout.InHand;

            bool armed = IsArmed;
            if (armed && !_wasArmed) BeginDraw(Time.time, Weapon);   // hands free again, or drawn from holstered
            else if (!armed && _wasArmed) BeginHolster(Weapon);      // picked something up, took the wheel...
            _wasArmed = armed;

            if (IsReloading && Time.time >= _reloadEndTime)
            {
                _ammo[hand] = Mathf.Min(Weapon.magazineSize, _ammo[hand] + _reloadFill);
                _wasArmed = IsArmed;
                _reloadEndTime = -1f;
            }

            if (!_triggerHeld)
            {
                _semiAutoLatched = false;
                return;
            }

            // Only fires aimed down sights, once the gun is up (never from the hip).
            if (!IsAiming || IsRaisingToAim || _semiAutoLatched || IsReloading || IsDrawing || Time.time < _nextFireTime)
                return;

            if (_ammo[hand] <= 0)
            {
                Reload();
                return;
            }

            if (!Weapon.automatic) _semiAutoLatched = true;
            _nextFireTime = Time.time + Weapon.fireInterval;
            _ammo[hand]--;
            FireLocal();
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
            bool value = aiming && IsArmed && !IsDrawing && !IsReloading;

            if (_aiming.Value == value) 
                return;
            if (value) 
                _aimStartTime = Time.time;
            _aiming.Value = value;
        }

        public void Reload()
        {
            if (!IsOwner || Weapon == null || IsReloading || IsDrawing || Ammo >= Weapon.magazineSize) return;
            if (Reserve <= 0) return;   // nothing to load

            // Decided now: the server may take these rounds from the synced reserve before we finish.
            _reloadFill = Mathf.Min(Weapon.magazineSize - Ammo, Reserve);
            _reloadEndTime = Time.time + Weapon.reloadTime;
            _reloadSeenTime = Time.time;
            ReloadServerRpc();
            ReloadStarted?.Invoke();
        }

        // ============================================================
        // GUNS (what's carried and in hand)
        // ============================================================

        /// <summary>
        /// OWNER: a family's new Serial (a new form, or a refill) brings its magazine count. A different family in
        /// hand, or the one in hand morphing to another form, drops the reload and the aim, and if the old form was
        /// out it's put away first; the new one is drawn once it's gone (from holstered, Update's usual draw covers
        /// it). Each takes that form's Draw Time.
        /// </summary>
        private void TrackGuns()
        {
            if (!_loadout.IsReady) return;
            for (int f = 0; f < CharacterLoadout.FamilyCount; f++)
            {
                FamilyState family = _loadout.Family(f);
                if (family.Serial == _seenSerial[f]) continue;
                _seenSerial[f] = family.Serial;
                _ammo[f] = family.Loaded;
            }

            int hand = _loadout.InHand;
            ushort handSerial = hand == CharacterLoadout.Holstered ? (ushort)0 : _loadout.Family(hand).Serial;
            if (hand == _seenHand && handSerial == _seenHandSerial) return;

            WeaponDefinition before = _seenWeapon, now = Weapon;
            _seenHand = hand;
            _seenHandSerial = handSerial;
            _seenWeapon = now;

            _reloadEndTime = -1f;
            if (_aiming.Value) _aiming.Value = false;

            if (before == null || !_wasArmed) return;   // nothing was out to put away
            BeginHolster(before);
            if (now != null) BeginDraw(_holsterEndTime, now);
        }

        private void BeginDraw(float start, WeaponDefinition gun)
        {
            _drawEndTime = start + gun.drawTime;
        }

        private void BeginHolster(WeaponDefinition gun)
        {
            _holsterEndTime = Time.time + gun.drawTime;
        }

        // ============================================================
        // FIRING (owner)
        // ============================================================

        private void FireLocal()
        {
            Vector3 origin = EyePosition;
            Vector3 baseDir = (GetAimPoint() - origin).normalized;
            Transform vehicle = SeatedVehicle();
            int count = Weapon.pelletsPerShot;

            if (Weapon.kind == WeaponDefinition.FireKind.Hitscan)
            {
                var hits = new ShotHit[count];
                for (int i = 0; i < count; i++)
                    hits[i] = TraceHitscan(origin, ApplySpread(baseDir), vehicle);

                HitscanShot?.Invoke(hits);
                FireHitscanServerRpc(origin, hits);
            }
            else
            {
                var dirs = new Vector3[count];
                Vector3 visualStart = MuzzlePosition;
                for (int i = 0; i < count; i++)
                {
                    dirs[i] = ApplySpread(baseDir);
                    ProjectileSystem.Instance.Spawn(Weapon, origin, dirs[i], hitMask, transform, vehicle,
                                                    OwnerClientId, authoritative: false, catchUp: 0f, visualStart);
                }
                FireProjectileServerRpc(origin, dirs);
            }

            Fired?.Invoke();

            if (_aim != null)
                _aim.AddRecoil(-Weapon.recoilPitch, Random.Range(-Weapon.recoilYaw, Weapon.recoilYaw));
        }

        /// <summary>
        /// The point under the crosshair. Shots go from the eye to this point, so they still land
        /// on the crosshair if the camera is ever offset from the eye.
        /// </summary>
        private Vector3 GetAimPoint()
        {
            Transform view = _camera != null && _camera.ViewTransform != null
                ? _camera.ViewTransform
                : eye != null ? eye.transform : transform;
            Vector3 forward = view.forward;

            if (ShotQuery.Cast(view.position, forward, 0f, Weapon.range, hitMask, transform, SeatedVehicle(), out RaycastHit hit) &&
                Vector3.Dot(hit.point - EyePosition, forward) > 0.5f)   // ignore anything between the camera and the eye
                return hit.point;

            return view.position + forward * Weapon.range;
        }

        private Vector3 ApplySpread(Vector3 direction)
        {
            if (Weapon.spreadDegrees <= 0f) return direction;
            Vector2 r = Random.insideUnitCircle * Mathf.Tan(Weapon.spreadDegrees * Mathf.Deg2Rad);
            return (Quaternion.LookRotation(direction) * new Vector3(r.x, r.y, 1f)).normalized;
        }

        private ShotHit TraceHitscan(Vector3 origin, Vector3 direction, Transform vehicle)
        {
            var shot = new ShotHit { Point = origin + direction * Weapon.range, Normal = -direction };
            if (!ShotQuery.Cast(origin, direction, 0f, Weapon.range, hitMask, transform, vehicle, out RaycastHit hit))
                return shot;

            shot.HitSurface = true;
            shot.Point = hit.point;
            shot.Normal = hit.normal;

            if (hit.collider.TryGetComponent(out Hitbox hitbox) && hitbox.Owner != null && hitbox.Owner.NetworkObject != null)
            {
                shot.HitTarget = true;
                shot.Target = hitbox.Owner.NetworkObject;
                shot.HitboxIndex = (byte)hitbox.Index;
            }
            return shot;
        }

        // ============================================================
        // HELPERS
        // ============================================================

        /// <summary>Where shots visually start on this machine (the muzzle you see), for projectile visuals.</summary>
        private Vector3 MuzzlePosition => _fx != null ? _fx.MuzzlePosition : EyePosition;

        /// <summary>Where shots start: the eye. Exists on every machine (the view uses it to aim the body's gun).</summary>
        public Vector3 EyePosition => eye.Position;

        /// <summary>The vehicle we're seated in, or null. Seats are server-written, so this works everywhere.</summary>
        private Transform SeatedVehicle()
        {
            return _player.TryGetVehicle(out NetworkObject vehicle) ? vehicle.transform : null;
        }
    }
}