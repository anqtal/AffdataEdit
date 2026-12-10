using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

public static class WindowsCiBuild
{
    public static void Build()
    {
        PlayerSettings.bundleVersion = System.DateTime.UtcNow.ToString("yyyy.MM.dd", System.Globalization.CultureInfo.InvariantCulture);
        const string folder = "Build/Windows";
        string appearance = Path.Combine(UnityEngine.Application.streamingAssetsPath, "Appearance");
        if (File.Exists(Path.Combine(appearance, "Themes.json")) || Directory.Exists(Path.Combine(appearance, "Diamonds")))
            throw new BuildFailedException("Portable appearance files belong outside the Unity project.");
        Directory.CreateDirectory(folder);
        BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/_Scenes/Startup.unity", "Assets/_Scenes/ArcEditor.unity" },
            locationPathName = Path.Combine(folder, "AffdataEdit.exe"),
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.StrictMode | BuildOptions.CompressWithLz4HC
        });
        if (report.summary.result != BuildResult.Succeeded || report.summary.totalWarnings != 0)
            throw new BuildFailedException($"Windows build: {report.summary.result}, " +
                $"{report.summary.totalErrors} errors, {report.summary.totalWarnings} warnings.");
        foreach (string backup in Directory.GetDirectories(folder, "*_BackUpThisFolder_ButDontShipItWithYourGame"))
            Directory.Delete(backup, true);
    }
}
