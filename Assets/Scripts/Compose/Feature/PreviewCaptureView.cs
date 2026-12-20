using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using HudMode = Arcade.Compose.ArcadeComposeManager.HudMode;

namespace Arcade.Compose.Feature
{
    // GameplayViewport draws the gameplay texture; EditorCamera adds the in-game HUD and combo.
    // Keep the progress dialog on the physical display while both preview cameras render the movie.
    internal sealed class PreviewCaptureView : IDisposable
    {
        private readonly ArcadeComposeManager compose;
        private readonly RenderTexture previous;
        private readonly Transform dialogs;
        private readonly int dialogIndex;
        private readonly Canvas dialogCanvas;
        private readonly bool dialogSorting;
        private readonly HudMode previousHud;
        private readonly List<(CanvasGroup group, float alpha, bool added)> hidden = new List<(CanvasGroup, float, bool)>();
        private GameObject overlay;
        private RenderTexture output;
        private Texture2D readback;
        private byte[] pixels;

        internal PreviewCaptureView(ArcadeComposeManager compose)
        {
            this.compose = compose;
            previousHud = compose.CurrentHud;
            previous = compose.EditorCamera.targetTexture;
            dialogs = compose.EditorCanvas.Find("Dialogs");
            dialogIndex = dialogs.GetSiblingIndex();
            dialogCanvas = dialogs.GetComponent<Canvas>();
            dialogSorting = dialogCanvas.overrideSorting;
        }

        internal FullPlaybackView Presentation { get; private set; }
        internal RenderTexture Output => output;

        internal void Open(int width, int height, bool synchronous, bool fullPlayback)
        {
            output = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { name = "MP4 preview" };
            if (!output.Create()) throw new InvalidOperationException("无法创建视频渲染画布。");
            if (synchronous)
            {
                readback = new Texture2D(width, height, TextureFormat.RGB24, false);
                pixels = new byte[checked(width * height * 3)];
            }
            overlay = new GameObject("Preview export display", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = overlay.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 300;
            var scaler = overlay.GetComponent<CanvasScaler>();
            var source = compose.EditorCanvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = source.uiScaleMode;
            scaler.referenceResolution = source.referenceResolution;
            scaler.screenMatchMode = source.screenMatchMode;
            scaler.matchWidthOrHeight = source.matchWidthOrHeight;
            scaler.scaleFactor = source.scaleFactor;
            var backdrop = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
            backdrop.transform.SetParent(overlay.transform, false);
            var rect = (RectTransform)backdrop.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            backdrop.GetComponent<Image>().color = Color.black;
            var preview = new GameObject("Video", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
            preview.transform.SetParent(overlay.transform, false);
            var aspect = preview.GetComponent<AspectRatioFitter>();
            aspect.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            aspect.aspectRatio = width / (float)height;
            preview.GetComponent<RawImage>().texture = output;
            dialogs.SetParent(overlay.transform, false);
            dialogCanvas.overrideSorting = false;
            foreach (Transform child in compose.EditorCanvas)
            {
                if (child.name == "InGame") continue;
                var group = child.GetComponent<CanvasGroup>();
                bool added = !group;
                if (added) group = child.gameObject.AddComponent<CanvasGroup>();
                hidden.Add((group, group.alpha, added));
            }
            compose.EditorCamera.targetTexture = output;
            compose.EditorCamera.ResetAspect();
            if (fullPlayback) Presentation = new FullPlaybackView(compose.EditorCanvas, capture: true);
            SetView(fullPlayback ? HudMode.Editor : HudMode.Preview);
            Canvas.ForceUpdateCanvases();
            Presentation?.Begin(AdeProjectManager.Instance);
        }

        private HudMode? currentView;

        internal void SetView(HudMode mode)
        {
            if (currentView == mode) return;
            currentView = mode;
            foreach (var item in hidden)
                if (item.group) item.group.alpha = mode == HudMode.Editor ? item.alpha : 0;
            compose.SetExportView(mode);
        }

        internal void WriteFrame(Stream stream)
        {
            var previousActive = RenderTexture.active;
            try
            {
                RenderTexture.active = output;
                readback.ReadPixels(new Rect(0, 0, output.width, output.height), 0, 0, false);
                readback.GetRawTextureData<byte>().CopyTo(pixels);
                stream.Write(pixels, 0, pixels.Length);
            }
            finally { RenderTexture.active = previousActive; }
        }

        public void Dispose()
        {
            Presentation?.Dispose();
            compose.EditorCamera.targetTexture = previous;
            compose.EditorCamera.ResetAspect();
            foreach (var item in hidden)
            {
                // A dropdown can destroy its root-canvas blocker while the export is running.
                if (!item.group) continue;
                item.group.alpha = item.alpha;
                if (item.added) Object.Destroy(item.group);
            }
            dialogs.SetParent(compose.EditorCanvas, false);
            dialogs.SetSiblingIndex(dialogIndex);
            dialogCanvas.overrideSorting = dialogSorting;
            compose.SetExportView(previousHud);
            if (overlay) { overlay.SetActive(false); Object.Destroy(overlay); }
            if (readback) Object.Destroy(readback);
            if (output) { output.Release(); Object.Destroy(output); }
            compose.UpdateResolution();
        }
    }
}
