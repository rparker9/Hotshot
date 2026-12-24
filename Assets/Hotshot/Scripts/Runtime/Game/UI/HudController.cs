using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using UnityEngine.UI;
using Hotshot.Combat;
using Hotshot.Interaction;
using Hotshot.Player;
using Unity.Netcode;
using Hotshot.Characters;

namespace Hotshot.UI
{
    /// <summary>
    /// Displays prompts, ammo, health, the downed screen and teammates for the local player (the life parts are in
    /// HudController.Life.cs, the teammate list in HudController.Team.cs; the layout is AppRoot.prefab's HUDCanvas). Reads state directly from the local CharacterInteraction /
    /// CharacterShooting each frame. Finds them through LocalPlayer when the local player spawns.
    ///
    /// Two kinds of prompt, shown separately:
    ///   Target prompt - what you're looking at ("Pick up", "Board"). Shown while you look at it.
    ///   Action hints  - what you can do because of what you're doing ("Get out", "Drop", "Throw").
    ///                   Shown when that changes (you board, you pick something up), then faded out.
    ///
    /// Each prompt row is the icon of the key the action is bound to (KeyIconSet, looked up through the live
    /// input action, so it follows rebinding) and a label.
    ///
    /// A leader line runs from the target panel's nearest edge to the chosen part of the target, projected from 3D
    /// with the main camera. It's placed in LateUpdate after the camera has moved (execution order 100), so it
    /// doesn't trail a frame behind when you turn.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed partial class HudController : MonoBehaviour
    {
        /// <summary>One prompt line: key icon + label, under a root that's hidden when unused.</summary>
        [Serializable]
        private struct PromptRow
        {
            public GameObject root;
            public Image icon;
            public TMP_Text label;
        }

        /// <summary>What to show for one action's key: its icon, or its name if there's no icon.</summary>
        private struct KeyHint
        {
            public Sprite Icon;
            public string Name;
        }

        [Header("Target Prompt (what you're looking at)")]
        [Tooltip("Panel shown while you look at something you can use")]
        [FormerlySerializedAs("root")]
        [SerializeField] private GameObject targetPanel;
        [FormerlySerializedAs("primaryRow")]
        [SerializeField] private PromptRow targetRow;

        [Header("Leader Line (target panel -> target)")]
        [Tooltip("A thin Image on the HUD canvas, pivot (0, 0.5). Stretched and turned to join the panel to the target. " +
                 "Put it above the panel in the Hierarchy so it draws behind it.")]
        [SerializeField] private RectTransform leaderLine;
        [Tooltip("Optional: a small dot at the target end (pivot in its centre)")]
        [SerializeField] private RectTransform leaderDot;
        [Tooltip("Space between the panel's edge and where the line starts (canvas units)")]
        [SerializeField, Min(0f)] private float lineGap = 4f;

        [Header("Action Hints (get out, drop, throw)")]
        [Tooltip("Panel for the hints, ideally small and out of the way")]
        [SerializeField] private GameObject hintPanel;
        [Tooltip("On the hint panel, for the fade")]
        [SerializeField] private CanvasGroup hintFade;
        [Tooltip("One row per hint; two is enough for now (Drop + Throw)")]
        [SerializeField] private PromptRow[] hintRows = Array.Empty<PromptRow>();
        [Tooltip("How long hints stay after what you're doing changes")]
        [SerializeField, Min(0f)] private float hintShowTime = 3f;
        [Tooltip("How long they take to fade out")]
        [SerializeField, Min(0.01f)] private float hintFadeTime = 0.5f;

        [Header("Other")]
        [Tooltip("The round count, in the ammo panel.")]
        [SerializeField] private TMP_Text ammoText;
        [SerializeField] private KeyIconSet keyIcons;

        private CharacterInteraction _interactor;
        private CharacterShooting _weapon;
        private PlayerInputRouter _input;
        private Camera _camera;          // the local player's main camera, for projecting the target
        private Canvas _canvas;

        // Looked up once the player's input exists (bindings don't change while playing yet).
        private bool _keysResolved;
        private KeyHint _interactKey;
        private KeyHint _throwKey;

        private ModeContext _hintContext;
        private float _hintAge;
        private bool _warnedTooManyHints;

        private void Awake()
        {
            if (targetPanel == null) Debug.LogError("[HUD] No Target Panel assigned; no prompt for what you look at.", this);
            if (hintPanel == null) Debug.LogError("[HUD] No Hint Panel assigned; no Get out / Drop / Throw hints.", this);
            if (keyIcons == null) Debug.LogError("[HUD] No KeyIconSet assigned; prompts will show key names instead of icons.", this);
            if (leaderLine == null) Debug.LogWarning("[HUD] No Leader Line assigned; prompts won't point at their target.", this);
            else _canvas = leaderLine.GetComponentInParent<Canvas>()?.rootCanvas;

            SetActive(targetPanel, false);
            SetActive(hintPanel, false);
            HideLeader();
            CheckLifeSetup();
            MakeGreyVolume();

            LocalPlayer.Spawned += OnLocalPlayerSpawned;
            LocalPlayer.Despawned += OnLocalPlayerDespawned;
            if (LocalPlayer.Object != null) OnLocalPlayerSpawned(LocalPlayer.Object); // spawned before we woke
        }

        private void OnDestroy()
        {
            LocalPlayer.Spawned -= OnLocalPlayerSpawned;
            LocalPlayer.Despawned -= OnLocalPlayerDespawned;
            DestroyGreyVolume();
        }

        private void OnLocalPlayerSpawned(NetworkObject player)
        {
            _interactor = player.GetComponent<CharacterInteraction>();
            _weapon = player.GetComponent<CharacterShooting>();
            _input = player.GetComponent<PlayerInputRouter>();
            _camera = player.TryGetComponent(out PlayerCamera cam) ? cam.Camera : null;
            _keysResolved = false;
            _hintContext = ModeContext.None;
            BindLife(player);
        }

        private void OnLocalPlayerDespawned()
        {
            _interactor = null;
            _weapon = null;
            _input = null;
            _camera = null;
            _keysResolved = false;
            BindLife(null);
        }

        private void Update()
        {
            UpdateAmmoPanel();
            UpdateLife(Time.deltaTime);
            UpdateTeammates();

            if (_interactor == null)
            {
                SetActive(targetPanel, false);
                SetActive(hintPanel, false);
                return;
            }

            ResolveKeys();
            UpdateTargetPrompt();
            UpdateHints(Time.deltaTime);
        }

        /// <summary>After the camera has been placed this frame (execution order 100).</summary>
        private void LateUpdate() => UpdateLeaderLine();

        // ============================================================
        // TARGET PROMPT
        // ============================================================

        /// <summary>
        /// What you're looking at. The line to it is drawn in LateUpdate. Hidden while you hold Interact on something that
        /// takes a while (a revive): the prompt has done its job, and what's happening shows instead (the revive ring).
        /// </summary>
        private void UpdateTargetPrompt()
        {
            Interactable target = _interactor.LookTarget;
            bool show = target != null && !_interactor.IsHoldingUse;
            SetActive(targetPanel, show);
            if (show) ShowRow(targetRow, _interactKey, target.Verb);
        }

        // ============================================================
        // LEADER LINE
        // ============================================================

        /// <summary>
        /// Joins the target panel to the target: project the chosen part (LookPoint) to the screen, then into the line's
        /// parent space, and run the line from the nearest point on the panel's edge to it.
        /// </summary>
        private void UpdateLeaderLine()
        {
            Interactable target = _interactor != null ? _interactor.LookTarget : null;
            if (leaderLine == null || _canvas == null || _camera == null || target == null ||
                targetPanel == null || !targetPanel.activeInHierarchy)
            {
                HideLeader();
                return;
            }

            // Behind the camera: nothing sensible to point at.
            Vector3 screen = _camera.WorldToScreenPoint(_interactor.LookPoint);
            if (screen.z <= 0f)
            {
                HideLeader();
                return;
            }

            var space = (RectTransform)leaderLine.parent;
            Camera uiCamera = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(space, screen, uiCamera, out Vector2 end))
            {
                HideLeader();
                return;
            }

            // Nearest point on the panel to the target (the panel's corners, in the line's space).
            GetRectIn(space, (RectTransform)targetPanel.transform, out Vector2 min, out Vector2 max);
            Vector2 start = new Vector2(Mathf.Clamp(end.x, min.x, max.x), Mathf.Clamp(end.y, min.y, max.y));

            Vector2 toEnd = end - start;
            float length = toEnd.magnitude - lineGap;
            if (length <= 1f)   // the target is under the panel
            {
                HideLeader();
                return;
            }
            Vector2 dir = toEnd / toEnd.magnitude;
            start += dir * lineGap;

            SetActive(leaderLine.gameObject, true);
            leaderLine.localPosition = start;
            leaderLine.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
            leaderLine.sizeDelta = new Vector2(length, leaderLine.sizeDelta.y);

            if (leaderDot != null)
            {
                SetActive(leaderDot.gameObject, true);
                leaderDot.position = space.TransformPoint(end);
            }
        }

