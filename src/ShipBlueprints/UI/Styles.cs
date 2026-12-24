using UnityEngine;

namespace ShipBlueprints.UI
{
    /// <summary>
    /// IMGUI styles in Sailwind's own parchment and typeface: a dark title band, and flat square
    /// controls with a thin ink edge (lighter at rest, warmer under the mouse, darker pressed).
    ///
    /// The palette is sampled from the game's assets, not matched by eye: the start-menu scroll's
    /// material "scroll_item_paint" is #BD9D83 ramping to #524439, the button plates are lit by
    /// #DBA583, and menu text is near-black (17, 17, 19). Sailwind has no TextMeshPro; its menus are
    /// TextMesh on real Font assets, so the menu face ("IMMORTAL") can go straight onto a GUIStyle.
    ///
    /// Sizes are given in 1080p pixels and drawn at Scale times that (screen height over 1080, never
    /// less than 1). Sailwind's own menus are world-space text that grows with the screen; IMGUI is laid
    /// out in raw pixels and would shrink on a 1440p or 4K screen without this. Font sizes and layout
    /// numbers are scaled, never GUI.matrix, which stretches glyphs rasterized at the small size.
    /// </summary>
    internal static class Styles
    {
        public static GUIStyle Panel;
        public static GUIStyle Title;
        public static GUIStyle Heading;
        public static GUIStyle Body;
        public static GUIStyle Small;
        public static GUIStyle Warning;
        public static GUIStyle Field;
        public static GUIStyle Button;
        public static GUIStyle Danger;
        public static GUIStyle Row;
        public static GUIStyle RowSelected;
        public static GUIStyle RowDanger;
        public static GUIStyle Empty;

        // Sampled from Sailwind's own UI assets (see the class summary).
        private static readonly Color Parchment = new Color32(0xBD, 0x9D, 0x83, 0xFF);
        private static readonly Color ParchmentDark = new Color32(0x52, 0x44, 0x39, 0xFF);
        private static readonly Color ButtonPlate = new Color32(0xDB, 0xA5, 0x83, 0xFF);

        public static readonly Color Ink = new Color32(17, 17, 19, 0xFF);
        private static readonly Color WarningInk = new Color(0.50f, 0.10f, 0.04f);

        // For a button one click away from deleting something. Not sampled: the game has no such button.
        private static readonly Color Brick = new Color32(0x8E, 0x33, 0x26, 0xFF);

        private static bool _ready;
        private static float _builtScale;
        private static int _edge;
        private static Font _font;

        /// <summary>How many times its 1080p size the panel is drawn.</summary>
        public static float Scale { get; private set; } = 1f;

        /// <summary>A size given in 1080p pixels, at the current scale, rounded to whole pixels.</summary>
        public static float Px(float pixels) => Mathf.Round(pixels * Scale);

        /// <summary>Call from OnGUI only; GUIStyle copies of GUI.skin are not valid anywhere else.</summary>
        public static void Ensure()
        {
            float scale = Mathf.Max(1f, Screen.height / 1080f);
            if (float.IsNaN(scale) || float.IsInfinity(scale)) scale = 1f;
            Scale = scale;
            if (_ready && Mathf.Approximately(scale, _builtScale)) return;

            if (!_ready)
            {
                _font = FindMenuFont();
                band = Solid(ParchmentDark);
            }
            Textures(scale);
            _ready = true;
            _builtScale = scale;
            Build();
        }

        private static Texture2D band;
        private static Texture2D panel, rest, hover, press, field, danger, dangerHover, dangerPress, dangerRow;

        /// <summary>The framed textures, for an ink edge as wide as the scale (1 px at 1080p, and 2 round the panel).</summary>
        private static void Textures(float scale)
        {
            int edge = Mathf.Max(1, Mathf.RoundToInt(scale));
            if (edge == _edge && rest != null) return;
            _edge = edge;
            foreach (Texture2D old in new[] { panel, rest, hover, press, field, danger, dangerHover, dangerPress, dangerRow })
            {
                if (old != null) Object.Destroy(old);
            }
            Color ink = ParchmentDark;
            // Darker and wider than a control's edge: it is all that sets the panel apart from sand and
            // stone of its own color behind it.
            panel = Frame(Parchment, Color.Lerp(ParchmentDark, Ink, 0.5f), edge * 2);
            rest = Frame(Color.Lerp(Parchment, ButtonPlate, 0.45f), ink, edge);
            hover = Frame(ButtonPlate, ink, edge);
            press = Frame(Color.Lerp(Parchment, ParchmentDark, 0.28f), ink, edge);
            field = Frame(Color.Lerp(Parchment, Color.white, 0.3f), ink, edge);

            Color dangerInk = Color.Lerp(Brick, Ink, 0.5f);
            danger = Frame(Brick, dangerInk, edge);
            dangerHover = Frame(Color.Lerp(Brick, Color.white, 0.07f), dangerInk, edge);
            dangerPress = Frame(Color.Lerp(Brick, Ink, 0.25f), dangerInk, edge);
            dangerRow = Frame(Color.Lerp(Parchment, Brick, 0.24f), Brick, edge);
        }

