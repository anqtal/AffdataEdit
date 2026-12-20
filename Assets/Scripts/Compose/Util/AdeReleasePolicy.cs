using System;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Arcade.Compose
{
    internal sealed class AdeReleasePolicy
    {
        private static readonly Regex Sha = new Regex(@"\A[0-9a-fA-F]{40}\z");
        private readonly string folder;
        private string installedSha = "";
        private long installedSequence;

        internal string Prompt { get; private set; }

        internal AdeReleasePolicy(string folder) => this.folder = folder;

        internal void Load()
        {
            installedSequence = 0;
            string shaFile = Path.Combine(folder, "build-version.txt");
            installedSha = File.Exists(shaFile) ? File.ReadAllText(shaFile).Trim() : "";
            string build = Path.Combine(folder, "build-release.json");
            if (!Sha.IsMatch(installedSha) || !File.Exists(build)) return;
            var release = JObject.Parse(File.ReadAllText(build));
            if (Matches(release.Value<string>("version"))) installedSequence = Sequence(release);
        }

        private bool Matches(string other) => string.Equals(installedSha, other, StringComparison.OrdinalIgnoreCase);

        private static long Sequence(JObject manifest) =>
            manifest["versionSequence"]?.Type == JTokenType.Integer ? manifest.Value<long>("versionSequence") : 0;

        private bool MissedImportantUpdate(JObject manifest, long remoteSequence)
        {
            if (manifest["latestImportantSequence"]?.Type != JTokenType.Integer) return false;
            long importantSequence = manifest.Value<long>("latestImportantSequence");
            if (importantSequence <= 0 || importantSequence >= remoteSequence) return false;
            if (installedSequence > 0) return installedSequence < importantSequence;

            // Older installations may only have build-version.txt.
            if (!Sha.IsMatch(installedSha) || !(manifest["versionsSinceImportant"] is JArray versions)
                || versions.Count != remoteSequence - importantSequence + 1) return false;
            foreach (var version in versions)
                if (version.Type != JTokenType.String || Matches((string)version)) return false;
            return true;
        }

        internal bool Evaluate(JObject manifest)
        {
            string latest = manifest.Value<string>("version");
            if (manifest["schema"]?.Type != JTokenType.Integer || manifest.Value<long>("schema") != 1
                || latest == null || !Sha.IsMatch(latest)) throw new FormatException("Invalid release manifest");

            long remoteSequence = Sequence(manifest);
            bool currentImportant = manifest["important"]?.Type == JTokenType.Boolean && manifest.Value<bool>("important");
            bool important = currentImportant || MissedImportantUpdate(manifest, remoteSequence);
            string reasonKey = currentImportant ? "reason" : "latestImportantReason";
            string reason = important && manifest[reasonKey]?.Type == JTokenType.String
                ? manifest.Value<string>(reasonKey).Trim() : "";
            Prompt = important ? "发现新版本 | 重要更新" : "发现新版本";
            if (reason.Length > 0) Prompt += "\n" + reason;
            return !Matches(latest) && (remoteSequence <= 0 || installedSequence <= 0 || remoteSequence > installedSequence);
        }
    }
}
