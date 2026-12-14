using System;
using UnityEngine;
using UnityEngine.UI;

namespace GuessYGO
{
    internal sealed class TableCanvas : IDisposable
    {
        public static readonly Color Ink = ColorFrom(0xEEF2F0);
        public static readonly Color Muted = ColorFrom(0xA5B3BC);
        public static readonly Color Gold = ColorFrom(0x6CD5ED);
        public static readonly Color Deep = ColorFrom(0x111720);
        public static readonly Color Panel = ColorFrom(0x181F29);
        public static readonly Color Surface = ColorFrom(0x293542);
        public static readonly Color Line = ColorFrom(0x40505E);
        public static readonly Color Green = ColorFrom(0x97DAC9);
        public static readonly Color Red = ColorFrom(0xFFAAA7);
        public static readonly Color Paper = ColorFrom(0xE8EEE8);

        private readonly Font font;
        private readonly Font titleFont;
        private readonly Font displayFont;
        private readonly Texture2D corners;
        private readonly Sprite panelShape;
        private readonly Texture2D deck;
        private readonly Texture2D backdrop;
        private readonly Texture2D cardBack;
        private readonly Texture2D stripes;
        private readonly Texture2D homeIllustration;

        public TableCanvas(GameResources resources, Font startupFont)
        {
            font = resources.BodyFont;
            titleFont = startupFont;
            displayFont = resources.DisplayFont;
            homeIllustration = resources.Illustration;
            corners = MakeTexture("Clipped panel corners", 32, 32, (x, y) =>
            {
                int corner = Mathf.Min(x + 31 - y, 31 - x + y);
                return new Color(1, 1, 1, Mathf.Clamp01(corner - 7.5f));
            });
            panelShape = Sprite.Create(corners, new Rect(0, 0, 32, 32), Vector2.one / 2, 100,
                0, SpriteMeshType.FullRect, new Vector4(9, 9, 9, 9));
            deck = MakeDeck();
            backdrop = MakeBackdrop();
            cardBack = MakeCardBack();
            stripes = MakeTexture("Diagonal stripes", 24, 24, (x, y) =>
                new Color(1, 1, 1, (x + y) % 24 < 10 ? 1 : 0));
            stripes.wrapMode = TextureWrapMode.Repeat;
        }

        public static Color ColorFrom(int rgb) =>
            new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);

        public static RectTransform Place(Transform parent, string name, float x, float y, float width, float height)
        {
            var item = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            item.SetParent(parent, false);
            item.anchorMin = item.anchorMax = new Vector2(0, 1);
            item.pivot = new Vector2(0, 1);
            item.anchoredPosition = new Vector2(x, -y);
            item.sizeDelta = new Vector2(width, height);
            return item;
        }

        public static void Fill(RectTransform item)
        {
            item.anchorMin = Vector2.zero;
            item.anchorMax = Vector2.one;
            item.offsetMin = item.offsetMax = Vector2.zero;
        }

