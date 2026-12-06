using System;
using System.IO;
using System.Threading;

namespace UniPlaySong.Services
{
    // Tells its owner when files matching a name pattern change in one folder - used to notice a theme pack swapping
    // its music (UPS_ThemePackBGAudio*.*) while it plays. Knows folders, not music.
    //
    // Windows reports the changes (no polling): idle, this is one open folder handle and an 8 KB buffer, no thread and
    // no running timer. Only the watched folder, no subfolders, and only names matching the pattern reach this code.
    public sealed class ThemePackAudioWatcher : IDisposable
    {
        // Tuning
        // A copy raises several change events, one per chunk written; act once the folder has been quiet this long,
        // so the file is whole. One-shot: restarted by each event, idle otherwise.
        private const int SettleMs = 500;

        private readonly Action _onChanged;
        private readonly Timer _settle;
        private FileSystemWatcher _watcher;

        // onChanged runs on a thread-pool thread; the owner moves it to the UI thread
        public ThemePackAudioWatcher(Action onChanged)
        {
            _onChanged = onChanged;
            _settle = new Timer(_ => _onChanged(), null, Timeout.Infinite, Timeout.Infinite);
        }

        // Starts watching folder for files matching pattern, or keeps watching if it already is.
        // A null or missing folder stops watching.
        public void Watch(string folder, string pattern)
        {
            if (_watcher != null && string.Equals(_watcher.Path, folder, StringComparison.OrdinalIgnoreCase))
                return;
            Stop();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                return;

            _watcher = new FileSystemWatcher(folder, pattern)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime
            };
            _watcher.Created += OnEvent;
            _watcher.Changed += OnEvent;
            _watcher.Deleted += OnEvent;
            _watcher.Renamed += OnEvent;
            // The buffer overflowed and changes were lost: check anyway
            _watcher.Error += (s, e) => Settle();
            _watcher.EnableRaisingEvents = true;
        }

        public void Stop()
        {
            if (_watcher == null) return;
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
            _settle.Change(Timeout.Infinite, Timeout.Infinite);
        }

        public void Dispose()
        {
            Stop();
            _settle.Dispose();
        }

        private void OnEvent(object sender, FileSystemEventArgs e) => Settle();

        private void Settle() => _settle.Change(SettleMs, Timeout.Infinite);
    }
}
