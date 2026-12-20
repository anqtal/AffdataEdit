using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Arcade.Audio;

namespace Arcade.Compose.Feature
{
    // Judgement reports the authored millisecond, even when several sounds cross in one video frame.
    internal sealed class PreviewAudioMix
    {
        internal const int Rate = 48000;
        internal static PreviewAudioMix Current;
        private readonly int origin;
        private readonly Dictionary<BassClip, string> files = new Dictionary<BassClip, string>();
        private readonly List<Cue> cues = new List<Cue>();
        private readonly string directory;
        internal readonly string Music;
        internal readonly float MusicGain;
        internal readonly int MusicAt;
        internal readonly int? FadeAt;
        internal readonly long SampleLimit;
        private sealed class Cue
        {
            internal long Start;
            internal string File;
            internal BassClip Clip;
            internal float Gain;
            internal int Dedup;
        }

        internal PreviewAudioMix(string directory, BassClip music, int chartOffset, int globalOffset, int musicAt, int? fadeAt, long sampleLimit)
        {
            this.directory = directory;
            MusicAt = musicAt;
            FadeAt = fadeAt;
            SampleLimit = sampleLimit;
            origin = checked(musicAt + chartOffset + globalOffset);
            Music = FileFor(music);
            MusicGain = BassAudio.MusicVolume;
        }

        private string FileFor(BassClip clip)
        {
            if (files.TryGetValue(clip, out var path)) return path;
            path = clip.FilePath;
            if (path == null)
            {
                path = Path.Combine(directory, "clip-" + files.Count);
                File.WriteAllBytes(path, clip.Bytes);
            }
            files.Add(clip, path);
            return path;
        }

        internal static void Add(BassClip clip, BassAudio.Bus bus, int timing, bool arc = false)
        {
            var mix = Current;
            if (mix == null || !clip) return;
            float gain = bus == BassAudio.Bus.Guide ? BassAudio.GuideVolume
                : bus == BassAudio.Bus.ChartSfx ? BassAudio.MusicVolume : BassAudio.EffectVolume;
            if (gain <= 0) return;
            mix.cues.Add(new Cue {
                Start = ((long)mix.origin + timing) * (Rate / 1000),
                Clip = clip, Gain = gain,
                Dedup = bus == BassAudio.Bus.Effect ? (arc ? 2 : 1) : 0
            });
        }

        internal void Presentation(BassClip clip, int ms)
        {
            if (clip && MusicGain > 0)
                cues.Add(new Cue { Start = (long)ms * (Rate / 1000), Clip = clip, Gain = MusicGain });
        }

        // Snapshot memory-backed skin and chart samples on Unity's thread before starting the worker.
        internal void PrepareSamples()
        {
            foreach (var cue in cues)
            {
                cue.File = FileFor(cue.Clip);
                cue.Clip = null;
            }
        }

        // Called on a worker after capture stops. Stream bounded blocks straight into the final mux.
        internal void WriteHits(Stream stream, long frames, string encoder, CancellationToken token)
        {
            var samples = new Dictionary<string, float[]>();
            var kept = new List<Cue>();
            var previous = new long[] { long.MinValue / 2, long.MinValue / 2, long.MinValue / 2 };
            cues.Sort((a, b) => a.Start.CompareTo(b.Start));
            foreach (var cue in cues)
            {
                token.ThrowIfCancellationRequested();
                if (cue.Start >= frames) break;
                if (cue.Dedup != 0 && cue.Start - previous[cue.Dedup] <= Rate / 100) continue;
                previous[cue.Dedup] = cue.Start;
                if (!samples.ContainsKey(cue.File))
                {
                    string pcm = Path.Combine(directory, "sample.f32");
                    PreviewEncoder.Run(encoder, "-i " + PreviewEncoder.Quote(cue.File)
                        + " -map 0:a:0 -ar 48000 -ac 2 -f f32le " + PreviewEncoder.Quote(pcm), token);
                    var bytes = File.ReadAllBytes(pcm);
                    var data = new float[bytes.Length / sizeof(float)];
                    Buffer.BlockCopy(bytes, 0, data, 0, bytes.Length);
                    samples.Add(cue.File, data);
                }
                kept.Add(cue);
            }
            const int block = 8192;
            var mixed = new float[block * 2];
            var output = new byte[mixed.Length * sizeof(float)];
            var active = new List<Cue>();
            int next = 0;
            for (long pos = 0; pos < frames; pos += block)
            {
                token.ThrowIfCancellationRequested();
                int count = (int)Math.Min(block, frames - pos);
                Array.Clear(mixed, 0, count * 2);
                while (next < kept.Count && kept[next].Start < pos + count) active.Add(kept[next++]);
                for (int i = active.Count - 1; i >= 0; i--)
                {
                    var cue = active[i];
                    var data = samples[cue.File];
                    long end = cue.Start + data.Length / 2;
                    long first = Math.Max(pos, cue.Start), last = Math.Min(pos + count, end);
                    if (last > first)
                    {
                        int src = checked((int)(first - cue.Start) * 2), dst = (int)(first - pos) * 2;
                        int stop = dst + (int)(last - first) * 2;
                        while (dst < stop) mixed[dst++] += data[src++] * cue.Gain;
                    }
                    if (end <= pos + count) active.RemoveAt(i);
                }
                int length = count * 2 * sizeof(float);
                Buffer.BlockCopy(mixed, 0, output, 0, length);
                stream.Write(output, 0, length);
            }
        }
    }
}
