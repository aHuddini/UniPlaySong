using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Playnite.SDK;
using UniPlaySong.Common;
using UniPlaySong.Models;

namespace UniPlaySong.Downloaders
{
    // The one song preview a download dialog is loading or playing. Starting another drops the current one: its
    // download is cancelled, and if it finishes anyway nobody hears about it. It knows files, not players.
    // Everything public runs on the UI thread, and so do the callbacks, so a cancel and a finish can't cross.
    public class SongPreviewLoader
    {
        private static readonly ILogger Logger = GatedLogger.Get();
        private const string LogPrefix = "SongPreviewLoader";

        // Tuning
        internal const int SettleDelayMs = 300; // a burst of clicks asks the server only for the last song (#6)

        private readonly Func<Song, string, CancellationToken, bool> _download;
        private readonly string _folder;
        private readonly Action<Action> _onUiThread;
        private readonly Dictionary<string, string> _files = new Dictionary<string, string>(); // finished, by song
        private string _currentKey;
        private CancellationTokenSource _current;

        public SongPreviewLoader(Func<Song, string, CancellationToken, bool> download, string folder, Action<Action> onUiThread)
        {
            _download = download;
            _folder = folder;
            _onUiThread = onUiThread;
        }

        public bool IsCurrent(Song song) => _currentKey != null && _currentKey == KeyOf(song);

        // Exactly one of ready (with the file) and failed (with the reason, null when unknown) follows, unless the
        // preview is stopped first. loading comes before them when the song has to be downloaded.
        public void Start(Song song, Action loading, Action<string> ready, Action<string> failed)
        {
            Stop();
            var key = _currentKey = KeyOf(song);
            var token = (_current = new CancellationTokenSource()).Token;

            if (_files.TryGetValue(key, out var file) && File.Exists(file))
            {
                ready(file);
                return;
            }

            loading();
            Task.Run(() => Load(song, key, token, ready, failed));
        }

        public void Stop()
        {
            _current?.Cancel();
            _current = null;
            _currentKey = null;
        }

        // For when the dialog closes: stops, and deletes every preview it downloaded.
        public void Clear()
        {
            Stop();
            foreach (var file in _files.Values) Discard(file);
            _files.Clear();
        }

        private void Load(Song song, string key, CancellationToken token, Action<string> ready, Action<string> failed)
        {
            if (token.WaitHandle.WaitOne(SettleDelayMs)) return;

            var file = NewFile(song);
            var downloaded = false;
            string reason;
            try
            {
                Directory.CreateDirectory(_folder);
                downloaded = _download(song, file, token) && File.Exists(file);
                reason = DownloadFailure.Reason; // same thread as the download
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] Preview download failed for '{song.Name}'");
                reason = ex.Message;
            }

            _onUiThread(() =>
            {
                if (token.IsCancellationRequested)
                {
                    Discard(file);
                }
                else if (downloaded)
                {
                    _files[key] = file;
                    ready(file);
                }
                else
                {
                    Stop(); // so the next click tries again instead of stopping nothing
                    Discard(file);
                    failed(reason);
                }
            });
        }

        private static string KeyOf(Song song) => $"{song.Source}:{song.Id}";

        // A new name each time: a cancelled download may still be letting go of its files when the song is asked for
        // again. No dot before the extension, because yt-dlp's intermediate files are found by the part before it.
        private string NewFile(Song song)
        {
            var extension = Path.GetExtension(song.Id);
            if (!Constants.SupportedAudioExtensionsLowercase.Contains(extension)) extension = Constants.DefaultAudioExtension;
            return Path.Combine(_folder, $"preview_{Guid.NewGuid():N}{extension}");
        }

        // The file and whatever a cancelled download left beside it (.part, .webm). One still in use stays behind;
        // the whole folder is emptied when Playnite starts.
        private void Discard(string file)
        {
            try
            {
                foreach (var leftover in Directory.GetFiles(_folder, Path.GetFileNameWithoutExtension(file) + "*"))
                    File.Delete(leftover);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Logger.DebugIf(LogPrefix, $"Preview file left for the next start: {ex.Message}");
            }
        }
    }
}
