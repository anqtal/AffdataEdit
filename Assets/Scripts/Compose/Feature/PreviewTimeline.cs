using System;
using Arcade.Gameplay;
using UnityEngine;
using HudMode = Arcade.Compose.ArcadeComposeManager.HudMode;

namespace Arcade.Compose.Feature
{
    internal enum PreviewMode { FullPlayback, Segment }

    internal sealed class PreviewTimeline
    {
        private const double FrameMs = 1000d / 60;
        internal readonly int MusicAt, Frames, IntroAt, LastHitAt;
        internal readonly int? ResultAt, FadeAt;
        internal readonly long SampleLimit;
        internal readonly PreviewMode Mode;
        private readonly int delay;

        internal PreviewTimeline(PreviewMode mode, ArcGameplayManager game, int delay, int first, int second)
        {
            Mode = mode;
            this.delay = delay;
            MusicAt = 3000;
            SampleLimit = long.MaxValue;
            if (mode == PreviewMode.Segment)
            {
                var (start, end) = AdeSongListExporter.AudioRange(first, second, game.ChartAudioOffset);
                if (end > game.Length) throw new ArgumentException("片段终点超过音频长度，请重新选择。");
                MusicAt = -start;
                Frames = FramesFor(end - start);
                SampleLimit = (long)(end - start) * 48;
                return;
            }
            // The export starts on black, 200 ms before the shutter and its confirm/close cues.
            IntroAt = 200 + Math.Max(0, -delay);
            MusicAt += IntroAt + Mathf.RoundToInt(AdeFullPlayback.StartAt * 1000);
            long chartOrigin = (long)MusicAt + game.ChartAudioOffset + game.GlobalAudioOffset;
            var (chartEnd, lastHit) = game.Chart.GetPlaybackEndTimes();
            if (chartEnd == 0) chartEnd = game.Length - game.ChartAudioOffset - game.GlobalAudioOffset;
            LastHitAt = lastHit == long.MinValue ? int.MaxValue : checked((int)(chartOrigin + lastHit + delay));
            if (lastHit != long.MinValue && ArcadeComposeManager.Instance.ArcadePreference.FullPlaybackResult)
            {
                FadeAt = checked((int)(chartEnd + game.ChartAudioOffset + game.GlobalAudioOffset));
                ResultAt = checked(MusicAt + FadeAt.Value + 4000);
                Frames = FramesFor(ResultAt.Value + Math.Max(0, delay) +
                    Mathf.CeilToInt((AdeFullPlayback.ReopenAtEnd + AdeShutterManager.OpenDuration) * 1000));
            }
            else Frames = FramesFor(Math.Max(chartOrigin + chartEnd + 3000, chartOrigin - game.ChartAudioOffset + game.Length) + delay);
        }

        private static int FramesFor(long ms) => Math.Max(1, checked((int)((ms * 60 + 999) / 1000)));

        internal void SetFullPlaybackFrame(PreviewCaptureView capture, ArcGameplayManager game, int frame, int editorPosition)
        {
            var view = capture.Presentation;
            float ms = (float)(frame * FrameMs);
            float intro = (ms - IntroAt - delay) / 1000;
            float result = (ms - ResultAt.GetValueOrDefault() - delay) / 1000;
            bool prepared = Math.Max(intro, (ms - IntroAt) / 1000) >= AdeFullPlayback.PrepareAt;
            bool returned = ResultAt.HasValue && result >= AdeFullPlayback.CloseAtEnd + AdeShutterManager.CloseDuration;
            capture.SetView(prepared && !returned ? HudMode.FullPlayback : HudMode.Editor);
            if (!prepared || returned)
            {
                if (frame == 0 || game.IsPlaying)
                {
                    game.IsPlaying = false;
                    game.AudioTiming = returned ? 0 : editorPosition;
                    game.ResetJudge(afterScroll: true);
                }
            }
            else
            {
                game.SetExportFrame(frame, delay, MusicAt);
                if (!game.IsPlaying)
                {
                    game.IsPlaying = true;
                    game.ResetJudge(afterScroll: true);
                }
            }
            if (intro < AdeFullPlayback.StartAt)
                view.Intro(intro, prepared);
            else if (ResultAt.HasValue && ms >= ResultAt.Value + Math.Min(0, delay))
            {
                if ((float)((frame - 1) * FrameMs) < ResultAt.Value + Math.Min(0, delay)) view.ShowResult(true);
                view.Ending(result);
            }
            else if (ms >= LastHitAt && ms < LastHitAt + 1000L)
            {
                if ((float)((frame - 1) * FrameMs) < LastHitAt)
                    view.ShowLastJudgement(ArcadeComposeManager.Instance.ArcadePreference.FullPlaybackRecallEffect);
                view.LastJudgement((ms - LastHitAt) / 1000);
            }
            else view.Hide();
        }
    }
}
