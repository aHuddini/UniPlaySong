using System;
using System.IO;
using System.Linq;
using Playnite.SDK;

namespace UniPlaySong.Common
{
    // Status of the Active Theme UPS Audio feature for the currently active fullscreen theme.
    public enum ActiveThemeUpsStatus
    {
        NotApplicable,      // Could not resolve a fullscreen theme (Desktop only, or theme ID lookup failed)
        Ready,              // UPS_BackgroundAudio.* found — UPS will play it
        CanBeCreated,       // No UPS file but background.* exists — settings UI offers a one-click copy
        Unsupported         // Neither file exists — theme dev must add one
    }

    public class ActiveThemeStatusInfo
    {
        public ActiveThemeUpsStatus Status { get; set; }
        public string ThemeName { get; set; }            // Display name from theme.yaml (falls back to dir name)
        public string ThemeDirectory { get; set; }       // Resolved active-theme folder
        public string UpsAudioPath { get; set; }         // Full path if Status == Ready
        public string BackgroundSourcePath { get; set; } // Full path if Status == CanBeCreated
    }

    public class CopyResult
    {
        public bool Success { get; set; }
        public string TargetPath { get; set; }
        public string ErrorMessage { get; set; }
    }

    // Resolves the active fullscreen theme's UPS audio file.
    //
    // Strict UPS_BackgroundAudio.* filename only — no fallback to background.*: Playnite's
    // built-in SDL player opens background.* at the same time in fullscreen, which glitches playback.
    public static class PlayniteThemeHelper
    {
        private static readonly string[] SupportedExtensions = { ".mp3", ".ogg", ".wav", ".flac" };
        private const string UpsAudioBaseName = "UPS_BackgroundAudio";
        public const string ThemePackAudioBaseName = "UPS_ThemePackBGAudio";
        private const string LegacyBackgroundBaseName = "background";

        // API reference for active theme lookup (set once during plugin init)
        private static IPlayniteAPI _api;

        // Cached active theme music path (resolved on first access; invalidated by InvalidateCache())
        private static string _activeThemeUpsAudioPath;
        private static bool _activeThemeScanned;

        // The theme ID the cached path was resolved for. When the active theme differs,
        // the cache is stale and must be rebuilt — this is what makes the path always a
        // function of the CURRENT theme rather than a value persisted from a prior one.
        private static string _cachedThemeId;

        // Per-rarity achievement-sound cache. Keyed by rarity; wiped whenever the active theme
        // changes (tracked by _achievementThemeId) or InvalidateCache() runs. A cached null means
        // "scanned, theme has no sound for this rarity" — distinct from "not scanned yet".
        private static readonly System.Collections.Generic.Dictionary<string, string> _achievementSoundCache =
            new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static string _achievementThemeId;
        private const string AchievementAudioSubfolder = "Achievements";

        // Call once during plugin initialization to enable active theme lookup
        public static void Initialize(IPlayniteAPI api)
        {
            _api = api;
        }

        // Returns the active theme's UPS_BackgroundAudio.* path, or null if not present.
        // Does NOT fall back to background.* — that file belongs to Playnite's SDL player.
        //
        // Cache hit only when we already scanned for THIS exact theme. A different (or first)
        // theme ID forces a fresh scan, so a prior theme's path can never leak through.
        public static string FindActiveThemeUpsAudioFile()
        {
            var currentThemeId = GetActiveFullscreenThemeId();

            // Cache hit only when we already scanned for THIS exact theme. A different
            // (or first) theme ID forces a fresh scan, so a prior theme's path can never
            // leak through. Resolving the theme ID is cheap (one settings read / small file).
            if (_activeThemeScanned && string.Equals(_cachedThemeId, currentThemeId, StringComparison.OrdinalIgnoreCase))
            {
                return _activeThemeUpsAudioPath;
            }

            _activeThemeScanned = true;
            _cachedThemeId = currentThemeId;
            _activeThemeUpsAudioPath = ScanForUpsAudioFile();
            return _activeThemeUpsAudioPath;
        }

        // Returns the theme pack music override, UPS_ThemePackBGAudio*.* in the active theme's audio folder, or null.
        // Theme pack systems write it at runtime, so it is NOT cached: the theme ID stays the same while packs change.
        public static string FindActiveThemePackAudioFile()
        {
            var audioDir = ActiveThemeAudioDirectory();
            try
            {
                return audioDir == null ? null : FindNewestPackAudio(audioDir);
            }
            catch (Exception ex)
            {
                global::UniPlaySong.Common.GatedLogger.Get()?.Error(ex, "PlayniteThemeHelper: Error finding theme pack audio file");
                return null;
            }
        }

