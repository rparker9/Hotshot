using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Hotshot.Characters;
using Hotshot.Combat;
using Hotshot.Core;

namespace Hotshot.UI
{
    /// <summary>
    /// The HUD's health and life: health out of 100 (red when low), a red flash at the screen's edges when hurt (and a
    /// slow pulse when low), the downed screen (grey, BLEEDING OUT or BEING REVIVED with a bar, then RESPAWNING IN),
    /// the revive ring round the crosshair while you revive someone, and the ammo panel.
    /// Reads the local player's Health and CharacterLife every frame; texts are only rebuilt when what they say changes.
    /// </summary>
    public sealed partial class HudController
    {
        [Header("Look")]
        [Tooltip("The HUD's live colours: the hurt flash, low health, downed, teammates.")]
        [SerializeField] private UiTheme theme;

        [Header("Health")]
        [Tooltip("The health panel (bottom left).")]
        [SerializeField] private GameObject healthPanel;
        [Tooltip("The panel's box: it flashes red when you're hurt.")]
        [SerializeField] private Image healthBox;
        [Tooltip("Health out of 100.")]
        [SerializeField] private TMP_Text healthNumber;
        [Tooltip("Hidden while you're down or dead (you can't shoot).")]
        [SerializeField] private GameObject crosshair;
        [Tooltip("Full screen, clear in the middle: the hurt flash and the low-health pulse.")]
        [SerializeField] private Image hurtVignette;
        [Tooltip("Below this share of health the number turns red and the screen's edges pulse.")]
        [SerializeField, Range(0f, 1f)] private float lowHealth = 0.3f;
        [Tooltip("How long a hurt flash takes to fade (s). Longer = each hit lingers.")]
        [Unit("s")][SerializeField, Min(0.05f)] private float hurtFadeTime = 0.35f;
        [Tooltip("Health lost in one go that makes the strongest flash. Lower = small hits flash harder.")]
        [SerializeField, Min(1f)] private float hurtFullFlash = 40f;

        [Header("Down and out")]
        [Tooltip("Full screen: fades in while you're down or dead. Also turns the world grey (a post-processing volume).")]
        [SerializeField] private CanvasGroup downedPanel;
        [Tooltip("BLEEDING OUT, BEING REVIVED, DEAD.")]
        [SerializeField] private TMP_Text downedTitle;
        [Tooltip("Seconds left, who's reviving you, when you come back.")]
        [SerializeField] private TMP_Text downedSub;
        [Tooltip("The bar under them (hidden when dead).")]
        [SerializeField] private GameObject downedBar;
        [Tooltip("The bar's fill: the bleed-out emptying, or the revive filling.")]
        [SerializeField] private Image downedBarFill;
        [Tooltip("How long the downed screen takes to fade in or out (s).")]
        [Unit("s")][SerializeField, Min(0.01f)] private float downedFadeTime = 0.3f;

        [Header("Reviving someone")]
        [Tooltip("Shown round the crosshair while you hold Interact on a downed teammate.")]
        [SerializeField] private GameObject reviveGroup;
        [Tooltip("Fills (radial) as the revive goes.")]
        [SerializeField] private Image reviveRing;
        [Tooltip("REVIVING PLAYER 2.")]
        [SerializeField] private TMP_Text reviveLabel;

        [Header("Ammo")]
        [Tooltip("The ammo panel (bottom right): hidden while holstered.")]
        [SerializeField] private GameObject ammoPanel;
        [Tooltip("The form in hand.")]
        [SerializeField] private TMP_Text ammoName;

        private CharacterRoot _root;
        private Health _health;
        private CharacterLife _life;

        private float _lastHealth = -1f;
        private float _hurt;               // 0..1: the flash now
        private int _shownHealth = int.MinValue;

        private enum DownedShows { None, Bleeding, Revived, Dead }
        private DownedShows _shownDowned;
        private int _shownDownedNumber = int.MinValue;
        private ulong _shownReviver = ulong.MaxValue;

        private CharacterLife _shownRevivee;
        private WeaponDefinition _shownWeapon;
        private int _shownAmmo = int.MinValue;

        private Volume _grey;
        private VolumeProfile _greyProfile;
        private bool _checkedPostProcessing;

        // ============================================================
        // SETUP
        // ============================================================