        private readonly Vector3[] _corners = new Vector3[4];

        /// <summary>A RectTransform's bounds in another RectTransform's local space.</summary>
        private void GetRectIn(RectTransform space, RectTransform rect, out Vector2 min, out Vector2 max)
        {
            rect.GetWorldCorners(_corners);
            min = max = space.InverseTransformPoint(_corners[0]);
            for (int i = 1; i < 4; i++)
            {
                Vector2 p = space.InverseTransformPoint(_corners[i]);
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
        }

        private void HideLeader()
        {
            if (leaderLine != null) SetActive(leaderLine.gameObject, false);
            if (leaderDot != null) SetActive(leaderDot.gameObject, false);
        }

        // ============================================================
        // ACTION HINTS
        // ============================================================

        /// <summary>Shown when what you're doing changes, then faded out.</summary>
        private void UpdateHints(float dt)
        {
            if (_interactor.Context != _hintContext)
            {
                _hintContext = _interactor.Context;
                _hintAge = 0f;
            }
            _hintAge += dt;

            IReadOnlyList<ModeAction> actions = _interactor.ModeActions;
            float alpha = actions.Count == 0 ? 0f : 1f - Mathf.Clamp01((_hintAge - hintShowTime) / hintFadeTime);

            SetActive(hintPanel, alpha > 0f);
            if (alpha <= 0f) return;
            if (hintFade != null) hintFade.alpha = alpha;

            if (actions.Count > hintRows.Length && !_warnedTooManyHints)
            {
                _warnedTooManyHints = true;
                Debug.LogWarning($"[HUD] {actions.Count} action hints but only {hintRows.Length} hint rows; add rows.", this);
            }

            for (int i = 0; i < hintRows.Length; i++)
            {
                if (i < actions.Count) ShowRow(hintRows[i], KeyFor(actions[i].Key), actions[i].Label);
                else ShowRow(hintRows[i], default, null);
            }
        }

        private KeyHint KeyFor(PromptKey key) => key == PromptKey.Throw ? _throwKey : _interactKey;

        // ============================================================
        // ROWS
        // ============================================================

        private static void ShowRow(PromptRow row, KeyHint key, string text)
        {
            bool show = !string.IsNullOrEmpty(text);
            if (row.root != null) row.root.SetActive(show);
            if (!show) return;

            bool hasIcon = key.Icon != null;
            if (row.icon != null)
            {
                row.icon.sprite = key.Icon;
                row.icon.enabled = hasIcon;
            }
            if (row.label != null)
                row.label.text = hasIcon ? text : $"[{key.Name}] {text}";
        }

        private static void SetActive(GameObject go, bool active)
        {
            if (go != null && go.activeSelf != active) go.SetActive(active);
        }

        // ============================================================
        // KEY LOOKUP
        // ============================================================

        /// <summary>
        /// Once the player's input exists (PlayerInputRouter creates it when CharacterRoot switches it on, which
        /// can happen after LocalPlayer fires), look up which key each action is bound to.
        /// </summary>
        private void ResolveKeys()
        {
            if (_keysResolved || _input == null || _input.InteractAction == null) return;

            _interactKey = Resolve(_input.InteractAction);
            _throwKey = Resolve(_input.ThrowAction);
            _keysResolved = true;
        }

        /// <summary>The first keyboard or mouse binding of an action, and its icon.</summary>
        private KeyHint Resolve(InputAction action)
        {
            for (int i = 0; i < action.bindings.Count; i++)
            {
                InputBinding binding = action.bindings[i];
                if (binding.isComposite || binding.isPartOfComposite) continue;

                // Reads the effective path, so overrides (rebinding) are picked up.
                string display = action.GetBindingDisplayString(i, out string device, out string control);
                if (device != "Keyboard" && device != "Mouse") continue;

                Sprite icon = keyIcons != null ? keyIcons.Find(control) : null;
                if (icon == null && keyIcons != null)
                    Debug.LogWarning($"[HUD] No key icon for '{control}' ({action.name}). " +
                                     "Add the sprite to the KeyIconSet, or an alias if it's named differently.", this);

                return new KeyHint { Icon = icon, Name = display };
            }

            Debug.LogWarning($"[HUD] '{action.name}' has no keyboard or mouse binding.", this);
            return new KeyHint { Icon = null, Name = "?" };
        }
    }
}
