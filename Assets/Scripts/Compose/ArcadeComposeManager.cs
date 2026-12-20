using System;
using UnityEngine;
using UnityEngine.UI;
using Text = TMPro.TMP_Text;
using InputField = TMPro.TMP_InputField;
using Dropdown = TMPro.TMP_Dropdown;
using Arcade.Gameplay;
using LitMotion;
using LitMotion.Extensions;
using Newtonsoft.Json;
using Arcade.Compose.Dialog;
using Arcade.Compose.Editing;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using System.Globalization;
using Arcade.Compose.Command;
using UnityEngine.InputSystem;
using Arcade.Compose.Operation;
using Arcade.Compose.UI;

namespace Arcade.Compose
{
	[Serializable]
	public class ArcadePreference
	{
		public int AgreedUserAgreementVersion;
		public string ScreenResolution;
		public bool Fullscreen = false;
		public int TargetFrameRate = -1;
		public int Velocity = 165; // Displayed scroll speed 5.5, stored as speed * 30.
		public uint UndoBufferSize = 200;
		public bool PlaybackSync = false;
		public bool FixNotesTimeOnPaste = true;
        public bool EnableTapWidthEditing = false;
		public bool ShowSpectrum = false;
		public bool ShowJudgementDetails = false;
		public bool FullPlaybackResult = true;
		public bool FullPlaybackRecallEffect;
        public bool LowPrecisionArcAndSlide = false;
        public bool LegacyArcGroupSelection = false;
        public const int AllArcColors = 0b11111; // Bits follow the blue/red/green/gray/black color IDs.
        public const int DefaultArcColors = 0b01111;
        public int ArcColorCycleMask = DefaultArcColors;
        public bool ArcColorCycleCustomized = false;
        public int GetArcColorCycleMask()
        {
            int mask = ArcColorCycleMask & AllArcColors;
            // The previous release saved all five colors even before the user chose any.
            if (!ArcColorCycleCustomized && mask == AllArcColors) return DefaultArcColors;
            return mask == 0 ? DefaultArcColors : mask;
        }
		public float SpectrumOpacity = AdeStorage.PortableDefaults ? 0.55f : 0.5f;
		// Spectrum frequency axis: false = linear (default), true = log (sliding bass lines show as curves).
		public bool SpectrumLogScale = false;
        // Missing in older preferences => false, preserving the existing dB display.
        public bool SpectrumLinearAmplitude = false;
		// User tuning of the spectrum look (Settings > 频谱); a missing field keeps these defaults.
		public SpectrumTuning SpectrumTuning = new SpectrumTuning();
		// Settings category shown when the settings window is opened from the toolbar (last one used).
		public int LastSettingsPage = 0;
		public bool KeepContextMenuOpen = true;
		// New installs start with the Legacy ring menu; saved preferences keep their choice.
		public bool VerticalContextMenu = false;
		// Added independently of the legacy setting to preserve existing preference files.
		public bool GridContextMenu = false;
		[JsonIgnore] public int ContextMenuStyle => (int)MenuLayout;
		[JsonIgnore] public ContextMenuLayout MenuLayout
		{
			get => GridContextMenu ? ContextMenuLayout.Grid : VerticalContextMenu ? ContextMenuLayout.Vertical : ContextMenuLayout.Circular;
			set
			{
				VerticalContextMenu = value == ContextMenuLayout.Vertical;
				GridContextMenu = value == ContextMenuLayout.Grid;
			}
		}
		public ContextMenuCustomization ContextMenuItems = new ContextMenuCustomization();
		public bool Auto;
		public int GlobalAudioOffset = 0;
		// 画面延迟补偿 (ms): draws notes later than the music; hit sounds stay on the music.
		public int DisplayDelay = 0;
		// Also delay the picture by the output latency BASS measures at startup.
		public bool AutoOutputLatency = true;
		public Arcade.Gameplay.Chart.ChartSortMode ChartSortMode;
	}

	// Spectrum look parameters. Defaults are the built-in look; "恢复默认" resets to a new instance.
	[Serializable]
	public class SpectrumTuning
	{
		// dB mode.
		public float DbFloor = -60f, DbCeiling = AdeStorage.PortableDefaults ? -14f : -20f; // absolute part: these dB map to empty..full
		public float DbBandShare = 50f; // % of each band's own (relative) range, the rest absolute
		public float DbContrast = 1.5f; // S-curve exponent, 1 = none
		public float DbGate = -72f; // below this level cells fade out
		// Linear amplitude mode.
		public float LinearGain = 0.8f; // x raw FFT magnitude (Arcade Alpha uses 0.5 without a window)
		public float LinearContrast = 1f; // power curve, 1 = straight
		public float LinearBoost = 1.6f;
		// Log frequency axis.
		public float LogMinFrequency = 380f, LogMaxFrequency = 16000f;
	}

	public class ArcadeComposeManager : MonoBehaviour
	{
		public static ArcadeComposeManager Instance { get; private set; }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetStaticState() => Instance = null;
		public const float ModeSwitchDuration = 0.3f;
		public const Ease ToEditorModeEase = Ease.OutCubic;
		public const Ease ToPlayerModeEase = Ease.InCubic;

		public bool IsEditorMode { get; set; } = true;
		internal AdeFullPlayback FullPlayback { get; private set; }
        public bool IsPlaybackPaused => !IsEditorMode && GameplayManager && !GameplayManager.IsPlaying;

