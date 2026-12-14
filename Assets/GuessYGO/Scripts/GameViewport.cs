using UnityEngine;

namespace GuessYGO
{
    // The canvas rasterizes text at the scale used to draw the safe-area layout.
    internal readonly struct GameViewport
    {
        public readonly Vector2 Size;
        public readonly float CanvasScale;
        public readonly bool Compact;

        public GameViewport(Rect safe, float pixelsPerPoint)
        {
            Compact = safe.height / pixelsPerPoint < 540;
            if (Compact)
            {
                float width = Mathf.Clamp(safe.width / pixelsPerPoint, 760, 1100);
                Size = new Vector2(width, width * safe.height / safe.width);
                CanvasScale = safe.width / width;
            }
            else
            {
                Size = new Vector2(1440, 900);
                CanvasScale = Mathf.Min(safe.width / Size.x, safe.height / Size.y);
            }
        }

        public float OverlayScale(Vector2 panel)
        {
            return Mathf.Min(1, (Size.x - 24) / panel.x, (Size.y - 20) / panel.y);
        }
    }
}
