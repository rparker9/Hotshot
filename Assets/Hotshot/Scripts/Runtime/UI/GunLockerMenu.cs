using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using Hotshot.Combat;
using Hotshot.Core;
using Hotshot.Player;
using Hotshot.Characters;

namespace Hotshot.UI
{
    /// <summary>
    /// PLACEHOLDER UI (drawn with OnGUI, like the F3 overlay): the gun locker menu. Opens when this machine's player
    /// uses a GunLocker (GunLocker.Opened), and lists the rack, what you carry, and the ammo, with buttons that send
    /// your requests (CharacterLoadout). The server does the moving; this only shows the synced result.
    ///
    /// While open, MenuFocus is set: gameplay input stops and the cursor is free. Closes on E, Esc (handled by
    /// PlayerInputRouter through MenuFocus), the Close button, or walking out of reach.
    /// Put it on any object in the scene (e.g. UIRoot).
    /// </summary>
    public sealed class GunLockerMenu : MonoBehaviour
    {
        private const float Width = 460f;

        private GunLocker _locker;
        private CharacterLoadout _loadout;
        private CharacterShooting _weapon;
        private int _openedFrame;

        private void Awake()
        {
            GunLocker.Opened += Open;
            MenuFocus.Changed += OnFocusChanged;
        }

        private void OnDestroy()
        {
            GunLocker.Opened -= Open;
            MenuFocus.Changed -= OnFocusChanged;
        }

        private void Open(GunLocker locker)
        {
            NetworkObject player = LocalPlayer.Object;
            if (player == null) return;

            _loadout = player.GetComponent<CharacterLoadout>();
            _weapon = player.GetComponent<CharacterShooting>();
            if (_loadout == null)
            {
                Debug.LogError("[GunLockerMenu] The local player has no CharacterLoadout.", this);
                return;
            }

            _locker = locker;
            _openedFrame = Time.frameCount;
            MenuFocus.Set(true);
        }

        private void Close() => MenuFocus.Set(false);

        private void OnFocusChanged(bool open)
        {
            if (!open) _locker = null;
        }

        private void Update()
        {
            if (_locker == null) return;

            NetworkObject player = LocalPlayer.Object;
            bool gone = _locker == null || !_locker.IsSpawned || player == null;
            bool walkedAway = !gone && !_locker.InReach(player.transform.position);
            // The E that opened it may land this same frame (on the host the round trip is instant).
            bool pressedE = Time.frameCount != _openedFrame && Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame;

            if (gone || walkedAway || pressedE) Close();
        }

        private void OnGUI()
        {
            if (_locker == null) return;

            WeaponCatalog catalog = _locker.Catalog;
            GUILayout.BeginArea(new Rect((Screen.width - Width) * 0.5f, Screen.height * 0.15f, Width, Screen.height * 0.7f), GUI.skin.box);
            GUILayout.Label("GUN LOCKER");

            // ---- Guns (not mid-reload: the gun in hand can't change then) ----
            bool canChange = _weapon == null || _weapon.CanSwitch;
            if (!canChange) GUILayout.Label("Finish reloading first.");
            GUI.enabled = canChange;

            GUILayout.Space(6);
            GUILayout.Label("Rack");
            for (int i = 0; i < _locker.Capacity; i++)
            {
                GunItem gun = _locker.GetRack(i);
                WeaponDefinition weapon = catalog.Get(gun.Weapon);
                GUILayout.BeginHorizontal();
                if (gun.IsEmpty || weapon == null)
                {
                    GUILayout.Label("   (empty)");
                }
                else
                {
                    GUILayout.Label($"   {weapon.name}  ({gun.Loaded}/{weapon.magazineSize})");
                    if (GUILayout.Button("Take", GUILayout.Width(80))) _loadout.RequestLockerTake(_locker, i);
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(6);
            GUILayout.Label("Carried");
            CarriedRow(WeaponDefinition.Slot.Sidearm, "Sidearm");
            CarriedRow(WeaponDefinition.Slot.LongGun, "Long gun");
            GUI.enabled = true;

            // ---- Ammo ----
            GUILayout.Space(6);
            GUILayout.Label("Ammo");
            for (int i = 0; i < catalog.CalibreCount; i++)
            {
                Calibre calibre = catalog.GetCalibre(i);
                if (calibre == null) continue;

                int stock = _locker.AmmoStock(i);
                int carried = _loadout.Reserve(calibre);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"   {calibre.name}:  locker {stock},  carrying {carried}/{calibre.maxCarried}");
                GUI.enabled = stock > 0 && carried < calibre.maxCarried;
                if (GUILayout.Button("Take", GUILayout.Width(80))) _loadout.RequestLockerAmmo(_locker, i);
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }

            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close  (E / Esc)")) Close();
            GUILayout.EndArea();
        }

        /// <summary>One carried slot: what's in it (with its magazine, as your machine sees it) and a Store button.</summary>
        private void CarriedRow(WeaponDefinition.Slot slot, string label)
        {
            GunItem gun = _loadout.Get(slot);
            WeaponDefinition weapon = _loadout.WeaponOf(gun);

            GUILayout.BeginHorizontal();
            if (weapon == null)
            {
                GUILayout.Label($"   {label}:  (none)");
            }
            else
            {
                int loaded = _weapon != null ? _weapon.AmmoIn((int)slot) : gun.Loaded;
                GUILayout.Label($"   {label}:  {weapon.name}  ({loaded}/{weapon.magazineSize})");
                if (GUILayout.Button("Store", GUILayout.Width(80))) _loadout.RequestLockerStore(_locker, slot);
            }
            GUILayout.EndHorizontal();
        }
    }
}