		// AA keeps the projection aspect while reserving a uniform 5% editor border.
		public Rect EditorModeGameplayCameraRect => new Rect(.05f, .05f, .9f, .9f);
		public Camera GameplayCamera, EditorCamera;
		public ArcGameplayManager GameplayManager;
		[Header("Bar")]
		public RectTransform EditorCanvas;
		public RectTransform TopBar;
		public RectTransform BottomBar, LeftBar, RightBar, Bars;
		public RectTransform TopBarView, BottomBarView, LeftBarView, RightBarView;

		[Header("Pause")]
		public Button PauseButton;
		public Image PauseButtonImage;
		public Sprite PausePause, PausePlay, PausePausePressed, PausePlayPressed;
		[Header("Info")]
		public CanvasGroup InfoCanvasGroup;
		public Image TimingSliderHandle;
		public Sprite DefaultSliderSprite, GlowSliderSprite;
		[Header("Auto")]
		public Button AutoButton;
		private int autoThemeRevision = -1;
		[Header("Misc")]

		public UnityEvent OnPlay = new UnityEvent();
		public UnityEvent OnPause = new UnityEvent();
		public AdeNumberInputWithSlider VelocitySlider;

		public ArcadePreference ArcadePreference = new ArcadePreference();
		public Text Version;

		public Dropdown ResolutionDropdown;
		public Toggle FullscreenToggle;
		public Dropdown TargetFramerateDropdown;
		public InputField UndoBufferSizeInput;
		public Toggle PlaybackSyncToggle;
		public InputField GlobalAudioOffsetInput;

		private bool switchingMode = false;
		internal bool SwitchingMode => switchingMode;
		private readonly CompositeMotionHandle modeSwitchMotions = new CompositeMotionHandle(5);
		private int playShotTiming = 0;
		private bool previewing = false;
		private bool advancing = false;

		private void Awake()
		{
			Instance = this;
			FullPlayback = gameObject.AddComponent<AdeFullPlayback>();
			gameObject.AddComponent<Feature.AdePreviewExport>();
			Version.text = Application.version;
			CultureInfo.CurrentCulture = new CultureInfo("zh-Hans");
		}
		private void Start()
		{
			ArcGameplayManager.Instance.OnMusicFinished.AddListener(Pause);
			ResolutionDropdown.onValueChanged.AddListener((int value) =>
			{
				ArcadePreference.ScreenResolution = ResolutionDropdown.options[value].text;
				SetResolution(ArcadePreference.ScreenResolution, ArcadePreference.Fullscreen);
				SavePreferences();
			});
			FullscreenToggle.onValueChanged.AddListener((bool value) =>
			{
				ArcadePreference.Fullscreen = value;
				ResolutionDropdown.interactable = !value;
				if (!AdeWindowState.ChangeFullscreen(ArcadePreference.ScreenResolution, value))
					SetResolution(ArcadePreference.ScreenResolution, value);
				SavePreferences();
			});
			TargetFramerateDropdown.onValueChanged.AddListener((int value) =>
			{
				int fps;
				if (!int.TryParse(TargetFramerateDropdown.options[value].text, NumberStyles.Integer, CultureInfo.InvariantCulture, out fps))
				{
					fps = -1;
				}
				SetTargetFramerate(fps);
				ArcadePreference.TargetFrameRate = fps;
				SavePreferences();
			});
			UndoBufferSizeInput.onEndEdit.AddListener(SetUndoBufferSize);
			GlobalAudioOffsetInput.onEndEdit.AddListener(SetGlobalAudioOffset);
			PlaybackSyncToggle.onValueChanged.AddListener((bool value) =>
			{
				ArcadePreference.PlaybackSync = value;
				ArcGameplayManager.Instance.EnablePlaybackSync = value;
				SavePreferences();
			});
			VelocitySlider.onValueEdited += OnVelocityEdited;
			LoadPreferences();
			SavePreferences();
			Pause();
		}
		private enum ScrollingOperation
		{
			ScrollForward,
			ScrollBackward,
			ScrollToNextBeat,
			ScrollToPreviousBeat,
			ScrollToNextMeasure,
			ScrollToPreviousMeasure,

		}

		private ScrollingOperation? currentScrollingOperation = null;
		private bool isFirstScrollInterval = true;
		private float timeFromLastScroll = float.PositiveInfinity;

		private bool CheckScrollingOperation(ScrollingOperation? operation, float firstInterval, float thenInterval)
		{
			timeFromLastScroll += Time.deltaTime;
			if (operation != currentScrollingOperation)
			{
				currentScrollingOperation = operation;
				isFirstScrollInterval = true;
				timeFromLastScroll = operation == null ? float.PositiveInfinity : 0f;
				return true;
			}
			else
			{
				if (operation == null)
				{
					timeFromLastScroll = 0f;
					return true;
				}
				else if (isFirstScrollInterval && timeFromLastScroll > firstInterval)
				{
					isFirstScrollInterval = false;
					timeFromLastScroll = 0f;
					return true;
				}
				else if (!isFirstScrollInterval && timeFromLastScroll > thenInterval)
				{
					isFirstScrollInterval = false;
					timeFromLastScroll = 0f;
					return true;
				}
			}
			return false;
		}

