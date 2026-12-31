using System;
using System.Collections.Generic;
using Playnite.SDK.Models;
using UniPlaySong.Models;
using UniPlaySong.Services;

namespace DashboardTestApp
{
    public class MockMusicPlaybackService : IMusicPlaybackService
    {
        private HashSet<PauseSource> _pauseSources = new HashSet<PauseSource>();

        public bool IsPlaying { get; set; }
        public bool IsPaused => _pauseSources.Count > 0;
        public bool IsRadioYieldedToGameMusic { get; set; }
        public bool IsLoaded { get; set; }
        public TimeSpan? CurrentTime { get; set; }
        public string CurrentSongPath { get; set; }
        public Game CurrentGame { get; set; }
        public int CurrentGameSongCount { get; set; }
        public bool IsPlayingDefaultMusic { get; set; }
        public bool IsPlayingBundledPreset { get; set; }
        public bool IsPlayingPoolBasedDefault { get; set; }
        public bool SuppressAutoLoop { get; set; }

        public HashSet<PauseSource> ActivePauseSources => _pauseSources;

        public event Action<global::UniPlaySong.UniPlaySongSettings> OnMusicStopped;
        public event Action<global::UniPlaySong.UniPlaySongSettings> OnMusicStarted;
        public event Action OnSongEnded;
        public event Action OnPlaybackStateChanged;
        public event Action OnSongCountChanged;
        public event Action<string> OnSongChanged;
        public event Action<string> OnNeedsPlayerSwitch;

        public void AddPauseSource(PauseSource source)
        {
            _pauseSources.Add(source);
            System.Diagnostics.Debug.WriteLine($"[MockMain] AddPauseSource({source})");
            OnPlaybackStateChanged?.Invoke();
        }

        public void RemovePauseSource(PauseSource source)
        {
            _pauseSources.Remove(source);
            System.Diagnostics.Debug.WriteLine($"[MockMain] RemovePauseSource({source})");
            OnPlaybackStateChanged?.Invoke();
        }

        public void ConvertPauseSource(PauseSource from, PauseSource to) { _pauseSources.Remove(from); _pauseSources.Add(to); }
        public void AddPauseSourceImmediate(PauseSource source) => AddPauseSource(source);
        public void RemovePauseSourceImmediate(PauseSource source) => RemovePauseSource(source);
        public bool HasPauseSource(PauseSource source) => _pauseSources.Contains(source);
        public bool IsGameSessionActive { get; private set; }
        public void SetGameSession(System.Guid? gameId) => IsGameSessionActive = gameId.HasValue;
        public global::UniPlaySong.UniPlaySongSettings CurrentSettings { get; private set; }
        public void RefreshSettings(global::UniPlaySong.UniPlaySongSettings settings) => CurrentSettings = settings;
        public void PlayGameMusic(Game game) { }
        public void PlayGameMusic(Game game, global::UniPlaySong.UniPlaySongSettings settings) { }
        public void PlayGameMusic(Game game, global::UniPlaySong.UniPlaySongSettings settings, bool forceReload) { }
        public void PlaySong(Game game, string songPath) { }
        public bool PlayFile(string path, Game selectedGame) => true;
        public void PlayDefaultMusicInterim(Game game, global::UniPlaySong.UniPlaySongSettings settings) { }
        public void Stop() { IsPlaying = false; }
        public void Shutdown() { IsPlaying = false; }
        public void ReplacePlayer(IMusicPlayer player) { }
        public void DropSourcesNowSuppressed(UniPlaySong.UniPlaySongSettings settings) { }
        public void Pause() { }
        public void Resume() { }
        public void PauseImmediate() { }
        public void ResumeImmediate() { }
        public void PauseForJingle() { }
        public void ResumeFromJingle() { }
        public List<string> GetAvailableSongs(Game game) => new List<string>();
        public void SetVolume(double volume) { }
        public double GetVolume() => 0.5;
        public bool IsMuted { get; set; }
        public void SetVolumeMultiplier(double multiplier) { }
        public void SetIdleVolumeMultiplier(double multiplier) { }
        public void SetDefaultSongPoolProvider(Func<global::UniPlaySong.DefaultMusicSource, global::UniPlaySong.UniPlaySongSettings, List<string>> provider) { }
        public void SetThemeMusicProvider(Func<string> provider) { }
        public void ReloadThemeMusic() { }
        public void SetFilterActiveProvider(Func<bool> provider) { }

        public void SetUserWarningHandler(System.Action<string, string> handler) { }
        public void SetWindowStateVerifier(System.Action verifier) { }
        public void SetRadioSongPoolProvider(Func<global::UniPlaySong.RadioMusicSource, global::UniPlaySong.UniPlaySongSettings, List<string>> provider) { }
        public bool StartRadioPlayback(global::UniPlaySong.UniPlaySongSettings settings) { return true; }
        public void StopRadioMode() { }
        public IReadOnlyList<string> RadioUpNext => new string[0];
#pragma warning disable CS0067 // the mock never raises it
        public event Action<IReadOnlyList<string>> OnRadioUpNextChanged;
#pragma warning restore CS0067
        public bool PlayNextInRadio(Playnite.SDK.Models.Game game) => false;
        public bool PlayRadioQueued(string path) => false;
        public void ClearRadioUpNext() { }
        public void ClearLastDefaultMusicPath() { }
        public void LoadAndPlayFile(string filePath) { }
        public void LoadAndPlayFileFrom(string filePath, TimeSpan startFrom) { }
        public void PlayPreview(string filePath, double volume) { }
        public void SkipToNextSong() { }
        public void RestartCurrentSong() { }
        public void TogglePlayPauseInternal() { }
        public double GetInternalVolume() => 0.0;
        public void SetInternalVolume(double volume0to1) { }
        public void RefreshSongCount() { }
        public void MarkInitializationComplete() { }
        public void NotifyManualStart() { }
        public bool IsInRadioMode => false;
        public bool UserHasManuallyStartedThisSession => false;
        public TimeSpan? GetCurrentSongTotalTime() => null;
        public TimeSpan? GetCurrentSongCurrentTime() => null;
        public bool CanSeek => false;
        public void Seek(TimeSpan position) { }
        public void StartCrossfadeIntoNext(string nextPath, double durationSeconds) { }
    }
}
