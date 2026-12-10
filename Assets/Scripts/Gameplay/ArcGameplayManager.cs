using Arcade.Audio;
using UnityEngine;
using Arcade.Gameplay.Chart;
using UnityEngine.Events;
using Arcade.Gameplay.Events;

namespace Arcade.Gameplay
{
	namespace Events
	{
		public class OnMusicFinishedEvent : UnityEvent
		{

		}
	}

	public class ArcGameplayManager : MonoBehaviour
	{
		public uint SelectionLayerMask;

		public static ArcGameplayManager Instance { get; private set; }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetStaticState() => Instance = null;

		public ShaderVariantCollection Shaders;
		private void Awake()
		{
			Instance = this;
			gameObject.AddComponent<ArcSlideManager>();
            gameObject.AddComponent<ArcNoteRenderer>();
		}
		private void Start()
		{
			Shaders.WarmUp();
		}

		public bool Auto { get; set; }
		public bool IsPlaying { get; set; }
        internal bool Exporting { get; set; }
        internal float ExportSeconds { get; private set; }
        internal void SetExportFrame(int frame, int manualDelay, int musicAt = 3000)
        {
            // Device buffers and the preview speed affect live output only.
            ExportSeconds = Mathf.Max(0, frame / 60f + (3000 - musicAt) / 1000f);
            audioTiming = (float)(frame / 60.0 - (musicAt + (double)GlobalAudioOffset + manualDelay) / 1000.0);
        }
		// Explicit seeks invalidate click cycling; normal playback advances without changing this.
		public uint SeekVersion { get; private set; }
		private float audioTiming;
		public int AudioTiming
		{
			get
			{
				return Mathf.RoundToInt(audioTiming * 1000);
			}
			set
			{
				SeekVersion++;
                float previousTiming = AudioTimingWithoutGlobalOffset;
				audioTiming = value / 1000f;
                var audio = ArcAudioManager.Instance;
                float transportTiming = AudioTimingWithoutGlobalOffset;
                if (IsPlaying && audio.Clip && (transportTiming < 0 || audio.StartScheduled ||
                    transportTiming >= audio.Clip.length || previousTiming >= audio.Clip.length))
                    Play();
                else
                    audio.Timing = Mathf.Max(0, transportTiming);
                lastDspTime = BassAudio.Clock;
			}
		}
		private float AudioTimingWithoutGlobalOffset
		{
			get
			{
				return audioTiming + (GlobalAudioOffset + DisplayDelayChart) / 1000f;
			}
			set
			{
				audioTiming = value - (GlobalAudioOffset + DisplayDelayChart) / 1000f;
			}
		}
		public int ChartAudioOffset { get; set; }
		public int GlobalAudioOffset { get; set; }
		// Visual-only delay in real ms (画面延迟补偿 + measured output latency): notes are drawn this much
		// later than the music, while hit sounds keep firing on the music's time (SoundChartTiming).
		public int DisplayDelay { get; set; }
		// In chart time: the timeline runs at the playback speed.
		public int DisplayDelayChart => Exporting ? Arcade.Compose.ArcadeComposeManager.Instance.ArcadePreference.DisplayDelay : Mathf.RoundToInt(DisplayDelay * (ArcAudioManager.Instance ? ArcAudioManager.Instance.PlayBackSpeed : 1));
		// Chart time to trigger hit sounds at: the drawn time plus the visual delay, so sounds stay on the music.
		public int SoundChartTiming => ChartTiming + DisplayDelayChart;
		public int ChartTiming
		{
			get
			{
				return AudioTiming - ChartAudioOffset;
			}
			set
			{
				AudioTiming = value + ChartAudioOffset;
			}
		}
		public int Length { get; private set; }
        private long? playerChartEnd;
        internal long ProgressLength => playerChartEnd ?? Length;

        internal void SetPlayerTimeline(bool player)
        {
            playerChartEnd = null;
            if (player && Chart != null && ArcScoreManager.Instance.HasScoringNotes(Chart))
                playerChartEnd = Chart.GetPlaybackEndTimes().End;
        }

		public int AllBeginChartTiming
		{
			get
			{
				return -ChartAudioOffset;
			}
		}
		public int AllEndChartTiming
		{
			get
			{
				return Length - ChartAudioOffset;
			}
		}
		public bool IsLoaded
		{
			get
			{
				return Chart != null;
			}
		}

		public UnityEvent OnChartLoad = new UnityEvent();
		[System.NonSerialized]
		public OnMusicFinishedEvent OnMusicFinished = new OnMusicFinishedEvent();
		public ArcChart Chart { get; set; }

		public float TimingPointDensityFactor
		{
			get
			{
				return Chart.TimingPointDensityFactor;
			}
		}

		public bool EnablePlaybackSync = false;

		private double lastDspTime = 0;
		private double deltaDspTime = 0;