		private void CheckScroll()
		{
			if (AdeCameraManager.FreeCameraPressing)
			{
				CheckScrollingOperation(null, 0f, 0f);
				return;
			}
			int timing = GameplayManager.ChartTiming;

			if (AdeInputManager.Instance.Hotkeys.ScrollToStart.WasPressedThisFrame())
			{
				CheckScrollingOperation(null, 0f, 0f);
				timing = GameplayManager.AllBeginChartTiming;
			}
			else if (AdeInputManager.Instance.Hotkeys.ScrollToEnd.WasPressedThisFrame())
			{
				CheckScrollingOperation(null, 0f, 0f);
				timing = GameplayManager.AllEndChartTiming;
			}
			else if (AdeInputManager.Instance.CheckHotkeyActionPressing(AdeInputManager.Instance.Hotkeys.ScrollToNextMeasure))
			{
				if (CheckScrollingOperation(ScrollingOperation.ScrollToNextMeasure, 0.5f, 0.05f))
				{
					timing = AdeGridManager.Instance.AttachMeasureScroll(timing, 1);
				}
			}
			else if (AdeInputManager.Instance.CheckHotkeyActionPressing(AdeInputManager.Instance.Hotkeys.ScrollToPreviousMeasure))
			{
				if (CheckScrollingOperation(ScrollingOperation.ScrollToPreviousBeat, 0.5f, 0.05f))
				{
					timing = AdeGridManager.Instance.AttachMeasureScroll(timing, -1);
				}
			}
			else if (AdeInputManager.Instance.CheckHotkeyActionPressing(AdeInputManager.Instance.Hotkeys.ScrollToNextBeat))
			{
				if (CheckScrollingOperation(ScrollingOperation.ScrollToNextBeat, 0.5f, 0.05f))
				{
					timing = AdeGridManager.Instance.AttachBeatScroll(timing, 1);
				}
			}
			else if (AdeInputManager.Instance.CheckHotkeyActionPressing(AdeInputManager.Instance.Hotkeys.ScrollToPreviousBeat))
			{
				if (CheckScrollingOperation(ScrollingOperation.ScrollToPreviousBeat, 0.5f, 0.05f))
				{
					timing = AdeGridManager.Instance.AttachBeatScroll(timing, -1);
				}
			}
			else if (AdeInputManager.Instance.CheckHotkeyActionPressing(AdeInputManager.Instance.Hotkeys.ScrollForward))
			{
				if (CheckScrollingOperation(ScrollingOperation.ScrollForward, 0.05f, 0.05f))
				{
					timing = AdeGridManager.Instance.AttachScroll(timing, 1);
				}
			}
			else if (AdeInputManager.Instance.CheckHotkeyActionPressing(AdeInputManager.Instance.Hotkeys.ScrollBackward))
			{
				if (CheckScrollingOperation(ScrollingOperation.ScrollBackward, 0.05f, 0.05f))
				{
					timing = AdeGridManager.Instance.AttachScroll(timing, -1);
				}
			}
			else if (Mouse.current.scroll.ReadValue().y != 0 && AdeGameplayContentInputHandler.InputActive)
			{
				CheckScrollingOperation(null, 0f, 0f);
				timing = AdeGridManager.Instance.AttachScroll(timing, Mouse.current.scroll.ReadValue().y);
			}
			else
			{
				CheckScrollingOperation(null, 0f, 0f);
				return;
			}

			if (timing > GameplayManager.AllEndChartTiming) timing = GameplayManager.AllEndChartTiming;
			if (timing < GameplayManager.AllBeginChartTiming) timing = GameplayManager.AllBeginChartTiming;

			if (GameplayManager.ChartTiming != Mathf.RoundToInt(timing))
			{
				GameplayManager.ChartTiming = Mathf.RoundToInt(timing);
				GameplayManager.ResetJudge(afterScroll: true);
			}
		}

		private void Update()
		{
			if ((GameplayManager && GameplayManager.Exporting) || FullPlayback.InTransition) return;
			// AUTO keeps its own tint, so repaint it with the new preset's accent after a theme change.
			if (autoThemeRevision != AdeUiTheme.Revision && AutoButton && ArcGameplayManager.Instance)
			{
				autoThemeRevision = AdeUiTheme.Revision;
				if (ArcGameplayManager.Instance.Auto) UpdateAutoButton();
			}
			CheckScroll();
			// A drag can begin during a held preview. Its key release still owns the pause/rollback.
			bool dragging = AdeDragEdit.Instance && AdeDragEdit.Instance.IsDragging;
			if (IsEditorMode)
			{
				// Space previews with rollback; Shift+Space advances in place; Q toggles playback.
				var hotkeys = AdeInputManager.Instance.Hotkeys;
				if (AdeInputManager.Instance.CheckHotkeyActionPressed(hotkeys.PlayWhenHolding))
				{
					previewing = false;
					advancing = false;
					TogglePlayback();
				}
				else if (!dragging && AdeInputManager.Instance.CheckHotkeyActionPressed(hotkeys.AdvanceWhenHolding))
				{
					previewing = false;
					advancing = true;
					if (!GameplayManager.IsPlaying) GameplayManager.Play();
				}
				else if (!dragging && AdeInputManager.Instance.CheckHotkeyActionPressed(hotkeys.PreviewWhenHolding))
				{
					advancing = false;
					if (!GameplayManager.IsPlaying) GameplayManager.Play();
					playShotTiming = GameplayManager.AudioTiming;
					previewing = true;
				}
				else if (advancing && !AdeInputManager.Instance.CheckHotkeyActionPressing(hotkeys.AdvanceWhenHolding))
				{
					advancing = false;
					GameplayManager.Pause();
				}
				else if (previewing && !AdeInputManager.Instance.CheckHotkeyActionPressing(hotkeys.PreviewWhenHolding))
				{
					previewing = false;
					GameplayManager.Pause();
					GameplayManager.AudioTiming = playShotTiming;
					GameplayManager.ResetJudge();
				}
			}
			else
			{
				previewing = false;
				advancing = false;
			}
			if (!IsEditorMode && AdeInputManager.Instance.CheckHotkeyActionPressed(AdeInputManager.Instance.Hotkeys.PlayWhenHolding))
				TogglePlayback();
			if (AdeInputManager.Instance.CheckHotkeyActionPressed(AdeInputManager.Instance.Hotkeys.PlayOrPause)
				|| (!dragging && !IsEditorMode && AdeInputManager.Instance.CheckHotkeyActionPressed(AdeInputManager.Instance.Hotkeys.PreviewWhenHolding)))
			{
				OnPauseClicked();
			}
		}
		private void OnEnable()
		{
			Application.logMessageReceived += OnLog;
		}
		private void OnDisable()
		{
			Application.logMessageReceived -= OnLog;
		}
		private void OnDestroy()
		{
			modeSwitchMotions.Cancel();
		}
		private void OnLog(string condition, string stackTrace, LogType type)
		{
			if (type != LogType.Exception) return;
			try
			{
				AdeBasicSingleDialogContent.Instance.Show(condition + "\n" + stackTrace, "异常", "确定", Copyable: true);
			}
			catch
			{

			}
		}

