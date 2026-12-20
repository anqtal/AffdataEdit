using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using Arcade.Gameplay;

namespace Arcade.Compose.UI
{
	[RequireComponent(typeof(Slider))]
	public class AdeTimingSlider : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler
	{
		public static AdeTimingSlider Instance { get; private set; }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetStaticState() => Instance = null;
		private Slider timingSlider;
        private RectTransform bar;
        private Image handle;
        private Vector2 editorHandleSize, editorHandlePosition;
        private bool playerMode;
        private Sprite playbackGlow;
        private Color editorTint;
        private double pulseStart;
		private bool pointerDown;
		private bool enable;
		public bool Enable
		{
			get
			{
				return enable;
			}
			set
			{
				if (!value) timingSlider.value = 0;
				timingSlider.interactable = value;
				enable = value;
			}
		}
        internal void AlignEdges(float rightEdge, float blend)
        {
            // Match the playback progress origin while retaining the editor inset.
            float left = Mathf.Lerp(3, PlaybackHudLayout.PanelSize.x - 405.0527f, blend);
            var start = bar.offsetMin;
            if (!Mathf.Approximately(start.x, left)) bar.offsetMin = new Vector2(left, start.y);
            // The panel tip stays visible while its right edge moves beyond the viewport.
            var inset = bar.offsetMax;
            if (Mathf.Approximately(inset.x, rightEdge)) return;
            inset.x = rightEdge;
            bar.offsetMax = inset;
        }

        internal void SetPlayerMode(bool player)
        {
            if (player && !playerMode) editorTint = handle.color;
            if (!player && playerMode)
            {
                if (playbackGlow && handle.overrideSprite == playbackGlow) handle.overrideSprite = null;
                handle.color = editorTint;
            }
            playerMode = player;
            var knob = handle.rectTransform;
            if (player)
            {
                // The Slider stretches its handle vertically. Match the rendered
                // 33 x 33 glow at 70%, independent of the track height.
                const float glowSize = 33 * .7f;
                knob.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, glowSize);
                knob.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, glowSize);
                knob.anchoredPosition = new Vector2(.0527f, .0805f);
            }
            else
            {
                knob.sizeDelta = editorHandleSize;
                knob.anchoredPosition = editorHandlePosition;
            }
            pointerDown = false;
            pulseStart = Time.unscaledTimeAsDouble;
            Refresh();
        }

        private void Awake()
        {
            Instance = this;
            timingSlider = GetComponent<Slider>();
            bar = (RectTransform)transform;
            handle = timingSlider.handleRect.GetComponent<Image>();
            editorHandleSize = handle.rectTransform.sizeDelta;
            editorHandlePosition = handle.rectTransform.anchoredPosition;
        }

        // The playback light falls off along a diamond, not a circle. Keep the
        // original sprite assigned so a custom skin can still replace it.
        private static Sprite MakePlaybackGlow()
        {
            const int size = 33;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float distance = Mathf.Abs(x - size / 2) + Mathf.Abs(y - size / 2);
                float t = Mathf.Clamp01(1 - distance / (size * .5f));
                float opacity = .875f * t - .035f * Mathf.Sin(2 * Mathf.PI * t);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255 * opacity));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
        }

        private void OnDestroy()
        {
            if (!playbackGlow) return;
            Destroy(playbackGlow.texture);
            Destroy(playbackGlow);
        }

        private void LateUpdate() => Refresh();

        private void Refresh()
        {
            if (!Enable) return;
            var game = ArcGameplayManager.Instance;
            timingSlider.maxValue = game.ProgressLength;
            // Both modes use the display-compensated audio clock, as does the reference slider.
            if (!pointerDown) timingSlider.SetValueWithoutNotify(game.AudioTiming);
            if (!playerMode) return;
            bool useDefault = handle.sprite == AdeSkinHost.Instance.rawDefaultData.ProgressGlow;
            if (useDefault && !playbackGlow) playbackGlow = MakePlaybackGlow();
            var target = useDefault ? playbackGlow : handle.sprite;
            if (handle.overrideSprite != target) handle.overrideSprite = useDefault ? playbackGlow : null;
            var color = useDefault ? Color.white : editorTint;
            color.a = PlaybackHudLayout.GlowAlpha(game, pulseStart);
            handle.color = color;
        }

		public void OnPointerDown(PointerEventData eventData)
		{
			pointerDown = true;
		}
		public void OnPointerUp(PointerEventData eventData)
		{
			pointerDown = false;
		}
		public void OnDrag(PointerEventData eventData)
		{
			ArcGameplayManager.Instance.AudioTiming = (int)timingSlider.value;
			ArcGameplayManager.Instance.ResetJudge();
		}
	}
}