        // True for a file theme music can play: an existing file with a theme-music extension inside Playnite's own data
        // (a plugin's ExtensionsData folder, a theme folder). Guards playnite://uniplaysong/thememusic/<path>, which any
        // program or web link can fire, and whose pick is saved and replayed every session:
        // - Outside Playnite's data is refused, so a link can't make UPS's native decoders parse a file a browser just
        //   dropped into Downloads or Temp. Theme plugins keep their tracks in their own data folder anyway.
        // - Everything that is not a plain local-drive path (UNC \\host\share, \\?\ device paths, mapped network drives)
        //   is refused BEFORE the file system is touched: even File.Exists on a UNC path opens an SMB connection that
        //   sends the user's NTLM credentials to that host.
        public static bool IsThemeMusicFile(string path)
            => IsAllowedFile(path, ext => Array.IndexOf(SupportedExtensions, ext.ToLowerInvariant()) >= 0, onlyPlayniteData: true);

        // True for a file playnite://uniplaysong/playfile/<path> may play: decided by file type, wherever the file is
        // (owner's choice: a file manager's songs can be anywhere). Unlike a theme music pick it plays once and is never
        // saved. Network share and device paths are still refused, for the credentials reason above; a mapped drive is a
        // server the user already signed in to. No emulated formats: they need the other player, and swapping it stops
        // the music this is meant to return to.
        public static bool IsPlayableFile(string path)
            => IsAllowedFile(path, ext => Constants.SupportedAudioExtensionsLowercase.Contains(ext) && !Audio.EmulatedFormats.Contains(ext), onlyPlayniteData: false);

        private static bool IsAllowedFile(string path, Func<string, bool> isSupported, bool onlyPlayniteData)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || path.StartsWith(@"\\") || path.StartsWith("//"))
                    return false;
                if (!isSupported(Path.GetExtension(path)))
                    return false;

                // "C:\..." only: a drive letter, colon, separator - not relative, not drive-relative ("C:music.mp3").
                // GetFullPath is then string work (no I/O) that folds "..".
                if (path.Length < 3 || !char.IsLetter(path[0]) || path[1] != ':' || (path[2] != '\\' && path[2] != '/'))
                    return false;
                var full = Path.GetFullPath(path);
                if (!onlyPlayniteData)
                    return File.Exists(full);
                if (!GetPlayniteDataRoots().Any(root => IsInside(full, root)))
                    return false;
                if (new DriveInfo(full.Substring(0, 1)).DriveType == DriveType.Network)
                    return false;