		public void SetResolution(string resolution, bool fullscreen)
		{
			AdeWindowState.BeforeResolutionChange(fullscreen);
			AdeScreenResolution.Apply(resolution, fullscreen);
		}
		public void SetTargetFramerate(int fps)
		{
			Application.targetFrameRate = fps;
		}

		public void SeekToChartTiming(int timing)
		{
			previewing = advancing = false;
			if (!IsEditorMode) Pause();
			else GameplayManager.Pause();
			GameplayManager.ChartTiming = timing;
			GameplayManager.ResetJudge();
		}

		internal enum HudMode { Editor, Preview, FullPlayback }
		internal HudMode CurrentHud { get; private set; }
		private FullPlaybackHud fullPlaybackHud;

		public void Play() => EnterPlayer(HudMode.Preview);

		internal void EnterPlayer(HudMode mode)
		{
			if (AdeProjectManager.Instance.CurrentProjectMetadata == null || !ArcGameplayManager.Instance.IsLoaded)
			{
				AdeToast.Instance.Show("请先加载谱面");
				return;
			}

			if (switchingMode) return;
			switchingMode = true;

			if (mode == HudMode.Preview) GameplayManager.Play();
			AnimateModeSwitch(mode);

			SetHudMode(mode);

			// Keep a prepared Hold/Arc edit alive while previewing; cursor pickers pause in player mode.
			if (!AdeOperationManager.Instance.HasOngoingOperation)
				AdeClickToCreate.Instance.Mode = ClickToCreateMode.Idle;

			IsEditorMode = false;
		}
		public void Pause()
		{
			if (FullPlayback && FullPlayback.Active)
			{
				FullPlayback.Cancel();
				modeSwitchMotions.Complete();
			}
			LeavePlayer();
		}

		internal void LeavePlayer()
		{
			if (switchingMode) return;
			switchingMode = true;

			GameplayManager.Pause();
			bool fromFullPlayback = CurrentHud == HudMode.FullPlayback;
			SetHudMode(HudMode.Editor);
			IsEditorMode = true;

			if (fromFullPlayback)
			{
				// Full playback kept the editor HUD hidden at its resting size.
				// Escape can arrive after LateUpdate, so lay out the first frame now.
				hudPlayerBlend = 1f;
				LayoutOrdinaryHud();
			}
			AnimateModeSwitch(HudMode.Editor);
		}

		private void AnimateModeSwitch(HudMode mode)
		{
			bool editorMode = mode == HudMode.Editor;
			modeSwitchMotions.Cancel();
			Ease ease = editorMode ? ToEditorModeEase : ToPlayerModeEase;
			LMotion.Create(TopBar.anchoredPosition.y, editorMode ? 0 : TopBar.sizeDelta.y, ModeSwitchDuration)
				.WithEase(ease).WithScheduler(MotionScheduler.Update)
				.BindToAnchoredPositionY(TopBar).AddTo(modeSwitchMotions);
			LMotion.Create(BottomBar.anchoredPosition.y, editorMode ? 0 : -BottomBar.sizeDelta.y, ModeSwitchDuration)
				.WithEase(ease).WithScheduler(MotionScheduler.Update)
				.BindToAnchoredPositionY(BottomBar).AddTo(modeSwitchMotions);
			LMotion.Create(LeftBar.anchoredPosition.x, editorMode ? 0 : -LeftBar.sizeDelta.x, ModeSwitchDuration)
				.WithEase(ease).WithScheduler(MotionScheduler.Update)
				.BindToAnchoredPositionX(LeftBar).AddTo(modeSwitchMotions);
			LMotion.Create(RightBar.anchoredPosition.x, editorMode ? 0 : RightBar.sizeDelta.x, ModeSwitchDuration)
				.WithEase(ease).WithScheduler(MotionScheduler.Update)
				.WithOnComplete(() => { switchingMode = false; })
				.BindToAnchoredPositionX(RightBar).AddTo(modeSwitchMotions);
			LMotion.Create(GameplayViewRect, editorMode ? EditorModeGameplayCameraRect : new Rect(0, 0, 1, 1), ModeSwitchDuration)
				.WithEase(ease).WithScheduler(MotionScheduler.Update)
				.Bind(this, (rect, compose) => { compose.GameplayViewRect = rect; }).AddTo(modeSwitchMotions);
            // Entering full playback leaves the hidden ordinary HUD untouched.
            if (mode == HudMode.FullPlayback) return;
            LMotion.Create(hudPlayerBlend, editorMode ? 0f : 1f, .25f)
                .WithEase(Ease.OutCubic).WithScheduler(MotionScheduler.Update)
                .Bind(this, (value, compose) => { compose.hudPlayerBlend = value; }).AddTo(modeSwitchMotions);
		}

