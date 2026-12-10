using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Arcade.Compose
{
    public static class AdeStorage
    {
        internal static bool LocalOnly { get; set; }
        internal static bool PortableDefaults { get; set; }

        internal static bool HasLegacyPortableIndexes()
        {
            // The 20261208 portable had no marker. Match both shipped private indexes by content.
            string appearance = Path.Combine(Application.streamingAssetsPath, "Appearance");
            return MatchesIndex(Path.Combine(appearance, "Themes.json"),
                "1d7f8bf0ea75721558f9f19ca450df8a4172fd0f98acb6bf723be0261441cf36")
                && MatchesIndex(Path.Combine(appearance, "Diamonds", "Diamonds.json"),
                    "66d795860735948d4c3b72be53cc1e7d76b0869ad28977e11f2189cd8dcd4488");
        }

        private static bool MatchesIndex(string path, string expected)
        {
            if (!File.Exists(path)) return false;
            using (var stream = File.OpenRead(path))
            using (var hash = System.Security.Cryptography.SHA256.Create())
                return string.Equals(BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", ""),
                    expected, StringComparison.OrdinalIgnoreCase);
        }

        public static string DataFolder
        {
            get
            {
                string folder = Path.GetDirectoryName(Application.dataPath);
                if (Application.platform == RuntimePlatform.OSXPlayer) folder = Path.GetDirectoryName(folder);
                return folder;
            }
        }

        public static string SettingsPath => Path.Combine(DataFolder, "settings.json");
        public static string CloudChartsFolder => Path.Combine(DataFolder, "Charts", "Cloud");
        public static string LegacyFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Arcade");

        public static string AccountPath
        {
            get
            {
                string folder = IsMac
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Library", "Application Support", "AffdataEdit", "Account")
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AffdataEdit", "Account");
                if (Application.isEditor) folder = Path.Combine(folder, "Editor");
                return Path.Combine(folder, "account.json");
            }
        }

        private static bool IsMac => Application.platform == RuntimePlatform.OSXEditor || Application.platform == RuntimePlatform.OSXPlayer;

        internal static void PrepareAccountFolder()
        {
            string folder = Path.GetDirectoryName(AccountPath);
            Directory.CreateDirectory(folder);
            // The account file stays with this OS user, outside the portable install.
            // Windows inherits the user's LocalAppData ACL; macOS restricts the directory.
            if (IsMac && chmod(folder, 448) != 0) // 0700
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot protect the account directory.");
        }

        [DllImport("libc", SetLastError = true)]
        private static extern int chmod(string path, uint mode);
    }
}