                return File.Exists(full);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException ||
                                       ex is PathTooLongException || ex is System.Security.SecurityException)
            {
                return false; // illegal characters, "C:x:y", over-long paths
            }
        }

        // fullPath (already GetFullPath'd) lies under folder, compared on whole folder names: "Playnite2" is not inside "Playnite"
        private static bool IsInside(string fullPath, string folder)
        {
            if (string.IsNullOrWhiteSpace(folder)) return false;
            var prefix = Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        // The active theme's pick through playnite://uniplaysong/thememusic (settings' ThemeMusicOverrides, keyed by
        // theme ID), or null when it has none or the file is gone. Shared by playback and the settings status.
        public static string FindActiveThemePick(System.Collections.Generic.IDictionary<string, string> overrides)
        {
            var themeId = GetActiveFullscreenThemeId();
            return themeId != null && overrides != null && overrides.TryGetValue(themeId, out var path) && IsThemeMusicFile(path)
                ? path
                : null;
        }

        // The active fullscreen theme's audio folder (it may not exist), or null when no theme resolves.
        public static string ActiveThemeAudioDirectory()
        {
            try
            {
                var themeDir = ResolveActiveThemeDirectory();
                return string.IsNullOrWhiteSpace(themeDir) ? null : Path.Combine(themeDir, "audio");
            }
            catch (Exception ex)
            {
                global::UniPlaySong.Common.GatedLogger.Get()?.Error(ex, "PlayniteThemeHelper: Error resolving the theme's audio folder");
                return null;
            }
        }

        // Any name starting UPS_ThemePackBGAudio (UPS_ThemePackBGAudio_Dreamcast.mp3), so a pack can add its own file
        // instead of overwriting one UPS may be playing. Several present: the one that arrived last. File.Copy keeps the
        // source's write time, so a file copied in today can carry an old one; its creation time is today.
        public static string FindNewestPackAudio(string audioDir)
        {
            if (!Directory.Exists(audioDir)) return null;

            string newest = null;
            var newestArrival = DateTime.MinValue;
            foreach (var file in PackAudioFiles(audioDir))
            {
                var created = File.GetCreationTimeUtc(file);
                var written = File.GetLastWriteTimeUtc(file);
                var arrival = created > written ? created : written;
                if (newest == null || arrival > newestArrival)
                {
                    newest = file;
                    newestArrival = arrival;
                }
            }
            return newest;
        }

        // Every UPS_ThemePackBGAudio*.* audio file in audioDir (none when it doesn't exist). The settings page recycles
        // them all to hand the theme its own music back: removing only the newest would surface an older one.
        public static string[] PackAudioFiles(string audioDir)
        {
            if (!Directory.Exists(audioDir)) return new string[0];
            return Directory.GetFiles(audioDir, ThemePackAudioBaseName + "*")
                .Where(f => Array.IndexOf(SupportedExtensions, Path.GetExtension(f).ToLowerInvariant()) >= 0)
                .ToArray();
        }

        // Invalidates the cached path so the next FindActiveThemeUpsAudioFile() re-scans.
        // Called after CreateUpsAudioFromBackground() succeeds and when the user
        // changes the active fullscreen theme.
        public static void InvalidateCache()
        {
            _activeThemeScanned = false;
            _activeThemeUpsAudioPath = null;
            _cachedThemeId = null;
            _achievementSoundCache.Clear();
            _achievementThemeId = null;
        }

        // Returns the active fullscreen theme's achievement sound for a rarity
        // (common|uncommon|rare|ultrarare|hidden|capstone) — audio/Achievements/{rarity}.{wav,mp3,ogg,flac},
        // first match — or null if the theme provides none. Cached per rarity, invalidated on theme
        // change (same mechanism as FindActiveThemeUpsAudioFile).
        public static string FindThemeAchievementSound(string rarity)
        {
            if (string.IsNullOrWhiteSpace(rarity)) return null;
            var key = rarity.Trim().ToLowerInvariant();

            var currentThemeId = GetActiveFullscreenThemeId();
            if (!string.Equals(_achievementThemeId, currentThemeId, StringComparison.OrdinalIgnoreCase))
            {
                _achievementSoundCache.Clear();
                _achievementThemeId = currentThemeId;
            }

            if (_achievementSoundCache.TryGetValue(key, out var cached))
                return cached;

            var resolved = ScanForThemeAchievementSound(key);
            _achievementSoundCache[key] = resolved;
            return resolved;
        }

        // Returns how many of the six rarities the active theme provides a sound for (0..6).
        // Drives the settings status line ("Active theme provides N/6 rarity sounds").
        public static int CountThemeAchievementSounds()
        {
            var rarities = new[] { "common", "uncommon", "rare", "ultrarare", "hidden", "capstone" };
            int count = 0;
            foreach (var r in rarities)
                if (!string.IsNullOrEmpty(FindThemeAchievementSound(r))) count++;
            return count;
        }

        private static string ScanForThemeAchievementSound(string rarity)
        {
            try
            {
                var themeDir = ResolveActiveThemeDirectory();
                if (string.IsNullOrWhiteSpace(themeDir)) return null;

                var achDir = Path.Combine(themeDir, "audio", AchievementAudioSubfolder);
                if (!Directory.Exists(achDir)) return null;

                return FindFileWithBaseName(achDir, rarity);
            }
            catch (Exception ex)
            {
                global::UniPlaySong.Common.GatedLogger.Get()?.Error(ex, "PlayniteThemeHelper: Error finding theme achievement sound");
                return null;
            }
        }

        // Returns rich status for the settings UI: which state to show, what theme is active,
        // whether a one-click copy is possible.
        public static ActiveThemeStatusInfo GetActiveThemeStatus()
        {
            var info = new ActiveThemeStatusInfo { Status = ActiveThemeUpsStatus.NotApplicable };

            try
            {
                var themeDir = ResolveActiveThemeDirectory();
                if (string.IsNullOrWhiteSpace(themeDir))
                    return info;

                info.ThemeDirectory = themeDir;
                info.ThemeName = ReadThemeDisplayName(themeDir) ?? Path.GetFileName(themeDir);

                var audioDir = Path.Combine(themeDir, "audio");
                if (!Directory.Exists(audioDir))
                {
                    info.Status = ActiveThemeUpsStatus.Unsupported;
                    return info;
                }

                var upsPath = FindFileWithBaseName(audioDir, UpsAudioBaseName);
                if (upsPath != null)
                {
                    info.Status = ActiveThemeUpsStatus.Ready;
                    info.UpsAudioPath = upsPath;
                    return info;
                }

                var backgroundPath = FindFileWithBaseName(audioDir, LegacyBackgroundBaseName);
                if (backgroundPath != null)
                {
                    info.Status = ActiveThemeUpsStatus.CanBeCreated;
                    info.BackgroundSourcePath = backgroundPath;
                    return info;
                }

                info.Status = ActiveThemeUpsStatus.Unsupported;
                return info;
            }
            catch (Exception ex)
            {
                global::UniPlaySong.Common.GatedLogger.Get()?.Error(ex, "PlayniteThemeHelper: Error reading active theme status");
                return info;
            }
        }

        // Copies the active theme's background.{ext} to UPS_BackgroundAudio.{ext} in the
        // same audio folder. User-initiated action surfaced through the settings UI.
        // Source extension is preserved (background.ogg -> UPS_BackgroundAudio.ogg).
        public static CopyResult CreateUpsAudioFromBackground()
        {
            var status = GetActiveThemeStatus();
            if (status.Status != ActiveThemeUpsStatus.CanBeCreated)
            {
                return new CopyResult
                {
                    Success = false,
                    ErrorMessage = "No background.* file to copy from in the active theme."
                };
            }

            try
            {
                var sourcePath = status.BackgroundSourcePath;
                var sourceExt = Path.GetExtension(sourcePath);
                var targetPath = Path.Combine(
                    Path.GetDirectoryName(sourcePath) ?? string.Empty,
                    UpsAudioBaseName + sourceExt);

                File.Copy(sourcePath, targetPath, overwrite: true);

                InvalidateCache();

                return new CopyResult { Success = true, TargetPath = targetPath };
            }
            catch (Exception ex)
            {
                return new CopyResult { Success = false, ErrorMessage = ex.Message };
            }
        }

        // === Internal helpers ===

        private static string ScanForUpsAudioFile()
        {
            try
            {
                var themeDir = ResolveActiveThemeDirectory();
                if (string.IsNullOrWhiteSpace(themeDir)) return null;

                var audioDir = Path.Combine(themeDir, "audio");
                if (!Directory.Exists(audioDir)) return null;

                return FindFileWithBaseName(audioDir, UpsAudioBaseName);
            }
            catch (Exception ex)
            {
                global::UniPlaySong.Common.GatedLogger.Get()?.Error(ex, "PlayniteThemeHelper: Error finding UPS audio file");
                return null;
            }
        }

        // Returns Playnite's data-folder roots to probe for themes/config, most-likely
        // first. ConfigurationPath comes from the SDK and is correct for BOTH installed
        // (%AppData%\Playnite) and portable (data folder next to the .exe, any drive)
        // installs, so never hardcode %AppData%. The %AppData% and %LocalAppData% paths
        // are only fallbacks so the built-in Default theme (which can live under
        // %LocalAppData%) still resolves for installed users.
        private static System.Collections.Generic.IEnumerable<string> GetPlayniteDataRoots()
        {
            var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string configPath = null;
            try { configPath = _api?.Paths?.ConfigurationPath; } catch { }
            if (!string.IsNullOrWhiteSpace(configPath) && seen.Add(configPath))
                yield return configPath;

            var roaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Playnite");
            if (seen.Add(roaming)) yield return roaming;

            var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playnite");
            if (seen.Add(local)) yield return local;
        }

        // Returns the full theme directory (parent of the audio/ folder) for the active
        // fullscreen theme, or null if the theme can't be resolved.
        private static string ResolveActiveThemeDirectory()
        {
            var themeId = GetActiveFullscreenThemeId();
            if (string.IsNullOrWhiteSpace(themeId)) return null;

            bool isDefault = themeId == "Playnite_builtin_DefaultFullscreen";

            // Probe each Playnite data root (ConfigurationPath first for portable support).
            foreach (var root in GetPlayniteDataRoots())
            {
                var searchDir = Path.Combine(root, "Themes", "Fullscreen");
                if (!Directory.Exists(searchDir)) continue;

                // Built-in default theme: ID is "Playnite_builtin_DefaultFullscreen", dir is just "Default"
                if (isDefault)
                {
                    var defaultDir = Path.Combine(searchDir, "Default");
                    if (Directory.Exists(defaultDir)) return defaultDir;
                    continue;
                }

                // User-installed themes: directory name matches the theme ID
                var match = Path.Combine(searchDir, themeId);
                if (Directory.Exists(match)) return match;

                // Fall back to case-insensitive name match for filesystems that need it
                foreach (var dir in Directory.GetDirectories(searchDir))
                {
                    if (string.Equals(Path.GetFileName(dir), themeId, StringComparison.OrdinalIgnoreCase))
                        return dir;
                }
            }
            return null;
        }

        // Gets the active fullscreen theme ID from Playnite's config.
        // Tries reflection first (through the SDK wrapper's inner settings field),
        // falls back to reading fullscreenConfig.json directly.
        public static string GetActiveFullscreenThemeId()
        {
            // Approach 1: Reflect through FullscreenSettingsAPI -> inner FullscreenSettings.Theme
            try
            {
                var fullscreenApi = _api?.ApplicationSettings?.Fullscreen;
                if (fullscreenApi != null)
                {
                    var settingsField = fullscreenApi.GetType()
                        .GetField("settings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    if (settingsField != null)
                    {
                        var innerSettings = settingsField.GetValue(fullscreenApi);
                        var themeId = innerSettings?.GetType()
                            .GetProperty("Theme")
                            ?.GetValue(innerSettings) as string;
                        if (!string.IsNullOrWhiteSpace(themeId))
                            return themeId;
                    }
                }
            }
            catch { }

            // Approach 2: Read from fullscreenConfig.json. Probe each Playnite data root
            // so portable installs (data folder next to the .exe, any drive) resolve too,
            // not just %AppData% installs.
            try
            {
                foreach (var root in GetPlayniteDataRoots())
                {
                    var configPath = Path.Combine(root, "fullscreenConfig.json");
                    if (!File.Exists(configPath)) continue;

                    // FileShare.ReadWrite deliberately. This file is Playnite's, and other extensions
                    // write it — PS5 Experience ducks Background Volume through it, and Playnite
                    // itself rewrites it on every exit. A plain ReadAllText holds FileShare.Read for
                    // the duration, which makes a concurrent write fail with a sharing violation.
                    // UniPlaySong has no business risking that over a theme-id lookup.
                    string json;
                    using (var fs = new FileStream(configPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(fs))
                        json = reader.ReadToEnd();
                    var key = "\"Theme\"";
                    var idx = json.IndexOf(key, StringComparison.OrdinalIgnoreCase);
                    if (idx >= 0)
                    {
                        var colonIdx = json.IndexOf(':', idx + key.Length);
                        var quoteStart = json.IndexOf('"', colonIdx + 1);
                        var quoteEnd = json.IndexOf('"', quoteStart + 1);
                        if (quoteStart >= 0 && quoteEnd > quoteStart)
                            return json.Substring(quoteStart + 1, quoteEnd - quoteStart - 1);
                    }
                }
            }
            catch { }

            return null;
        }

        // Reads "Name:" from theme.yaml so the settings UI can show "Aniki ReMake" instead of
        // the raw theme-ID directory name. Best-effort; returns null on any failure.
        private static string ReadThemeDisplayName(string themeDir)
        {
            try
            {
                var yamlPath = Path.Combine(themeDir, "theme.yaml");
                if (!File.Exists(yamlPath)) return null;

                var lines = File.ReadAllLines(yamlPath);
                foreach (var line in lines)
                {
                    var trimmed = line.TrimStart();
                    if (!trimmed.StartsWith("Name:", StringComparison.OrdinalIgnoreCase)) continue;

                    var value = trimmed.Substring("Name:".Length).Trim().Trim('"', '\'');
                    return string.IsNullOrWhiteSpace(value) ? null : value;
                }
            }
            catch { }
            return null;
        }

        private static string FindFileWithBaseName(string audioDir, string baseName)
        {
            foreach (var ext in SupportedExtensions)
            {
                var filePath = Path.Combine(audioDir, baseName + ext);
                if (File.Exists(filePath)) return filePath;
            }
            return null;
        }
    }
}
