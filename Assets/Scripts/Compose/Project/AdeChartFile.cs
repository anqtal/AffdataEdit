using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;

namespace Arcade.Compose
{
    // An AFF is versioned by its actual bytes, never by its timestamp or watcher events.
    internal static class AdeChartFile
    {
        internal sealed class Conflict : IOException
        {
            internal Conflict(string path) : base("谱面已在外部更改或删除，未覆盖磁盘版本。") { ChartPath = path; }
            internal string ChartPath { get; }
        }

        internal static byte[] ReadVersion(string path)
        {
            try { return File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return null; }
        }

        internal static bool Same(byte[] a, byte[] b)
            => ReferenceEquals(a, b) || (a != null && b != null && a.AsSpan().SequenceEqual(b));

        // Content addressing keeps repeated save / quit attempts from making duplicate rescue files.
        internal static void KeepVersion(string path, int difficulty, string role, byte[] bytes)
        {
            if (bytes == null) return; // A deletion is not an empty file.
            string folder = Path.Combine(Path.GetDirectoryName(path), "Arcade", "Conflicts");
            Directory.CreateDirectory(folder);
            string hash;
            using (var sha = SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
            string destination = Path.Combine(folder, difficulty.ToString(CultureInfo.InvariantCulture)
                + "_" + role + "_" + hash + ".aff");
            if (File.Exists(destination) && Same(File.ReadAllBytes(destination), bytes)) return;
            // Never open or truncate an existing recovery. A partial write must not become a valid snapshot.
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                WriteNew(temporary, bytes);
                try { File.Move(temporary, destination); }
                catch (IOException) when (File.Exists(destination) && Same(File.ReadAllBytes(destination), bytes)) { }
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static void WriteNew(string path, byte[] bytes)
        {
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes, 0, bytes.Length);
                output.Flush(true);
            }
        }

        private static Conflict PreserveConflict(string path, int difficulty, byte[] local, byte[] external)
        {
            KeepVersion(path, difficulty, "local", local);
            KeepVersion(path, difficulty, "external", external);
            return new Conflict(path);
        }

        internal static void WriteChecked(string path, int difficulty, byte[] expected, byte[] local, string backup)
        {
            byte[] current = ReadVersion(path);
            if (Same(current, local)) return; // No overwrite is needed, even if another editor wrote identical bytes.
            if (!Same(current, expected)) throw PreserveConflict(path, difficulty, local, current);
            string id = Guid.NewGuid().ToString("N");
            string temporary = path + "." + id + ".tmp";
            string displaced = backup ?? path + "." + id + ".previous";
            bool mayRemoveTransient = false;
            try
            {
                WriteNew(temporary, local);
                if (expected == null)
                {
                    // Recreating a deleted file is only allowed after an explicit decision on that deletion.
                    try { File.Move(temporary, path); }
                    catch (IOException) when (File.Exists(path))
                    {
                        current = ReadVersion(path);
                        if (!Same(current, local)) throw PreserveConflict(path, difficulty, local, current);
                    }
                    return;
                }
                try { File.Replace(temporary, path, displaced); }
                catch (IOException) when (!File.Exists(path) && File.Exists(temporary))
                {
                    throw PreserveConflict(path, difficulty, local, null);
                }
                // The atomic replacement returns the exact former target. Detect a rename or rewrite
                // that raced the preflight, not just ordinary changes between clicks.
                byte[] previous = File.ReadAllBytes(displaced);
                if (!Same(previous, expected) && !Same(previous, local))
                {
                    // Only roll back our own write. Preserve any subsequent external edit/deletion.
                    try
                    {
                        using (var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                        {
                            if (Matches(file, local))
                            {
                                file.Position = 0;
                                file.Write(previous, 0, previous.Length);
                                file.SetLength(previous.Length);
                                file.Flush(true);
                            }
                        }
                    }
                    catch (FileNotFoundException) { /* A later external deletion wins. */ }
                    var conflict = PreserveConflict(path, difficulty, local, previous);
                    mayRemoveTransient = true;
                    throw conflict;
                }
                mayRemoveTransient = true;
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
                // On an unexpected replace/restore error keep any displaced file for recovery.
                if (backup == null && mayRemoveTransient && File.Exists(displaced)) File.Delete(displaced);
            }
        }

        internal static bool Matches(Stream stream, byte[] expected)
        {
            if (expected == null || stream.Length != expected.Length) return false;
            var buffer = new byte[8192];
            int offset = 0, count;
            while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (!buffer.AsSpan(0, count).SequenceEqual(expected.AsSpan(offset, count))) return false;
                offset += count;
            }
            return offset == expected.Length;
        }
    }
}
