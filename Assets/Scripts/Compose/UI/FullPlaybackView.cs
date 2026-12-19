using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose
{
    internal sealed class FullPlaybackView : System.IDisposable
    {
        private const float JacketWidth = 450;
        private static readonly Vector2 Top = new Vector2(.5f, 1);
        private static readonly Vector2 Middle = new Vector2(.5f, .5f);
        private readonly RectTransform root, info, credits, titleBand, jacket, loadShadow, left, right;
        private readonly CanvasGroup coverFade, titleFade, creditsFade, shadowFade;
        private readonly Image curtain, cover;
        private readonly bool capture;
        private readonly ShutterLine title;
        private readonly ShutterLine[] names = new ShutterLine[3];
        private readonly ShutterLine[] labels = new ShutterLine[3];
        private readonly RectTransform result;
        private readonly Image dim, band, upper, lower, emblem, status;
        private readonly RectTransform finish;
        private readonly Image glow, sparkle, wideSparkle;
        private readonly Sprite[] pure, fail;
        private readonly TMP_FontAsset regular, light;
        private float titleWidth;

        internal FullPlaybackView(Transform owner, bool capture = false)
        {
            this.capture = capture;
            var obj = new GameObject("Full playback", typeof(RectTransform), typeof(Canvas));
            root = (RectTransform)obj.transform;
            root.SetParent(owner, false);
            var canvas = obj.GetComponent<Canvas>();
            if (capture)
            {
                // Nested canvases share the editor camera and its export render target.
                var bounds = ((RectTransform)owner).rect.size;
                float scale = Mathf.Min(bounds.x / 1280, bounds.y / 720);
                root.anchorMin = root.anchorMax = Middle;
                root.sizeDelta = bounds / scale;
                root.localScale = Vector3.one * scale;
                canvas.overrideSorting = true;
                canvas.sortingLayerID = owner.GetComponent<Canvas>().sortingLayerID;
            }
            else
            {
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                obj.AddComponent<GraphicRaycaster>();
                var scaler = obj.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1280, 720);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            }
            canvas.sortingOrder = 9999;
            regular = Font("Kazesawa-Regular");
            light = Font("NotoSansCJKsc-Light");

            finish = Rect("Last judgement", root);
            var bottom = new Vector2(.5f, 0);
            glow = Picture("Ramp", finish);
            sparkle = Picture("Sparkle", finish);
            wideSparkle = Picture("Sparkle 2", finish);
            Place(glow.rectTransform, bottom, bottom, 0, 0, Vector2.zero);
            Place(sparkle.rectTransform, bottom, bottom, 0, 0, Vector2.zero);
            Place(wideSparkle.rectTransform, bottom, bottom, 0, 0, Vector2.zero);
            result = Rect("Result", root);
            dim = Picture("Dim", result);
            Stretch(dim.rectTransform);
            band = Picture("Band", result);
            upper = Picture("Upper", result);
            lower = Picture("Lower", result);
            emblem = Picture("Emblem", result);
            status = Picture("Status", result);
            pure = ResultSprites(true);
            fail = ResultSprites(false);

            curtain = Picture("Backdrop", root);
            Stretch(curtain.rectTransform);
            // The backdrop also intercepts clicks while the editor and chart are transitioning.
            curtain.raycastTarget = true;
            // Draw the left shutter over the right where their artwork overlaps.
            right = Picture("Right", root).rectTransform;
            left = Picture("Left", root).rectTransform;
            info = Rect("Song information", root);
            loadShadow = Art("songload_shadow", info, Vector2.up, Vector2.up, 0, -78);
            shadowFade = loadShadow.gameObject.AddComponent<CanvasGroup>();
            jacket = Art("song_jacket_back_light", info, Top, Middle, 0, -350);
            coverFade = jacket.gameObject.AddComponent<CanvasGroup>();
            Opacity(jacket.GetComponent<Image>(), .784f);
            cover = Picture("Jacket", jacket);
            Place(cover.rectTransform, Middle, Middle, -4, 4, Vector2.one * JacketWidth);
            titleBand = Art("title_back", info, Top, Middle, 0, -630);
            titleFade = titleBand.gameObject.AddComponent<CanvasGroup>();
            Opacity(titleBand.GetComponent<Image>(), .235f);
            title = new ShutterLine("Title", titleBand, regular, 70, TextAlignmentOptions.Center, 140);
            Place(title.RectTransform, Middle, Middle, 0, 0, new Vector2(1200, 100));
            credits = Rect("Credits", info);
            creditsFade = credits.gameObject.AddComponent<CanvasGroup>();
            string[] captions = { "音乐", "插画", "谱面设计" };
            float[] rows = { -225, -298, -470 };
            for (int i = 0; i < captions.Length; i++)
            {
                labels[i] = new ShutterLine(captions[i], credits, light, i == 2 ? 15 : 20, TextAlignmentOptions.TopRight, 80);
                labels[i].SetText(captions[i]);
                names[i] = new ShutterLine(captions[i] + "署名", credits, regular, i == 2 ? 21 : 28,
                    TextAlignmentOptions.TopRight, (byte)(i == 2 ? 65 : 80));
                Place(labels[i].RectTransform, Top, Vector2.one, -290, rows[i], new Vector2(360, 30));
                Place(names[i].RectTransform, Top, Vector2.one, -290, rows[i] - (i == 2 ? 17 : 20), new Vector2(360, 105));
            }
            if (capture)
                foreach (var child in root.GetComponentsInChildren<Transform>(true))
                    child.gameObject.layer = owner.gameObject.layer;
            Hide();
        }

        private static RectTransform Rect(string name, Transform parent)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            Stretch(rect);
            return rect;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, float x, float y, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = size;
        }

        private static Sprite SpriteFor(string name) => Resources.Load<Sprite>("AffdataEdit/FullPlayback/" + name);

        private static Image Picture(string name, Transform parent)
        {
            var image = Rect(name, parent).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            return image;
        }

        private static RectTransform Art(string name, Transform parent, Vector2 anchor, Vector2 pivot, float x, float y)
        {
            var image = Picture(name, parent);
            image.sprite = SpriteFor(name);
            Place(image.rectTransform, anchor, pivot, x, y, image.sprite.rect.size);
            return image.rectTransform;
        }

        private static TMP_FontAsset Font(string name)
        {
            var source = Resources.Load<Font>("AffdataEdit/Fonts/" + name);
            var font = TMP_FontAsset.CreateFontAsset(source);
            font.fallbackFontAssetTable = new List<TMP_FontAsset> { AdeEditorText.Font };
            return font;
        }

        // A second glyph layer gives every font (including fallbacks) the same design-space
        // offset. Both layers inherit fitting, shutter motion and fading from their parent.
        private sealed class ShutterLine
        {
            internal readonly RectTransform RectTransform;
            private readonly TMP_Text shadow, face;

            internal ShutterLine(string name, Transform parent, TMP_FontAsset font, float size,
                TextAlignmentOptions alignment, byte shadowAlpha)
            {
                RectTransform = Rect(name, parent);
                shadow = Layer("Shadow", new Color32(0, 0, 0, shadowAlpha));
                shadow.rectTransform.anchoredPosition = new Vector2(2, -2);
                face = Layer("Face", Color.white);

                TMP_Text Layer(string layerName, Color color)
                {
                    var text = Rect(layerName, RectTransform).gameObject.AddComponent<TextMeshProUGUI>();
                    AdeEditorText.Configure(text, size, font);
                    text.alignment = alignment;
                    text.color = color;
                    return text;
                }
            }

            internal void SetText(string value) => shadow.text = face.text = value;
            internal float Width => face.GetPreferredValues(face.text).x;
        }

        private static void Opacity(Image image, float alpha)
        {
            var color = image.color;
            color.a = alpha;
            image.color = color;
        }

        internal void Begin(AdeProjectManager project)
        {
            root.gameObject.SetActive(true);
            finish.gameObject.SetActive(false);
            curtain.gameObject.SetActive(true);
            result.gameObject.SetActive(false);
            info.gameObject.SetActive(true);
            var shutter = AdeShutterManager.Instance;
            left.GetComponent<Image>().sprite = shutter.Left.GetComponent<Image>().sprite;
            right.GetComponent<Image>().sprite = shutter.Right.GetComponent<Image>().sprite;
            CoverLayout.SetSprite(cover, project.CoverImage.sprite);
            // The backing artwork includes an offset shadow around its 450-unit face.
            float coverRatio = cover.rectTransform.rect.height / JacketWidth;
            var backing = jacket.GetComponent<Image>().sprite.rect.size;
            jacket.sizeDelta = new Vector2(backing.x, backing.y * coverRatio);
            cover.rectTransform.anchoredPosition = new Vector2(-4, 4 * coverRatio);
            title.SetText(project.CurrentProjectMetadata.Title ?? "");
            titleWidth = title.Width;
            var difficulties = project.CurrentProjectMetadata.Difficulties;
            var difficulty = difficulties != null && (uint)project.CurrentDifficulty < (uint)difficulties.Length
                ? difficulties[project.CurrentDifficulty] : null;
            string[] values = { project.CurrentProjectMetadata.Artist, difficulty?.JacketDesigner, difficulty?.ChartDesigner };
            for (int i = 0; i < names.Length; i++)
            {
                string value = (values[i] ?? "").Replace("\\n", "\n");
                bool visible = !string.IsNullOrWhiteSpace(value);
                names[i].RectTransform.gameObject.SetActive(visible);
                labels[i].RectTransform.gameObject.SetActive(visible);
                if (!visible) continue;
                names[i].SetText(value);
                float ratio = Mathf.Min(1, 360 / Mathf.Max(1, names[i].Width));
                names[i].RectTransform.localScale = new Vector3(ratio, .5f + .5f * ratio, 1);
            }
            Canvas.ForceUpdateCanvases();
            Intro(0, false);
        }

        private void Doors(float closed, float darkness)
        {
            curtain.color = new Color(0, 0, 0, darkness);
            Vector2 sizeL = left.GetComponent<Image>().sprite.rect.size;
            Vector2 sizeR = right.GetComponent<Image>().sprite.rect.size;
            float scale = Mathf.Max(1, root.rect.width / 1280, root.rect.height / Mathf.Min(sizeL.y, sizeR.y));
            Place(left, Vector2.up, Vector2.up, -(1 - closed) * sizeL.x * scale, 0, sizeL * scale);
            Place(right, Vector2.one, Vector2.one, (1 - closed) * sizeR.x * scale, 0, sizeR * scale);
        }

        private static float Ramp(float t, float duration) => Mathf.Clamp01(t / duration);
        private static float OutSine(float t) => Mathf.Sin(t * Mathf.PI / 2);

        internal void Intro(float time, bool prepared)
        {
            float opening = Ramp(time - AdeFullPlayback.OpenAt, AdeShutterManager.OpenDuration);
            float close = 1 - Mathf.Pow(1 - Ramp(time, AdeShutterManager.CloseDuration), 3);
            float backdropAlpha = prepared ? 0f : capture ? 1f : (128f / 255f) * Ramp(time, .3f);
            Doors(close * (1 - Mathf.Pow(opening, 1.5f)), backdropAlpha);
            float reveal = Ramp(time, .4f);
            coverFade.alpha = Ramp(time, .28f) * (1 - opening);
            float scale = Mathf.Lerp(1.4f, 1, OutSine(Ramp(time, .36f))) * .95f;
            jacket.localScale = Vector3.one * Mathf.Lerp(scale, 1.425f, opening * opening * opening);
            shadowFade.alpha = reveal * (1 - Ramp(time - AdeFullPlayback.OpenAt, .15f));
            loadShadow.anchoredPosition = new Vector2(Mathf.Lerp(-12, 0, OutSine(Ramp(time, .2f)))
                - left.rect.width * Mathf.Pow(opening, 1.5f), -78);
            titleFade.alpha = creditsFade.alpha = reveal * (1 - opening);
            credits.anchoredPosition = new Vector2(50 * OutSine(reveal), 0);
            float width = Mathf.Min(root.rect.width * .95f, titleWidth);
            titleBand.sizeDelta = new Vector2(width, 58);
            title.RectTransform.localScale = Vector3.one * (width / Mathf.Max(1, titleWidth));
            title.RectTransform.anchoredPosition = new Vector2(-50 * (1 - OutSine(reveal)), 0);
        }

        private static Sprite[] ResultSprites(bool success)
        {
            string suffix = success ? "_p" : "";
            return new[] { SpriteFor("end_back" + suffix), SpriteFor("end_stripe_top" + suffix),
                SpriteFor("end_stripe_bottom" + suffix), SpriteFor(success ? "end_mid_p" : "end_mid_ff"),
                SpriteFor(success ? "clear_pure" : "clear_fail") };
        }

        internal void ShowResult(bool success)
        {
            root.gameObject.SetActive(true);
            finish.gameObject.SetActive(false);
            curtain.gameObject.SetActive(true);
            info.gameObject.SetActive(false);
            result.gameObject.SetActive(true);
            var sprites = success ? pure : fail;
            Image[] pieces = { band, upper, lower, emblem, status };
            for (int i = 0; i < pieces.Length; i++)
            {
                pieces[i].sprite = sprites[i];
                Place(pieces[i].rectTransform, Middle, Middle, 0, 0, sprites[i].rect.size);
            }
            Ending(0);
        }

        internal void Ending(float time)
        {
            float f = Mathf.Max(0, time) * 60;
            float exit = f - 170; // 50 frames to enter, then a two-second hold.
            float topIn = 1 - Mathf.Pow(1 - Ramp(f, 40), 2);
            float bottomIn = 1 - Mathf.Pow(1 - Ramp(f, 40), 3);
            float outSlide = OutSine(Ramp(exit - 10, 20));
            dim.color = new Color(0, 0, 0, .2f * OutSine(Ramp(f, 50)));
            band.rectTransform.sizeDelta = new Vector2(root.rect.width, 173 / 1.5f);
            band.rectTransform.localScale = Vector3.one * Mathf.Lerp(Mathf.Lerp(2.5f, 1.3f, bottomIn), 2.5f, outSlide);
            Opacity(band, .6f * bottomIn * (1 - OutSine(Ramp(exit, 30))));
            upper.rectTransform.anchoredPosition = new Vector2(Mathf.Lerp(-510, 0, topIn) + 210 * outSlide, Mathf.Lerp(210, 135, topIn) + 75 * outSlide) / 1.5f;
            lower.rectTransform.anchoredPosition = new Vector2(Mathf.Lerp(510, 0, bottomIn) - 210 * outSlide, Mathf.Lerp(-255, -135, bottomIn) - 75 * outSlide) / 1.5f;
            Opacity(upper, topIn * (1 - outSlide));
            Opacity(lower, bottomIn * (1 - outSlide));
            float midIn = OutSine(Ramp(f, 40));
            float midOut = Mathf.Pow(Ramp(exit - 5, 20), 3);
            emblem.rectTransform.localScale = Vector3.one * Mathf.Lerp(Mathf.Lerp(1.5f, .67f, midIn), 1, midOut);
            Opacity(emblem, midIn * (1 - midOut));
            float statusIn = OutSine(Ramp(f - 10, 30));
            float statusOut = Mathf.Pow(Ramp(exit, 25), 2);
            status.rectTransform.localScale = Vector3.one * Mathf.Lerp(Mathf.Lerp(2, 1, statusIn), 2, statusOut);
            Opacity(status, statusIn * (1 - statusOut));
            float close = 1 - Mathf.Pow(1 - Ramp(time - AdeFullPlayback.CloseAtEnd, AdeShutterManager.CloseDuration), 3);
            float open = Mathf.Pow(Ramp(time - AdeFullPlayback.ReopenAtEnd, AdeShutterManager.OpenDuration), 1.5f);
            Doors(close * (1 - open), 0);
            result.gameObject.SetActive(time < AdeFullPlayback.CloseAtEnd + AdeShutterManager.CloseDuration);
        }

        internal void ShowLastJudgement(bool fullRecall)
        {
            string style = fullRecall ? "fr-" : "pm-";
            glow.sprite = SpriteFor(style + "ramp");
            sparkle.sprite = wideSparkle.sprite = SpriteFor(style + "solo-sparkle");
            sparkle.rectTransform.sizeDelta = wideSparkle.rectTransform.sizeDelta = sparkle.sprite.rect.size;
            root.gameObject.SetActive(true);
            info.gameObject.SetActive(false);
            finish.gameObject.SetActive(true);
            curtain.gameObject.SetActive(false);
            Doors(0, 0);
        }

        internal void LastJudgement(float time)
        {
            glow.rectTransform.sizeDelta = root.rect.size;
            float fade = Ramp(time, .8f);
            Opacity(glow, (127f / 255) * (1 - fade) * (1 - fade));
            Opacity(sparkle, 1 - fade);
            Opacity(wideSparkle, 1 - OutSine(fade));
            float travel = Mathf.Pow(1 - Ramp(time, 1), 2);
            sparkle.rectTransform.anchoredPosition = new Vector2(0, -100 * travel / 1.5f);
            wideSparkle.rectTransform.anchoredPosition = new Vector2(0, -200 * travel / 1.5f);
            float scale = root.rect.width / sparkle.sprite.rect.width;
            sparkle.rectTransform.localScale = new Vector3(-1.2f * scale, 1.2f * scale, 1);
            wideSparkle.rectTransform.localScale = Vector3.one * scale;
        }

        internal void Hide() { if (root) root.gameObject.SetActive(false); }

        public void Dispose()
        {
            if (root) { Hide(); Object.Destroy(root.gameObject); }
            foreach (var font in new[] { regular, light })
            {
                foreach (var texture in font.atlasTextures) if (texture) Object.Destroy(texture);
                Object.Destroy(font.material);
                Object.Destroy(font);
            }
        }
    }
}