		// Playback sync corrects drift only. The music's reported position (from the BASS_FX tempo
		// stream, used even at 100%) trails what is heard, so the gap between the clock and that
		// position is measured once after playback starts and kept, instead of snapping to it.
		private const int SyncCalibrationSamples = 12;
		// SyncRate 20/s removes about 95% of any drift within 150 ms.
		private const float SyncDeadZone = .003f, SyncResnap = .25f, SyncRate = 20f;
		private float syncBaseline, syncSum, lastSyncPosition = -1, syncSpeed;
		private int syncSamples;
		private uint syncSeekVersion, syncVoiceVersion;
		private bool syncWasPlaying;

		private void ResetPlaybackSync()
		{
			syncSamples = 0;
			syncSum = 0;
			lastSyncPosition = -1;
		}

		private void Update()
		{
			if (Exporting) return;
			double now = BassAudio.Clock;
			AdvancePlaybackClock(now, IsPlaying ? ArcAudioManager.Instance.PlayBackSpeed : 1);
			if (IsPlaying)
			{
				float playBackSpeed = ArcAudioManager.Instance.PlayBackSpeed;
				uint voiceVersion = ArcAudioManager.Instance.VoiceVersion;
				if (!syncWasPlaying || syncSeekVersion != SeekVersion || syncSpeed != playBackSpeed || syncVoiceVersion != voiceVersion) ResetPlaybackSync();
				syncSeekVersion = SeekVersion;
				syncVoiceVersion = voiceVersion;
				syncSpeed = playBackSpeed;
				var clip = ArcAudioManager.Instance.Clip;
				if (EnablePlaybackSync && clip && AudioTimingWithoutGlobalOffset < clip.length) SyncToMusic();
			}
			syncWasPlaying = IsPlaying;
			if (AudioTiming > Length && AudioTiming > ProgressLength && !(Arcade.Compose.ArcadeComposeManager.Instance?.FullPlayback?.Active ?? false))
			{
				OnMusicFinished.Invoke();
				Stop();
			}
		}

        private void AdvancePlaybackClock(double now, float speed)
        {
            deltaDspTime = System.Math.Max(0, now - lastDspTime);
            lastDspTime = now;
            if (IsPlaying) audioTiming += (float)deltaDspTime * speed;
        }

        // Preserve the music/sound clock across rate changes. DisplayDelayChart changes with
        // speed, so preserving only the drawn time would jump hit sounds backwards/forwards.
        internal float CapturePlaybackTransition(float previousSpeed, double now)
        {
            AdvancePlaybackClock(now, previousSpeed);
            return audioTiming + (GlobalAudioOffset + Mathf.RoundToInt(DisplayDelay * previousSpeed)) / 1000f;
        }

        internal void CompletePlaybackTransition(float transportTiming, double now)
        {
            if (IsPlaying) AudioTimingWithoutGlobalOffset = transportTiming;
            // Buffer preparation and seeking happened while music was paused. Do not advance
            // the chart through that wall time, or every switch accumulates a phase error.
            lastDspTime = now;
            ResetPlaybackSync();
        }
		private void SyncToMusic()
		{
			float position = ArcAudioManager.Instance.Timing;
			// Wait for the music to start; sample only fresh positions, since BASS updates them in steps.
			if (position <= 0 || deltaDspTime <= 0 || position == lastSyncPosition) return;
			lastSyncPosition = position;
			float gap = AudioTimingWithoutGlobalOffset - position;
			if (syncSamples < SyncCalibrationSamples)
			{
				syncSum += gap;
				if (++syncSamples == SyncCalibrationSamples) syncBaseline = syncSum / SyncCalibrationSamples;
				return;
			}
			float drift = gap - syncBaseline;
			// A large jump means the music stalled or skipped: follow it at once, keeping the baseline.
			if (Mathf.Abs(drift) > SyncResnap) AudioTimingWithoutGlobalOffset = position + syncBaseline;
			else if (Mathf.Abs(drift) > SyncDeadZone)
				AudioTimingWithoutGlobalOffset -= drift * Mathf.Min(1, (float)deltaDspTime * SyncRate);
		}

		public bool Load(ArcChart chart, BassClip audio)
		{
			if (audio == null || chart == null) return false;

			Clean();
			Chart = chart;
			Length = (int)(audio.length * 1000);
			ChartAudioOffset = chart.AudioOffset;

			ArcCameraManager.Instance.ResetCamera();
			ArcAudioManager.Instance.Load(audio);
			ArcTimingManager.Instance.Load(chart.Timings, chart.TimingGroups);
			ArcTapNoteManager.Instance.Load(chart.Taps);
			ArcHoldNoteManager.Instance.Load(chart.Holds);
			ArcArcManager.Instance.Load(chart.Arcs);
			ArcSlideManager.Instance.Load(chart.Slides);
			ArcCameraManager.Instance.Load(chart.Cameras);
			ArcSceneControlManager.Instance.Load(chart.SceneControl);

            var compose = Arcade.Compose.ArcadeComposeManager.Instance;
            SetPlayerTimeline(compose && !compose.IsEditorMode);
			OnChartLoad.Invoke();
			return true;
		}
		public void Clean()
		{
            BassAudio.StopChartSounds();
            ArcNoteRenderer.Instance?.ReleaseChartMemory();
            ArcAudioManager.Instance.ReleaseVoice();
			AudioTiming = 0;
			ArcTimingManager.Instance.Clean();
			ArcTapNoteManager.Instance.Clean();
			ArcHoldNoteManager.Instance.Clean();
			ArcArcManager.Instance.Clean();
			ArcSlideManager.Instance.Clean();
			ArcCameraManager.Instance.Clean();
			ArcSceneControlManager.Instance.Clean();
            ArcEffectManager.Instance?.ReleaseChartMemory();
            playerChartEnd = null;
			Chart = null;
			Length = 0;
		}

