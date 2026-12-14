using Affdata.Core.Chart;
using UnityEngine;

namespace Arcade.Gameplay
{
    // One CPU record per sample interval; no Transform, Renderer, or per-segment Mesh.
    internal sealed class ArcSegmentData
    {
        internal const float SlamShadowDepth = 3f;
        public float FromTiming, ToTiming;
        public Vector3 FromPos, ToPos;
        public float From, To = 1, ToHeight, Width;
        public bool Enable, Highlight, Selected, IsTrace, UseGoldTrace;
        public Color HighColor, LowColor;
        public bool TraceHidden;
        public Vector3? TraceClippedStart;
        public float Alpha
        {
            get => HighColor.a;
            set { HighColor.a = value; LowColor.a = value; }
        }
        public void BuildSegment(Vector3 from, Vector3 to, float width, float start, float end, float endHeight)
        {
            From = 0; To = 1;
            FromPos = from; ToPos = to; Width = width; FromTiming = start; ToTiming = end;
            ToHeight = endHeight;
            TraceHidden = false; TraceClippedStart = null;
        }
        public void Submit(ArcNoteRenderer renderer, Matrix4x4 parent, Texture normal, Texture highlight, Texture gold,
            int colorId, Arcade.Gameplay.Chart.ArcArc note, Color shadowTint, float slamShadowOffsetX)
        {
            if (!Enable) return;
            Vector3 start;
            float verticalWidth, opacity;
            if (IsTrace)
            {
                start = TraceClippedStart ?? FromPos;
                // The thin cross-section's 30-unit width has integer half-height 7.
                verticalWidth = .14f;
                opacity = 1;
            }
            else
            {
                start = FromPos;
                verticalWidth = Width;
                opacity = ArcNoteRenderer.ArcOpacityMultiplier;
            }
            if (start == ToPos) return;
            var local = Matrix4x4.identity;
            local.SetColumn(0, new Vector4(Width,0,0,0));
            local.SetColumn(1, new Vector4(0,verticalWidth,0,0));
            local.SetColumn(2, (Vector4)(ToPos - start));
            local.SetColumn(3, new Vector4(start.x,start.y,start.z,1));
            var data = ArcNoteRenderer.NoteInstance.Create(renderer.SegmentToWorld(parent, local), 2, Selected);
            data.HighColor = HighColor; data.LowColor = LowColor;
            data.Options.y = opacity;
            // Alpha colors a whole segment by its end height.
            data.ClipHeight = new Vector4(From,To,ToHeight,ToHeight);
            if (UseGoldTrace && !Highlight) data.UvTransform = new Vector4(-.5f,1,.5f,0);
            Texture texture = Highlight ? highlight : UseGoldTrace ? gold : normal;
            // Trace and solid Arc halves interleave in the same order as Play.
            int order = ArcRenderOrder.SegmentOrder(colorId, ToPos.y);
            // A level, instantaneous solid Arc shows only its leading face. Chart X runs opposite world X.
            bool singleFace = !IsTrace && note.Timing == note.EndTiming && start.y == ToPos.y;
            if (!singleFace || start.x < ToPos.x)
            {
                // The native X-minus face samples the texture's right edge at the ridge.
                Vector4 baseUv = data.UvTransform;
                if (!IsTrace) data.UvTransform = new Vector4(-1,1,1,0);
                renderer.Submit(ArcNoteMeshes.Segment, texture, data, "Arc", order,
                    submesh: 1, sortGroup: ArcNoteRenderer.ArcSortGroup.Body, note: note);
                data.UvTransform = baseUv;
            }
            if (!singleFace || start.x >= ToPos.x)
                renderer.Submit(ArcNoteMeshes.Segment, texture, data, "Arc", order + ArcRenderOrder.RightHalfOffset,
                    submesh: 2, sortGroup: ArcNoteRenderer.ArcSortGroup.Body, note: note);
            if (shadowTint.a <= 0) return;
            local.m13 = local.m12 = local.m11 = 0;
            if (!IsTrace && FromTiming == ToTiming)
            {
                // X=-1/+1 selects the near/far edge. Only the far end corner has Y=1.
                float side = start.x > ToPos.x ? Width : -Width;
                local.m00 = 0;
                local.m03 = start.x + side;
                local.m01 = slamShadowOffsetX;
                local.m20 = local.m23 = -SlamShadowDepth / 2;
            }
            data.Transform = renderer.SegmentToWorld(parent, local);
            data.Options = new Vector4(4,1,0,0);
            data.ClipHeight.y = 1;
            if (!IsTrace) shadowTint.a *= Alpha;
            data.HighColor = shadowTint;
            renderer.Submit(ArcNoteMeshes.Shadow, null, data, "Arc", colorId, sortGroup: ArcNoteRenderer.ArcSortGroup.Flat);
        }
    }
}