		public void OnPauseClicked()
		{
            if (switchingMode || FullPlayback.InTransition) return;
            if (IsEditorMode)
            {
                GameplayManager.ResetJudge();
                Play();
            }
            else Pause();
		}

        // AA keeps switching play state independent from switching editor/player mode.
        public void TogglePlayback()
        {
            if (!GameplayManager.IsLoaded) return;
            if (GameplayManager.IsPlaying) GameplayManager.Pause(false);
            else GameplayManager.Play();
        }

        internal void SetExportView(HudMode mode)
        {
            modeSwitchMotions.Complete();
            IsEditorMode = mode == HudMode.Editor;
            GameplayViewRect = IsEditorMode ? EditorModeGameplayCameraRect : new Rect(0, 0, 1, 1);
            if (mode == CurrentHud && IsEditorMode) return;
            if (mode == HudMode.Preview || CurrentHud == HudMode.Preview)
                hudPlayerBlend = mode == HudMode.Preview ? 1 : 0;
            SetHudMode(mode);
        }

        private void SetHudMode(HudMode mode)
        {
            bool wasFull = CurrentHud == HudMode.FullPlayback;
            bool full = mode == HudMode.FullPlayback;
            CurrentHud = mode;
            if (full != wasFull)
            {
                if (full) HideHudMarquee();
                if (!fullPlaybackHud)
                    fullPlaybackHud = FullPlaybackHud.Create(this, InfoCanvasGroup.transform.parent);
                fullPlaybackHud.SetVisible(full);
                PauseButton.gameObject.SetActive(!full);
                InfoCanvasGroup.alpha = full ? 0 : 1;
                InfoCanvasGroup.blocksRaycasts = !full;
                InfoCanvasGroup.interactable = !full;
                // The slider ignores the parent CanvasGroup and would otherwise intercept clicks.
                AdeTimingSlider.Instance.gameObject.SetActive(!full);
                GameplayManager.SetPlayerTimeline(full);
            }
            if (!full && (!wasFull || mode == HudMode.Preview))
                SetPlayerHud(mode == HudMode.Preview);
        }

        private void SetPlayerHud(bool playing)
        {
            if (!playing) HideHudMarquee();
            marqueeTime = 0;
            PauseButtonImage.sprite = playing ? PausePause : PausePlay;
            AdeUiTheme.SetTransportArtwork(playing);
            PauseButton.spriteState = new SpriteState { pressedSprite = playing ? PausePausePressed : PausePlayPressed };
            InfoCanvasGroup.interactable = !playing;
            TimingSliderHandle.sprite = playing ? GlowSliderSprite : DefaultSliderSprite;
            GameplayManager.SetPlayerTimeline(playing);
            AdeTimingSlider.Instance.SetPlayerMode(playing);
        }

        private float hudPlayerBlend;
        private PlaybackHudEdges pauseEdges, panelEdges;
        private Vector2 editorPanelSize;
        private CanvasGroup difficultyButtons, songFields;
        private RectTransform hudRating, hudName, hudComposer, hudDifficulties, hudDifficultyCut;
        private readonly HudMarquee nameMarquee = new HudMarquee(), composerMarquee = new HudMarquee();
        private float marqueeTime;
        private bool marqueeActive;

        private void LateUpdate()
        {
            UpdateGameplayProjection();
            if (CurrentHud != HudMode.FullPlayback) LayoutOrdinaryHud();
        }

