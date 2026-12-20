using System.Collections.Generic;
using Arcade.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose
{
    public sealed partial class AdeUiTheme
    {
        private Material hudMaterial, transportMaterial;

        internal static void SetTransportArtwork(bool playing)
        {
            if (Instance && Instance.transportMaterial)
                Instance.transportMaterial.SetFloat("_Transport", playing ? 2 : 1);
        }
        private static TMP_FontAsset hudRegular, hudSemibold;
        private static Material titleShadow, artistShadow;

        // Full playback shares the typefaces and materials, never the editable text fields.
        internal static TMP_FontAsset HudRegular => HudFont(ref hudRegular, "Regular");
        internal static TMP_FontAsset HudSemibold => HudFont(ref hudSemibold, "Semibold");
        internal static Material TitleShadow => titleShadow;
        internal static Material ArtistShadow => artistShadow;

        private static TMP_FontAsset HudFont(ref TMP_FontAsset cached, string weight)
        {
            if (cached) return cached;
            var source = Resources.Load<Font>("AffdataEdit/Fonts/Kazesawa-" + weight);
            if (!source) return null;
            cached = TMP_FontAsset.CreateFontAsset(source);
            if (!cached) return null;
            cached.name = "Kazesawa-" + weight + " SDF";
            if (AdeEditorText.Font) cached.fallbackFontAssetTable = new List<TMP_FontAsset> { AdeEditorText.Font };
            return cached;
        }

        private static void StyleSongField(RectTransform field, TMP_FontAsset font, float size, ref Material shadow)
        {
            var input = field.GetComponent<TMP_InputField>();
            input.textComponent.fontSize = size;
            if (input.placeholder is TMP_Text placeholder) placeholder.fontSize = size;
            if (!font) return;
            if (input.fontAsset != font) input.fontAsset = font;
            // Share the atlas with the rating, but keep the song text's shadow on its own material.
            if (!shadow)
            {
                shadow = new Material(font.material);
                shadow.EnableKeyword("UNDERLAY_ON");
                shadow.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(0, 0, 0, 100f / 255));
                shadow.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, .5f);
                shadow.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -.5f);
            }
            if (input.textComponent.fontSharedMaterial != shadow) input.textComponent.fontSharedMaterial = shadow;
            UseCjkPlaceholder(input);
        }

        // Kazesawa lacks simplified forms such as 师 and 难, so "曲师" mixed it with the Noto
        // fallback. Like AA (Noto Sans CJK SC placeholders), draw the Chinese labels in one font.
        private static void UseCjkPlaceholder(TMP_InputField input)
        {
            var cjk = AdeEditorText.Font;
            if (cjk && input.placeholder is TMP_Text placeholder && placeholder.font != cjk) placeholder.font = cjk;
        }

        private void StylePlaybackHud()
        {
            var compose = ArcadeComposeManager.Instance;
            if (!compose) return;
            var hud = darkPreset;
            Color surface = hud.Chrome, raised = hud.Panel;
            Color border = Color.Lerp(hud.Border, hud.Text, .18f);
            Color foreground = hud.Text, muted = hud.Muted;
            if (!Dark)
            {
                // A charcoal surface with the light theme's warm/cool undertone.
                // Keep luminance independent of its accent so white HUD text stays readable.
                Color chrome = Current.Chrome, text = Current.Text;
                float chromeMean = (chrome.r + chrome.g + chrome.b) / 3f;
                float textMean = (text.r + text.g + text.b) / 3f;
                surface = new Color(
                    .27f + (chrome.r - chromeMean) * .55f + (text.r - textMean) * .25f,
                    .28f + (chrome.g - chromeMean) * .55f + (text.g - textMean) * .25f,
                    .29f + (chrome.b - chromeMean) * .55f + (text.b - textMean) * .25f);
                raised = Color.Lerp(surface, chrome, .10f);
                border = Color.Lerp(surface, chrome, .28f);
                foreground = Color.white;
                muted = Color.Lerp(surface, Color.white, .78f);
            }
            if (!hudMaterial) hudMaterial = new Material(Resources.Load<Shader>("AffdataEdit/Theme/HudPalette"));
            hudMaterial.SetTexture("_LabelMasks", Resources.Load<Texture2D>("AffdataEdit/Theme/HudLabelMasks"));
            hudMaterial.SetColor("_SurfaceColor", surface);
            hudMaterial.SetColor("_RaisedColor", raised);
            hudMaterial.SetColor("_BorderColor", border);
            hudMaterial.SetColor("_TextColor", foreground);
            var panel = ArcSkinManager.Instance.SongInfo;
            LayoutHudFields(panel.rectTransform);
            panel.sprite = darkSprites[11];
            panel.material = hudMaterial;
            panel.color = Color.white;
            if (!transportMaterial) transportMaterial = new Material(hudMaterial);
            else transportMaterial.CopyPropertiesFromMaterial(hudMaterial);
            compose.PauseButtonImage.material = transportMaterial;
            compose.PauseButtonImage.color = Color.white;
            compose.TimingSliderHandle.color = foreground;
            var timingSlider = compose.TimingSliderHandle.GetComponentInParent<Slider>();
            if (timingSlider && timingSlider.fillRect && timingSlider.fillRect.TryGetComponent<Image>(out var timingFill))
                timingFill.color = foreground;
            compose.SetPlaySprite(darkSprites[12]);
            compose.SetPlayPressedSprite(darkSprites[13]);
            compose.SetPauseSprite(darkSprites[14]);
            compose.SetPausePressedSprite(darkSprites[15]);
            SetTransportArtwork(compose.PauseButtonImage.sprite == darkSprites[14]);
            AlignToolbarEdges(compose.LeftBarView, compose.PauseButtonImage.rectTransform, compose.BottomBarView);
            AlignToolbarEdges(compose.RightBarView, panel.rectTransform, compose.BottomBarView);
            var score = ArcScoreManager.Instance.ScoreText;
            score.color = foreground;
            score.fontSharedMaterial.SetColor("_OutlineColor", surface);
            foreach (var label in panel.GetComponentsInChildren<TMP_Text>(true))
            {
                if (label == score) continue;
                Color color = label.transform.IsChildOf(panel.transform.Find("Cover")) ? Color.white
                    : label.name == "Placeholder" ? muted : foreground;
                color.a = label.color.a;
                label.color = color;
            }
        }

        private static void LayoutHudFields(RectTransform panel)
        {
            // The free-text rating ("Future 10+") sits on AA's difficulty cut in the
            // strip. ArcadeComposeManager places the difficulty buttons, cut and the
            // shared text right edge for editor and player positions.
            var rating = (RectTransform)panel.Find("Difficult");
            // Match the 112-unit playback label inside two 10-unit text insets.
            rating.anchoredPosition = new Vector2(rating.anchoredPosition.x, -87);
            rating.sizeDelta = new Vector2(112 + 2 * 10, 40);
            var ratingInput = rating.GetComponent<TMP_InputField>();
            ratingInput.characterLimit = 0;
            var ratingText = ratingInput.textComponent;
            var font = HudFont(ref hudSemibold, "Semibold");
            if (font) ratingText.font = font;
            ratingText.alignment = TextAlignmentOptions.Center;
            // Capitals take about 0.42 of the strip height (AA's 3/8 read too small in
            // Kazesawa). Longer ratings shrink a little instead of running into the buttons.
            ratingText.enableAutoSizing = true;
            ratingText.fontSizeMin = 14;
            ratingText.fontSizeMax = 18;
            if (ratingInput.placeholder is TMP_Text placeholder)
                placeholder.alignment = TextAlignmentOptions.Center;
            UseCjkPlaceholder(ratingInput);
            // AA's title/artist lines (-145/-173) are centred on the cover (-113 to -203).
            var fields = panel.Find("SongFields");
            var name = (RectTransform)fields.Find("Name");
            name.anchoredPosition = new Vector2(-255, -125);
            name.sizeDelta = new Vector2(name.sizeDelta.x, 40);
            var composer = (RectTransform)fields.Find("Composer");
            composer.anchoredPosition = new Vector2(-255, -153);
            composer.sizeDelta = new Vector2(composer.sizeDelta.x, 40);
            // AA's title/artist are 40/32 pt at 0.5 x 1.02 scale.
            StyleSongField(name, HudFont(ref hudRegular, "Regular"), 20.4f, ref titleShadow);
            StyleSongField(composer, font, 16.32f, ref artistShadow);
        }

        private static bool IsPlaybackHud(Graphic graphic)
        {
            var compose = ArcadeComposeManager.Instance;
            var skin = ArcSkinManager.Instance;
            var score = ArcScoreManager.Instance;
            return (compose && graphic == compose.PauseButtonImage)
                || (score && graphic == score.ScoreText)
                || (skin && skin.SongInfo && graphic.transform.IsChildOf(skin.SongInfo.transform));
        }

        private static void AlignToolbarEdges(RectTransform bar, RectTransform header, RectTransform footer)
        {
            var layout = bar.GetComponent<VerticalLayoutGroup>();
            var corners = new Vector3[4];
            header.GetWorldCorners(corners);
            float topEdge = bar.rect.yMax - bar.InverseTransformPoint(corners[0]).y;
            footer.GetWorldCorners(corners);
            float bottomEdge = bar.InverseTransformPoint(corners[1]).y - bar.rect.yMin;
            var buttons = bar.GetComponentsInChildren<Button>();
            // Tool backgrounds extend beyond their 60px hit rects. Align the full square.
            float topOutset = buttons.Length == 0 ? 0 : BackgroundOutset(buttons[0], true);
            float bottomOutset = buttons.Length == 0 ? 0 : BackgroundOutset(buttons[buttons.Length - 1], false);
            int top = Mathf.CeilToInt(topEdge + topOutset - .001f);
            int bottom = Mathf.CeilToInt(bottomEdge + bottomOutset - .001f);
            layout.padding = new RectOffset(layout.padding.left, layout.padding.right, top, bottom);
        }

        private static float BackgroundOutset(Button button, bool top)
        {
            var rect = (RectTransform)button.transform;
            var corners = new Vector3[4];
            button.targetGraphic.rectTransform.GetWorldCorners(corners);
            return Mathf.Max(0, top ? rect.InverseTransformPoint(corners[1]).y - rect.rect.yMax
                : rect.rect.yMin - rect.InverseTransformPoint(corners[0]).y);
        }
    }
}
