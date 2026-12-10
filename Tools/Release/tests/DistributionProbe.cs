using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Arcade.Gameplay;
using Arcade.Compose;
using Arcade.Compose.Command;
using Arcade.Compose.Dialog;
using Arcade.Compose.Editing;
using Arcade.Gameplay.Chart;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

// Runs in disposable players on the non-input test desktop.
public sealed class DistributionProbe : MonoBehaviour
{
    private bool started, pressed;
    private static int folderPickers;

    public static bool ObserveFolderPicker()
    {
        if (Environment.GetEnvironmentVariable("AE_DISTRIBUTION") != "routes") return false;
        folderPickers++;
        return true;
    }
    private static readonly BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    public static void Begin()
    {
        var obj = new GameObject("DistributionProbe");
        DontDestroyOnLoad(obj);
        obj.AddComponent<DistributionProbe>();
    }

    public static void Observe(UnityWebRequest request)
    {
        var uri = new Uri(request.url);
        if (!uri.IsFile && !uri.IsLoopback)
        {
            Debug.LogError("AE_FORBIDDEN_REQUEST " + uri.Host);
            throw new InvalidOperationException("Non-local request in isolated test");
        }
        Debug.Log("AE_TRANSPORT " + uri.Scheme + " " + uri.AbsolutePath);
    }

    private static void Check(bool passed, string what)
    {
        if (!passed) throw new InvalidOperationException(what);
    }

    private static T Field<T>(object obj, string name)
    {
        return (T)obj.GetType().GetField(name, Fields).GetValue(obj);
    }

    private void Update()
    {
        if (started) return;
        var choice = GameObject.Find("ContinueAction");
        if (!pressed && choice && choice.GetComponent<Button>().IsInteractable())
        {
            pressed = true;
            var target = Environment.GetEnvironmentVariable("AE_DISTRIBUTION") == "install" ? GameObject.Find("UpdateAction") : choice;
            Debug.Log("AE_CLICK " + target.GetComponentInChildren<TMP_Text>().text);
            target.GetComponent<Button>().onClick.Invoke();
        }
        if (!AdeSettingsDialog.Instance || !AdeSettingsDialog.Instance.Ready) return;
        started = true;
        StartCoroutine(Run());
    }

    private IEnumerator Run()
    {
        var steps = Verify();
        while (true)
        {
            try { if (!steps.MoveNext()) break; }
            catch (Exception ex) { Debug.LogException(ex); Application.Quit(24); yield break; }
            yield return steps.Current;
        }
        Debug.Log("AE_DISTRIBUTION_OK");
        Application.Quit();
    }

    private static void CheckMode(bool local, Toggle toggle)
    {
        var m = ArcadeComposeManager.Instance;
        var cloud = AdeCloudManager.Instance;
        Check(toggle.isOn == local && cloud.enabled != local, "toggle or realtime update loop");
        foreach (string path in new[] { "Top/CloudSave", "Top/CloudRealtime" })
            Check(m.LeftBarView.Find(path).gameObject.activeSelf != local, path);
        var nav = Field<Button[]>(AdeSettingsDialog.Instance, "navigation");
        Check(nav[(int)AdeSettingsDialog.Page.Account].gameObject.activeSelf != local, "account navigation");
        Check((Field<object>(cloud, "requests") == null) == local, "cloud request scope");
        Check((Field<object>(AdeAccountManager.Instance, "requests") == null) == local, "account request scope");
        Check(m.RightBarView.Find("ExportSongList").gameObject.activeSelf, "songlist export");
        Check(m.LeftBarView.Find("Bottom/PreviewExport").gameObject.activeSelf, "preview export");
        Debug.Log("AE_MODE " + local);
    }

