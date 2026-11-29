using System;
using System.Windows.Threading;
using Playnite.SDK;
using UniPlaySong.Common;

namespace UniPlaySong.Services
{
    // Polls the current song's position and fires a crossfade into the next song when
    // the remaining time drops to the configured crossfade duration. Used by
    // MusicPlaybackService in place of ScheduleSongEndFade when EnableTrueCrossfade is on.
    //
    // Owns a single 500ms DispatcherTimer. Fires crossfade at most once per scheduled
    // session; the timer stops itself after firing or when explicitly cancelled.
    //
    // Next-song selection is delegated to MusicPlaybackService via a Func<string> at
    // schedule time — this captures the current auto-advance CONTEXT (radio pool /
    // default pool / RandomizeOnMusicEnd game folder).
    public class CrossfadeCoordinator
    {
        private const string LogPrefix = "Crossfade";
        private const int PollIntervalMs = 500;
        private const double PhraseFinePollSeconds = 3;   // this close to a phrase boundary, poll every...
        private const int PhraseFinePollMs = 100;         // ...this often, so the crossfade starts on the boundary

        private readonly IMusicPlaybackService _playbackService;
        private readonly Func<UniPlaySongSettings> _settingsGetter;
        private readonly FileLogger _fileLogger;

        private DispatcherTimer _pollTimer;
        private Func<string> _nextSongPicker;
        private bool _hasFired;

        // song path, song length s, crossfade s -> the second to start the crossfade at (a phrase boundary), or null for
        // the usual point. Asked once per song; null when no analysis is known (PhraseBoundary, SongAnalysisCache).
        private readonly Func<string, double, double, double?> _firePoint;
        private double? _songFirePoint;
        private bool _firePointSettled;   // found, or too late in the song for one to matter

        public CrossfadeCoordinator(
            IMusicPlaybackService playbackService,
            Func<UniPlaySongSettings> settingsGetter,
            FileLogger fileLogger,
            Func<string, double, double, double?> firePoint = null)
        {
            _playbackService = playbackService ?? throw new ArgumentNullException(nameof(playbackService));
            _settingsGetter = settingsGetter ?? throw new ArgumentNullException(nameof(settingsGetter));
            _fileLogger = fileLogger;
            _firePoint = firePoint;
        }

        // Starts polling for the current song. When position reaches
        // (TotalTime - crossfadeDuration), invokes the picker and fires the crossfade.
        // Cancels any previous polling session first.
        //
        // nextSongPicker: delegate that picks the next song when crossfade fires.
        // Returns null/empty to skip crossfade (fallback to sequential behavior).
        public void ScheduleCrossfade(Func<string> nextSongPicker)
        {
            Cancel();

            if (nextSongPicker == null)
            {
                _fileLogger?.Warn($"[{LogPrefix}] ScheduleCrossfade called with null picker — ignoring.");
                return;
            }

            _nextSongPicker = nextSongPicker;
            _hasFired = false;
            _songFirePoint = null;
            _firePointSettled = false;

            _pollTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(PollIntervalMs)
            };
            _pollTimer.Tick += OnPollTick;
            _pollTimer.Start();

            _fileLogger?.Debug($"[{LogPrefix}] Polling started (500ms interval)");
        }

        public void Cancel()
        {
            if (_pollTimer != null)
            {
                _pollTimer.Stop();
                _pollTimer.Tick -= OnPollTick;
                _pollTimer = null;
                _fileLogger?.Debug($"[{LogPrefix}] Polling cancelled");
            }
            _nextSongPicker = null;
            _hasFired = false;
        }

        private void OnPollTick(object sender, EventArgs e)
        {
            try
            {
                if (_hasFired) { Cancel(); return; }

                var settings = _settingsGetter();
                if (settings == null || !settings.EnableTrueCrossfade)
                {
                    _fileLogger?.Debug($"[{LogPrefix}] Setting off mid-poll — cancelling.");
                    Cancel();
                    return;
                }

                var totalTime = _playbackService.GetCurrentSongTotalTime();
                var currentTime = _playbackService.GetCurrentSongCurrentTime();

                if (totalTime == null || currentTime == null)
                {
                    // Song unloaded or backend swap in progress — just keep polling.
                    return;
                }

                double crossfadeDuration = settings.CrossfadeDurationSeconds;
                double remainingSeconds = (totalTime.Value - currentTime.Value).TotalSeconds;

                // An analysed song starts the crossfade on a phrase boundary a little before the usual point
                // Asked on every poll until found: the background analysis may finish a few seconds into the song
                if (!_firePointSettled)
                {
                    _songFirePoint = _firePoint?.Invoke(_playbackService.CurrentSongPath, totalTime.Value.TotalSeconds, crossfadeDuration);
                    if (_songFirePoint != null)
                        _fileLogger?.Debug($"[{LogPrefix}] Phrase boundary at {_songFirePoint:0.00}s (usual point {totalTime.Value.TotalSeconds - crossfadeDuration - Constants.CrossfadeMarginSeconds:0.00}s)");
                    _firePointSettled = _songFirePoint != null
                        || remainingSeconds <= crossfadeDuration + Constants.CrossfadeMarginSeconds + Constants.PhraseWindowSeconds;
                }
                if (_songFirePoint != null)
                {
                    double untilFire = _songFirePoint.Value - currentTime.Value.TotalSeconds;
                    if (untilFire > 0)
                    {
                        // poll finely near the boundary so the crossfade lands on it
                        _pollTimer.Interval = TimeSpan.FromMilliseconds(untilFire < PhraseFinePollSeconds ? PhraseFinePollMs : PollIntervalMs);
                        return;
                    }
                }
                // Need CrossfadeMarginSeconds of post-crossfade buffer to be safe (per spec).
                else if (remainingSeconds > crossfadeDuration + Constants.CrossfadeMarginSeconds)
                {
                    // Not yet — keep polling.
                    return;
                }

                if (remainingSeconds < crossfadeDuration)
                {
                    // Song is ending too fast — crossfade duration won't fit. Skip this
                    // transition; fall back to sequential (OnMediaEnded will handle normally).
                    _fileLogger?.Debug($"[{LogPrefix}] Song too close to EOF ({remainingSeconds:F2}s remaining < {crossfadeDuration}s) — skipping crossfade.");
                    Cancel();
                    return;
                }

                // Time to fire.
                var picker = _nextSongPicker;
                if (picker == null) { Cancel(); return; }

                string nextPath;
                try
                {
                    nextPath = picker();
                }
                catch (Exception ex)
                {
                    _fileLogger?.Error($"[{LogPrefix}] Picker threw: {ex.Message}");
                    Cancel();
                    return;
                }

                if (string.IsNullOrEmpty(nextPath))
                {
                    _fileLogger?.Debug($"[{LogPrefix}] Picker returned empty — skipping crossfade.");
                    Cancel();
                    return;
                }

                _hasFired = true;
                _fileLogger?.Info($"[{LogPrefix}] Firing crossfade into {System.IO.Path.GetFileName(nextPath)} over {crossfadeDuration}s (remaining={remainingSeconds:F2}s)");
                _playbackService.StartCrossfadeIntoNext(nextPath, crossfadeDuration);

                // Stop polling — fire-once semantics. Subsequent promotion will trigger
                // MarkSongStart() on the new primary, which will call ScheduleCrossfade
                // again with a fresh picker.
                Cancel();
            }
            catch (Exception ex)
            {
                _fileLogger?.Error($"[{LogPrefix}] OnPollTick error: {ex.Message}");
                Cancel();
            }
        }
    }
}