        private void LayoutOrdinaryHud()
        {
            if (!EditorCanvas) return;
            Vector2 bounds = EditorCanvas.rect.size;
            float playerScale = PlaybackHudLayout.Scale(bounds);
            if (playerScale <= 0) return;
            float scale = Mathf.Lerp(1, playerScale, hudPlayerBlend);
            float overhang = PlaybackHudLayout.Overhang * hudPlayerBlend;
            if (PauseButtonImage)
            {
                var rect = PauseButtonImage.rectTransform;
                rect.localScale = new Vector3(scale, scale, 1);
                rect.sizeDelta = Vector2.Lerp(new Vector2(254, 100), PlaybackHudLayout.PauseSize, hudPlayerBlend);
                // The editor button pivots on its left, the playback sprite on its right.
                float left = PlaybackHudLayout.PauseRight(bounds / playerScale) - PlaybackHudLayout.PauseSize.x;
                rect.anchoredPosition = new Vector2(Mathf.Lerp(-65, left, hudPlayerBlend), -PlaybackHudLayout.Top) * scale;
                if (!pauseEdges && hudPlayerBlend > 0)
                    pauseEdges = rect.gameObject.AddComponent<PlaybackHudEdges>();
                if (pauseEdges) pauseEdges.SetBlend(hudPlayerBlend, true);
            }
            if (InfoCanvasGroup)
            {
                var rect = (RectTransform)InfoCanvasGroup.transform;
                rect.localScale = new Vector3(scale, scale, 1);
                rect.anchoredPosition = new Vector2(overhang, -PlaybackHudLayout.Top) * scale;
                if (!panelEdges && hudPlayerBlend > 0)
                {
                    editorPanelSize = rect.sizeDelta;
                    panelEdges = rect.gameObject.AddComponent<PlaybackHudEdges>();
                }
                if (panelEdges)
                {
                    rect.sizeDelta = Vector2.Lerp(editorPanelSize, PlaybackHudLayout.PanelSize, hudPlayerBlend);
                    panelEdges.SetBlend(hudPlayerBlend, false);
                }
                if (!hudRating)
                {
                    hudRating = (RectTransform)rect.Find("Difficult");
                    songFields = rect.Find("SongFields").GetComponent<CanvasGroup>();
                    hudName = (RectTransform)songFields.transform.Find("Name");
                    hudComposer = (RectTransform)songFields.transform.Find("Composer");
                    hudDifficulties = (RectTransform)rect.Find("Difficulties");
                    difficultyButtons = hudDifficulties.gameObject.AddComponent<CanvasGroup>();
                    hudDifficultyCut = rect.Find("DifficultyCut") as RectTransform;
                }
                // Measure where the window actually cuts the panel instead of assuming the
                // nominal overhang; the gameplay camera's projection also moves this edge.
                float shift = VisibleHudRight(rect, -overhang);
                AdeTimingSlider.Instance.AlignEdges(shift, hudPlayerBlend);
                difficultyButtons.alpha = 1f - hudPlayerBlend;
                difficultyButtons.blocksRaycasts = IsEditorMode;
                hudDifficulties.anchoredPosition = new Vector2(shift - PlaybackHudLayout.CutWidth - hudDifficulties.rect.width,
                    hudDifficulties.anchoredPosition.y);
                if (hudDifficultyCut) hudDifficultyCut.anchoredPosition = new Vector2(shift, hudDifficultyCut.anchoredPosition.y);
                // Full playback places the rating 84 units from the panel's right
                // edge, of which 25 units extend beyond the screen.
                hudRating.anchoredPosition = new Vector2(shift - (84 - PlaybackHudLayout.Overhang) - hudRating.sizeDelta.x / 2,
                    hudRating.anchoredPosition.y);
                // Like AA (text clipped at -36 with the panel 25 out), text ends 11 units
                // inside the visible edge; fields have 10 units of padding on each side.
                float fieldRight = shift - 1;
                if (IsEditorMode)
                {
                    hudName.sizeDelta = new Vector2(fieldRight - hudName.anchoredPosition.x, hudName.sizeDelta.y);
                    hudComposer.sizeDelta = new Vector2(fieldRight - hudComposer.anchoredPosition.x, hudComposer.sizeDelta.y);
                }
                else UpdateHudMarquee(fieldRight);
            }
        }
        private readonly Vector3[] hudCorners = new Vector3[4];

        private float VisibleHudRight(RectTransform panel, float fallback)
        {
            // Panel pivot is its top-right corner, so x = 0 is the panel's right edge.
            var canvas = EditorCanvas ? EditorCanvas.GetComponent<Canvas>() : null;
            if (!canvas) return fallback;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            var output = camera ? camera.targetTexture : null;
            float width = output ? output.width : Screen.width;
            float height = output ? output.height : Screen.height;
            var corners = hudCorners;
            panel.GetWorldCorners(corners);
            // Sample the screen edge at the panel's own height.
            float y = RectTransformUtility.WorldToScreenPoint(camera, (corners[1] + corners[0]) / 2).y;
            if (y < 0 || y > height
                || !RectTransformUtility.ScreenPointToLocalPointInRectangle(panel, new Vector2(width, y), camera, out var edge))
                return fallback;
            return Mathf.Min(0, edge.x);
        }

        private void UpdateHudMarquee(float fieldRight)
        {
            if (!marqueeActive)
            {
                // The editor keeps its own text, scroll position, selection and clipping hierarchy.
                nameMarquee.Show(InfoCanvasGroup.transform, hudName);
                composerMarquee.Show(InfoCanvasGroup.transform, hudComposer);
                songFields.alpha = 0;
                songFields.blocksRaycasts = false;
                marqueeActive = true;
            }
            if (hudPlayerBlend > .999f)
                marqueeTime += GameplayManager.Exporting ? 1f / 60 : Time.unscaledDeltaTime;
            nameMarquee.Layout(fieldRight, marqueeTime);
            composerMarquee.Layout(fieldRight, marqueeTime);
        }

        private void HideHudMarquee()
        {
            if (!marqueeActive) return;
            nameMarquee.Hide();
            composerMarquee.Hide();
            songFields.alpha = 1;
            songFields.blocksRaycasts = true;
            marqueeActive = false;
        }

        private sealed class HudMarquee
        {
            private const float Hold = 2, Speed = 40, Gap = 48;
            private RectTransform viewport;
            private Text label, continuation;
            private float textWidth, rightInset;

            public void Show(Transform panel, RectTransform row)
            {
                if (!viewport)
                {
                    // This mask is a sibling of the editing group, outside the input field.
                    var root = new GameObject(row.name + " Marquee", typeof(RectTransform), typeof(RectMask2D));
                    root.layer = panel.gameObject.layer;
                    viewport = (RectTransform)root.transform;
                    viewport.SetParent(panel, false);
                    viewport.anchorMin = viewport.anchorMax = Vector2.one;
                    viewport.pivot = new Vector2(0, 1);
                    label = CreateLabel();
                    continuation = CreateLabel();
                }
                viewport.gameObject.SetActive(true);
                var field = row.GetComponent<InputField>();
                viewport.anchoredPosition = row.anchoredPosition + new Vector2(field.textViewport.offsetMin.x, 0);
                rightInset = -field.textViewport.offsetMax.x;
                viewport.sizeDelta = field.textViewport.rect.size;
                var style = field.textComponent;
                string value = field.text;
                if (string.IsNullOrEmpty(value) && field.placeholder is Text placeholder)
                {
                    style = placeholder;
                    value = placeholder.text;
                }
                SetLine(label, style, value);
                SetLine(continuation, style, value);
                textWidth = label.GetPreferredValues(value).x;
            }

