using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Arcade.Compose.Dialog;
using Arcade.Gameplay;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Dropdown = TMPro.TMP_Dropdown;

namespace Arcade.Compose.Feature
{
    public sealed class AdePreviewExport : MonoBehaviour
    {
        private const int Fps = 60;
        private AdeDualDialog dialog;
        private TMPro.TMP_Text status, details;
        private Transform fields;
        private CancellationTokenSource job;
        private Dropdown mode, aspect, encoder, quality, graphics;
        private Arcade.Gameplay.Chart.ArcChart selectedChart;
        private int first, second;
        private CancellationTokenSource selecting;
        private PreviewMode Mode => (PreviewMode)mode.value;
        private bool HasRange => selectedChart != null && selectedChart == ArcGameplayManager.Instance.Chart;
        private CancellationTokenSource probing;
        private Task probeDone = Task.CompletedTask;
        private bool Wide => aspect.value == 0;
        private string activeEncoder;
        private int startupGraphics;
        private const string QualityKey = "PreviewExport.Quality";
        private const string AspectKey = "PreviewExport.Aspect";
        private const string EncoderKey = "PreviewExport.Encoder";

        private static int SavedEncoder()
        {
            if (PlayerPrefs.HasKey(EncoderKey + ".v2")) return PlayerPrefs.GetInt(EncoderKey + ".v2");
            int old = PlayerPrefs.GetInt(EncoderKey);
            // Windows formerly listed native and FFmpeg NVENC at indices 1 and 2.
            return Path.DirectorySeparatorChar == '\\' && old >= 2 ? old - 1 : old;
        }

        private static Dropdown Option(Transform parent, string name, string label, string[] choices, int selected)
        {
            var template = ArcadeComposeManager.Instance.TargetFramerateDropdown.GetComponentInParent<HorizontalLayoutGroup>(true).transform;
            var dropdown = AdeAudioOutputSettings.AddDropdown(template, parent, name, label, parent.childCount,
                choices.ToList(), Mathf.Clamp(selected, 0, choices.Length - 1));
            var row = dropdown.transform.parent.GetComponent<HorizontalLayoutGroup>();
            row.padding = new RectOffset();
            row.spacing = 16;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
            var caption = dropdown.transform.parent.GetComponentInChildren<TMPro.TMP_Text>(true);
            caption.fontSize = 22;
            caption.alignment = TMPro.TextAlignmentOptions.Left;
            var layout = caption.GetComponent<LayoutElement>() ?? caption.gameObject.AddComponent<LayoutElement>();
            layout.minWidth = layout.preferredWidth = 156;
            layout.flexibleWidth = 0;
            var field = dropdown.GetComponent<LayoutElement>() ?? dropdown.gameObject.AddComponent<LayoutElement>();
            field.minWidth = field.preferredWidth = 0;
            field.flexibleWidth = 1;
            field.minHeight = field.preferredHeight = 50;
            dropdown.captionText.fontSize = dropdown.itemText.fontSize = 22;
            return dropdown;
        }

        private static string GraphicsName(UnityEngine.Rendering.GraphicsDeviceType type) =>
            type == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 ? "Direct3D 11"
            : type == UnityEngine.Rendering.GraphicsDeviceType.Direct3D12 ? "Direct3D 12" : type.ToString();

        private static TMPro.TMP_Text RecordingLabel(Transform parent, TMPro.TMP_Text template, string caption, float fontSize, float height)
        {
            var text = Instantiate(template, parent, false);
            text.name = "RecordingHelp";
            AdeEditorText.Configure(text, fontSize);
            text.text = caption;
            text.color = new Color(AdeUiTheme.Current.Text.r, AdeUiTheme.Current.Text.g, AdeUiTheme.Current.Text.b, .75f);
            var size = text.GetComponent<LayoutElement>() ?? text.gameObject.AddComponent<LayoutElement>();
            size.minWidth = size.preferredWidth = 0;
            size.flexibleWidth = 1;
            size.preferredHeight = height;
            return text;
        }

        private void Start()
        {
            var bottom = ArcadeComposeManager.Instance.LeftBarView.Find("Bottom");
            var icon = AdeUiKit.CreateIconButton(bottom, "PreviewExport", "PreviewExport", Open);
            icon.transform.parent.SetAsFirstSibling();
            AdeUiTheme.Refresh();
        }

