using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace UniPlaySong.Downloaders
{
    // The yt-dlp.exe program itself: its version, its age, its self-update, and the user's extra options.
    public static class YtDlpTool
    {
        // Tuning
        private const int OutdatedAfterDays = 90;          // the age at which yt-dlp itself starts warning
        private const int VersionTimeoutMs = 3000;
        private const int KillTimeoutMs = 5000;
        private const int UpdateTimeoutMs = 5 * 60 * 1000; // ~25 MB download, on slow connections too

        // Versions are release dates ("2026.12.12"; nightlies append a time). Anything else counts as current.
        public static bool IsOutdated(string version, DateTime today)
        {
            var date = string.Join(".", (version ?? string.Empty).Split('.').Take(3));
            return DateTime.TryParseExact(date, "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var released)
                && (today.Date - released).TotalDays > OutdatedAfterDays;
        }

        // Null when yt-dlp doesn't start, answer in time, or succeed.
        public static string QueryVersion(string ytDlpPath)
        {
            try
            {
                var run = Run(ytDlpPath, "--version", VersionTimeoutMs);
                return run?.exitCode == 0 ? run.Value.output.Trim() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        // Runs yt-dlp's own updater, which replaces the exe in place. Returns null on success, else why it failed.
        public static string Update(string ytDlpPath)
        {
            try
            {
                var run = Run(ytDlpPath, "-U", UpdateTimeoutMs);
                if (run == null) return "The update took too long.";
                if (run.Value.exitCode == 0) return null;

                var error = run.Value.error.Split('\n').LastOrDefault(l => l.StartsWith("ERROR:"));
                return error?.Substring("ERROR:".Length).Trim() ?? $"yt-dlp stopped with code {run.Value.exitCode}.";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        // The user's options go last, after the URL: yt-dlp lets a later option override an earlier one, and an
        // unclosed quote can then only spoil the user's own part.
        public static string WithExtraOptions(string arguments, string extraOptions) =>
            string.IsNullOrWhiteSpace(extraOptions) ? arguments : $"{arguments} {extraOptions.Trim()}";

        // The command as logged: users post logs publicly, and their options can hold a proxy or account password.
        public static string ForLog(string arguments, string extraOptions) =>
            string.IsNullOrWhiteSpace(extraOptions) ? arguments : $"{arguments} [+ the user's extra options]";

        // yt-dlp.exe unpacks itself and does the work in a second process, which Process.Kill leaves running: it would
        // finish the download anyway. taskkill /T ends the whole tree, ffmpeg included.
        public static void KillTree(Process process)
        {
            try
            {
                var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), $"/PID {process.Id} /T /F")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using (var kill = Process.Start(info)) kill.WaitForExit(KillTimeoutMs);
                if (!process.HasExited) process.Kill();
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {
                // it finished just now
            }
        }

        // Null when it ran past the timeout.
        private static (int exitCode, string output, string error)? Run(string ytDlpPath, string arguments, int timeoutMs)
        {
            var info = new ProcessStartInfo(ytDlpPath, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var process = Process.Start(info))
            {
                var output = Task.Run(() => process.StandardOutput.ReadToEnd());
                var error = Task.Run(() => process.StandardError.ReadToEnd());
                if (!process.WaitForExit(timeoutMs))
                {
                    KillTree(process);
                    return null;
                }
                return (process.ExitCode, output.Result, error.Result);
            }
        }
    }
}