            private Text CreateLabel()
            {
                var obj = new GameObject("Line", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI));
                obj.layer = viewport.gameObject.layer;
                var rect = (RectTransform)obj.transform;
                rect.SetParent(viewport, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                return obj.GetComponent<Text>();
            }

            private static void SetLine(Text line, Text style, string value)
            {
                line.name = style.name;
                AdeEditorText.Configure(line, style.fontSize, style.font);
                line.fontSharedMaterial = style.fontSharedMaterial;
                line.color = style.color;
                line.text = value;
            }

            public void Layout(float fieldRight, float time)
            {
                float width = Mathf.Max(0, fieldRight - viewport.anchoredPosition.x - rightInset);
                viewport.sizeDelta = new Vector2(width, viewport.sizeDelta.y);
                bool scroll = textWidth > width;
                float period = textWidth + Gap;
                float offset = scroll ? -Mathf.Repeat(Mathf.Max(0, time - Hold) * Speed, period) : 0;
                label.rectTransform.anchoredPosition = new Vector2(offset, 0);
                continuation.gameObject.SetActive(scroll);
                if (scroll) continuation.rectTransform.anchoredPosition = new Vector2(offset + period, 0);
            }

            public void Hide() => viewport.gameObject.SetActive(false);
        }

        public Rect GameplayViewRect { get; private set; } = new Rect(.05f, .05f, .9f, .9f);

        private void UpdateGameplayProjection()
        {
            if (!GameplayCamera) return;
            // Preserve AA's framing, while rendering the continuation behind AE's
            // narrow toolbars instead of physically cutting geometry at the 5% border.
            GameplayCamera.rect = new Rect(0, 0, 1, 1);
            GameplayCamera.ResetProjectionMatrix();
            var projection = GameplayCamera.projectionMatrix;
            Rect view = GameplayViewRect;
            projection.m00 *= view.width;
            projection.m11 *= view.height;
            projection.m02 = projection.m02 * view.width - (view.center.x * 2 - 1);
            projection.m12 = projection.m12 * view.height - (view.center.y * 2 - 1);
            GameplayCamera.projectionMatrix = projection;
        }

		public void OnAutoClicked()
		{
			ArcGameplayManager.Instance.Auto = !ArcGameplayManager.Instance.Auto;
			ArcGameplayManager.Instance.ResetJudge();
			UpdateAutoButton();
		}
		// On: a translucent accent tile like a VS Code selection; off: the plain tool tile.
		private void UpdateAutoButton()
		{
			AutoButton.image.color = ArcGameplayManager.Instance.Auto ? AdeUiTheme.ToolbarActiveColor : new Color(0.9f, 0.9f, 0.9f, 1);
			AdeUiTheme.Refresh();
		}
		public void OnShutdownClicked()
		{
			AdeProjectManager.Instance.SaveAndQuit();
		}

		public void SetUndoBufferSize(string x)
		{
			if (!uint.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint size))
			{
				UndoBufferSizeInput.SetTextWithoutNotify(ArcadePreference.UndoBufferSize.ToString(CultureInfo.InvariantCulture));
				return;
			}
			UndoBufferSizeInput.SetTextWithoutNotify(size.ToString(CultureInfo.InvariantCulture));
			ArcadePreference.UndoBufferSize = size;
			SavePreferences();
			AdeCommandManager.Instance.SetBufferSize(size);
		}

		// Visual-only delay = 画面延迟补偿 + (if enabled) the device's measured output latency.
		public void ApplyDisplayDelay()
		{
			ArcGameplayManager.Instance.DisplayDelay = ArcadePreference.DisplayDelay
				+ (ArcadePreference.AutoOutputLatency ? Arcade.Audio.BassAudio.OutputLatencyMs : 0);
		}