        private void Open()
        {
            if (job != null) return;
            if (dialog && dialog.View.activeSelf) { dialog.SwitchOpenState(); return; }
            if (!ArcGameplayManager.Instance.IsLoaded || AdeProjectManager.Instance.IsLoading)
            { AdeToast.Instance.Show("请先打开谱面"); return; }
            if (AdeOperationManager.Instance.HasOngoingOperation)
            { AdeToast.Instance.Show("请先结束当前操作"); return; }
            if (!dialog)
            {
                dialog = AdeUiKit.CloneDialog(AdeDialogManager.Instance.FormTemplate, "PreviewExportDialog");
                dialog.Title.text = "导出预览视频";
                ((RectTransform)dialog.View.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 920);
                var content = AdeUiKit.Content(dialog);
                var form = content.GetComponent<VerticalLayoutGroup>();
                form.padding = new RectOffset(32, 32, 24, 28);
                form.spacing = 18;
                form.childControlWidth = form.childControlHeight = true;
                form.childForceExpandWidth = true;
                form.childForceExpandHeight = false;
                var inputRow = AdeUiKit.FindRow(AdeDialogManager.Instance.FormTemplate, "InputTemplate");
                var template = inputRow.Find("Text").GetComponent<TMPro.TMP_Text>();
                status = RecordingLabel(content, template, "", 26, 40);
                status.fontStyle = TMPro.FontStyles.Bold;
                var intro = RecordingLabel(content, template, $"把当前谱面录制为 MP4 视频（{Fps} fps），音乐和音效沿用当前音量。", 22, 34);
                status.alignment = intro.alignment = TMPro.TextAlignmentOptions.Left;
                fields = new GameObject("Fields", typeof(RectTransform), typeof(VerticalLayoutGroup)).transform;
                fields.SetParent(content, false);
                var fieldsLayout = fields.GetComponent<VerticalLayoutGroup>();
                fieldsLayout.spacing = 16;
                fieldsLayout.childControlWidth = fieldsLayout.childControlHeight = true;
                fieldsLayout.childForceExpandWidth = true;
                fieldsLayout.childForceExpandHeight = false;
                content = fields;
                mode = Option(content, "RecordingMode", "录制内容", new[] { "完整播放", "片段选择" }, 0);
                mode.onValueChanged.AddListener(_ => Refresh());
                aspect = Option(content, "Aspect", "画幅", new[] { "16:9 · 1920 × 1080", "4:3 · 1440 × 1080" }, PlayerPrefs.GetInt(AspectKey));
                encoder = Option(content, "Encoder", "视频编码器", PreviewEncoder.Choices.Select(c => c.Name).ToArray(), SavedEncoder());
                quality = Option(content, "Quality", "视频画质", new[] { "默认（沿用原设置）", "标准", "极高" },
                    PlayerPrefs.GetInt(QualityKey));
                quality.onValueChanged.AddListener(value => { PlayerPrefs.SetInt(QualityKey, value); Probe(); });
                if (Application.platform == RuntimePlatform.WindowsPlayer)
                {
                    startupGraphics = PreviewGraphics.Preference;
                    graphics = Option(content, "Graphics", "图形后端", new[] { "自动选择", "Direct3D 11", "Direct3D 12" }, PreviewGraphics.Preference);
                    graphics.onValueChanged.AddListener(value => { PreviewGraphics.Preference = value; Refresh(); });
                }
                details = RecordingLabel(fields.parent, template, "", 20, -1);
                details.textWrappingMode = TMPro.TextWrappingModes.Normal;
                details.alignment = TMPro.TextAlignmentOptions.Left;
                aspect.onValueChanged.AddListener(value => { PlayerPrefs.SetInt(AspectKey, value); Probe(); });
                encoder.onValueChanged.AddListener(value => PlayerPrefs.SetInt(EncoderKey + ".v2", value));
                // The title bar's close button closes the dialog; this button only cancels or reselects.
                AdeUiKit.SetOnClick(dialog.LeftButton, () => { if (job != null) job.Cancel(); else PickRange(); });
                AdeUiKit.SetOnClick(dialog.RightButton, ChooseDestination);
                dialog.OnClose += () => { probing?.Cancel(); job?.Cancel(); };
                AdeUiKit.SetMaxHeight(dialog, 704);
            }
            Refresh();
            dialog.Open();
            Probe();
        }

