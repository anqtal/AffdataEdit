using Arcade.Util.UniTaskHelper;
using Cysharp.Threading.Tasks;
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using Arcade.Compose.Feature;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace Arcade.Compose
{
    // The startup surface owns presentation; checking requires no editor scene or dialogs.
    // Prompt messages use their first line as the heading and the rest as the explanation.
    public sealed class AdeUpdateChecker : MonoBehaviour
    {
        private static readonly bool Mac = Application.platform == RuntimePlatform.OSXPlayer;
        private static readonly string UpdaterName = Mac ? "AffdataEdit-Updater" : "AffdataEdit-Updater.exe";
        // AffdataEdit_Data on Windows, AffdataEdit.app/Contents on macOS.
        private static readonly string Folder = Mac
            ? Path.GetDirectoryName(Path.GetDirectoryName(Application.dataPath))
            : Path.GetDirectoryName(Application.dataPath);

        private bool updateAvailable, entered, refreshingUpdater;
        private Uri updateManifestUri;
        private AdeReleasePolicy policy;
        private Action<bool, bool, string> showState;
        private bool checking;

        public static bool ShouldCheck => !Application.isEditor
            && File.Exists(Path.Combine(Folder, "updater-config.json"));

        public async UniTask RunAtStartup(Action<bool, bool, string> display)
        {
            DontDestroyOnLoad(gameObject);
            showState = display;
            await CheckAtStartup();
            while (!entered) await UniTask.NextFrame(destroyCancellationToken);
            showState = null;
            if (!refreshingUpdater) Destroy(gameObject);
        }

        public void RetryOrUpdate()
        {
            if (checking || entered) return;
            if (updateAvailable && updateManifestUri != null) LaunchUpdater().Forget();
            else CheckAtStartup().Forget();
        }

        public void ContinueStartup()
        {
            if (checking || entered) return;
            Pass();
        }

        private void SetState(bool isChecking, string text)
        {
            checking = isChecking;
            showState?.Invoke(isChecking, updateAvailable, text);
        }

        private void Pass() => entered = true;

        private async UniTask CheckAtStartup()
        {
            SetState(true, "正在检查最新版本…");
            string configPath = Path.Combine(Folder, "updater-config.json");
            policy = policy ?? new AdeReleasePolicy(Folder);
            try { policy.Load(); }
            catch (Exception error) when (IsPolicyError(error)) { Debug.Log($"Update metadata unavailable: {error.Message}"); }
            updateManifestUri = null;
            if (!File.Exists(configPath))
            {
                FailCheck();
                return;
            }

            Uri manifestUri;
            try
            {
                string url = (string)JObject.Parse(File.ReadAllText(configPath))["manifestUrl"];
                if (!Uri.TryCreate(url, UriKind.Absolute, out manifestUri)
                    || manifestUri.Scheme != Uri.UriSchemeHttps)
                {
                    FailCheck();
                    return;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                || error is JsonException || error is ArgumentException)
            {
                Debug.Log($"Update check skipped: {error.Message}");
                FailCheck();
                return;
            }

            updateManifestUri = manifestUri;
            using (var request = UnityWebRequest.Get(manifestUri.AbsoluteUri))
            {
                request.timeout = 10;
                request.SetRequestHeader("Cache-Control", "no-cache");
                await request.SendWithResultAsync(destroyCancellationToken);
                if (request.result != UnityWebRequest.Result.Success)
                {
                    FailCheck();
                    Debug.Log($"Update check unavailable: {request.error}");
                    return;
                }
                try
                {
                    JObject manifest = JObject.Parse(request.downloadHandler.text);
                    updateAvailable = policy.Evaluate(manifest);
                }
                catch (Exception error) when (IsPolicyError(error))
                {
                    FailCheck();
                    Debug.Log($"Update check skipped: {error.Message}");
                    return;
                }
            }
            if (!updateAvailable)
            {
                if (!refreshingUpdater) RefreshUpdater(manifestUri).Forget();
                Pass();
                return;
            }
            SetState(false, policy.Prompt);
        }

        private static bool IsPolicyError(Exception error) => error is IOException || error is UnauthorizedAccessException
            || error is JsonException || error is ArgumentException || error is FormatException
            || error is InvalidCastException || error is OverflowException;

        // Replaces the updater beside AffdataEdit when its manifest lists a different file.
        // Failures only keep the current updater, which can still update AffdataEdit.
        private async UniTask RefreshUpdater(Uri manifestUri)
        {
            refreshingUpdater = true;
            try
            {
                var updaterUri = new Uri(manifestUri, $"../updater/{(Mac ? "macos" : "windows")}/latest.json");
                string target = Path.Combine(Folder, UpdaterName);
                string sha;
                long size;
                using (var request = UnityWebRequest.Get(updaterUri.AbsoluteUri))
                {
                    request.timeout = 10;
                    request.SetRequestHeader("Cache-Control", "no-cache");
                    await request.SendWithResultAsync(destroyCancellationToken);
                    if (request.result != UnityWebRequest.Result.Success)
                    {
                        Debug.Log($"Updater check unavailable: {request.error}");
                        return;
                    }
                    try
                    {
                        JToken file = JObject.Parse(request.downloadHandler.text)["files"]?[0];
                        sha = ((string)file?["sha256"])?.ToLowerInvariant();
                        size = (long?)file?["size"] ?? -1;
                        if ((string)file?["path"] != UpdaterName || sha == null || sha.Length != 64 || size < 0)
                            throw new FormatException("unexpected updater manifest");
                        if (File.Exists(target) && new FileInfo(target).Length == size && Hash(target) == sha)
                        {
                            return;
                        }
                    }
                    catch (Exception error) when (error is JsonException || error is ArgumentException || error is FormatException
                        || error is InvalidCastException || error is OverflowException || error is IOException || error is UnauthorizedAccessException)
                    {
                        Debug.Log($"Updater check skipped: {error.Message}");
                        return;
                    }
                }
                string download = target + ".download";
                using (var request = new UnityWebRequest(new Uri(updaterUri, "objects/" + sha).AbsoluteUri, "GET",
                    new DownloadHandlerFile(download) { removeFileOnAbort = true }, null))
                {
                    request.timeout = 120;
                    await request.SendWithResultAsync(destroyCancellationToken);
                    try
                    {
                        if (request.result != UnityWebRequest.Result.Success)
                            throw new IOException(request.error);
                        if (new FileInfo(download).Length != size || Hash(download) != sha)
                            throw new IOException("updater hash mismatch");
                        if (Mac) Process.Start("/bin/chmod", $"755 \"{download}\"").WaitForExit();
                        // Replaced by renaming; on Windows a running updater cannot be deleted and is kept.
                        if (File.Exists(target)) File.Delete(target);
                        File.Move(download, target);
                        Debug.Log("Updater refreshed");
                    }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException
                        || error is InvalidOperationException || error is System.ComponentModel.Win32Exception)
                    {
                        Debug.Log($"Updater refresh failed: {error.Message}");
                        try { File.Delete(download); } catch (Exception) { }
                    }
                }
            }
            finally { EndRefresh(); }
        }

        private void EndRefresh()
        {
            refreshingUpdater = false;
            if (this && entered && showState == null) Destroy(gameObject);
        }

        private static string Hash(string path)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        // Opens the updater (in Terminal on macOS) and quits so it can replace AffdataEdit.
        private async UniTask LaunchUpdater()
        {
            SetState(true, "正在准备更新器…");
            await RefreshUpdater(updateManifestUri);
            string updater = Path.Combine(Folder, UpdaterName);
            try
            {
                if (!File.Exists(updater)) throw new FileNotFoundException(updater);
                if (Mac) Process.Start("/usr/bin/open", $"-a Terminal \"{updater}\"");
                else Process.Start(new ProcessStartInfo(updater) { UseShellExecute = false, WorkingDirectory = Folder });
                Application.Quit();
            }
            catch (Exception error) when (error is IOException || error is InvalidOperationException
                || error is System.ComponentModel.Win32Exception)
            {
                Debug.Log($"Updater launch failed: {error.Message}");
                SetState(false, $"无法启动更新器\n请关闭 AffdataEdit 后手动运行：\n{updater}");
            }
        }

        private void FailCheck()
        {
            updateAvailable = false;
            SetState(false, "无法检查更新\n可能是网络不可用或服务器暂时无响应。\n可以重试，或先继续使用当前版本。");
        }
    }
}