        private static void Build()
        {
            var edges = new RectOffset(_edge, _edge, _edge, _edge);

            Panel = new GUIStyle(GUIStyle.none) { border = new RectOffset(_edge * 2, _edge * 2, _edge * 2, _edge * 2) };
            Panel.normal.background = panel;

            Title = Text(22, FontStyle.Bold, Parchment);
            Title.normal.background = band;
            Title.padding = Offset(12, 12, 7, 7);
            Title.margin = Offset(0, 0, 0, 4);
            Title.wordWrap = false;
            Heading = Text(17, FontStyle.Bold, Color.Lerp(ParchmentDark, Ink, 0.4f));
            Body = Text(18, FontStyle.Normal, Ink);
            Small = Text(16, FontStyle.Normal, Ink);
            Warning = Text(15, FontStyle.Normal, WarningInk);

            Field = new GUIStyle(GUI.skin.textField)
            {
                font = _font,
                fontSize = Size(18),
                padding = Offset(6, 6, 5, 5),
                border = edges,
                clipping = TextClipping.Clip,
            };
            SetAll(Field, field, field, field, Ink);

            Button = new GUIStyle(GUI.skin.button)
            {
                font = _font,
                fontSize = Size(18),
                padding = Offset(10, 10, 5, 5),
                margin = Offset(3, 3, 2, 2),
                border = edges,
                overflow = new RectOffset(0, 0, 0, 0),
            };
            SetAll(Button, rest, hover, press, Ink);

            Danger = new GUIStyle(Button);
            SetAll(Danger, danger, dangerHover, dangerPress, Color.Lerp(Parchment, Color.white, 0.6f));

            Row = new GUIStyle(GUIStyle.none)
            {
                padding = Offset(6, 6, 6, 6),
                margin = Offset(0, 0, 2, 2),
                border = edges,
            };
            RowSelected = new GUIStyle(Row);
            RowSelected.normal.background = press;
            RowDanger = new GUIStyle(Row);
            RowDanger.normal.background = dangerRow;

            Empty = new GUIStyle(GUIStyle.none) { border = edges };
            Empty.normal.background = field;
        }

        private static int Size(int pixels) => Mathf.RoundToInt(pixels * Scale);

        private static RectOffset Offset(int left, int right, int top, int bottom) =>
            new RectOffset(Size(left), Size(right), Size(top), Size(bottom));

        private static GUIStyle Text(int size, FontStyle style, Color color)
        {
            var text = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = Size(size),
                fontStyle = style,
                wordWrap = true,
                richText = false,
                padding = Offset(0, 0, 1, 1),
                margin = Offset(0, 0, 2, 2),
            };
            text.normal.textColor = color;
            return text;
        }

        private static void SetAll(GUIStyle style, Texture2D normal, Texture2D hovered, Texture2D pressed, Color textColor)
        {
            style.normal.background = normal;
            style.focused.background = normal;
            style.hover.background = hovered;
            style.active.background = pressed;
            style.onNormal.background = pressed;
            style.onHover.background = pressed;
            style.onActive.background = pressed;
            style.onFocused.background = pressed;
            foreach (GUIStyleState state in new[] { style.normal, style.focused, style.hover, style.active, style.onNormal, style.onHover, style.onActive, style.onFocused })
            {
                state.textColor = textColor;
            }
        }

        /// <summary>
        /// Sailwind's menu face ("IMMORTAL"); failing that, the shipyard screen's own lettering. Only a
        /// dynamic font is used, because size and style overrides on a bitmap font are ignored and
        /// logged every frame.
        /// </summary>
        private static Font FindMenuFont()
        {
            try
            {
                foreach (Font font in Resources.FindObjectsOfTypeAll<Font>())
                {
                    if (font != null && font.dynamic && !string.IsNullOrEmpty(font.name)
                        && font.name.IndexOf("IMMORTAL", System.StringComparison.OrdinalIgnoreCase) >= 0) return font;
                }
                if (ShipyardUI.instance != null)
                {
                    foreach (TextMesh text in ShipyardUI.instance.GetComponentsInChildren<TextMesh>(true))
                    {
                        if (text != null && text.font != null && text.font.dynamic) return text.font;
                    }
                }
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("[UI] could not find Sailwind's menu font; using the default face. " + e.Message);
            }
            return null;
        }

        private static Texture2D Solid(Color color)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            texture.SetPixel(0, 0, color);
            texture.Apply();
            texture.hideFlags = HideFlags.HideAndDontSave;
            return texture;
        }

        /// <summary>A square of fill with an edge round it, nine-sliced by the style's border, so any size keeps a thin edge.</summary>
        private static Texture2D Frame(Color fillColor, Color edgeColor, int edge)
        {
            int size = edge * 2 + 2;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool rim = x < edge || y < edge || x >= size - edge || y >= size - edge;
                    pixels[y * size + x] = rim ? edgeColor : fillColor;
                }
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply();
            texture.hideFlags = HideFlags.HideAndDontSave;
            return texture;
        }
    }
}