        private uint judgementSeekVersion;
        public void ResetJudge() => ResetJudge(false);

        internal void ResetJudge(bool afterScroll)
		{
            // Editing rebuilds visual judgement, but does not rewind the music.
            bool resetSound = afterScroll || !IsPlaying || judgementSeekVersion != SeekVersion;
            judgementSeekVersion = SeekVersion;
            int soundNow = SoundChartTiming;
            int? soundStart = resetSound ? soundNow : (int?)null;
            if (ArcTapNoteManager.Instance) ArcTapNoteManager.Instance.ResetJudgement(soundStart);
            if (ArcArcManager.Instance) ArcArcManager.Instance.ResetJudgement(soundStart);
            if (resetSound && ArcEffectManager.Instance) ArcEffectManager.Instance.ResetHitSoundDeduplication();
            ArcLongNoteEffect.ResetAll();
			if (ArcSlideManager.Instance)
            {
                if (resetSound)
                {
                    ArcSlideManager.Instance.ResetFeedback();
                    if (afterScroll || IsPlaying) ArcSlideManager.Instance.ResumeSoundFrom(soundNow);
                }
                else ArcSlideManager.Instance.ResetVisualFeedback();
            }
			if (Chart != null)
			{
				// Visual and audio judgement follows the screen, including an unconfirmed gesture;
                // the chart itself stays at the last committed revision for saving.
                bool preview = Compose.Command.AdeCommandManager.Instance?.HasNotePreview == true;
				foreach (var t in preview && ArcArcManager.Instance ? ArcArcManager.Instance.Arcs : Chart.Arcs)
				{
					foreach (var a in t.ArcTaps) { a.Judged = false; }
                    ResetLongNote(t);
                    if (resetSound && t.CreationPreviewSoundTiming.HasValue) t.CreationPreviewSoundTiming = soundNow;
					if (t.ConvertedVariousSizedArctap != null)
					{
						t.ConvertedVariousSizedArctap.Judged = false;
					}
				};
                foreach (var t in preview && ArcHoldNoteManager.Instance ? ArcHoldNoteManager.Instance.Holds : Chart.Holds) ResetLongNote(t);
				foreach (var t in preview && ArcTapNoteManager.Instance ? ArcTapNoteManager.Instance.Taps : Chart.Taps) { t.Judged = false; };
			}
            void ResetLongNote(ArcLongNote note)
            {
                note.Judged = note.Judging = false;
                if (resetSound || note.Timing > soundNow)
                {
                    note.AudioPlayed = note.Timing < soundNow;
                    note.ShouldPlayAudio = !note.AudioPlayed;
                }
            }
		}
		public void PlayDelayed()
		{
			PrepareDelayed();
			StartPreparedPlayback(0);
		}

		internal void StartPreparedPlayback(float secondsLate)
		{
			AudioTimingWithoutGlobalOffset = -3 + secondsLate * ArcAudioManager.Instance.PlayBackSpeed;
			Play();
		}

		internal void PrepareDelayed()
		{
			SeekVersion++;
			AudioTimingWithoutGlobalOffset = -3f;
			ArcAudioManager.Instance.Stop();
			ArcAudioManager.Instance.Timing = 0;
			IsPlaying = false;
			ResetJudge();
		}

		public void Play()
		{
			var audio = ArcAudioManager.Instance;
			float transportTiming = AudioTimingWithoutGlobalOffset;
			if (transportTiming < 0)
			{
				audio.Stop();
				audio.Timing = 0;
				audio.PlayDelayed(-transportTiming / audio.PlayBackSpeed);
			}
			else
			{
				audio.Timing = transportTiming;
				if (audio.Clip && transportTiming < audio.Clip.length) audio.Play();
				else audio.Pause();
			}
			// Seeking and starting the stream can prepare buffers synchronously.
			lastDspTime = BassAudio.Clock;
			IsPlaying = true;
		}
		public void Pause()
		{
            Pause(true);
		}
        public void Pause(bool resetJudge)
		{
            BassAudio.StopChartSounds();
			ArcAudioManager.Instance.Pause();
			IsPlaying = false;
			if (resetJudge) ResetJudge();
		}
		public void Stop()
		{
            BassAudio.StopChartSounds();
			SeekVersion++;
			audioTiming = 0;
			ArcAudioManager.Instance.Pause();
			ArcAudioManager.Instance.Timing = 0;
			IsPlaying = false;
			ResetJudge();
		}


	}
}

