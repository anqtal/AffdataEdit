using System.IO;
using System;
using Arcade.Audio;
using Arcade.Compose.Feature;
using Arcade.Gameplay;
using Arcade.Gameplay.Chart;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Arcade.Compose
{
    internal sealed class AdeFullPlayback : MonoBehaviour
    {
        internal const float PrepareAt = AdeShutterManager.CloseDuration + 2;
        internal const float OpenAt = PrepareAt + 1;
        internal const float StartAt = OpenAt + AdeShutterManager.OpenDuration;
        internal const float CloseAtEnd = 50f / 60 + 2 + .3f;
        internal const float ReopenAtEnd = CloseAtEnd + AdeShutterManager.CloseDuration + .6f;
        private enum Stage { Idle, Intro, Song, Result }
        private Stage stage;
        internal bool Active => stage != Stage.Idle;
        internal bool InTransition => stage == Stage.Intro || stage == Stage.Result;

        private ArcadeComposeManager compose;
        private ArcGameplayManager game;
        private FullPlaybackView view;
        private BassClip confirm, clear, fail;
        private double origin;
        private bool prepared, started, returned, firstCue, closeCue, openCue;
        private ArcChart chart;
        private long chartEnd, lastHit;
        private double? finishStartedAt;
        private bool finishVisible;
        private float visualDelay;

        private void Start()
        {
            compose = ArcadeComposeManager.Instance;
            game = compose.GameplayManager;
            var auto = compose.AutoButton.transform;
            var icon = AdeUiKit.CreateIconButton(auto.parent, "FullPlayback", "FullPlayback", Begin);
            icon.transform.parent.SetSiblingIndex(auto.GetSiblingIndex() + 1);
            AdeUiTheme.Refresh();
        }

        internal void Begin()
        {
            var project = AdeProjectManager.Instance;
            if (Active || game.Exporting || !compose.IsEditorMode || compose.SwitchingMode) return;
            if (!game.IsLoaded || project.IsLoading) { AdeToast.Instance.Show("请先加载谱面"); return; }
            if (AdeOperationManager.Instance.HasOngoingOperation)
            { AdeToast.Instance.Show("请先结束当前操作"); return; }
            if (view == null) view = new FullPlaybackView(transform);
            EnsureAudio();
            game.Pause();
            BassAudio.StopPresentationSounds();
            chart = game.Chart;
            (chartEnd, lastHit) = chart.GetPlaybackEndTimes();
            if (chartEnd == 0) chartEnd = (long)game.Length - game.ChartAudioOffset - game.GlobalAudioOffset;
            finishStartedAt = null;
            finishVisible = false;
            prepared = started = returned = firstCue = closeCue = openCue = false;
            view.Begin(project);
            stage = Stage.Intro;
            // Give negative visual compensation room before the first sample is played.
            visualDelay = game.DisplayDelay / 1000f;
            origin = BassAudio.Clock - Mathf.Min(0, visualDelay);
            LateUpdate();
        }

        private void EnsureAudio()
        {
            if (!confirm)
            {
                string folder = Path.Combine(Application.streamingAssetsPath, "Audio");
                confirm = BassClip.Load(Path.Combine(folder, "song_confirm.wav"));
                clear = BassClip.Load(Path.Combine(folder, "track_pure.wav"));
                fail = BassClip.Load(Path.Combine(folder, "track_fail.wav"));
            }
        }

        internal void AddExportCues(PreviewAudioMix mix, int intro, int? result)
        {
            EnsureAudio();
            var shutter = AdeShutterManager.Instance;
            mix.Presentation(confirm, intro);
            mix.Presentation(shutter.CloseAudio, intro);
            mix.Presentation(shutter.OpenAudio, intro + Mathf.RoundToInt(OpenAt * 1000));
            if (!result.HasValue) return;
            mix.Presentation(clear, result.Value);
            mix.Presentation(shutter.CloseAudio, result.Value + Mathf.RoundToInt(CloseAtEnd * 1000));
            mix.Presentation(shutter.OpenAudio, result.Value + Mathf.RoundToInt(ReopenAtEnd * 1000));
        }

        private void LateUpdate()
        {
            if (!Active) return;
            if (game.Chart != chart || AdeProjectManager.Instance.IsLoading ||
                (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame))
            {
                CancelAndReturn();
                return;
            }
            double now = BassAudio.Clock;
            if (stage == Stage.Song)
            {
                if (!game.IsPlaying) return;
                float speed = ArcAudioManager.Instance.PlayBackSpeed;
                UpdateLastJudgement(now);
                if (!compose.ArcadePreference.FullPlaybackResult || lastHit == long.MinValue)
                {
                    if (game.ChartTiming >= chartEnd + 3000 && game.AudioTiming >= game.Length)
                    {
                        game.Stop();
                        compose.Pause();
                    }
                    return;
                }
                float sinceEnd = (game.SoundChartTiming - chartEnd) / (1000 * speed);
                ArcAudioManager.Instance.SetSongGain(1 - sinceEnd / 2);
                visualDelay = game.DisplayDelay / 1000f;
                float resultTime = (game.SoundChartTiming - chartEnd - 4000) / (1000 * speed);
                if (resultTime < Mathf.Min(0, visualDelay)) return;
                origin = now - resultTime;
                stage = Stage.Result;
                firstCue = closeCue = openCue = false;
                view.ShowResult(game.Auto);
            }
            float audioTime = (float)(now - origin);
            float visualTime = audioTime - visualDelay;
            if (stage == Stage.Intro) Intro(audioTime, visualTime);
            else if (stage == Stage.Result) End(audioTime, visualTime);
        }

        private void UpdateLastJudgement(double now)
        {
            // ChartTiming already includes the visual compensation used to draw the notes.
            if (!game.Auto || lastHit == long.MinValue || game.ChartTiming < lastHit)
            {
                finishStartedAt = null;
            }
            else if (!finishStartedAt.HasValue)
            {
                finishStartedAt = now;
                view.ShowLastJudgement(compose.ArcadePreference.FullPlaybackRecallEffect);
                finishVisible = true;
            }

            if (!finishVisible) return;
            if (finishStartedAt.HasValue && now - finishStartedAt.Value < 1)
                view.LastJudgement((float)(now - finishStartedAt.Value));
            else
            {
                view.Hide();
                finishVisible = false;
            }
        }

        private static void Cue(ref bool fired, float time, float at, BassClip clip)
        {
            if (fired || time < at) return;
            fired = true;
            BassAudio.PlayOneShot(clip, BassAudio.Bus.Presentation);
        }

        private void Intro(float audioTime, float visualTime)
        {
            var shutter = AdeShutterManager.Instance;
            Cue(ref firstCue, audioTime, 0, confirm);
            Cue(ref closeCue, audioTime, 0, shutter.CloseAudio);
            Cue(ref openCue, audioTime, OpenAt, shutter.OpenAudio);
            if (!prepared && Mathf.Max(audioTime, visualTime) >= PrepareAt)
            {
                prepared = true;
                compose.EnterPlayer(ArcadeComposeManager.HudMode.FullPlayback);
                game.PrepareDelayed();
                ArcCameraManager.Instance.ResetCamera();
                ArcSceneControlManager.Instance.ResetScene();
            }
            view.Intro(visualTime, prepared);
            if (!started && audioTime >= StartAt)
            {
                started = true;
                game.StartPreparedPlayback(Mathf.Max(0, audioTime - StartAt));
            }
            if (started && visualTime >= StartAt)
            {
                view.Hide();
                stage = Stage.Song;
            }
        }

        private void End(float audioTime, float visualTime)
        {
            var shutter = AdeShutterManager.Instance;
            Cue(ref firstCue, audioTime, 0, game.Auto ? clear : fail);
            Cue(ref closeCue, audioTime, CloseAtEnd, shutter.CloseAudio);
            Cue(ref openCue, audioTime, ReopenAtEnd, shutter.OpenAudio);
            view.Ending(visualTime);
            if (!returned && visualTime >= CloseAtEnd + AdeShutterManager.CloseDuration)
            {
                returned = true;
                game.Stop();
                compose.LeavePlayer();
            }
            if (returned && openCue && visualTime >= ReopenAtEnd + AdeShutterManager.OpenDuration) Release();
        }

        internal void Cancel()
        {
            if (!Active) return;
            BassAudio.StopPresentationSounds();
            Release();
        }

        private void Release()
        {
            stage = Stage.Idle;
            view.Hide();
            chart = null;
            ArcAudioManager.Instance.SetSongGain(1);
        }

        private void CancelAndReturn()
        {
            if (!compose.IsEditorMode) compose.Pause();
            else Cancel();
        }

        private void OnDestroy()
        {
            if (Active && ArcAudioManager.Instance) Cancel();
            view?.Dispose();
            if (confirm) Destroy(confirm);
            if (clear) Destroy(clear);
            if (fail) Destroy(fail);
        }
    }
}