        private void Refresh()
        {
            bool segment = Mode == PreviewMode.Segment;
            status.text = !segment ? "准备导出" : HasRange ? $"已选择片段 {Math.Min(first, second)} – {Math.Max(first, second)} ms" : "未选择片段";
            details.text = (!segment
                ? ArcadeComposeManager.Instance.ArcadePreference.FullPlaybackResult ? "录制整首曲目，包含开场和结算动画。" : "录制整首曲目，包含开场动画。"
                : HasRange ? "按谱面时间录制所选片段。" : "点击“选择片段”，在谱面上点选起点和终点。")
                + "\n编码器不可用时会自动改用其他编码器。";
            if (graphics)
                details.text += graphics.value != startupGraphics ? "\n图形后端更改将在重启 AE 后生效。"
                    : "\n当前图形后端：" + GraphicsName(SystemInfo.graphicsDeviceType);
            dialog.LeftButton.gameObject.SetActive(segment && HasRange);
            dialog.LeftButtonText.text = "重新选择";
            dialog.RightButtonText.text = segment && !HasRange ? "选择片段" : "导出视频";
            AdeUiKit.SetInteractable(dialog.RightButton, true);
            SetOptionsVisible(true);
        }

        private void SetOptionsVisible(bool visible)
        {
            fields.gameObject.SetActive(visible);
        }

        private void Probe()
        {
            probing?.Cancel();
            var operation = new CancellationTokenSource();
            probing = operation;
            int width = Wide ? 1920 : 1440;
            probeDone = ProbeOptions(probeDone, operation, width, (PreviewEncoder.Quality)quality.value);
        }

