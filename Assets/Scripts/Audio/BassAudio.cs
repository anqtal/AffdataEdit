using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UnityEngine;

namespace Arcade.Audio
{
    public sealed class BassAudio : MonoBehaviour
    {
        private static BassAudio instance;
        private static readonly Dictionary<BassClip, int> samples = new Dictionary<BassClip, int>();
        // Voice channel -> bus, so bus volume changes reach playing voices.
        private static readonly Dictionary<int, Bus> voices = new Dictionary<int, Bus>();
        private readonly List<int> finished = new List<int>();
        internal static float DefaultEffectVolume => Arcade.Compose.AdeStorage.PortableDefaults ? .7f : 0f;
        internal static float DefaultGuideVolume => Arcade.Compose.AdeStorage.PortableDefaults ? 0f : 1f;
        private static float musicVolume = .7f, effectVolume = DefaultEffectVolume, guideVolume = DefaultGuideVolume;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            instance = null;
            outputLatencyMs = 0;
            ShuttingDown = null;
            samples.Clear();
            voices.Clear();
            musicVolume = .7f;
            effectVolume = DefaultEffectVolume;
            guideVolume = DefaultGuideVolume;
        }

        internal static event System.Action ShuttingDown;

        public enum Bus { Effect, Music, Guide, ChartSfx, Presentation }
        public static double Clock => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        // Volumes range 0.0-2.0 like AffdataPlay; BASS amplifies above 1.
        public const float MaxVolume = 2;
        public static float MusicVolume { get => musicVolume; set { musicVolume = Mathf.Clamp(value, 0, MaxVolume); Gameplay.ArcAudioManager.Instance?.ApplyVolume(); } }
        public static float EffectVolume { get => effectVolume; set => effectVolume = Mathf.Clamp(value, 0, MaxVolume); }
        public static float GuideVolume { get => guideVolume; set => guideVolume = Mathf.Clamp(value, 0, MaxVolume); }
        private static float Volume(Bus bus) => bus == Bus.Music || bus == Bus.ChartSfx || bus == Bus.Presentation ? musicVolume : bus == Bus.Guide ? guideVolume : effectVolume;

        // Measured delay (ms) from starting a stream to it being heard on this device and output setup. BASS
        // measures it once per start (it varies a little between launches and with the output settings).
        public static int OutputLatencyMs
        {
            get
            {
                // Read from settings at startup; a failing device must not break loading them.
                try { EnsureInitialized(); }
                catch (System.Exception) { return 0; }
                return outputLatencyMs;
            }
        }
        private static int outputLatencyMs;

        // Only native calls run on the worker. Settings and GameObjects stay on
        // Unity's main thread, which also owns adoption and shutdown of this task.
        private static Task<int> openingDevice;

        internal static void PreloadOutputDevice()
        {
            if (instance || openingDevice != null) return;
            uint flags = BassOutputSettings.DeviceFlags;
            int buffer = BassOutputSettings.BufferMilliseconds;
            openingDevice = Task.Run(() =>
            {
                OpenDevice(flags, buffer);
                return BassNative.BASS_GetDevice();
            });
            Application.quitting += ReleaseUnclaimedDevice;
        }

        private static void AdoptOpeningDevice()
        {
            var pending = openingDevice;
            openingDevice = null;
            Application.quitting -= ReleaseUnclaimedDevice;
            int device = pending.GetAwaiter().GetResult();
            // BASS device selection belongs to the calling thread.
            BassNative.Check(BassNative.BASS_SetDevice(device), "select initialized device");
        }

        private static void ReleaseUnclaimedDevice()
        {
            try { AdoptOpeningDevice(); }
            catch (System.Exception error)
            {
                UnityEngine.Debug.LogWarning("Audio device was unavailable at shutdown: " + error.Message);
                return;
            }
            BassNative.BASS_Free();
        }

