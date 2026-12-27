using System;
using System.IO;
using System.Linq;

namespace UniPlaySong.Downloaders
{
    // Finds deno.exe where yt-dlp itself looks: its own folder, then the PATH.
    public static class DenoLocator
    {
        private const string DenoExe = "deno.exe";

        // Full path of deno.exe, or null when yt-dlp would not find one.
        public static string Find(string ytDlpPath, string pathVariable)
        {
            var folders = new[] { FolderOf(ytDlpPath) }.Concat((pathVariable ?? string.Empty).Split(Path.PathSeparator));
            return folders.Select(DenoIn).FirstOrDefault(p => p != null);
        }

        private static string FolderOf(string file)
        {
            try { return string.IsNullOrWhiteSpace(file) ? null : Path.GetDirectoryName(file); }
            catch (ArgumentException) { return null; }
        }

        // PATH is the user's: entries can be empty, quoted or malformed.
        private static string DenoIn(string folder)
        {
            folder = folder?.Trim().Trim('"');
            if (string.IsNullOrEmpty(folder)) return null;
            try
            {
                var candidate = Path.Combine(folder, DenoExe);
                return File.Exists(candidate) ? candidate : null;
            }
            catch (ArgumentException) { return null; }
        }
    }
}
