using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose
{
    // Both HUDs use an expanding 1280 x 720 canvas. Work in canvas units, including
    // when the canvas is rendering to a video target instead of the player window.
    internal static class PlaybackHudLayout
    {
        internal const float Top = 20, Overhang = 25;
        internal const int CutTop = 90, CutSlant = 48;
        internal const float CutScale = .67f, CutWidth = 226 * CutScale;
        internal static readonly Vector2 PauseSize = new Vector2(356, 140) * .667f;
        internal static readonly Vector2 PanelSize = new Vector2(616, 314) * .6667f;

        // Two linear fades, 255 to 200 and back. Exports use the captured frame clock.
        internal static float GlowAlpha(Arcade.Gameplay.ArcGameplayManager game, double startedAt)
        {
            const float halfCycle = .7f;
            float elapsed = game.Exporting ? game.ExportSeconds : (float)(Time.unscaledTimeAsDouble - startedAt);
            return Mathf.Lerp(1, 200f / 255, Mathf.PingPong(elapsed, halfCycle) / halfCycle);
        }

        internal static float Scale(Vector2 bounds) => Mathf.Min(bounds.x / 1280, bounds.y / 720);

        // Right edge of the pause sprite, measured from the left of the view.
        internal static float PauseRight(Vector2 design) =>
            design.x > 1280.001f && Mathf.Abs(design.y - 720) < .001f ? 165 : 120;
    }

    // Draw behind the buttons in their own CanvasGroup, so the whole strip
    // fades out with the editor. The right edge meets the rating's 45-degree cut.
    internal sealed class DifficultyStrip : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var r = rectTransform.rect;
            float inset = -rectTransform.anchoredPosition.y - PlaybackHudLayout.CutTop;
            float right = r.xMax + PlaybackHudLayout.CutSlant * PlaybackHudLayout.CutScale - inset;
            AddColumn(mesh, r, r.xMin - 52, 0, 0);
            AddColumn(mesh, r, r.xMin + 34, 0, 29);
            AddColumn(mesh, r, right, r.height, 46);
        }

        private static void AddColumn(VertexHelper mesh, Rect r, float x, float slant, byte alpha)
        {
            var tint = new Color32(194, 197, 207, alpha);
            int i = mesh.currentVertCount;
            mesh.AddVert(new Vector3(x - slant, r.yMin), tint, Vector2.zero);
            mesh.AddVert(new Vector3(x, r.yMax), tint, Vector2.zero);
            if (i == 0) return;
            mesh.AddTriangle(i - 2, i - 1, i + 1);
            mesh.AddTriangle(i - 2, i + 1, i);
        }
    }

    internal sealed class DifficultyChip : MonoBehaviour, ICanvasRaycastFilter
    {
        private const float Width = 18, Gap = 12, Pitch = Width + Gap, Slope = 10f / 17f;

        internal static Vector4 Layout(Image[] images)
        {
            var row = (RectTransform)images[0].transform.parent;
            // All three siblings are top-anchored. The track's centre would expose
            // the top half of the overlap wherever the progress fill has not reached.
            var track = (RectTransform)row.parent.Find("Timing");
            var jacket = (RectTransform)row.parent.Find("Cover");
            float top = track.offsetMin.y;
            float height = top - jacket.offsetMax.y;
            float slant = height * Slope;
            row.anchoredPosition = new Vector2(row.anchoredPosition.x, top);
            // Keep the strip width from the scene and centre the buttons independently of their spacing.
            row.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            float firstX = (row.rect.width - (images.Length - 1) * Pitch - Width - slant) * .5f;
            row.gameObject.AddComponent<DifficultyStrip>().raycastTarget = false;
            for (int i = 0; i < images.Length; i++)
            {
                var rect = images[i].rectTransform;
                rect.pivot = Vector2.zero;
                rect.sizeDelta = new Vector2(Width + slant, height);
                rect.anchoredPosition = new Vector2(firstX + i * Pitch, 0);
                images[i].gameObject.AddComponent<DifficultyChip>();
            }
            return new Vector4(Width, height, slant, 0);
        }

        public bool IsRaycastLocationValid(Vector2 point, Camera camera)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, point, camera, out var p))
                return false;
            float x = p.x - p.y * Slope;
            return x >= 0 && x <= Width;
        }
    }

    // The black artwork runs to the edges of the texture. Fit only its perimeter
    // to the inset playback silhouette, leaving labels, children and hit rects alone.
    internal sealed class PlaybackHudEdges : BaseMeshEffect
    {
        // Landmarks in the artwork at 1/3 source resolution, measured from top left.
        // Keep the score strip, progress axis and jacket opening separate from the rims.
        private static readonly float[] PanelX = { 0, 40, 100, 120, 160, 230, 616 };
        private static readonly float[] PanelY = { 0, 4, 16, 131, 135, 139, 235, 239, 301, 314 };
        private static readonly float[] PauseX = { 0, 276, 284, 356 };
        private static readonly float[] PauseY = { 0, 3, 16, 104, 110, 140 };
        private bool pause;
        private float blend;

        internal void SetBlend(float value, bool isPause)
        {
            if (value == blend) return;
            pause = isPause;
            blend = value;
            graphic.SetVerticesDirty();
        }

        private Vector2 Offset(float x, float y)
        {
            if (pause)
            {
                // The pause slant is slightly steeper and has a three-pixel rim.
                if (y == 0) return new Vector2(x >= 284 ? -1.25f : 0, 3);
                if (y == 3) return new Vector2(x >= 284 ? 2.5f : 0, 3);
                if (y == 140) return new Vector2(x >= 276 ? -1.5f : 0, -3);
                // Widen the slanted section below the icon, while the entire rim
                // is still right of x=284. Both sides then share the same shear
                // all the way to the bottom, even when the rim crosses that column.
                if (x < (y >= 110 ? 276 : 284)) return Vector2.zero;
                return new Vector2(2.5f - (y - 16) * (5f / 108f), 0);
            }

            if (y == 0) return new Vector2(x <= 100 ? 1.4f : 0, 4);
            if (x <= 100 && y <= 239)
            {
                // Keep four source units of the original mapping at each join.
                // Across each straight run every column shares one affine map,
                // so crossing a triangle or column cannot change the rim slope.
                const float tip = 4.4f;
                if (y <= 131)
                {
                    var start = new Vector2(1.4f + 2.1f * (4f / 16), 3);
                    var end = new Vector2(tip - .9f * (4f / 119), 0);
                    return Vector2.Lerp(start, end, (y - 4) / 127);
                }
                if (y == 135) return new Vector2(tip, 0);
                if (y == 139) return new Vector2(tip + 1.4f * (4f / 39), 0);
                if (y == 235) return new Vector2(-.3f, -6.1f);
                return new Vector2(-.7f, -6.5f);
            }
            if (y == 4) return new Vector2(0, 3);
            if (y == 301) return new Vector2(x == 160 ? 4.75f : 0, 1);
            if (y == 314) return new Vector2(x == 160 ? 3 : 0, -4);
            return Vector2.zero;
        }

        public override void ModifyMesh(VertexHelper mesh)
        {
            if (!IsActive() || blend <= 0 || mesh.currentVertCount != 4) return;
            var topLeft = default(UIVertex);
            var bottomRight = default(UIVertex);
            mesh.PopulateUIVertex(ref topLeft, 1);
            mesh.PopulateUIVertex(ref bottomRight, 3);
            var xs = pause ? PauseX : PanelX;
            var ys = pause ? PauseY : PanelY;
            int columns = xs.Length;
            float width = xs[columns - 1], height = ys[ys.Length - 1];
            mesh.Clear();
            var vertex = topLeft;
            for (int row = 0; row < ys.Length; row++)
            for (int col = 0; col < columns; col++)
            {
                float x = xs[col], y = ys[row];
                Vector2 delta = Offset(x, y) * blend;
                // Let the transparent margin past the pause bevel extend beyond the quad.
                vertex.position.x = Mathf.LerpUnclamped(topLeft.position.x, bottomRight.position.x, (x + delta.x) / width);
                vertex.position.y = Mathf.Lerp(topLeft.position.y, bottomRight.position.y, (y + delta.y) / height);
                vertex.uv0.x = Mathf.Lerp(topLeft.uv0.x, bottomRight.uv0.x, x / width);
                vertex.uv0.y = Mathf.Lerp(topLeft.uv0.y, bottomRight.uv0.y, y / height);
                mesh.AddVert(vertex);
                if (row == 0 || col == 0) continue;
                int n = row * columns + col;
                mesh.AddTriangle(n - columns - 1, n - columns, n);
                mesh.AddTriangle(n, n - 1, n - columns - 1);
            }
        }
    }
}