        public Image Box(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            Image image = Place(parent, name, x, y, w, h).gameObject.AddComponent<Image>();
            image.sprite = panelShape;
            image.type = Image.Type.Sliced;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        public Image PanelBox(Transform parent, string name, float x, float y, float w, float h, Color color,
            Color border)
        {
            Image edge = Box(parent, name, x, y, w, h, border);
            return Box(edge.transform, "Fill", 1, 1, w - 2, h - 2, color);
        }

        public static Image Rule(Transform parent, float x, float y, float w, float h, Color color)
        {
            Image image = Place(parent, "Divider", x, y, w, h).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        public Text Label(Transform parent, string value, float x, float y, float w, float h, int size,
            Color color, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false, Font typeface = null)
        {
            Text label = Place(parent, value, x, y, w, h).gameObject.AddComponent<Text>();
            label.font = typeface != null ? typeface : font;
            label.fontSize = size;
            label.fontStyle = bold && typeface == null ? FontStyle.Bold : FontStyle.Normal;
            label.color = color;
            label.alignment = align;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.supportRichText = false;
            label.text = value;
            return label;
        }

        public Text Heading(Transform parent, string value, float x, float y, float w, float h, int size, Color color,
            TextAnchor align = TextAnchor.MiddleLeft) => Label(parent, value, x, y, w, h, size, color, align, true, titleFont);

        public Text Metric(Transform parent, string value, float x, float y, float w, float h, int size, Color color,
            TextAnchor align = TextAnchor.MiddleLeft) => Label(parent, value, x, y, w, h, size, color, align, true, displayFont);

        public Button Action(Transform parent, string value, float x, float y, float w, float h,
            Action action, bool primary = false, bool danger = false, int size = 16, bool showCaption = true)
        {
            Color background = primary ? Gold : danger ? ColorFrom(0x3C2933) : Surface;
            Image target = Box(parent, value, x, y, w, h, background);
            target.raycastTarget = true;
            Button button = target.gameObject.AddComponent<Button>();
            button.targetGraphic = target;
            button.colors = new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = ColorFrom(0xD3E2F4),
                pressedColor = ColorFrom(0xA6B4C6),
                selectedColor = ColorFrom(0xECF5FF),
                disabledColor = ColorFrom(0xA4AAB0),
                colorMultiplier = 1,
                fadeDuration = 0.12f
            };
            button.onClick.AddListener(() => action());
            if (primary)
                Rule(button.transform, 5, 6, 2, h - 12, new Color(0.12f, 0.16f, 0.08f, 0.41f));
            if (showCaption)
                Label(button.transform, value, 6, 0, w - 12, h, size, primary ? Deep : danger ? Red : Ink,
                    TextAnchor.MiddleCenter, true);
            return button;
        }

        public InputField Entry(Transform parent, string name, string hint, string initialText,
            float x, float y, float w, float h, int maxLength)
        {
            Image border = Box(parent, name, x, y, w, h, Line);
            Image field = Box(border.transform, "Fill", 1, 1, w - 2, h - 2, Deep);
            field.raycastTarget = true;
            Text hintText = Label(field.transform, hint, 13, 0, w - 28, h - 2, 16, Muted);
            Text fieldText = Label(field.transform, "", 13, 0, w - 28, h - 2, 16, Ink);
            var input = field.gameObject.AddComponent<InputField>();
            input.targetGraphic = field;
            input.characterLimit = maxLength;
            input.textComponent = fieldText;
            input.placeholder = hintText;
            input.caretColor = Gold;
            input.selectionColor = ColorFrom(0x3A5873);
            input.customCaretColor = true;
            input.text = initialText;
            return input;
        }

        public static RawImage Picture(Transform parent, string name, Texture texture,
            float x, float y, float w, float h)
        {
            RawImage picture = Place(parent, name, x, y, w, h).gameObject.AddComponent<RawImage>();
            picture.texture = texture;
            picture.raycastTarget = false;
            picture.enabled = texture != null;
            return picture;
        }

        public void Backdrop(Transform parent)
        {
            RawImage image = Picture(parent, "Backdrop", backdrop, 0, 0, 0, 0);
            Fill(image.rectTransform);
            image.transform.SetAsFirstSibling();
        }

        public RectTransform HomeCards(Transform parent)
        {
            RectTransform art = Place(parent, "Mystery cards", 0, 0, 800, 720);
            if (homeIllustration != null)
                Picture(art, "Sun, moon and hidden card", homeIllustration, 0, 0, 800, 720);
            else
            {
                CardBack(art, 247, 140, 306, 440);
                Metric(art, "?", 247, 140, 306, 440, 140, Ink, TextAnchor.MiddleCenter);
            }
            return art;
        }

        public void Deck(Transform parent, float x, float y, float w, float h) =>
            Picture(parent, "Play surface", deck, x, y, w, h);

        public void Stripes(Transform parent, float x, float y, float w, float h, Color color)
        {
            RawImage image = Picture(parent, "Diagonal markings", stripes, x, y, w, h);
            image.uvRect = new Rect(0, 0, w / 24, h / 24);
            image.color = color;
        }

        public RawImage CardBack(Transform parent, float x, float y, float w, float h) =>
            Picture(parent, "Face down", cardBack, x, y, w, h);

        private static Texture2D MakeTexture(string name, int width, int height, Func<int, int, Color> pixel)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = name, wrapMode = TextureWrapMode.Clamp
            };
            var colors = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                colors[y * width + x] = pixel(x, y);
            texture.SetPixels32(colors);
            texture.Apply(false, true);
            return texture;
        }

        private static Texture2D MakeBackdrop()
        {
            var random = new System.Random(183);
            Color center = ColorFrom(0x263440);
            Color edge = ColorFrom(0x0C121B);
            return MakeTexture("Interface backdrop", 576, 360, (x, y) =>
            {
                var point = new Vector2(x / 575f - 0.24f, y / 359f - 0.75f);
                Color color = Color.Lerp(center, edge, Mathf.Clamp01(point.magnitude * 1.25f));
                float lines = (x + y) % 12 == 0 ? 0.018f : 0;
                color *= 0.99f + 0.02f * (float)random.NextDouble() + lines;
                color.a = 1;
                return color;
            });
        }

        private static Texture2D MakeDeck()
        {
            var random = new System.Random(39);
            Color center = ColorFrom(0x293C49);
            Color outer = ColorFrom(0x121F2D);
            Color edge = ColorFrom(0x4E667A);
            return MakeTexture("Beveled play surface", 660, 414, (x, y) =>
            {
                int insetX = Mathf.Min(x, 659 - x);
                int insetY = Mathf.Min(y, 413 - y);
                int inset = Mathf.Min(Mathf.Min(insetX, insetY), insetX + insetY - 43);
                if (inset < 0)
                    return Color.clear;
                if (inset < 2 || inset == 11)
                    return edge;
                var point = new Vector2(x / 329.5f - 1, y / 206.5f - 1);
                Color color = Color.Lerp(center, outer, Mathf.Clamp01(point.magnitude * 0.88f));
                if (inset > 14 && (x % 25 == 0 || y % 25 == 0))
                    color = Color.Lerp(color, edge, x % 100 == 0 || y % 100 == 0 ? 0.20f : 0.10f);
                color *= 0.97f + 0.06f * (float)random.NextDouble();
                color.a = 1;
                return color;
            });
        }

        private static Texture2D MakeCardBack()
        {
            Color outer = ColorFrom(0x6F899B);
            Color alloy = ColorFrom(0x2D4C64);
            Color dark = ColorFrom(0x131E2A);
            return MakeTexture("Guess YGO card back", 104, 150, (x, y) =>
            {
                float edge = Mathf.Min(Mathf.Min(x, 103 - x), Mathf.Min(y, 149 - y));
                if (edge < 3)
                    return edge < 1 ? dark : outer;
                if (edge == 6 || edge == 9)
                    return outer * 0.78f;
                var point = new Vector2((x - 51.5f) / 44, (y - 74.5f) / 63);
                float radius = Mathf.Abs(point.x) + Mathf.Abs(point.y);
                if (Mathf.Abs(radius - 0.63f) < 0.024f || Mathf.Abs(radius - 0.50f) < 0.017f)
                    return outer;
                if (radius < 0.18f)
                    return Gold;
                float grid = (Mathf.Abs((x + y) % 13 - 6) < 1 || Mathf.Abs((x - y + 156) % 13 - 6) < 1)
                    ? 0.22f : 0;
                return Color.Lerp(dark, alloy, Mathf.Clamp01(0.6f - radius * 0.35f + grid));
            });
        }

        public void Dispose()
        {
            UnityEngine.Object.Destroy(panelShape);
            UnityEngine.Object.Destroy(corners);
            UnityEngine.Object.Destroy(deck);
            UnityEngine.Object.Destroy(backdrop);
            UnityEngine.Object.Destroy(cardBack);
            UnityEngine.Object.Destroy(stripes);
        }
    }
}
