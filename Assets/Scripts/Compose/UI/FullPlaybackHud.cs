using System.Globalization;
using Arcade.Gameplay;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Arcade.Compose
{
    // IngameUILeft/Right use an expanding 1280 x 720 canvas and per-sprite scales.
    // Both corners live on InGame's camera canvas, including when it renders to a movie.
    internal sealed class FullPlaybackHud : MonoBehaviour
    {
        private const float ProgressWidth = 380;
        private static readonly Vector2 TopRight = Vector2.one, TopLeft = new Vector2(0, 1);
        private static readonly Vector2 Middle = new Vector2(.5f, .5f), LeftMiddle = new Vector2(0, .5f);
        private ArcadeComposeManager compose;
        private RectTransform right, left, progress, counts;
        private Image jacket, glow;
        private double pulseStart;
        private TMP_Text title, artist, difficulty, score, pure;
        private Material counterMaterial;
        private int previousCount;

        internal static FullPlaybackHud Create(ArcadeComposeManager compose, Transform parent)
        {
            var root = Rect("Full playback HUD", parent);
            root.gameObject.SetActive(false);
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.offsetMin = root.offsetMax = Vector2.zero;
            var hud = root.gameObject.AddComponent<FullPlaybackHud>();
            hud.compose = compose;
            hud.Build(root);
            return hud;
        }

        private void Build(RectTransform root)
        {
            var pause = Art("uileft", root, TopLeft, TopRight, 0, 0, .667f);
            left = pause.rectTransform;
            pause.raycastTarget = true;
            var button = left.gameObject.AddComponent<Button>();
            button.targetGraphic = pause;
            button.transition = Selectable.Transition.SpriteSwap;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.spriteState = new SpriteState { pressedSprite = SpriteFor("uileft_pressed") };
            button.onClick.AddListener(compose.OnPauseClicked);

            right = Art("uiright", root, TopRight, TopRight, 0, 0).rectTransform;
            jacket = Picture("Jacket", right, Middle, -302, -158, 90, 90);
            title = Label("Title", right, LeftMiddle, -245, -145, 205, 30, 20, AdeUiTheme.HudRegular);
            title.fontSharedMaterial = AdeUiTheme.TitleShadow;
            artist = Label("Artist", right, LeftMiddle, -245, -173, 205, 24, 16, AdeUiTheme.HudSemibold);
            artist.fontSharedMaterial = AdeUiTheme.ArtistShadow;
            Art("cutoff_dia_2", right, TopRight, TopRight, -25, -90, .67f);
            difficulty = Label("Difficulty", right, Middle, -84, -107, 112, 30, 18, AdeUiTheme.HudSemibold);

            score = Label("Score", right, TopLeft, -330, -20, 305, 70, 55, null);
            ArcBitmapText.Attach(score, true);
            score.enableAutoSizing = false;
            var fill = Picture("Progress", right, LeftMiddle, -405.0527f, -90.0805f, 0, 4);
            fill.color = new Color32(223, 219, 229, 255);
            progress = fill.rectTransform;
            glow = Art("progress_glow", right, TopRight, Middle, -405, -90, .7f);

            counts = Place(Rect("Auto judgements", right), TopRight, TopRight, -22, 0, 0, 0);
            Art("notecount-top", counts, TopRight, TopRight, 0, 0);
            Art("notecount-bottom", counts, TopRight, TopRight, 0, -60);
            counterMaterial = new Material(title.font.material);
            Color ink = new Color32(56, 57, 83, 255);
            counterMaterial.EnableKeyword("OUTLINE_ON");
            counterMaterial.SetColor(ShaderUtilities.ID_OutlineColor, ink);
            // Expand the face by the inner half of the stroke to keep the digits white.
            counterMaterial.SetFloat(ShaderUtilities.ID_FaceDilate, .5f);
            counterMaterial.SetFloat(ShaderUtilities.ID_OutlineWidth, .5f);
            counterMaterial.EnableKeyword("UNDERLAY_ON");
            counterMaterial.SetColor(ShaderUtilities.ID_UnderlayColor, ink);
            counterMaterial.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, .5f);
            counterMaterial.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -.5f);
            pure = Counter("Pure", -126.6719f, -37);
            Counter("Far", -79.4064f, -37);
            Counter("Lost", -33.5129f, -37);
            Counter("Early", -82.0231f, -97);
            Counter("Late", -33.9295f, -97);
        }

        private TMP_Text Counter(string name, float x, float y)
        {
            var label = Label(name, counts, Middle, x, y, 44, 29, 18, title.font);
            label.fontSharedMaterial = counterMaterial;
            // The four zeros in the layout only size the field. Live counts are unpadded.
            label.text = "0";
            return label;
        }

        private void OnDestroy()
        {
            if (counterMaterial) Destroy(counterMaterial);
        }

        private static RectTransform Rect(string name, Transform parent)
        {
            var obj = new GameObject(name, typeof(RectTransform));
            obj.layer = parent.gameObject.layer;
            obj.transform.SetParent(parent, false);
            return (RectTransform)obj.transform;
        }

        private static RectTransform Place(RectTransform rect, Vector2 anchor, Vector2 pivot,
            float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, y);
            return rect;
        }

        private static Image Picture(string name, Transform parent, Vector2 pivot,
            float x, float y, float width, float height)
        {
            var image = Place(Rect(name, parent), TopRight, pivot, x, y, width, height).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            return image;
        }

        private static Sprite SpriteFor(string name) => Resources.Load<Sprite>("AffdataEdit/FullPlayback/Hud/" + name);

        private static Image Art(string name, Transform parent, Vector2 anchor, Vector2 pivot,
            float x, float y, float spriteScale = .6667f)
        {
            var sprite = SpriteFor(name);
            var size = sprite.rect.size * spriteScale;
            var image = Picture(name, parent, pivot, x, y, size.x, size.y);
            image.rectTransform.anchorMin = image.rectTransform.anchorMax = anchor;
            image.sprite = sprite;
            return image;
        }

        private static TMP_Text Label(string name, Transform parent, Vector2 pivot, float x, float y,
            float width, float height, float size, TMP_FontAsset font)
        {
            var rect = Place(Rect(name, parent), TopRight, pivot, x, y, width, height);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            AdeEditorText.Configure(label, size, font);
            label.color = Color.white;
            label.alignment = pivot == LeftMiddle ? TextAlignmentOptions.Left : TextAlignmentOptions.Center;
            label.enableAutoSizing = true;
            label.fontSizeMin = size * .72f;
            label.fontSizeMax = size;
            label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }

        internal void SetVisible(bool visible)
        {
            if (gameObject.activeSelf == visible) return;
            // TMP initializes its font metrics on first activation, before we fit the song lines.
            gameObject.SetActive(visible);
            if (visible)
            {
                pulseStart = Time.unscaledTimeAsDouble;
                var project = AdeProjectManager.Instance;
                CoverLayout.SetSprite(jacket, project.CoverImage.sprite);
                var metadata = project.CurrentProjectMetadata;
                SetSongLine(title, metadata.Title ?? "");
                SetSongLine(artist, metadata.Artist ?? "");
                int index = project.CurrentDifficulty;
                string rating = metadata.Difficulties[index]?.Rating;
                difficulty.text = string.IsNullOrWhiteSpace(rating) ? AdeProjectManager.DefaultRating(index) : rating;
                previousCount = -1;
            }
            if (visible) LateUpdate();
        }

        private static void SetSongLine(TMP_Text label, string value)
        {
            label.enableAutoSizing = false;
            label.overflowMode = TextOverflowModes.Overflow;
            label.text = value;
            float limit = label.rectTransform.rect.width;
            float width = label.GetPreferredValues(value).x;
            float fit = width > limit ? limit / width : 1;
            label.rectTransform.localScale = new Vector3(fit, (1 + fit) * .5f, 1);
        }

        private void LayoutCorners()
        {
            var bounds = compose.EditorCanvas.rect.size;
            float scale = PlaybackHudLayout.Scale(bounds);
            if (scale <= 0) return;
            Vector2 design = bounds / scale;
            left.localScale = right.localScale = new Vector3(scale, scale, 1);
            left.anchoredPosition = new Vector2(PlaybackHudLayout.PauseRight(design), -PlaybackHudLayout.Top) * scale;
            right.anchoredPosition = new Vector2(PlaybackHudLayout.Overhang, -PlaybackHudLayout.Top) * scale;

            // The runtime overrides noteInfo's authored Y. On tall screens it sits
            // below the panel, otherwise it tracks the height of the playfield.
            float countTop = design.y >= 890
                ? PlaybackHudLayout.Top + 16 + (314 - 8) * .6667f
                : 344 + Mathf.InverseLerp(720, 960, design.y) * 130;
            counts.anchoredPosition = new Vector2(-22, PlaybackHudLayout.Top - countTop);
        }

        private void LateUpdate()
        {
            LayoutCorners();
            var game = compose.GameplayManager;
            var scoring = ArcScoreManager.Instance;
            score.text = scoring.DisplayedScoreText;
            counts.gameObject.SetActive(game.Auto);
            if (game.Auto && previousCount != scoring.JudgementsReached)
            {
                previousCount = scoring.JudgementsReached;
                pure.text = previousCount.ToString(CultureInfo.InvariantCulture);
            }
            float fraction = game.ProgressLength > 0 ? Mathf.Clamp01((float)game.AudioTiming / game.ProgressLength) : 0;
            float width = ProgressWidth * fraction;
            progress.sizeDelta = new Vector2(width, 4);
            glow.rectTransform.anchoredPosition = new Vector2(-405 + width, -90);
            glow.color = new Color(1, 1, 1, PlaybackHudLayout.GlowAlpha(game, pulseStart));
        }
    }
}
