using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;

namespace Arcade.Compose
{
    // Grid tiles sit over a blur of the chart frozen when the menu opens: one capture and
    // two quarter-resolution blur passes, no per-frame work, released after the menu closes.
    public partial class AdeMarkingMenuManager
    {
        private const float BackdropReleaseDelay = .2f; // outlasts the 0.15 s tile fade-out
        private static readonly int BlurAxisId = Shader.PropertyToID("_BlurAxis");
        private static readonly int BlurTexId = Shader.PropertyToID("_BlurTex");
        private static readonly int FillWeightId = Shader.PropertyToID("_FillWeight");
        private Material backdropBlur, backdropNormal, backdropHighlight;
        private RenderTexture backdrop;
        private int backdropSession;
        private float backdropReleaseAt = -1;

        internal Material GridBackdropMaterial(bool highlighted)
            => backdrop ? highlighted ? backdropHighlight : backdropNormal : null;

        private void BeginGridBackdrop()
        {
            // A reopened menu needs the chart as it is now, not the previous capture.
            ReleaseGridBackdrop();
            CaptureGridBackdropAsync(++backdropSession, this.GetCancellationTokenOnDestroy()).Forget();
        }

        private async UniTaskVoid CaptureGridBackdropAsync(int session, CancellationToken token)
        {
            // The tiles begin their fade-in transparent, so this frame still shows only the chart.
            if (await UniTask.WaitForEndOfFrame(token).SuppressCancellationThrow()) return;
            if (session != backdropSession || !isOn || !gridStyle) return;
            int width = Screen.width, height = Screen.height;
            if (width <= 0 || height <= 0 || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || !EnsureBackdropMaterials()) return;

            int blurWidth = Mathf.Max(1, width / 4), blurHeight = Mathf.Max(1, height / 4);
            var previous = RenderTexture.active;
            var screen = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
            var work = RenderTexture.GetTemporary(blurWidth, blurHeight, 0, RenderTextureFormat.ARGB32);
            try
            {
                // GPU-side copy of the back buffer: no CPU readback or system memory.
                ScreenCapture.CaptureScreenshotIntoRenderTexture(screen);
                backdrop = RenderTexture.GetTemporary(blurWidth, blurHeight, 0, RenderTextureFormat.ARGB32);
                backdrop.filterMode = work.filterMode = FilterMode.Bilinear;
                backdrop.wrapMode = work.wrapMode = TextureWrapMode.Clamp;
                // The capture keeps the back buffer's row order, which is top-down on these APIs.
                if (SystemInfo.graphicsUVStartsAtTop) Graphics.Blit(screen, backdrop, new Vector2(1, -1), new Vector2(0, 1));
                else Graphics.Blit(screen, backdrop);
                for (int pass = 0; pass < 2; pass++)
                {
                    backdropBlur.SetVector(BlurAxisId, new Vector4(1, 0, 0, 0));
                    Graphics.Blit(backdrop, work, backdropBlur);
                    backdropBlur.SetVector(BlurAxisId, new Vector4(0, 1, 0, 0));
                    Graphics.Blit(work, backdrop, backdropBlur);
                }
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(screen);
                RenderTexture.ReleaseTemporary(work);
            }
            backdropNormal.SetTexture(BlurTexId, backdrop);
            backdropHighlight.SetTexture(BlurTexId, backdrop);
            foreach (var page in shownItems)
                foreach (var item in page.Items)
                    if (item) item.RefreshTheme();
        }

        private bool EnsureBackdropMaterials()
        {
            if (backdropBlur && backdropNormal && backdropHighlight) return true;
            var blur = Resources.Load<Shader>("AffdataEdit/ChartLoad/AdpShutterBlur");
            var tile = Resources.Load<Shader>("AffdataEdit/GridMenuBackdrop");
            if (!blur || !tile) return false;
            if (!backdropBlur) backdropBlur = new Material(blur);
            if (!backdropNormal) backdropNormal = new Material(tile);
            if (!backdropHighlight) backdropHighlight = new Material(tile);
            // The blur already keeps labels readable, so more of the chart can show through
            // than in the plain translucent fallback (.75/.85).
            backdropNormal.SetFloat(FillWeightId, .6f);
            backdropHighlight.SetFloat(FillWeightId, .75f);
            return true;
        }

        private void ScheduleGridBackdropRelease()
        {
            backdropSession++; // abandons a capture still waiting for the end of the frame
            if (backdrop) backdropReleaseAt = Time.unscaledTime + BackdropReleaseDelay;
        }

        private void UpdateGridBackdropRelease()
        {
            if (!isOn && backdropReleaseAt >= 0 && Time.unscaledTime >= backdropReleaseAt) ReleaseGridBackdrop();
        }

        private void ReleaseGridBackdrop()
        {
            backdropReleaseAt = -1;
            if (!backdrop) return;
            if (backdropNormal) backdropNormal.SetTexture(BlurTexId, null);
            if (backdropHighlight) backdropHighlight.SetTexture(BlurTexId, null);
            RenderTexture.ReleaseTemporary(backdrop);
            backdrop = null;
        }

        private void DestroyGridBackdrop()
        {
            ReleaseGridBackdrop();
            if (backdropBlur) Destroy(backdropBlur);
            if (backdropNormal) Destroy(backdropNormal);
            if (backdropHighlight) Destroy(backdropHighlight);
        }
    }
}
