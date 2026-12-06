using System;
using System.IO;

namespace UniPlaySong.Services
{
    // Keeps a private copy of the theme pack's music (UPS_ThemePackBGAudio*.*) and plays that instead of the pack's file.
    //
    // Theme pack systems apply a pack by writing files into the theme's audio folder at runtime. The player holds the
    // file it plays open, so playing the pack's file directly would block (or race) a pack overwriting it. Playing a
    // copy leaves the pack's file free, and the copy's name changes whenever the pack's file does, so a new name is how
    // the playback path tells "a pack swapped the music" from "same song, carry on".
    //
    // Checked on demand (each time theme music is about to play) - nothing watches the folder.
    public class ThemeMusicCopy
    {
        private readonly string _cacheDir;
        private string _currentCopy;

        public ThemeMusicCopy(string cacheDir)
        {
            _cacheDir = cacheDir;
        }

        // Returns the copy of sourcePath to play, copying only when the source changed since the last copy.
        // Null when there is no source. When the source can't be read (a pack still writing it), the previous copy.
        public string Refresh(string sourcePath)
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                return null;

            try
            {
                var source = new FileInfo(sourcePath);
                // Named after the source's name, size and write time: same name means same file, across restarts too
                var copyPath = Path.Combine(_cacheDir,
                    $"{Path.GetFileNameWithoutExtension(sourcePath)}_{source.Length:x}_{source.LastWriteTimeUtc.Ticks:x}" +
                    source.Extension.ToLowerInvariant());

                if (!File.Exists(copyPath))
                {
                    Directory.CreateDirectory(_cacheDir);
                    // Copy under a temp name and rename, so a failed copy never leaves a half file under the real name
                    var tempPath = copyPath + ".tmp";
                    File.Copy(sourcePath, tempPath, overwrite: true);
                    File.Move(tempPath, copyPath);
                }

                _currentCopy = copyPath;
                DeleteOtherCopies(copyPath);
                return copyPath;
            }
            catch (Exception ex)
            {
                Common.GatedLogger.Get()?.Warn($"ThemeMusicCopy: could not copy {sourcePath} ({ex.Message}); keeping the previous copy");
                return _currentCopy != null && File.Exists(_currentCopy) ? _currentCopy : null;
            }
        }

        // Best effort: a copy the player still has open is skipped and goes on a later refresh.
        private void DeleteOtherCopies(string keep)
        {
            foreach (var file in Directory.GetFiles(_cacheDir))
            {
                if (string.Equals(file, keep, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(file); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
