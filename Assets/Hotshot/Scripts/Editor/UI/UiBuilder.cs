using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;
using Hotshot.App;
using Hotshot.UI;

namespace Hotshot.EditorTools.UI
{
    /// <summary>
    /// Tools > Hotshot > Rebuild UI: lays out the main menu, the HUD, the pause menu and the connecting screen inside
    /// AppRoot.prefab from the UI Theme (Source / Left 4 Dead style: dark see-through boxes, amber text, plain word menus
    /// bottom left). The four canvases and their scripts stay (with their settings, e.g. the HUD's Key Icon Set); every
    /// object under them is thrown away and made again, and every reference and button is wired up again.
    ///
    /// Change the look in the theme (Assets/Hotshot/Data/UI/UI Theme.asset) or here, then rebuild: edits made by hand
    /// under the canvases are lost on the next rebuild. Makes the theme, its sprites and the font asset if missing.
    /// </summary>
    public static class UiBuilder
    {
        private const string PrefabPath = "Assets/Hotshot/Prefabs/AppRoot.prefab";
        private const string ThemePath = "Assets/Hotshot/Data/UI/UI Theme.asset";
        private const string KeyIconsPath = "Assets/Hotshot/Data/UI/Key Icon Set.asset";
        private const string SpriteDir = "Assets/Hotshot/UI/Sprites";
        private const string FontDir = "Assets/Hotshot/UI/Fonts";
        private const int UiLayer = 5;

        private static UiTheme T;   // the theme, while building

        [MenuItem("Tools/Hotshot/Rebuild UI")]
        public static void Rebuild()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[UiBuilder] Leave Play mode first.");
                return;
            }

            T = LoadOrCreateTheme();
            EnsureSprites(T);
            EnsureFont(T);
            EditorUtility.SetDirty(T);
            AssetDatabase.SaveAssets();

            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                Transform menu = Canvas(root, "MainMenuCanvas"), hud = Canvas(root, "HUDCanvas"),
                          pause = Canvas(root, "PauseCanvas"), connecting = Canvas(root, "ConnectingOverlay");
                if (menu == null || hud == null || pause == null || connecting == null) return;

