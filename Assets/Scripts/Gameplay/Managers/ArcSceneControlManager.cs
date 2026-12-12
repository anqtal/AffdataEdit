using System.Collections.Generic;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using UnityEngine;
using UnityEngine.UI;
using System.Linq;
using Arcade.Aff;
using System;

public class ArcSceneControlManager : MonoBehaviour
{
	public static ArcSceneControlManager Instance { get; private set; }
    internal static bool DefaultGroupHidden { get; private set; }

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        Instance = null;
        DefaultGroupHidden = false;
    }
	private void Awake()
	{
		Instance = this;
	}
	[SerializeField] private Affdata.Gameplay.Visuals.HudDissolve hudDissolve;
	public Image BackgroundDarkenLayer;
	public SpriteRenderer[] TrackMainRenderers;
	public SpriteRenderer[] TrackBorderRenderers;
	public SpriteRenderer[] ExtraLaneRenderers;
	public SpriteRenderer[] ExtraTrackBorderRenderers;
	public SpriteRenderer[] MainLaneDividerRenderers;
	public SpriteRenderer[] ExtraLaneDividerRenderers;
	public SpriteRenderer[] ExtraLaneCriticalLineRenderers;
	public Transform SkyInput;
	[HideInInspector]
	[System.NonSerialized]
	public List<ArcSceneControl> SceneControls = new List<ArcSceneControl>();
    private readonly List<ArcSceneControl> orderedSceneControls = new List<ArcSceneControl>();
    public IReadOnlyList<ArcSceneControl> OrderedSceneControls => orderedSceneControls;
    public int Revision { get; private set; }
	private const float trackAnimationDefaultDuration = 1f;
	// Background darken mirrors AffdataPlay's TrackDisplay darken: alpha, timings and the
	// scale animation of the 1024px radial sprite (shown width = 96% of the background).
	private const float darkenAlpha = 0.9411765f;
	private const int darkenInDuration = 200, darkenOutDuration = 200, darkenInScaleDuration = 250;
	private const float darkenShownScale = 1.2f, darkenTallScreenShownScaleY = 1.5f;
	private const float darkenHiddenScaleY = 0.2f, darkenInitialScale = 0.5f;
	private const float darkenShownWidthOfBackground = 1228.8f / 1280f;

	public void Load(List<ArcSceneControl> sceneControls)
	{
		ClearArcahvEffects();
		SceneControls = sceneControls;
        // Stable ordering preserves precedence for events at the same timestamp.
        orderedSceneControls.Clear();
        orderedSceneControls.AddRange(sceneControls.OrderBy(sc => sc.Timing));
        if (hudDissolve)
        {
            hudDissolve.Clear();
            foreach (var sc in orderedSceneControls)
                if (sc.Type == SceneControlType.HudDissolve)
                    hudDissolve.Add(sc.Timing, sc.Duration, sc.Enable);
            hudDissolve.Apply(ArcGameplayManager.Instance.ChartTiming);
        }
        Revision++;
        LoadArcahvEffects();
		ResetScene();
	}
	public void Clean()
	{
        DefaultGroupHidden = false;
        if (hudDissolve) hudDissolve.Clear();
		ClearArcahvEffects();
		SceneControls.Clear();
        orderedSceneControls.Clear();
        Revision++;
	}
	public void ResetScene()
	{
        DefaultGroupHidden = false;
		UpdateEnwidenCameraRatio(0);
		UpdateLane(1, 0);
        UpdateArcahvEffects();
	}

	private void Update()
	{
        int timing = ArcGameplayManager.Instance.ChartTiming;
		if (hudDissolve && hudDissolve.HasEvents) hudDissolve.Apply(timing);
        var trackFade = new OpacityFade { Start = 255, Target = 255 };
		float darkenStart = 0, darkenTarget = 0;
		int darkenStartTiming = 0, darkenDuration = 0;
		bool darkenEaseOut = false;
		Vector2 darkenInitial = Vector2.one * (darkenInitialScale / darkenShownScale);
		Vector2 scaleStart = darkenInitial, scaleTarget = darkenInitial;
		int scaleStartTiming = 0, scaleDuration = 0;
		float enwidenCameraRatio = 0;
		float enwidenLaneRatio = 0;
        DefaultGroupHidden = false;
		foreach (ArcTimingGroup tg in ArcTimingManager.Instance.timingGroups)
		{
			tg.GroupHide = false;
			tg.GroupAlpha = 1;
		}
		groupAlphaFades.Clear();

		foreach (ArcSceneControl sc in orderedSceneControls)
		{
			if (sc.Timing > timing)
			{
				break;
			}
			switch (sc.Type)
			{
				case SceneControlType.TrackHide:
				case SceneControlType.TrackShow:
				case SceneControlType.TrackDisplay:
					{
                        float duration = sc.Type == SceneControlType.TrackDisplay ? sc.Duration : trackAnimationDefaultDuration;
                        int target = sc.Type == SceneControlType.TrackShow ? 255
                            : sc.Type == SceneControlType.TrackHide ? 0 : sc.TrackDisplayValue & 255;
                        // Every transition starts where its predecessor actually was at this event.
                        trackFade.Begin(sc.Timing, target, duration * 1000f, steppedQuadratic: true);

						float nextDarken = darkenAlpha;
						if (sc.Type == SceneControlType.TrackShow)
						{
							nextDarken = 0;
						}
						else if (sc.Type == SceneControlType.TrackDisplay)
						{
							nextDarken = sc.TrackDisplayValue < 255 ? darkenAlpha : 0;
						}
						darkenStart = EvaluateDarken(darkenStart, darkenTarget, darkenStartTiming, darkenDuration, sc.Timing, darkenEaseOut);
						darkenTarget = nextDarken;
						darkenStartTiming = sc.Timing;
						darkenDuration = nextDarken > 0.5f ? darkenInDuration : darkenOutDuration;
						darkenEaseOut = nextDarken > 0.5f;
						scaleStart = EvaluateDarkenScale(scaleStart, scaleTarget, scaleStartTiming, scaleDuration, sc.Timing);
						scaleTarget = new Vector2(1, (nextDarken > 0 ? DarkenShownScaleY() : darkenHiddenScaleY) / darkenShownScale);
						scaleStartTiming = sc.Timing;
						scaleDuration = nextDarken > 0 ? darkenInScaleDuration : darkenOutDuration;
					}
					break;
				case SceneControlType.HideGroup:
                    SetGroupHidden(sc.TimingGroup, sc.Enable);
					break;
				case SceneControlType.GroupAlpha:
					if (sc.TimingGroup != null)
					{
						// Fade linearly from the group's alpha at sc.Timing, like ArcCreate's key pair.
						bool hasPrevious = groupAlphaFades.TryGetValue(sc.TimingGroup, out GroupAlphaFade previous);
						var fade = new GroupAlphaFade
						{
							Start = hasPrevious ? previous.ValueAt(sc.Timing) : 1,
							Target = sc.EffectValue / 255f,
							Timing = sc.Timing,
							Duration = sc.Duration,
						};
						groupAlphaFades[sc.TimingGroup] = fade;
						sc.TimingGroup.GroupAlpha = fade.ValueAt(timing);
					}
					break;
				case SceneControlType.EnwidenCamera:
					{
						int offset = timing - sc.Timing;
						if (offset <= 0)
						{
							enwidenCameraRatio = sc.Enable ? 0 : 1;
						}
						else if (offset >= sc.Duration)
						{
							enwidenCameraRatio = sc.Enable ? 1 : 0;
						}
						else
						{
							float precent = (timing - sc.Timing) / sc.Duration;
							enwidenCameraRatio = sc.Enable ? precent : 1 - precent;
						}
					}
					break;
				case SceneControlType.EnwidenLanes:
					{
						int offset = timing - sc.Timing;
						if (offset <= 0)
						{
							enwidenLaneRatio = sc.Enable ? 0 : 1;
						}
						else if (offset >= sc.Duration)
						{
							enwidenLaneRatio = sc.Enable ? 1 : 0;
						}
						else
						{
							float precent = (timing - sc.Timing) / sc.Duration;
							enwidenLaneRatio = sc.Enable ? precent : 1 - precent;
						}
					}
					break;
			}
		}
		UpdateEnwidenCameraRatio(enwidenCameraRatio);
		UpdateLane(trackFade.ValueAt(timing, steppedQuadratic: true) / 255f, enwidenLaneRatio);
		UpdateBackgroundDarkenLayer(
			EvaluateDarken(darkenStart, darkenTarget, darkenStartTiming, darkenDuration, timing, darkenEaseOut),
			EvaluateDarkenScale(scaleStart, scaleTarget, scaleStartTiming, scaleDuration, timing));
        UpdateArcahvEffects();
	}

    private static void SetGroupHidden(ArcTimingGroup group, bool hidden)
    {
        if (group == null) DefaultGroupHidden = hidden;
        else group.GroupHide = hidden;
    }

    private struct OpacityFade
    {
        public int Start, Target, Timing;
        public float Duration;

        public void Begin(int timing, int target, float duration, bool steppedQuadratic = false)
        {
            Start = ValueAt(timing, steppedQuadratic);
            Target = target;
            Timing = timing;
            Duration = duration;
        }

        public int ValueAt(int timing, bool steppedQuadratic = false)
        {
            // Integer opacity mirrors the byte-valued fades. A zero-length transition is
            // applied immediately when evaluating chart time, even when seeking to its start.
            if (Duration <= 0) return Target;
            long elapsed = (long)timing - Timing;
            if (elapsed <= 0) return Start;
            if (elapsed >= Duration) return Target;
            float progress = steppedQuadratic
                ? (int)(elapsed * 100f / Duration) * .01f
                : elapsed / Duration;
            if (steppedQuadratic) progress *= progress;
            return (int)(Start + (Target - Start) * progress);
        }
    }

    private readonly Dictionary<ArcTimingGroup, GroupAlphaFade> groupAlphaFades = new Dictionary<ArcTimingGroup, GroupAlphaFade>();

    private struct GroupAlphaFade
    {
        public float Start, Target, Timing, Duration;
        public float ValueAt(float timing)
        {
            if (Duration <= 0 || timing >= Timing + Duration) return Target;
            return Mathf.Lerp(Start, Target, Mathf.Clamp01((timing - Timing) / Duration));
        }
    }

    private GameObject arcahvRoot;
    private CanvasGroup arcahvDistort, arcahvDebris;
    private RectTransform arcahvDebrisTransform;
    private readonly Dictionary<ArcSceneControl, SpriteRenderer> redlines = new Dictionary<ArcSceneControl, SpriteRenderer>();

    private void LoadArcahvEffects()
    {
        if (!SceneControls.Any(sc => sc.Type == SceneControlType.ArcahvDistort
            || sc.Type == SceneControlType.ArcahvDebris || sc.Type == SceneControlType.Redline)) return;
        // Use the same background image space (1280 x 960) as Alpha, beneath gameplay/UI.
        Transform background = BackgroundDarkenLayer.transform.parent.Find("Image");
        arcahvRoot = Instantiate(Resources.Load<GameObject>("AlphaSceneControl/Arcahv"), background);
        arcahvDistort = arcahvRoot.transform.Find("Distort").GetComponent<CanvasGroup>();
        arcahvDebris = arcahvRoot.transform.Find("Debris").GetComponent<CanvasGroup>();
        arcahvDebrisTransform = (RectTransform)arcahvDebris.transform;
        var prefab = Resources.Load<GameObject>("AlphaSceneControl/RedlinePrefab");
        foreach (var sc in SceneControls)
        {
            if (sc.Type != SceneControlType.Redline) continue;
            var line = Instantiate(prefab, arcahvRoot.transform);
            // Keep the position stable when scrubbing, but use discrete design units.
            line.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, UnityEngine.Random.Range(300, 761));
            line.SetActive(false);
            redlines.Add(sc, line.GetComponent<SpriteRenderer>());
        }
    }

    private void ClearArcahvEffects()
    {
        if (arcahvRoot)
        {
            arcahvRoot.SetActive(false);
            Destroy(arcahvRoot);
        }
        arcahvRoot = null;
        arcahvDistort = arcahvDebris = null;
        arcahvDebrisTransform = null;
        redlines.Clear();
    }

    private void OnDestroy()
    {
        if (Instance == this) DefaultGroupHidden = false;
        ClearArcahvEffects();
    }

    private static float DebrisXAt(int timing)
    {
        // The shake continues independently of opacity events: 6 ms move, 70 ms hold, 6 ms return.
        int phase = timing % 82;
        if (phase < 0) phase += 82;
        if (phase < 6) return phase * (4f / 6f);
        return phase < 76 ? 4 : (82 - phase) * (4f / 6f);
    }

    private static byte RedlineAlphaAt(long elapsed)
    {
        if (elapsed <= 0) return 0;
        if (elapsed < 50) return (byte)(elapsed * 255 / 50);
        // After a 50 ms fade-in, fade to 200 in 6 ms, wait 50 ms, then fade back in 6 ms.
        int phase = (int)((elapsed - 50) % 62);
        if (phase < 6) return (byte)(255 - phase * (55f / 6f));
        return phase < 56 ? (byte)200 : (byte)(200 + (phase - 56) * (55f / 6f));
    }

    private void UpdateArcahvEffects()
    {
        if (!arcahvRoot) return;
        int timing = ArcGameplayManager.Instance.ChartTiming;
        var distort = new OpacityFade();
        var debris = new OpacityFade();
        foreach (var sc in orderedSceneControls)
        {
            if (sc.Timing > timing) break;
            if (sc.Type == SceneControlType.ArcahvDistort)
                distort.Begin(sc.Timing, Mathf.Clamp(sc.EffectValue, 0, 255), sc.Duration * 1000f);
            else if (sc.Type == SceneControlType.ArcahvDebris)
                debris.Begin(sc.Timing, Mathf.Clamp(sc.EffectValue, 0, 255), sc.Duration * 1000f);
        }
        arcahvDistort.alpha = distort.ValueAt(timing) / 255f;
        arcahvDebris.alpha = debris.ValueAt(timing) / 255f;
        var debrisPosition = arcahvDebrisTransform.anchoredPosition;
        debrisPosition.x = DebrisXAt(timing);
        arcahvDebrisTransform.anchoredPosition = debrisPosition;
        foreach (var pair in redlines)
        {
            var sc = pair.Key;
            long elapsed = (long)timing - sc.Timing;
            bool visible = elapsed >= 0 && elapsed <= sc.Duration * 1000f;
            var line = pair.Value;
            line.gameObject.SetActive(visible);
            if (visible) line.color = new Color32(255, 255, 255, RedlineAlphaAt(elapsed));
        }
    }

	private void UpdateEnwidenCameraRatio(float enwidenCameraRatio)
	{
		Vector3 SkyInputPosition = SkyInput.localPosition;
		SkyInputPosition.y = 5.5f * (1 + enwidenCameraRatio * .5f);
		SkyInput.localPosition = SkyInputPosition;
		ArcCameraManager.Instance.EnwidenRatio = enwidenCameraRatio;
	}

	private void UpdateLane(float laneOpacity, float enwidenLaneRatio)
	{
		foreach (var ExtraLaneRenderer in ExtraLaneRenderers)
		{
			ExtraLaneRenderer.gameObject.SetActive(enwidenLaneRatio > 0);
			ExtraLaneRenderer.size = new Vector2(ExtraLaneRenderer.size.x, 53.5f + 100 * enwidenLaneRatio);
			ExtraLaneRenderer.color = new Color(1, 1, 1, enwidenLaneRatio * laneOpacity);
		}
		foreach (var TrackMainRenderer in TrackMainRenderers)
		{
			TrackMainRenderer.color = new Color(1, 1, 1, laneOpacity);
		}
		foreach (var TrackBorderRenderer in TrackBorderRenderers)
		{
			TrackBorderRenderer.gameObject.SetActive(enwidenLaneRatio < 1);
			TrackBorderRenderer.color = new Color(1, 1, 1, (1 - enwidenLaneRatio) * laneOpacity);
		}
		foreach (var ExtraTrackBorderRenderer in ExtraTrackBorderRenderers)
		{
			ExtraTrackBorderRenderer.gameObject.SetActive(enwidenLaneRatio > 0);
			ExtraTrackBorderRenderer.color = new Color(1, 1, 1, enwidenLaneRatio * laneOpacity);
		}
		foreach (var MainLaneDividerRenderer in MainLaneDividerRenderers)
		{
			MainLaneDividerRenderer.color = new Color(1, 1, 1, laneOpacity);
		}
		foreach (var ExtraLaneDividerRenderer in ExtraLaneDividerRenderers)
		{
			ExtraLaneDividerRenderer.gameObject.SetActive(enwidenLaneRatio > 0);
			ExtraLaneDividerRenderer.color = new Color(1, 1, 1, enwidenLaneRatio * laneOpacity);
		}
		foreach (var ExtraLaneCriticalLineRenderer in ExtraLaneCriticalLineRenderers)
		{
			ExtraLaneCriticalLineRenderer.gameObject.SetActive(enwidenLaneRatio > 0);
			ExtraLaneCriticalLineRenderer.color = new Color(1, 1, 1, enwidenLaneRatio);
		}
		ArcTimingManager.Instance.BeatlineEnwidenRatio = enwidenLaneRatio;
	}

	private static float EvaluateDarken(float start, float target, int startTiming, int duration, int timing, bool easeOut)
	{
		if (duration <= 0) return target;
		float progress = Mathf.Clamp01((float)(timing - startTiming) / duration);
        if (easeOut)
        {
            float remaining = 1 - progress;
            progress = 1 - remaining * remaining * remaining;
        }
		return Mathf.Lerp(start, target, progress);
	}

	private static Vector2 EvaluateDarkenScale(Vector2 start, Vector2 target, int startTiming, int duration, int timing)
	{
		if (duration <= 0) return target;
		float progress = Mathf.Clamp01((float)(timing - startTiming) / duration);
        float remaining = 1 - progress;
		return Vector2.Lerp(start, target, 1 - remaining * remaining * remaining);
	}

	// Taller viewports stretch the darken vertically (1280-wide design height 720 -> 960).
	private static float DarkenShownScaleY()
	{
        float blend = ArcCameraManager.Instance
            ? Mathf.InverseLerp(720f, 960f, ArcCameraManager.Instance.GameplayDesignResolution.y)
            : Mathf.InverseLerp(720f, 960f, 1280f * Screen.height / Mathf.Max(1, Screen.width));
		return Mathf.Lerp(darkenShownScale, darkenTallScreenShownScaleY, blend);
	}

	private RectTransform darkenBackground;
	private void UpdateBackgroundDarkenLayer(float alpha, Vector2 scale)
	{
		BackgroundDarkenLayer.color = new Color(0, 0, 0, alpha);
		if (!darkenBackground) darkenBackground = (RectTransform)BackgroundDarkenLayer.transform.parent.Find("Image");
		float size = darkenBackground.rect.width * darkenShownWidthOfBackground;
		BackgroundDarkenLayer.rectTransform.sizeDelta = new Vector2(size * scale.x, size * scale.y);
	}
}

