using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose.MarkingMenu
{
    // Small line icons stay sharp at the UI's scale and follow the active theme.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class ContextMenuIcon : MaskableGraphic
    {
        public string Kind;

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            switch (Kind)
            {
                case "mouse":
                    Path(mesh, 7, 4, 9, 2, 15, 2, 18, 5, 18, 17, 15, 21, 9, 21, 6, 18, 6, 6, 7, 4);
                    Path(mesh, 12, 2, 12, 10); Path(mesh, 6, 10, 18, 10);
                    Polygon(mesh, 12, 3, 15, 3, 17, 5, 17, 9, 12, 9); break;
                case "clock":
                    Circle(mesh, 12, 12, 9); Path(mesh, 12, 6, 12, 12, 16, 15); break;
                case "sync":
                    Path(mesh, 20, 9, 19, 5, 15, 3, 10, 3, 6, 5, 4, 8);
                    Path(mesh, 4, 3, 4, 8, 9, 8);
                    Path(mesh, 4, 15, 5, 19, 9, 21, 14, 21, 18, 19, 20, 16);
                    Path(mesh, 20, 21, 20, 16, 15, 16); break;
                case "copy":
                    Box(mesh, 8, 8, 12, 13); Path(mesh, 15, 4, 4, 4, 4, 16); break;
                case "cut":
                    Circle(mesh, 6, 7, 3); Circle(mesh, 6, 17, 3);
                    Path(mesh, 8, 9, 20, 20); Path(mesh, 8, 15, 20, 4); break;
                case "horizontal-cut":
                    // Raised scissors over a baseline: moves the cut traces sideways.
                    Circle(mesh, 6, 6, 3); Circle(mesh, 6, 15, 3);
                    Path(mesh, 8, 7.5f, 20, 17); Path(mesh, 8, 13.5f, 20, 4);
                    Path(mesh, 3, 21, 21, 21); break;
                case "grid":
                    Box(mesh, 3, 3, 18, 18);
                    Path(mesh, 9, 3, 9, 21); Path(mesh, 15, 3, 15, 21);
                    Path(mesh, 3, 9, 21, 9); Path(mesh, 3, 15, 21, 15); break;
                case "delete":
                    Path(mesh, 4, 6, 20, 6); Path(mesh, 9, 6, 9, 3, 15, 3, 15, 6);
                    Path(mesh, 6, 6, 7, 21, 17, 21, 18, 6);
                    Path(mesh, 10, 10, 10, 17); Path(mesh, 14, 10, 14, 17); break;
                case "mirror-x":
                    Path(mesh, 12, 3, 12, 21); Path(mesh, 8, 6, 3, 17, 8, 17, 8, 6);
                    Path(mesh, 16, 6, 21, 17, 16, 17, 16, 6); break;
                case "mirror-y":
                    Path(mesh, 3, 12, 21, 12); Path(mesh, 6, 8, 17, 3, 17, 8, 6, 8);
                    Path(mesh, 6, 16, 17, 21, 17, 16, 6, 16); break;
                case "snap-time":
                    Path(mesh, 5, 3, 5, 21); Path(mesh, 10, 7, 20, 7);
                    Path(mesh, 10, 12, 17, 12); Path(mesh, 10, 17, 20, 17); break;
                case "create-toggle":
                    Path(mesh, 5, 3, 5, 20, 10, 15, 14, 21, 17, 19, 13, 13, 20, 12, 5, 3); break;
                case "create-none":
                    Circle(mesh, 12, 12, 9); Path(mesh, 6, 6, 18, 18); break;
                case "create-tap": Box(mesh, 3, 8, 18, 8); break;
                case "create-hold":
                    Box(mesh, 7, 3, 10, 18); Path(mesh, 12, 7, 12, 17); break;
                case "create-arc":
                    Curve(mesh, Smooth, 3, 15, 21, 3); Curve(mesh, Smooth, 9, 21, 21, 3); break;
                case "create-arctap":
                case "create-single-arctap":
                    Path(mesh, 12, 3, 21, 12, 12, 21, 3, 12, 12, 3);
                    if (Kind == "create-single-arctap") Dot(mesh);
                    break;
                case "create-slide":
                    Path(mesh, 7, 5, 21, 5, 17, 19, 3, 19, 7, 5);
                    break;
                case "convert-slide":
                    // Slide with motion lines: a shared start, each ending the same gap before the slanted edge.
                    Path(mesh, 11, 5, 22, 5, 18, 19, 7, 19, 11, 5);
                    for (int y = 8; y <= 16; y += 4)
                        Path(mesh, 2, y, 7 + 4 * (19 - y) / 14f - 2.5f, y);
                    break;
                case "create-exit":
                    Path(mesh, 11, 3, 4, 3, 4, 21, 11, 21);
                    Path(mesh, 10, 12, 21, 12, 17, 8); Path(mesh, 21, 12, 17, 16); break;
                case "switch-void":
                    Path(mesh, 3, 8, 21, 8);
                    Path(mesh, 3, 16, 7, 16); Path(mesh, 10, 16, 14, 16); Path(mesh, 17, 16, 21, 16);
                    break;
                case "switch-color":
                    // Outline and filled colour swapped by two curved arrows.
                    Circle(mesh, 7, 7, 4); FilledCircle(mesh, 17, 17, 4);
                    Path(mesh, 13, 4.5f, 17, 4.5f, 19.5f, 7, 19.5f, 11); Path(mesh, 17.5f, 9, 19.5f, 11, 21.5f, 9);
                    Path(mesh, 11, 19.5f, 7, 19.5f, 4.5f, 17, 4.5f, 13); Path(mesh, 2.5f, 15, 4.5f, 13, 6.5f, 15);
                    break;
                // Time runs upwards, so a near-horizontal start means fast sideways movement.
                case "curve-s": EasedArc(mesh, Linear, 4, 20, 1.8f); break;
                case "curve-si": EasedArc(mesh, SineIn, 4, 20, 1.8f); break;
                case "curve-so": EasedArc(mesh, SineOut, 4, 20, 1.8f); break;
                case "curve-b": EasedArc(mesh, Bezier, 4, 20, 1.8f); break;
                case "curve-sisi":
                case "curve-siso":
                case "curve-sosi":
                case "curve-soso":
                    // Combined types display the two easing directions as separate curves.
                    EasedArc(mesh, Kind == "curve-sisi" || Kind == "curve-siso" ? SineIn : SineOut, 2, 10, 1.5f);
                    EasedArc(mesh, Kind == "curve-sisi" || Kind == "curve-sosi" ? SineIn : SineOut, 14, 22, 1.5f);
                    break;
                case "more":
                    FilledCircle(mesh, 5, 12, 2); FilledCircle(mesh, 12, 12, 2); FilledCircle(mesh, 19, 12, 2);
                    break;
                case "cancel": Path(mesh, 5, 5, 19, 19); Path(mesh, 19, 5, 5, 19); break;
                case "action": Box(mesh, 4, 4, 16, 16); Path(mesh, 12, 8, 12, 16); Path(mesh, 8, 12, 16, 12); break;
                case "check": Path(mesh, 5, 12, 10, 17, 19, 7); break;
                case "back":
                    Path(mesh, 10, 5, 3, 12, 10, 19); Path(mesh, 3, 12, 21, 12); break;
            }
        }

        private static float SineIn(float t) => Mathf.Sin(t * Mathf.PI / 2);
        private static float SineOut(float t) => 1 - Mathf.Cos(t * Mathf.PI / 2);
        private static float Linear(float t) => t;
        private static float Smooth(float t) => t * t * (3 - 2 * t);
        // Exaggerated ease-in-out so B stays distinct from Si/So at menu size.
        private static float Bezier(float t) => t * t * t * (t * (6 * t - 15) + 10);

        // Arc easing: horizontal position eased by f, time rising linearly from y0 to y1.
        private void Curve(VertexHelper mesh, System.Func<float, float> f, float x0, float x1, float y0, float y1)
        {
            const int steps = 16;
            var points = new float[(steps + 1) * 2];
            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                points[i * 2] = x0 + (x1 - x0) * f(t);
                points[i * 2 + 1] = y0 + (y1 - y0) * t;
            }
            Path(mesh, points);
        }

        private void EasedArc(VertexHelper mesh, System.Func<float, float> f, float x0, float x1, float radius)
        {
            Curve(mesh, f, x0, x1, 20, 4);
            FilledCircle(mesh, x0, 20, radius);
            FilledCircle(mesh, x1, 4, radius);
        }

        private void Box(VertexHelper mesh, float x, float y, float width, float height)
            => Path(mesh, x, y, x + width, y, x + width, y + height, x, y + height, x, y);

        private Vector2 Local(float x, float y)
        {
            var rect = rectTransform.rect;
            return new Vector2(rect.xMin + x / 24 * rect.width, rect.yMax - y / 24 * rect.height);
        }

        // 2-unit strokes with a one-pixel alpha fringe: the UI has no MSAA, so hard mesh
        // edges looked jagged on diagonals and curves at menu size.
        private float HalfWidth => rectTransform.rect.width / 24;
        private float Feather => Mathf.Min(HalfWidth, canvas && canvas.scaleFactor > 0 ? 1 / canvas.scaleFactor : 1);
        private Color32 Clear { get { Color32 c = color; c.a = 0; return c; } }

        private void Disc(VertexHelper mesh, Vector2 center, float radius)
        {
            const int steps = 16;
            float inner = Mathf.Max(radius - Feather / 2, 0), outer = radius + Feather / 2;
            int first = mesh.currentVertCount;
            mesh.AddVert(center, color, Vector2.zero);
            for (int i = 0; i < steps; i++)
            {
                float angle = i * Mathf.PI * 2 / steps;
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                mesh.AddVert(center + direction * inner, color, Vector2.zero);
                mesh.AddVert(center + direction * outer, Clear, Vector2.zero);
            }
            for (int i = 0; i < steps; i++)
            {
                int a = first + 1 + i * 2, b = first + 1 + (i + 1) % steps * 2;
                mesh.AddTriangle(first, a, b);
                mesh.AddTriangle(a, a + 1, b + 1);
                mesh.AddTriangle(a, b + 1, b);
            }
        }

        private void FilledCircle(VertexHelper mesh, float x, float y, float radius)
            => Disc(mesh, Local(x, y), radius / 24 * rectTransform.rect.width);

        private void Polygon(VertexHelper mesh, params float[] points)
        {
            var rect = rectTransform.rect;
            int first = mesh.currentVertCount;
            for (int i = 0; i < points.Length; i += 2)
            {
                mesh.AddVert(new Vector2(rect.xMin + points[i] / 24 * rect.width,
                    rect.yMax - points[i + 1] / 24 * rect.height), color, Vector2.zero);
                if (i >= 4) mesh.AddTriangle(first, first + i / 2 - 1, first + i / 2);
            }
        }

        private void Dot(VertexHelper mesh) => Disc(mesh, rectTransform.rect.center, rectTransform.rect.width / 15);

        // Stroked ring; an annulus with fringes on both edges instead of joined chords.
        private void Circle(VertexHelper mesh, float x, float y, float radius)
        {
            const int steps = 40;
            var center = Local(x, y);
            float r = radius / 24 * rectTransform.rect.width, half = HalfWidth, feather = Feather;
            float[] radii = { Mathf.Max(r - half - feather / 2, 0), Mathf.Max(r - half + feather / 2, 0), r + half - feather / 2, r + half + feather / 2 };
            int first = mesh.currentVertCount;
            for (int i = 0; i < steps; i++)
            {
                float angle = i * Mathf.PI * 2 / steps;
                var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                for (int k = 0; k < 4; k++)
                    mesh.AddVert(center + direction * radii[k], k == 0 || k == 3 ? Clear : color, Vector2.zero);
            }
            for (int i = 0; i < steps; i++)
            {
                int a = first + i * 4, b = first + (i + 1) % steps * 4;
                for (int k = 0; k < 3; k++)
                {
                    mesh.AddTriangle(a + k, a + k + 1, b + k + 1);
                    mesh.AddTriangle(a + k, b + k + 1, b + k);
                }
            }
        }

        // Round joins and caps: a disc at every vertex covers the butt ends of both segments.
        private void Path(VertexHelper mesh, params float[] points)
        {
            for (int i = 2; i < points.Length; i += 2)
                Segment(mesh, Local(points[i - 2], points[i - 1]), Local(points[i], points[i + 1]));
            for (int i = 0; i < points.Length; i += 2)
                Disc(mesh, Local(points[i], points[i + 1]), HalfWidth);
        }

        private void Segment(VertexHelper mesh, Vector2 start, Vector2 end)
        {
            Vector2 normal = new Vector2(start.y - end.y, end.x - start.x).normalized;
            if (normal == Vector2.zero) return;
            float inner = Mathf.Max(HalfWidth - Feather / 2, 0), outer = HalfWidth + Feather / 2;
            int first = mesh.currentVertCount;
            foreach (var point in new[] { start, end })
            {
                mesh.AddVert(point - normal * outer, Clear, Vector2.zero);
                mesh.AddVert(point - normal * inner, color, Vector2.zero);
                mesh.AddVert(point + normal * inner, color, Vector2.zero);
                mesh.AddVert(point + normal * outer, Clear, Vector2.zero);
            }
            for (int k = 0; k < 3; k++)
            {
                mesh.AddTriangle(first + k, first + k + 1, first + k + 5);
                mesh.AddTriangle(first + k, first + k + 5, first + k + 4);
            }
        }
    }
}