                BuildMainMenu(menu);
                BuildHud(hud);
                BuildPause(pause);
                BuildConnecting(connecting);

                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out bool saved);
                if (saved) Debug.Log($"[UiBuilder] Rebuilt the main menu, HUD, pause menu and connecting screen in {PrefabPath}.");
                else Debug.LogError($"[UiBuilder] Couldn't save {PrefabPath} (Unity says why above); nothing was changed.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
                T = null;
            }
        }

        // ============================================================
        // SCREENS
        // ============================================================

        private static void BuildMainMenu(Transform canvas)
        {
            Prepare(canvas);
            var screen = canvas.GetComponent<MainMenuScreen>();
            if (screen == null) { Debug.LogError("[UiBuilder] MainMenuCanvas has no MainMenuScreen; its buttons are left unwired.", canvas); }

            Stretch(Image("Background", canvas, T.whiteSprite, T.menuBackground));

            TextMeshProUGUI title = Text("Title", canvas, "HOTSHOT", T.titleSize, T.text, TextAlignmentOptions.BottomLeft, bold: true);
            title.characterSpacing = 14f;
            Place(title.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(120, 420), new Vector2(1200, 160));

            RectTransform items = Column("Items", canvas, new Vector2(120, 110));
            Button host = MenuItem("Host", items, "HOST GAME");

            // The address: a small label over a box you type in.
            RectTransform addressRow = Make("Address Row", items, typeof(VerticalLayoutGroup));
            var rowLayout = addressRow.GetComponent<VerticalLayoutGroup>();
            rowLayout.spacing = 4;
            rowLayout.padding = new RectOffset(0, 0, 6, 10);
            rowLayout.childControlWidth = rowLayout.childControlHeight = true;
            rowLayout.childForceExpandWidth = rowLayout.childForceExpandHeight = false;
            Fixed(Text("Label", addressRow, "ADDRESS", T.labelSize, T.textDim, TextAlignmentOptions.Left, spacing: 4f).gameObject, 360, 26);
            TMP_InputField address = InputField("Address", addressRow, "127.0.0.1");
            Fixed(address.gameObject, 360, 46);

            Button join = MenuItem("Join", items, "JOIN GAME");
            Spacer(items, 26);
            Button quit = MenuItem("Quit", items, "QUIT");

            if (screen == null) return;
            UnityEventTools.AddPersistentListener(host.onClick, new UnityAction(screen.OnHostPressed));
            UnityEventTools.AddPersistentListener(join.onClick, new UnityAction(screen.OnJoinPressed));
            UnityEventTools.AddPersistentListener(quit.onClick, new UnityAction(screen.OnQuitPressed));
            Assign(screen, "addressInput", address);
        }

        private static void BuildPause(Transform canvas)
        {
            Prepare(canvas);
            var screen = canvas.GetComponent<PauseMenuScreen>();
            if (screen == null) Debug.LogError("[UiBuilder] PauseCanvas has no PauseMenuScreen; its buttons are left unwired.", canvas);

            Stretch(Image("Background", canvas, T.whiteSprite, T.pauseBackground)).GetComponent<Image>().raycastTarget = true;

            TextMeshProUGUI title = Text("Title", canvas, "PAUSED", T.menuSize * 1.4f, T.text, TextAlignmentOptions.BottomLeft, bold: true);
            title.characterSpacing = 10f;
            Place(title.rectTransform, Vector2.zero, Vector2.zero, new Vector2(120, 330), new Vector2(800, 90));

            RectTransform items = Column("Items", canvas, new Vector2(120, 110));
            Button resume = MenuItem("Resume", items, "RESUME");
            Button disconnect = MenuItem("Disconnect", items, "DISCONNECT");
            Spacer(items, 26);
            Button quit = MenuItem("Quit", items, "QUIT");

            if (screen == null) return;
            UnityEventTools.AddPersistentListener(resume.onClick, new UnityAction(screen.OnResumePressed));
            UnityEventTools.AddPersistentListener(disconnect.onClick, new UnityAction(screen.OnDisconnectPressed));
            UnityEventTools.AddPersistentListener(quit.onClick, new UnityAction(screen.OnQuitPressed));
        }

        private static void BuildConnecting(Transform canvas)
        {
            Prepare(canvas);
            Stretch(Image("Background", canvas, T.whiteSprite, T.menuBackground)).GetComponent<Image>().raycastTarget = true;
            TextMeshProUGUI text = Text("Connecting", canvas, "CONNECTING", T.menuSize, T.text, TextAlignmentOptions.BottomLeft);
            text.characterSpacing = 6f;
            Place(text.rectTransform, Vector2.zero, Vector2.zero, new Vector2(120, 110), new Vector2(800, 70));
            text.gameObject.AddComponent<UiEllipsis>();
        }

        private static void BuildHud(Transform canvas)
        {
            Prepare(canvas);
            var hud = canvas.GetComponent<HudController>();
            if (hud == null)
            {
                Debug.LogError("[UiBuilder] HUDCanvas has no HudController (or it shows as a missing script): the HUD would show " +
                               "nothing. Fix the script on HUDCanvas and rebuild.", canvas);
                return;
            }
            float m = T.margin;

            // ---- Behind everything: the downed screen and the hurt flash ----
            RectTransform downed = Stretch(Make("Downed", canvas, typeof(CanvasGroup)));
            var downedGroup = downed.GetComponent<CanvasGroup>();
            downedGroup.alpha = 0f;
            downedGroup.blocksRaycasts = downedGroup.interactable = false;
            Stretch(Image("Tint", downed, T.whiteSprite, new Color(0f, 0f, 0f, 0.25f)));
            RectTransform downedInfo = Make("Info", downed);
            Place(downedInfo, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -170), new Vector2(520, 140));
            TextMeshProUGUI downedTitle = Text("Title", downedInfo, "BLEEDING OUT", T.bodySize * 1.5f, T.danger, TextAlignmentOptions.Bottom,
                                               bold: true, spacing: 8f);
            Place(downedTitle.rectTransform, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, 0), new Vector2(520, 50));
            RectTransform bar = Image("Bar", downedInfo, T.boxSprite, T.box).rectTransform;
            Place(bar, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -62), new Vector2(440, 16));
            Image fill = Image("Fill", bar, T.whiteSprite, T.danger);
            Stretch(fill.rectTransform, 3f);
            fill.type = UnityEngine.UI.Image.Type.Filled;
            fill.fillMethod = UnityEngine.UI.Image.FillMethod.Horizontal;
            fill.fillAmount = 1f;
            TextMeshProUGUI downedSub = Text("Sub", downedInfo, "30", T.bodySize, T.text, TextAlignmentOptions.Top, spacing: 4f);
            Place(downedSub.rectTransform, new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -88), new Vector2(520, 40));
            downed.gameObject.SetActive(false);

            Image vignette = Image("Hurt", canvas, T.vignetteSprite, new Color(T.danger.r, T.danger.g, T.danger.b, 0f));
            Stretch(vignette.rectTransform);
            vignette.enabled = false;

            // ---- Middle: crosshair, revive ring, the prompt and its line ----
            RectTransform crosshair = Make("Crosshair", canvas);
            Place(crosshair, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(40, 40));
            Color line = new(T.text.r, T.text.g, T.text.b, 0.9f);
            CrossLine(crosshair, "Up", new Vector2(0, 10), new Vector2(2, 9), line);
            CrossLine(crosshair, "Down", new Vector2(0, -10), new Vector2(2, 9), line);
            CrossLine(crosshair, "Left", new Vector2(-10, 0), new Vector2(9, 2), line);
            CrossLine(crosshair, "Right", new Vector2(10, 0), new Vector2(9, 2), line);
            CrossLine(crosshair, "Dot", Vector2.zero, new Vector2(2, 2), line);

            RectTransform revive = Make("Revive", canvas);
            Place(revive, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(72, 72));
            Stretch(Image("Back", revive, T.ringSprite, T.box).rectTransform);
            Image ring = Image("Ring", revive, T.ringSprite, T.text);
            Stretch(ring.rectTransform);
            ring.type = UnityEngine.UI.Image.Type.Filled;
            ring.fillMethod = UnityEngine.UI.Image.FillMethod.Radial360;
            ring.fillOrigin = (int)UnityEngine.UI.Image.Origin360.Top;
            ring.fillClockwise = true;
            ring.fillAmount = 0f;
            TextMeshProUGUI reviveLabel = Text("Label", revive, "REVIVING", T.labelSize, T.text, TextAlignmentOptions.Top, spacing: 4f);
            Place(reviveLabel.rectTransform, new Vector2(0.5f, 0), new Vector2(0.5f, 1), new Vector2(0, -10), new Vector2(400, 30));
            revive.gameObject.SetActive(false);

            // The leader line is above the panel in the hierarchy, so it draws behind it.
            Image leaderLine = Image("LeaderLine", canvas, T.whiteSprite, new Color(T.text.r, T.text.g, T.text.b, 0.75f));
            leaderLine.rectTransform.pivot = new Vector2(0f, 0.5f);
            leaderLine.rectTransform.anchorMin = leaderLine.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            leaderLine.rectTransform.sizeDelta = new Vector2(10, 2);
            Image leaderDot = Image("LeaderDot", canvas, T.dotSprite, T.text);
            leaderDot.rectTransform.anchorMin = leaderDot.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            leaderDot.rectTransform.sizeDelta = new Vector2(8, 8);

            RectTransform prompt = Panel("PromptPanel", canvas, new RectOffset(12, 16, 8, 8));
            Place(prompt, new Vector2(0.5f, 0.5f), new Vector2(0f, 1f), new Vector2(40, -40), Vector2.zero);
            (GameObject promptRow, Image promptIcon, TextMeshProUGUI promptLabel) = Row("Row", prompt, 32, T.bodySize, T.text);
            prompt.gameObject.AddComponent<CanvasGroup>();

            // ---- Bottom middle: action hints ----
            RectTransform hints = Panel("HintPanel", canvas, new RectOffset(12, 16, 8, 8), spacing: 6);
            Place(hints, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, m + 110), Vector2.zero);
            var hintFade = hints.gameObject.AddComponent<CanvasGroup>();
            (GameObject hint1, Image hint1Icon, TextMeshProUGUI hint1Label) = Row("Hint 1", hints, 26, T.bodySize * 0.9f, T.text);
            (GameObject hint2, Image hint2Icon, TextMeshProUGUI hint2Label) = Row("Hint 2", hints, 26, T.bodySize * 0.9f, T.text);

            // ---- Bottom left: teammates over health ----
            RectTransform health = Image("Health", canvas, T.boxSprite, T.box).rectTransform;
            Place(health, Vector2.zero, Vector2.zero, new Vector2(m, m), new Vector2(270, 92));
            TextMeshProUGUI healthLabel = Text("Label", health, "HEALTH", T.labelSize, T.textDim, TextAlignmentOptions.BottomLeft, spacing: 4f);
            Place(healthLabel.rectTransform, Vector2.zero, Vector2.zero, new Vector2(18, 16), new Vector2(120, 30));
            TextMeshProUGUI healthNumber = Text("Number", health, "100", T.numberSize, T.text, TextAlignmentOptions.BottomRight, bold: true);
            Place(healthNumber.rectTransform, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-18, 2), new Vector2(160, 90));

            RectTransform team = Make("Teammates", canvas, typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            Place(team, Vector2.zero, Vector2.zero, new Vector2(m, m + 92 + 14), new Vector2(270, 0));
            var teamLayout = team.GetComponent<VerticalLayoutGroup>();
            teamLayout.spacing = 6;
            teamLayout.childAlignment = TextAnchor.LowerLeft;
            teamLayout.childControlWidth = teamLayout.childControlHeight = true;
            teamLayout.childForceExpandWidth = teamLayout.childForceExpandHeight = false;
            team.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            HudTeammateRow template = TeammateRow(team);

            // ---- Bottom right: ammo ----
            RectTransform ammo = Image("Ammo", canvas, T.boxSprite, T.box).rectTransform;
            Place(ammo, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-m, m), new Vector2(330, 92));
            TextMeshProUGUI ammoName = Text("Form", ammo, "RAPID", T.labelSize, T.textDim, TextAlignmentOptions.BottomLeft, spacing: 3f);
            ammoName.overflowMode = TextOverflowModes.Ellipsis;
            Place(ammoName.rectTransform, Vector2.zero, Vector2.zero, new Vector2(18, 16), new Vector2(170, 30));
            TextMeshProUGUI ammoCount = Text("Count", ammo, "120", T.numberSize, T.text, TextAlignmentOptions.BottomRight, bold: true);
            Place(ammoCount.rectTransform, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-18, 2), new Vector2(150, 90));

            // ---- Wiring ----
            var so = new SerializedObject(hud);
            Set(so, "theme", T);
            Set(so, "targetPanel", prompt.gameObject);
            SetRow(so, "targetRow", promptRow, promptIcon, promptLabel);
            Set(so, "leaderLine", leaderLine.rectTransform);
            Set(so, "leaderDot", leaderDot.rectTransform);
            Set(so, "hintPanel", hints.gameObject);
            Set(so, "hintFade", hintFade);
            SerializedProperty rows = so.FindProperty("hintRows");
            rows.arraySize = 2;
            SetRow(rows.GetArrayElementAtIndex(0), hint1, hint1Icon, hint1Label);
            SetRow(rows.GetArrayElementAtIndex(1), hint2, hint2Icon, hint2Label);
            Set(so, "ammoText", ammoCount);
            Set(so, "ammoPanel", ammo.gameObject);
            Set(so, "ammoName", ammoName);
            Set(so, "healthPanel", health.gameObject);
            Set(so, "healthBox", health.GetComponent<Image>());
            Set(so, "healthNumber", healthNumber);
            Set(so, "crosshair", crosshair.gameObject);
            Set(so, "hurtVignette", vignette);
            Set(so, "downedPanel", downedGroup);
            Set(so, "downedTitle", downedTitle);
            Set(so, "downedSub", downedSub);
            Set(so, "downedBar", bar.gameObject);
            Set(so, "downedBarFill", fill);
            Set(so, "reviveGroup", revive.gameObject);
            Set(so, "reviveRing", ring);
            Set(so, "reviveLabel", reviveLabel);
            Set(so, "teammateList", team);
            Set(so, "teammateTemplate", template);
            if (so.FindProperty("keyIcons").objectReferenceValue == null)
            {
                var icons = AssetDatabase.LoadAssetAtPath<KeyIconSet>(KeyIconsPath);
                if (icons != null) Set(so, "keyIcons", icons);
                else Debug.LogError($"[UiBuilder] No Key Icon Set at {KeyIconsPath}; prompts will show key names. Assign one on the HUD.");
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            prompt.gameObject.SetActive(false);
            hints.gameObject.SetActive(false);
            leaderLine.gameObject.SetActive(false);
            leaderDot.gameObject.SetActive(false);
        }

        // ============================================================
        // PIECES
        // ============================================================

        /// <summary>One menu choice: words that brighten under the mouse (no button box).</summary>
        private static Button MenuItem(string name, Transform parent, string words)
        {
            TextMeshProUGUI text = Text(name, parent, words, T.menuSize, Color.white, TextAlignmentOptions.Left, spacing: 4f);
            text.raycastTarget = true;
            Fixed(text.gameObject, 520, T.menuSize + 12);
            var button = text.gameObject.AddComponent<Button>();
            button.targetGraphic = text;
            button.transition = Selectable.Transition.ColorTint;
            button.colors = new ColorBlock
            {
                normalColor = T.textDim,
                highlightedColor = T.text,
                pressedColor = Color.white,
                selectedColor = T.text,
                disabledColor = new Color(T.textDim.r, T.textDim.g, T.textDim.b, T.textDim.a * 0.4f),
                colorMultiplier = 1f,
                fadeDuration = 0.08f,
            };
            return button;
        }

        private static TMP_InputField InputField(string name, Transform parent, string placeholderText)
        {
            Image box = Image(name, parent, T.boxSprite, T.box);
            box.raycastTarget = true;
            var field = box.gameObject.AddComponent<TMP_InputField>();

            RectTransform area = Make("Text Area", box.transform, typeof(RectMask2D));
            Stretch(area);
            area.offsetMin = new Vector2(14, 6);
            area.offsetMax = new Vector2(-14, -6);

            TextMeshProUGUI placeholder = Text("Placeholder", area, placeholderText, T.bodySize, T.textDim, TextAlignmentOptions.Left);
            placeholder.fontStyle = FontStyles.Italic;
            Stretch(placeholder.rectTransform);
            TextMeshProUGUI text = Text("Text", area, "", T.bodySize, T.text, TextAlignmentOptions.Left);
            Stretch(text.rectTransform);

            field.textViewport = area;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.fontAsset = T.font;
            field.pointSize = T.bodySize;
            field.caretColor = T.text;
            field.customCaretColor = true;
            field.selectionColor = new Color(T.text.r, T.text.g, T.text.b, 0.3f);
            field.targetGraphic = box;
            field.transition = Selectable.Transition.ColorTint;
            field.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = new Color(1.3f, 1.3f, 1.3f),
                pressedColor = Color.white,
                selectedColor = new Color(1.5f, 1.5f, 1.5f),
                disabledColor = new Color(1f, 1f, 1f, 0.4f),
                colorMultiplier = 1f,
                fadeDuration = 0.08f,
            };
            return field;
        }

        /// <summary>A dark box that sizes itself to a column of rows.</summary>
        private static RectTransform Panel(string name, Transform parent, RectOffset padding, float spacing = 0f)
        {
            Image box = Image(name, parent, T.boxSprite, T.box);
            var layout = box.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = padding;
            layout.spacing = spacing;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            var fit = box.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return box.rectTransform;
        }

        /// <summary>A prompt line: the key's icon, then the words.</summary>
        private static (GameObject root, Image icon, TextMeshProUGUI label) Row(string name, Transform parent, float iconSize,
                                                                               float textSize, Color colour)
        {
            RectTransform row = Make(name, parent, typeof(HorizontalLayoutGroup));
            var layout = row.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 10;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            Image icon = Image("Key", row, null, Color.white);
            icon.preserveAspect = true;
            Fixed(icon.gameObject, iconSize, iconSize);
            TextMeshProUGUI label = Text("Label", row, "USE", textSize, colour, TextAlignmentOptions.Left, spacing: 2f);
            label.fontStyle |= FontStyles.UpperCase;
            return (row.gameObject, icon, label);
        }

        private static HudTeammateRow TeammateRow(Transform list)
        {
            Image box = Image("Template", list, T.boxSprite, T.box);
            Fixed(box.gameObject, 270, 44);
            var row = box.gameObject.AddComponent<HudTeammateRow>();
            row.box = box;
            row.nameText = Text("Name", box.transform, "PLAYER 2", T.labelSize, T.textDim, TextAlignmentOptions.Left, spacing: 3f);
            row.nameText.overflowMode = TextOverflowModes.Ellipsis;
            Place(row.nameText.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(16, 0), new Vector2(150, 40));
            row.valueText = Text("Value", box.transform, "100", T.bodySize * 1.15f, T.text, TextAlignmentOptions.Right, bold: true);
            Place(row.valueText.rectTransform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-16, 0), new Vector2(110, 40));
            box.gameObject.SetActive(false);
            return row;
        }

        private static void CrossLine(Transform parent, string name, Vector2 at, Vector2 size, Color colour)
        {
            Image line = Image(name, parent, T.whiteSprite, colour);
            Place(line.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), at, size);
            var shadow = line.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.6f);
            shadow.effectDistance = new Vector2(1, -1);
        }

        /// <summary>A column of menu items, bottom left, growing upward from its bottom.</summary>
        private static RectTransform Column(string name, Transform parent, Vector2 at)
        {
            RectTransform column = Make(name, parent, typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            Place(column, Vector2.zero, Vector2.zero, at, new Vector2(520, 0));
            var layout = column.GetComponent<VerticalLayoutGroup>();
            layout.spacing = 2;
            layout.childAlignment = TextAnchor.LowerLeft;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            column.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return column;
        }

        private static void Spacer(Transform parent, float height) => Fixed(Make("Gap", parent).gameObject, 10, height);

        // ============================================================
        // BASICS
        // ============================================================

        private static Transform Canvas(GameObject root, string name)
        {
            Transform canvas = root.transform.Find(name);
            if (canvas == null)
                Debug.LogError($"[UiBuilder] No '{name}' under AppRoot in {PrefabPath}; nothing was rebuilt. Rename it back or add it.");
            return canvas;
        }

        /// <summary>Empty the canvas (its own components stay) and set its scaling: 1920 x 1080, scaled by height.</summary>
        private static void Prepare(Transform canvas)
        {
            for (int i = canvas.childCount - 1; i >= 0; i--) Object.DestroyImmediate(canvas.GetChild(i).gameObject);
            if (canvas.TryGetComponent(out CanvasScaler scaler))
            {
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                scaler.matchWidthOrHeight = 1f;
            }
        }

        private static RectTransform Make(string name, Transform parent, params System.Type[] components)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = UiLayer };
            go.transform.SetParent(parent, false);
            foreach (System.Type type in components) go.AddComponent(type);
            return (RectTransform)go.transform;
        }

        private static Image Image(string name, Transform parent, Sprite sprite, Color colour)
        {
            RectTransform rect = Make(name, parent, typeof(CanvasRenderer), typeof(Image));
            var image = rect.GetComponent<Image>();
            image.sprite = sprite;
            image.color = colour;
            image.raycastTarget = false;
            if (sprite != null && sprite.border != Vector4.zero) image.type = UnityEngine.UI.Image.Type.Sliced;
            return image;
        }

        private static TextMeshProUGUI Text(string name, Transform parent, string words, float size, Color colour,
                                            TextAlignmentOptions align, bool bold = false, float spacing = 0f)
        {
            RectTransform rect = Make(name, parent, typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            var text = rect.GetComponent<TextMeshProUGUI>();
            if (T.font != null) text.font = T.font;
            text.text = words;
            text.fontSize = size;
            text.color = colour;
            text.alignment = align;
            text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            text.characterSpacing = spacing;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            return text;
        }

        private static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static RectTransform Stretch(Graphic graphic) => Stretch(graphic.rectTransform);

        private static RectTransform Stretch(RectTransform rect, float inset = 0f)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
            return rect;
        }

        private static void Fixed(GameObject go, float width, float height)
        {
            if (!go.TryGetComponent(out LayoutElement element)) element = go.AddComponent<LayoutElement>();
            element.preferredWidth = element.minWidth = width;
            element.preferredHeight = element.minHeight = height;
        }

        private static void Set(SerializedObject so, string field, Object value)
        {
            SerializedProperty property = so.FindProperty(field);
            if (property == null)
            {
                Debug.LogError($"[UiBuilder] {so.targetObject.GetType().Name} has no field '{field}': the builder and the script disagree.");
                return;
            }
            property.objectReferenceValue = value;
        }

        private static void SetRow(SerializedObject so, string field, GameObject root, Image icon, TMP_Text label) =>
            SetRow(so.FindProperty(field), root, icon, label);

        private static void SetRow(SerializedProperty row, GameObject root, Image icon, TMP_Text label)
        {
            row.FindPropertyRelative("root").objectReferenceValue = root;
            row.FindPropertyRelative("icon").objectReferenceValue = icon;
            row.FindPropertyRelative("label").objectReferenceValue = label;
        }

        private static void Assign(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            Set(so, field, value);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ============================================================
        // ASSETS: THEME, SPRITES, FONT
        // ============================================================

        private static UiTheme LoadOrCreateTheme()
        {
            var theme = AssetDatabase.LoadAssetAtPath<UiTheme>(ThemePath);
            if (theme != null) return theme;
            Directory.CreateDirectory(Path.GetDirectoryName(ThemePath));
            theme = ScriptableObject.CreateInstance<UiTheme>();
            AssetDatabase.CreateAsset(theme, ThemePath);
            Debug.Log($"[UiBuilder] Made the UI Theme at {ThemePath}.", theme);
            return theme;
        }

        /// <summary>The theme's sprites: made as PNGs once, then left alone (edit them freely).</summary>
        private static void EnsureSprites(UiTheme theme)
        {
            Directory.CreateDirectory(SpriteDir);
            // Unity's == (not ??=): an empty reference can be a "fake null" object.
            if (theme.boxSprite == null) theme.boxSprite = MakeSprite("Box", 32, (x, y) => RoundedBox(x, y, 32, 7f), border: 10);
            if (theme.whiteSprite == null) theme.whiteSprite = MakeSprite("White", 8, (x, y) => 1f);
            if (theme.ringSprite == null) theme.ringSprite = MakeSprite("Ring", 128, (x, y) => Ring(x, y, 128, 0.78f));
            if (theme.dotSprite == null) theme.dotSprite = MakeSprite("Dot", 32, (x, y) => Ring(x, y, 32, 0f));
            if (theme.vignetteSprite == null) theme.vignetteSprite = MakeSprite("Vignette", 256, (x, y) => Vignette(x, y, 256));
        }

        private static Sprite MakeSprite(string name, int size, System.Func<float, float, float> alpha, int border = 0)
        {
            string path = $"{SpriteDir}/{name}.png";
            if (!File.Exists(path))
            {
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha(x + 0.5f, y + 0.5f)) * 255f));
                texture.SetPixels32(pixels);
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Object.DestroyImmediate(texture);
                AssetDatabase.ImportAsset(path);
            }

            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.spriteBorder = new Vector4(border, border, border, border);
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static float RoundedBox(float x, float y, int size, float radius)
        {
            float half = size * 0.5f;
            float dx = Mathf.Max(Mathf.Abs(x - half) - (half - radius), 0f);
            float dy = Mathf.Max(Mathf.Abs(y - half) - (half - radius), 0f);
            return Mathf.Clamp01(radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
        }

        /// <summary>A ring from inner (share of the radius) to the edge; inner 0 is a disc.</summary>
        private static float Ring(float x, float y, int size, float inner)
        {
            float half = size * 0.5f;
            float d = Mathf.Sqrt((x - half) * (x - half) + (y - half) * (y - half));
            float outer = Mathf.Clamp01(half - 1f - d + 0.5f);
            float hole = inner <= 0f ? 1f : Mathf.Clamp01(d - half * inner + 0.5f);
            return Mathf.Min(outer, hole);
        }

        private static float Vignette(float x, float y, int size)
        {
            float u = x / size * 2f - 1f, v = y / size * 2f - 1f;
            float d = Mathf.Sqrt(u * u + v * v) / Mathf.Sqrt(2f);
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 1f, d));
        }

        /// <summary>The theme's font: a TMP font asset in the fonts folder, made from the .ttf there if there's none.</summary>
        private static void EnsureFont(UiTheme theme)
        {
            if (theme.font != null) return;

            foreach (string guid in AssetDatabase.FindAssets("t:TMP_FontAsset", new[] { FontDir }))
            {
                theme.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (theme.font != null) return;
            }

            foreach (string guid in AssetDatabase.FindAssets("t:Font", new[] { FontDir }))
            {
                string fontPath = AssetDatabase.GUIDToAssetPath(guid);
                var source = AssetDatabase.LoadAssetAtPath<Font>(fontPath);
                if (source == null) continue;

                TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(source, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024);
                string name = Path.GetFileNameWithoutExtension(fontPath) + " SDF";
                asset.name = name;
                AssetDatabase.CreateAsset(asset, $"{FontDir}/{name}.asset");
                asset.atlasTextures[0].name = name + " Atlas";
                AssetDatabase.AddObjectToAsset(asset.atlasTextures[0], asset);
                asset.material.name = name + " Material";
                AssetDatabase.AddObjectToAsset(asset.material, asset);
                AssetDatabase.SaveAssets();
                theme.font = asset;
                Debug.Log($"[UiBuilder] Made the font asset {name} from {fontPath}.", asset);
                return;
            }

            Debug.LogError($"[UiBuilder] No font in {FontDir} (a .ttf or a TMP font asset): the UI uses TextMesh Pro's default font. " +
                           "Put one there, or set Font on the UI Theme, and rebuild.", theme);
        }
    }
}