        private async Task ProbeOptions(Task previous, CancellationTokenSource operation, int width, PreviewEncoder.Quality selectedQuality)
        {
            var choices = PreviewEncoder.Choices;
            for (int i = 1; i < choices.Length; i++) encoder.options[i].text = choices[i].Name + "（检测中）";
            encoder.RefreshShownValue();
            try
            {
                await previous;
                operation.Token.ThrowIfCancellationRequested();
                string exe = PreviewEncoder.Find();
                bool packed = PreviewFrameQueue.FindShader();
                for (int i = 1; i < choices.Length; i++)
                {
                    var choice = choices[i];
                    bool available = await Task.Run(() => (packed && choice.NativeId != 0 && PreviewHardwareEncoder.CanOpen(choice.NativeId, choice.QualityValue(selectedQuality), width, 1080, Fps))
                        || PreviewEncoder.CanEncode(exe, choice, selectedQuality, width, 1080, operation.Token));
                    if (operation.IsCancellationRequested) return;
                    encoder.options[i].text = choice.Name + (available ? "" : "（不可用）");
                    encoder.RefreshShownValue();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { if (!operation.IsCancellationRequested) details.text = e.Message; }
            finally { if (probing == operation) probing = null; operation.Dispose(); }
        }

        private void PickRange()
        {
            if (!ArcadeComposeManager.Instance.IsEditorMode) { AdeToast.Instance.Show("请切回编辑模式选择片段"); return; }
            AdeOperationManager.Instance.TryExecuteOperation(() =>
            {
                dialog.Close();
                selecting = new CancellationTokenSource();
                return new AdeOngoingOperation { cancellation = selecting, task = SelectRange(selecting), keepSelection = true };
            });
        }

        private async UniTask SelectRange(CancellationTokenSource operation)
        {
            var game = ArcGameplayManager.Instance;
            var chart = game.Chart;
            try
            {
                var range = await AdeSongListExport.SelectRange("录制片段", operation.Token);
                if (game.Chart != chart) return;
                var audio = AdeSongListExporter.AudioRange(range.first, range.second, game.ChartAudioOffset);
                if (audio.end > game.Length) throw new ArgumentException("片段终点超过音频长度，请重新选择。");
                (first, second) = range;
                selectedChart = chart;
            }
            catch (OperationCanceledException) { }
            catch (ArgumentException e) { AdeToast.Instance.Show(e.Message); }
            finally
            {
                selecting = null;
                operation.Dispose();
                if (this && game && game.IsLoaded && game.Chart == chart) { Refresh(); dialog.Open(); Probe(); }
            }
        }

        private void ChooseDestination()
        {
            if (job != null) return;
            var project = AdeProjectManager.Instance;
            string folder = project.CurrentProjectFolder;
            if (project.IsLoading || !ArcGameplayManager.Instance.IsLoaded || string.IsNullOrEmpty(folder)) return;
            if (Mode == PreviewMode.Segment && !HasRange) { PickRange(); return; }
            string path = SFB.StandaloneFileBrowser.SaveFilePanel("导出预览视频", folder,
                Path.GetFileName(folder) + "-" + project.CurrentDifficulty, "mp4");
            if (string.IsNullOrEmpty(path)) return;
            Export(path, Wide ? 1920 : 1440, 1080).Forget();
        }

        private void Update()
        {
            if (job != null && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) job.Cancel();
        }

        private void OnDestroy() { selecting?.Cancel(); probing?.Cancel(); job?.Cancel(); }

        internal async UniTask Export(string destination, int width, int height)
        {
            if (job != null) return;
            var selectedQuality = (PreviewEncoder.Quality)quality.value;
            job = new CancellationTokenSource();
            var token = job.Token;
            string id = Guid.NewGuid().ToString("N");
            string work = Path.Combine(Path.GetTempPath(), "affdata-mp4-" + id);
            string pending = Path.Combine(Path.GetDirectoryName(destination), ".affdata-" + id + ".mp4");
            bool replace = File.Exists(destination);
            string failure = null;
            try
            {
                var game = ArcGameplayManager.Instance;
                var compose = ArcadeComposeManager.Instance;
                string exe = PreviewEncoder.Find();
                Directory.CreateDirectory(work);
                string video = Path.Combine(work, "video.mp4");
                int delay = compose.ArcadePreference.DisplayDelay;
                if (Mode == PreviewMode.Segment && !HasRange) throw new ArgumentException("请先选择片段。");
                var timeline = new PreviewTimeline(Mode, game, delay, first, second);
                int total = timeline.Frames;
                dialog.LeftButtonText.text = "取消导出";
                dialog.LeftButton.gameObject.SetActive(true);
                AdeUiKit.SetInteractable(dialog.RightButton, false);
                status.text = "正在导出";
                details.text = "正在准备画面…";
                var shader = PreviewFrameQueue.FindShader();
                probing?.Cancel();
                SetOptionsVisible(false);
                // Some drivers allow only one session. Release the panel's probe before opening the real export.
                await probeDone;
                token.ThrowIfCancellationRequested();
                var preferred = PreviewEncoder.Choices[encoder.value];
                var mix = await EncodeVideo(exe, work, video, width, height, timeline, delay, preferred, selectedQuality, shader, token);
                details.text = "正在合成音乐和打击音…";
                mix.PrepareSamples();
                long samples = (long)total * (PreviewAudioMix.Rate / Fps);
                await Task.Run(() => PreviewEncoder.Mux(exe, video, mix, pending, samples, token));
                token.ThrowIfCancellationRequested();
                if (replace) File.Replace(pending, destination, null);
                else File.Move(pending, destination);
                AdeToast.Instance.Show("已导出 " + destination);
            }
            catch (Exception) when (token.IsCancellationRequested) { if (this) AdeToast.Instance.Show("已取消视频导出"); }
            catch (Exception e) { Debug.LogException(e); failure = e.Message; }
            finally
            {
                job.Dispose();
                job = null;
                if (File.Exists(pending)) File.Delete(pending);
                if (Directory.Exists(work)) Directory.Delete(work, true);
                if (this && dialog) dialog.Close();
            }
            if (failure != null && this) AdeBasicSingleDialogContent.Instance.Show(failure, "视频导出失败", Copyable: true);
        }

        private async UniTask<PreviewAudioMix> EncodeVideo(string exe, string work, string video, int width, int height,
            PreviewTimeline timeline, int delay, PreviewEncoder.Choice preferred, PreviewEncoder.Quality selectedQuality, Shader shader, CancellationToken token)
        {
            var game = ArcGameplayManager.Instance;
            PreviewAudioMix NewMix() => new PreviewAudioMix(work, ArcAudioManager.Instance.Clip, game.ChartAudioOffset, game.GlobalAudioOffset, timeline.MusicAt, timeline.FadeAt, timeline.SampleLimit);
            foreach (var route in PreviewEncoder.Routes(preferred))
            {
                token.ThrowIfCancellationRequested();
                var codec = route.Codec;
                if (route.Native)
                {
                    if (!shader) continue;
                    using (var writer = await Task.Run(() => PreviewHardwareEncoder.TryOpen(codec.NativeId, codec.QualityValue(selectedQuality), video, width, height, Fps)))
                    {
                        if (writer == null) continue;
                        try
                        {
                            var mix = NewMix();
                            activeEncoder = codec.Name;
                            Debug.Log("视频导出：进程内 " + codec.Name);
                            await Capture(null, writer, mix, timeline, delay, width, height, shader, token);
                            await Task.Run(writer.Finish);
                            return mix;
                        }
                        catch (Exception e) when (Retryable(e, token)) { details.text = "正在切换视频编码器…"; }
                    }
                    continue;
                }
                if (codec != PreviewEncoder.Cpu && !await Task.Run(() => PreviewEncoder.CanEncode(exe, codec, selectedQuality, width, height, token))) continue;
                string arguments = codec.Arguments(selectedQuality);
                while (true)
                {
                    var mix = NewMix();
                    const string color = "-colorspace bt709 -color_range tv";
                    string input = shader ? "-pix_fmt nv12 " + color : "-pix_fmt rgb24";
                    string conversion = shader ? color : "-vf vflip,scale=out_color_matrix=bt709:out_range=tv,format=nv12 " + color;
                    using (var writer = new PreviewEncoder(exe, $"-f rawvideo {input} -video_size {width}x{height} -framerate {Fps} -i pipe:0 " +
                        $"{conversion} -an {arguments} " + PreviewEncoder.Quote(video), true))
                    using (token.Register(writer.Abort))
                    {
                        try
                        {
                            activeEncoder = codec.Name;
                            Debug.Log("视频导出：FFmpeg " + arguments);
                            await Capture(writer.Frames, null, mix, timeline, delay, width, height, shader, token);
                            await Task.Run(() => writer.Finish(token));
                            return mix;
                        }
                        catch (Exception e) when ((shader || codec != PreviewEncoder.Cpu) && Retryable(e, token))
                        {
                            details.text = "正在使用兼容模式重新导出…";
                            if (codec != PreviewEncoder.Cpu) break;
                            shader = null;
                        }
                    }
                }
            }
            throw new IOException("无法启动视频编码器。");
        }

        private static bool Retryable(Exception error, CancellationToken token) =>
            !token.IsCancellationRequested && (error is IOException || error is UnityException || error is NotSupportedException);

        private async UniTask Capture(Stream pipe, PreviewHardwareEncoder native, PreviewAudioMix mix, PreviewTimeline timeline, int delay,
            int width, int height, Shader shader, CancellationToken token)
        {
            var game = ArcGameplayManager.Instance;
            var compose = ArcadeComposeManager.Instance;
            int total = timeline.Frames;
            int position = game.AudioTiming;
            bool playing = game.IsPlaying, auto = game.Auto;
            float oldDelta = Time.captureDeltaTime;
            bool background = Application.runInBackground;
            int vSync = QualitySettings.vSyncCount, targetRate = Application.targetFrameRate;
            // Start between frames so every visual system gets exactly one Update and LateUpdate per captured frame.
            await UniTask.WaitForEndOfFrame(token);
            game.Pause();
            try
            {
                using (var view = new PreviewCaptureView(compose))
                using (var frames = shader ? new PreviewFrameQueue(shader, width, height, pipe, native) : null)
                {
                    game.Exporting = true;
                    PreviewAudioMix.Current = mix;
                    game.Auto = true;
                    game.IsPlaying = true;
                    Time.captureDeltaTime = 1f / Fps;
                    Application.runInBackground = true;
                    QualitySettings.vSyncCount = 0;
                    Application.targetFrameRate = -1;
                    view.Open(width, height, frames == null, timeline.Mode == PreviewMode.FullPlayback);
                    if (view.Presentation != null)
                        compose.FullPlayback.AddExportCues(mix, timeline.IntroAt, timeline.ResultAt);
                    int warmup = timeline.Mode == PreviewMode.Segment ? 180 : 0;
                    game.SetExportFrame(-warmup, delay, timeline.MusicAt);
                    game.ResetJudge(afterScroll: true);
                    for (int frame = -warmup; frame < total + (timeline.Mode == PreviewMode.Segment ? 1 : 0); frame++)
                    {
                        if (view.Presentation != null) timeline.SetFullPlaybackFrame(view, game, frame, position);
                        else game.SetExportFrame(frame, delay, timeline.MusicAt);
                        if (frame >= 0 && frame % 15 == 0) details.text = $"{activeEncoder}　{100L * frame / total}%\n{frame:N0} / {total:N0} 帧";
                        await UniTask.NextFrame(cancellationToken: token);
                        await UniTask.WaitForEndOfFrame(token);
                        if (frame < 0 || frame == total) continue;
                        if (frames != null) frames.Submit(view.Output);
                        else view.WriteFrame(pipe);
                    }
                    frames?.Finish();
                }
            }
            finally
            {
                PreviewAudioMix.Current = null;
                game.Exporting = false;
                game.IsPlaying = false;
                game.Auto = auto;
                QualitySettings.vSyncCount = vSync;
                Application.targetFrameRate = targetRate;
                Time.captureDeltaTime = oldDelta;
                Application.runInBackground = background;
                game.AudioTiming = position;
                game.ResetJudge(afterScroll: true);
                if (playing) game.Play();
            }
        }
    }
}
