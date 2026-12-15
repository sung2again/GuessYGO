using UnityEngine;
using UnityEngine.UI;

namespace GuessYGO
{
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class LoadingSpinner : MaskableGraphic
    {
        public static LoadingSpinner Create(RectTransform parent)
        {
            float size = Mathf.Clamp(parent.rect.width * 0.48f, 32, 48);
            var ring = TableCanvas.Place(parent, "Loading", 0, 0, size, size);
            ring.anchorMin = ring.anchorMax = ring.pivot = Vector2.one * 0.5f;
            var spinner = ring.gameObject.AddComponent<LoadingSpinner>();
            spinner.raycastTarget = false;
            spinner.color = TableCanvas.Gold;
            return spinner;
        }

        private void Update() => rectTransform.localRotation = Quaternion.Euler(0, 0, -300 * Time.unscaledTime);

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            const int segments = 48;
            float radius = rectTransform.rect.width / 2;
            for (int i = 0; i <= segments; i++)
            {
                float t = (float)i / segments;
                float angle = (1 - t) * 1.8f * Mathf.PI;
                var dir = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle));
                Color tint = color;
                tint.a *= 0.1f + 0.9f * t;
                mesh.AddVert(dir * radius, tint, Vector2.zero);
                mesh.AddVert(dir * (radius * 0.8f), tint, Vector2.zero);
                if (i == 0)
                    continue;
                int end = 2 * i;
                mesh.AddTriangle(end - 2, end, end - 1);
                mesh.AddTriangle(end - 1, end, end + 1);
            }
        }
    }
}