		public void SetGlobalAudioOffset(string x)
		{
			if (!int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out int offset))
			{
				GlobalAudioOffsetInput.SetTextWithoutNotify(ArcadePreference.GlobalAudioOffset.ToString(CultureInfo.InvariantCulture));
				return;
			}
			GlobalAudioOffsetInput.SetTextWithoutNotify(offset.ToString(CultureInfo.InvariantCulture));
			ArcadePreference.GlobalAudioOffset = offset;
			SavePreferences();
			ArcGameplayManager.Instance.GlobalAudioOffset = offset;
		}

		private void OnVelocityEdited(float value)
		{
			ArcTimingManager.Instance.SettingVelocity = Mathf.RoundToInt(value * 30);
		}


		internal static ArcadePreference ReadPreferences()
		{
			try
			{
				return JsonConvert.DeserializeObject<ArcadePreference>(AdeSettings.GetString("ArcadeComposeManagerPreference", ""))
					?? new ArcadePreference();
			}
			catch (JsonException)
			{
				return new ArcadePreference();
			}
		}

		public void LoadPreferences()
		{
			try
			{
				ArcadePreference = ReadPreferences();
			}
			catch (Exception)
			{
				ArcadePreference = new ArcadePreference();
			}
			finally
			{
				if (string.IsNullOrEmpty(ArcadePreference.ScreenResolution))
					ArcadePreference.ScreenResolution = AdeScreenResolution.GetDefaultResolution(
						Screen.mainWindowDisplayInfo.workArea, AdeScreenResolution.ScaleFactor);
				if (ArcadePreference.Velocity < 30)
				{
					ArcadePreference.Velocity = 30;
				}
				if (ArcadePreference.Velocity > 195)
				{
					ArcadePreference.Velocity = 195;
				}
				ArcTimingManager.Instance.SettingVelocity = ArcadePreference.Velocity;
				ArcGameplayManager.Instance.Auto = ArcadePreference.Auto;
				AdeProjectManager.Instance.SaveMode.text = ArcadePreference.ChartSortMode == Gameplay.Chart.ChartSortMode.Timing ? "按时间" : "按类别";
				UpdateAutoButton();
				if (ArcadePreference.AgreedUserAgreementVersion < ArcadeUserAgreementDialogContent.CurrentUserAgreementVersion)
				{
					ArcadeUserAgreementDialogContent.Instance.OpenDialog();
				}
				UndoBufferSizeInput.SetTextWithoutNotify($"{ArcadePreference.UndoBufferSize.ToString(CultureInfo.InvariantCulture)}");
				AdeCommandManager.Instance.bufferSize = ArcadePreference.UndoBufferSize;
				GlobalAudioOffsetInput.SetTextWithoutNotify($"{ArcadePreference.GlobalAudioOffset.ToString(CultureInfo.InvariantCulture)}");
				ArcGameplayManager.Instance.GlobalAudioOffset = ArcadePreference.GlobalAudioOffset;
				ApplyDisplayDelay();
				bool resolutionHit = false;
				for (int i = 0; i < ResolutionDropdown.options.Count; i++)
				{
					Dropdown.OptionData options = ResolutionDropdown.options[i];
					if (options.text == ArcadePreference.ScreenResolution)
					{
						ResolutionDropdown.SetValueWithoutNotify(i);
						resolutionHit = true;
					}
				}
				if (!resolutionHit)
				{
					ArcadePreference.ScreenResolution = ResolutionDropdown.options[ResolutionDropdown.value].text;
				}
				ResolutionDropdown.interactable = !ArcadePreference.Fullscreen;
				FullscreenToggle.SetIsOnWithoutNotify(ArcadePreference.Fullscreen);
				if (!AdeWindowState.WasRestored(ArcadePreference.ScreenResolution, ArcadePreference.Fullscreen))
					SetResolution(ArcadePreference.ScreenResolution, ArcadePreference.Fullscreen);
				bool targetFramerateHit = false;
				for (int i = 0; i < TargetFramerateDropdown.options.Count; i++)
				{
					Dropdown.OptionData options = TargetFramerateDropdown.options[i];
					if (options.text == ArcadePreference.TargetFrameRate.ToString(CultureInfo.InvariantCulture))
					{
						TargetFramerateDropdown.SetValueWithoutNotify(i);
						targetFramerateHit = true;
					}
				}
				if (!targetFramerateHit)
				{
					ArcadePreference.TargetFrameRate = -1;
				}
				SetTargetFramerate(ArcadePreference.TargetFrameRate);
				PlaybackSyncToggle.SetIsOnWithoutNotify(ArcadePreference.PlaybackSync);
				ArcGameplayManager.Instance.EnablePlaybackSync = ArcadePreference.PlaybackSync;
			}
		}
		public void SavePreferences()
		{
			ArcadePreference.Velocity = ArcTimingManager.Instance.SettingVelocity;
			ArcadePreference.Auto = ArcGameplayManager.Instance.Auto;
			AdeSettings.SetString("ArcadeComposeManagerPreference", JsonConvert.SerializeObject(ArcadePreference));
		}

		public void SetGlowSliderKnob(Sprite sprite)
		{
			if (TimingSliderHandle.sprite == GlowSliderSprite)
			{
				TimingSliderHandle.sprite = sprite;
			}
			GlowSliderSprite = sprite;
		}

		public void SetPauseSprite(Sprite sprite)
		{
			if (PauseButtonImage.sprite == PausePause)
			{
				PauseButtonImage.sprite = sprite;
			}
			PausePause = sprite;
		}
		public void SetPlaySprite(Sprite sprite)
		{
			if (PauseButtonImage.sprite == PausePlay)
			{
				PauseButtonImage.sprite = sprite;
			}
			PausePlay = sprite;
		}
		public void SetPausePressedSprite(Sprite sprite)
		{
			if (PauseButton.spriteState.pressedSprite == PausePausePressed)
			{
				PauseButton.spriteState = new SpriteState { pressedSprite = sprite };
			}
			PausePausePressed = sprite;
		}
		public void SetPlayPressedSprite(Sprite sprite)
		{
			if (PauseButton.spriteState.pressedSprite == PausePlayPressed)
			{
				PauseButton.spriteState = new SpriteState { pressedSprite = sprite };
			}
			PausePlayPressed = sprite;
		}
		private void OnApplicationQuit()
		{
			Debug.Log("saving main setting when exit...");
			SavePreferences();
			Debug.Log("saved main setting when exit");
		}
		public void OpenLogFile()
		{
			Util.Shell.FileBrowser.OpenExplorer(Application.consoleLogPath);
		}

		public void UpdateResolution()
		{
			if (ResolutionDropdown && ResolutionDropdown.captionText)
			{
				float scale = AdeScreenResolution.ScaleFactor;
				int width = Mathf.RoundToInt(Screen.width / scale);
				int height = Mathf.RoundToInt(Screen.height / scale);
				ResolutionDropdown.captionText.text = $"{width}x{height}";
			}
			var cameraManager = ArcCameraManager.Instance;
			if (GameplayCamera && cameraManager)
			{
				modeSwitchMotions.Complete();
				GameplayViewRect = IsEditorMode ? EditorModeGameplayCameraRect : new Rect(0, 0, 1, 1);
				cameraManager.ResetCamera();
			}
		}
	}
}