        private void BindLife(NetworkObject player)
        {
            _root = player != null ? player.GetComponent<CharacterRoot>() : null;
            _health = player != null ? player.GetComponent<Health>() : null;
            _life = player != null ? player.GetComponent<CharacterLife>() : null;
            _lastHealth = -1f;
            _hurt = 0f;
            _shownHealth = int.MinValue;
            _shownDowned = DownedShows.None;
            _checkedPostProcessing = false;
            if (player != null && _life == null)
                Debug.LogError($"[HUD] {player.name} has no CharacterLife: the HUD can't show going down, reviving or respawning.", this);
        }

        private void CheckLifeSetup()
        {
            if (theme == null) Debug.LogError("[HUD] No UI Theme assigned (Data/UI/UI Theme): no health, hurt or downed display.", this);
            if (healthNumber == null || downedPanel == null || hurtVignette == null)
                Debug.LogError("[HUD] Health, hurt or downed parts aren't assigned on the HUD Controller (HUDCanvas in AppRoot).", this);
        }

        /// <summary>A global volume that turns the world grey while you're down, its weight following the downed screen.</summary>
        private void MakeGreyVolume()
        {
            var go = new GameObject("[HUD] Downed Grey") { layer = 0 };   // Default: in every camera's volume mask
            go.transform.SetParent(transform, false);
            _grey = go.AddComponent<Volume>();
            _grey.isGlobal = true;
            _grey.priority = 100f;
            _grey.weight = 0f;
            _greyProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            ColorAdjustments colour = _greyProfile.Add<ColorAdjustments>(true);
            colour.saturation.Override(-90f);
            colour.postExposure.Override(-0.3f);
            _grey.sharedProfile = _greyProfile;
        }

        private void DestroyGreyVolume()
        {
            if (_greyProfile != null) Destroy(_greyProfile);
        }

        // ============================================================
        // EVERY FRAME
        // ============================================================

        private void UpdateLife(float dt)
        {
            if (theme == null) return;
            bool have = _health != null && _health.IsSpawned;
            SetActive(healthPanel, have);

            bool down = _life != null && !_life.IsAlive;
            SetActive(crosshair, !down);

            if (have) UpdateHealth(dt);
            UpdateDowned(dt, down);
            UpdateReviving();
        }

        private void UpdateHealth(float dt)
        {
            float current = _health.Current;
            if (_lastHealth >= 0f && current < _lastHealth - 0.01f)
                _hurt = Mathf.Max(_hurt, Mathf.Clamp(0.35f + (_lastHealth - current) / hurtFullFlash, 0.35f, 1f));
            _lastHealth = current;
            _hurt = Mathf.Max(0f, _hurt - dt / hurtFadeTime);

            float share = _health.Max > 0f ? current / _health.Max : 0f;
            int shown = current <= 0f ? 0 : Mathf.Max(1, Mathf.RoundToInt(share * 100f));
            bool low = share < lowHealth;
            if (healthNumber != null)
            {
                if (shown != _shownHealth)   // the text only when it changes; the colour every frame (free if unchanged)
                {
                    _shownHealth = shown;
                    healthNumber.SetText("{0}", shown);
                }
                healthNumber.color = low ? theme.danger : theme.text;
            }

            if (healthBox != null)
                healthBox.color = Color.Lerp(theme.box, new Color(theme.danger.r, theme.danger.g, theme.danger.b, 0.6f), _hurt);

            if (hurtVignette != null)
            {
                bool alive = _life == null || _life.IsAlive;
                float pulse = low && alive && current > 0f ? 0.18f + 0.1f * Mathf.Sin(Time.time * 3f) : 0f;
                float alpha = Mathf.Max(_hurt * 0.6f, pulse);
                hurtVignette.enabled = alpha > 0.001f;
                Color c = theme.danger;
                c.a = alpha;
                hurtVignette.color = c;
            }
        }