    private IEnumerator Verify()
    {
        string action = Environment.GetEnvironmentVariable("AE_DISTRIBUTION");
        Check(action != "install", "update action entered old editor");
        bool local = Environment.GetEnvironmentVariable("AE_EXPECT_LOCAL") == "1";
        var hub = AdeSettingsDialog.Instance;
        hub.Show(AdeSettingsDialog.Page.General);
        yield return null;
        var toggle = GameObject.Find("LocalMode").GetComponentInChildren<Toggle>(true);
        CheckMode(local, toggle);
        if (action == "flip" || action == "chart")
        {
            var project = AdeProjectManager.Instance;
            if (action == "chart")
            {
                string folder = Path.Combine(AdeStorage.CloudChartsFolder, "127");
                var loading = project.OpenProjectFolderAsync(folder).AsTask();
                while (!loading.IsCompleted) yield return null;
                Check(loading.Result && project.CurrentDifficulty >= 0, "open local chart");
                var watcher = Field<FileSystemWatcher>(project, "watcher");
                bool was = watcher.EnableRaisingEvents;
                project.OnFileWatchClicked();
                Check(watcher.EnableRaisingEvents != was, "local file sync");
                project.OnFileWatchClicked();
                AdeCommandManager.Instance.Add(new AddTimingEvent(null, new ArcTiming { Timing = 345, Bpm = 151, BeatsPerLine = 4 }));
                Check(AdeCommandManager.Instance.HasUnsavedChanges, "pending edit");
            }
            var cloudRequests = Field<CancellationTokenSource>(AdeCloudManager.Instance, "requests");
            var accountRequests = Field<CancellationTokenSource>(AdeAccountManager.Instance, "requests");
            var cloudToken = cloudRequests == null ? CancellationToken.None : cloudRequests.Token;
            var accountToken = accountRequests == null ? CancellationToken.None : accountRequests.Token;
            toggle.isOn = !local;
            if (!local) Check(cloudToken.IsCancellationRequested && accountToken.IsCancellationRequested, "request cancellation");
            CheckMode(!local, toggle);
            if (action == "chart")
            {
                Check(!AdeCommandManager.Instance.HasUnsavedChanges, "dirty cloud chart was not saved");
                string aff = Path.Combine(project.CurrentProjectFolder, project.CurrentDifficulty + ".aff");
                Check(File.ReadAllText(aff).Contains("timing(345,"), "changed timing not written");
                project.OnFileWatchClicked();
                var watcher = Field<FileSystemWatcher>(project, "watcher");
                bool was = watcher.EnableRaisingEvents;
                project.OnFileWatchClicked();
                Check(watcher.EnableRaisingEvents != was, "file sync after mode switch");
                if (!watcher.EnableRaisingEvents) project.OnFileWatchClicked();
                File.AppendAllText(aff, "\ntiming(789,175,4);\n");
                float deadline = Time.realtimeSinceStartup + 10;
                while (!ArcTimingManager.Instance.GetTiming(null).Any(t => t.Timing == 789) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Check(ArcTimingManager.Instance.GetTiming(null).Any(t => t.Timing == 789), "external file change not reloaded");
                Debug.Log("AE_LOCAL_FILE_RELOADED");
            }
        }
        if (action == "routes")
        {
            var chooser = Field<AdeDualDialog>(AdeCloudManager.Instance, "chooserDialog");
            AdeProjectManager.Instance.OpenProject();
            Check(folderPickers == (local ? 1 : 0), "open did not route to the expected file picker");
            Check(chooser.View.activeSelf != local, "cloud chooser visibility");
            if (!local) chooser.Close();
            else
            {
                AdeAccountManager.Instance.ShowLoginWindow();
                Check(!Field<AdeDualDialog>(AdeAccountManager.Instance, "dialog").View.activeSelf, "local account opened");
            }
            Debug.Log(local ? "AE_OPEN local picker" : "AE_OPEN local/cloud chooser");
        }
        if (action == "assets")
        {
            var skin = AdeSkinDialogContent.Instance;
            var card = Field<AdeRightSideCard>(skin, "sideCard");
            card.Open();
            skin.ShowCustom();
            yield return null;
            const string pick = "dynamix_light";
            var bg = skin.ExternalBackgroundContainer.GetComponentsInChildren<AdeSkinBackgroundOption>(true)
                .First(o => o.BackgroundName == pick);
            bg.GetComponent<Button>().onClick.Invoke();
            var pref = Field<SkinPreference>(skin, "preference");
            Check(pref.SelectedBackground == pick && pref.IsExternalBackground, "external background selection");
            var entry = skin.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.name == "SceneAppearance");
            if (!entry) entry = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Include).First(b => b.name == "SceneAppearance");
            entry.onClick.Invoke();
            var diamond = UnityEngine.Object.FindObjectsByType<TMP_Dropdown>(FindObjectsInactive.Include).First(x => x.transform.parent.name == "菱形装饰");
            int index = diamond.options.FindIndex(o => o.text == pick);
            Check(index > 0, "private diamond in dropdown");
            diamond.value = index;
            Check(pref.Appearance.Diamond == pick, "diamond selection");
            skin.ShowPresets();
            yield return null;
            var preset = skin.InternalBackgroundContainer.GetComponentsInChildren<AdeSkinBackgroundOption>(true).First(o => o.PresetName == pick);
            preset.GetComponent<Button>().onClick.Invoke();
            Check(pref.SelectedPreset == pick && !pref.Customize && pref.Appearance.Diamond == pick, "preset selection");
            Debug.Log("AE_SELECTED background/diamond/preset " + pick);
        }
    }
}