        private static void OpenDevice(uint flags, int buffer)
        {
            BassOutputSettings.ConfigureDeviceBuffer(buffer);
            // Native state can survive an Editor domain reload. Error 14 means the
            // device is already initialized and can be reused by the new owner.
            if (!BassNative.BASS_Init(-1, 48000, flags | BassNative.DeviceLatency, System.IntPtr.Zero, System.IntPtr.Zero)
                && BassNative.BASS_ErrorGetCode() != 14)
                BassNative.Check(false, "initialize");
        }

        internal static void EnsureInitialized()
        {
            if (instance) return;
            if (openingDevice != null) AdoptOpeningDevice();
            else OpenDevice(BassOutputSettings.DeviceFlags,
                BassOutputSettings.IsWindows ? BassOutputSettings.BufferMilliseconds : 0);
            // Keep silence flowing while editing so the device need not wake on play.
            BassNative.Check(BassNative.BASS_SetConfig(50, 1), "keep audio output active"); // BASS_CONFIG_DEV_NONSTOP
            BassNative.BASS_SetConfig(0, 100); // output buffer in milliseconds
            BassNative.BASS_SetConfig(1, 5);   // update period
            outputLatencyMs = BassNative.BASS_GetInfo(out var info) ? (int)Mathf.Min(info.latency, 1000) : 0;
            var go = new GameObject("BASS Audio");
            instance = go.AddComponent<BassAudio>();
            if (Application.isPlaying) DontDestroyOnLoad(go);
        }

        public static void PlayOneShot(BassClip clip, bool musicBus = false) => PlayOneShot(clip, musicBus ? Bus.Music : Bus.Effect);

        public static void PlayOneShot(BassClip clip, Bus bus)
        {
            if (!clip) return;
            EnsureInitialized();
            if (!samples.TryGetValue(clip, out int sample))
            {
                var bytes = clip.Bytes;
                var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                try { sample = BassNative.BASS_SampleLoad(true, pin.AddrOfPinnedObject(), 0, (uint)bytes.Length, 32, 0x20000); }
                finally { pin.Free(); }
                BassNative.Check(sample != 0, "load hit sample");
                samples.Add(clip, sample);
            }
            int channel = BassNative.BASS_SampleGetChannel(sample, false);
            BassNative.Check(channel != 0, "sample voice");
            BassNative.Check(BassNative.BASS_ChannelSetAttribute(channel, 2, Volume(bus)), "sample volume");
            BassNative.Check(BassNative.BASS_ChannelPlay(channel, true), "play sample");
            voices[channel] = bus;
        }

        internal static void StopChartSounds()
        {
            // Stopping the song stream alone leaves independent sample channels playing.
            foreach (var voice in voices)
                if (voice.Value != Bus.Music && voice.Value != Bus.Presentation && !BassNative.BASS_ChannelStop(voice.Key))
                    // One-shot channels may already have finished and been freed.
                    BassNative.Check(BassNative.BASS_ChannelIsActive(voice.Key) == 0, "stop chart sound");
        }

        internal static void StopPresentationSounds()
        {
            foreach (var voice in voices)
                if (voice.Value == Bus.Presentation && !BassNative.BASS_ChannelStop(voice.Key))
                    BassNative.Check(BassNative.BASS_ChannelIsActive(voice.Key) == 0, "stop playback transition");
        }

        internal static void ReleaseSample(BassClip clip)
        {
            if (!samples.TryGetValue(clip, out int sample)) return;
            BassNative.BASS_SampleFree(sample);
            samples.Remove(clip);
        }
        private void Update()
        {
            finished.Clear();
            foreach (var voice in voices)
            {
                if (BassNative.BASS_ChannelIsActive(voice.Key) == 0) finished.Add(voice.Key);
                else BassNative.BASS_ChannelSetAttribute(voice.Key, 2, Volume(voice.Value));
            }
            foreach (int channel in finished) voices.Remove(channel);
        }
        private void OnDisable() { Shutdown(); }
        private void OnDestroy() { Shutdown(); }
        private void Shutdown()
        {
            if (instance != this) return;
            ShuttingDown?.Invoke();
            SlowAudioCache.Shutdown();
            Gameplay.ArcAudioManager.Instance?.ReleaseVoice();
            voices.Clear(); samples.Clear();
            BassNative.BASS_Free();
            instance = null;
        }
    }
}