        private void UpdateDowned(float dt, bool down)
        {
            if (downedPanel == null) return;
            float target = down ? 1f : 0f;
            downedPanel.alpha = Mathf.MoveTowards(downedPanel.alpha, target, dt / downedFadeTime);
            SetActive(downedPanel.gameObject, downedPanel.alpha > 0f);
            if (_grey != null) _grey.weight = downedPanel.alpha;
            if (down) CheckPostProcessing();
            if (!down || _life == null) return;

            if (_life.IsDead)
            {
                ShowDowned(DownedShows.Dead, Mathf.CeilToInt(_life.RespawnIn), 0, 0f, theme.danger);
            }
            else if (_life.BeingRevived)
            {
                CharacterRoot reviver = _life.Reviver;
                ShowDowned(DownedShows.Revived, 0, reviver != null ? reviver.NetworkObjectId : 0, _life.ReviveProgress, theme.text);
            }
            else
            {
                float left = _life.BleedOutLeft;
                ShowDowned(DownedShows.Bleeding, Mathf.CeilToInt(left), 0, _life.BleedOutTime > 0f ? left / _life.BleedOutTime : 0f,
                           theme.danger);
            }
        }

        /// <summary>The downed screen's words and bar; the words only rebuilt when they change.</summary>
        private void ShowDowned(DownedShows what, int number, ulong reviver, float fill, Color barColour)
        {
            if (what != _shownDowned)
            {
                _shownDowned = what;
                _shownDownedNumber = int.MinValue;
                _shownReviver = ulong.MaxValue;
                if (downedTitle != null)
                {
                    downedTitle.text = what switch
                    {
                        DownedShows.Dead => "DEAD",
                        DownedShows.Revived => "BEING REVIVED",
                        _ => "BLEEDING OUT",
                    };
                }
                SetActive(downedBar, what != DownedShows.Dead);
            }
            // Colours every frame (free if unchanged), so theme edits show at once.
            if (downedTitle != null) downedTitle.color = what == DownedShows.Revived ? theme.text : theme.danger;
            if (downedBarFill != null) downedBarFill.color = barColour;

            if (downedSub != null)
            {
                if (what == DownedShows.Revived)
                {
                    if (reviver != _shownReviver)
                    {
                        _shownReviver = reviver;
                        CharacterRoot who = _life.Reviver;
                        downedSub.text = who != null ? "BY " + who.DisplayName.ToUpperInvariant() : "";
                    }
                }
                else if (number != _shownDownedNumber)
                {
                    _shownDownedNumber = number;
                    if (what == DownedShows.Dead) downedSub.SetText("RESPAWNING IN {0}", number);
                    else downedSub.SetText("{0}", number);
                }
            }
            if (downedBarFill != null) downedBarFill.fillAmount = fill;
        }

        /// <summary>The ring round the crosshair while you're the one reviving someone.</summary>
        private void UpdateReviving()
        {
            CharacterLife revivee = null;
            if (_root != null)
                foreach (CharacterLife life in CharacterLife.All)
                    if (life != null && life.BeingRevived && life.Reviver == _root) { revivee = life; break; }

            SetActive(reviveGroup, revivee != null);
            if (revivee == null)
            {
                _shownRevivee = null;
                return;
            }
            if (reviveRing != null) reviveRing.fillAmount = revivee.ReviveProgress;
            if (revivee != _shownRevivee && reviveLabel != null)
            {
                _shownRevivee = revivee;
                reviveLabel.text = "REVIVING " + revivee.Root.DisplayName.ToUpperInvariant();
            }
        }

        private void UpdateAmmoPanel()
        {
            bool show = _weapon != null && _weapon.Weapon != null;
            SetActive(ammoPanel, show);
            if (ammoPanel == null && ammoText != null) SetActive(ammoText.gameObject, show);
            if (!show) return;

            if (_weapon.Weapon != _shownWeapon)
            {
                _shownWeapon = _weapon.Weapon;
                if (ammoName != null) ammoName.text = _shownWeapon.name.ToUpperInvariant();
            }
            int ammo = _weapon.Ammo;
            if (ammo != _shownAmmo && ammoText != null)
            {
                _shownAmmo = ammo;
                ammoText.SetText("{0}", ammo);
            }
        }

        /// <summary>Once, the first time you're down: the grey needs post-processing on the camera.</summary>
        private void CheckPostProcessing()
        {
            if (_checkedPostProcessing || _camera == null) return;
            _checkedPostProcessing = true;
            if (_camera.TryGetComponent(out UniversalAdditionalCameraData data) && !data.renderPostProcessing)
                Debug.LogWarning($"[HUD] {_camera.name} has Post Processing off, so the world won't turn grey while you're " +
                                 "down. Tick Rendering > Post Processing on the player's camera.", _camera);
        }
    }
}
