using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

using Playnite.SDK;
using UniPlaySong.Audio;
using UniPlaySong.Common;

namespace UniPlaySong.Services
{
    // NAudio-based music player with persistent mixer architecture. A single WaveOutEvent + MixingSampleProvider
    // lives for the lifetime of the player. Songs are swapped via AddMixerInput/RemoveMixerInput — no device
    // create/destroy per song. This eliminates the ~70ms UI-thread freeze from WaveOutEvent lifecycle on every game
    // switch.
    public class NAudioMusicPlayer : IMusicPlayer, IDisposable
    {
        private static readonly ILogger Logger = global::UniPlaySong.Common.GatedLogger.Get();
        private const string LogPrefix = "NAudioPlayer";
        private FileLogger _fileLogger;

        private readonly SettingsService _settingsService;
        private bool _isDisposed;

        // Fixed mixer format — all songs resampled to match
        private static readonly WaveFormat MixerFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

        // How far the device has really played; lets the visualizer show what is heard, not what was just queued.
        // Outlives each persistent layer, because visualizer taps keep a reference across a device rebuild.
        private readonly OutputClock _outputClock = new OutputClock(MixerFormat);

        // When true, Load() won't set VisualizationDataProvider.Current (for multi-instance support)
        public bool SuppressVisualizationProvider { get; set; }

        // Persistent infrastructure (created once on first Load, torn down by Dispose
        // OR by ReleaseAudioDevice() when the AudioDeviceRegistry releases
        // devices on idle/lock/suspend so Windows can sleep)
        private WaveOutEvent _outputDevice;
        private MixingSampleProvider _mixer;              // game-music inputs, pre-master
        private MixingSampleProvider _outputMixer;        // master + external source, feeds device
        private CalmDownProcessor _calmDownProcessor;
        private SmoothVolumeSampleProvider _volumeProvider;
        private bool _persistentLayerInitialized;

        // Per-song chain (created on Load, removed on Close)
        // WaveStream base type supports both AudioFileReader (MP3/WAV/FLAC) and VorbisWaveReader (OGG)
        private WaveStream _audioFile;
        private EffectsChain _effectsChain;
        private VisualizationDataProvider _visualizationProvider;
        private SongEndDetectorSampleProvider _songEndDetector;
        private ISampleProvider _mixerInput; // Final provider added to mixer (after format normalization)

        // Per-input volume provider, wrapped between the song's normalized chain and the mixer.
        // Only created when EnableTrueCrossfade is true; the mixer-level _volumeProvider handles
        // master volume otherwise. Enables independent per-song volume ramps during crossfade.
        private SmoothVolumeSampleProvider _primaryInputVolume;

        // Secondary song state used only during a crossfade (next song overlapping with current).
        // All null when not crossfading. Populated by StartCrossfadeIntoNext().
        private SmoothVolumeSampleProvider _secondaryInputVolume;
        private WaveStream _secondaryAudioFile;
        private EffectsChain _secondaryEffectsChain;
        private VisualizationDataProvider _secondaryVisualizationProvider;
        private SongEndDetectorSampleProvider _secondarySongEndDetector;
        private ISampleProvider _secondaryMixerInput;
        private string _secondarySource;
        public bool IsCrossfading => _secondaryInputVolume != null;

        // External live-source chain (e.g. Spotify capture). Runs the SAME EffectsChain/viz as a file and goes through
        // the SAME persistent mixer, but with its own per-input SmoothVolumeSampleProvider so it's audible regardless
        // of the master fader, and never EOFs (the gate wrapper zero-fills) so there's no SongEndDetector. Held in
        // fields so the chain (and VisualizationDataProvider.Current) isn't GC'd while playing.
        private ISampleProvider _externalInput;
        private EffectsChain _externalEffects;
        private VisualizationDataProvider _externalViz;
        private CalmDownProcessor _externalCalmDown;
        private SmoothVolumeSampleProvider _externalVolume;

        // The mixer the current song's input was added to. "In the mixer" is derived from it, so a teardown or a rebuilt
        // mixer can never leave a stale "yes" behind (which once made every later song silent until restart).
        private MixingSampleProvider _mixerHoldingSong;
        private bool IsInMixer => _mixerHoldingSong != null && _mixerHoldingSong == _mixer;

        // Preloaded file reader — built during fade-out so Load() doesn't pay for it. Guarded because PreLoad
        // runs on a worker thread (building the reader is ~57ms of file I/O, too slow for the UI thread
        // mid-navigation) while Load() consumes it on the UI thread. The lock only ever covers the field swap, never
        // the expensive build.
        private readonly object _preloadLock = new object();
        private WaveStream _preloadedAudioFile;
        private string _preloadedPath;

        // Logical state (replaces PlaybackState checks since WaveOutEvent never stops)
        private bool _isPlaying;
        private bool _logicallyPaused;
        private TimeSpan _pausedPosition;

        // GME async-resume state. When a background gme_seek is running, _seekInFlightTarget
        // holds the position it's seeking to so Pause() can save it without blocking on
        // GmeReader's internal lock (which the seek task owns). _seekCallbacks collects any
        // onReady callbacks from additional Resume() invocations that arrive while the
        // seek is in flight at the same target — all of them fire when the seek completes,
        // unless a Pause arrived during the seek (in which case the callbacks are discarded;
        // the next Resume will kick a fresh seek and fire its own onReady).
        // Guarded by _seekStateLock because Pause/Resume run on the UI thread while the
        // seek's completion dispatch marshals back to the UI thread via BeginInvoke.
        private readonly object _seekStateLock = new object();
        private TimeSpan? _seekInFlightTarget;
        private System.Collections.Generic.List<Action> _seekCallbacks;

        public event EventHandler MediaEnded;
        public event EventHandler<ExceptionEventArgs> MediaFailed;

        public double Volume
        {
            get => _volumeProvider?.Volume ?? 0;
            set
            {
                if (_volumeProvider != null)
                {
                    _fileLogger?.Debug($"[NAudio] Volume SET: {_volumeProvider.Volume:F4} → {value:F4} (instant, cancels ramp)");
                    _volumeProvider.Volume = (float)value;
                }
            }
        }

        public bool IsLoaded { get; private set; }

        // IsActive: true when playing or logically paused (so fader takes Resume path, not Play)
        public bool IsActive => _isPlaying || _logicallyPaused;

        public TimeSpan? CurrentTime => _audioFile?.CurrentTime;
        public TimeSpan? TotalTime => _audioFile?.TotalTime;

        public string Source { get; private set; }

        public NAudioMusicPlayer(SettingsService settingsService, FileLogger fileLogger = null)
        {
            _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
            _fileLogger = fileLogger;
        }

        // Creates the persistent mixer + WaveOutEvent on first use.
        // Mixer uses ReadFully=true so it outputs silence when no inputs are connected.
        private void EnsurePersistentLayer()
        {
            if (_persistentLayerInitialized) return;

            var sw = Stopwatch.StartNew();

            _mixer = new MixingSampleProvider(MixerFormat) { ReadFully = true };

            // CalmDownProcessor sits post-mixer, pre-volume. It applies a
            // low-pass + volume attenuation when CalmDownModeEnabled is set, with
            // an internal S-curve ramp on toggle. Independent of LiveEffectsEnabled —
            // works whether or not the per-song EffectsChain is doing anything.
            _calmDownProcessor = new CalmDownProcessor(_mixer, _settingsService);

            _volumeProvider = new SmoothVolumeSampleProvider(
                _calmDownProcessor,
                getFadeInCurve: () => _settingsService.Current?.NaudioFadeInCurve ?? FadeCurveType.Quadratic,
                getFadeOutCurve: () => _settingsService.Current?.NaudioFadeOutCurve ?? FadeCurveType.Cubic);

            // Output mixer combines the master-faded game-music chain with any external live source. The external source is
            // added here — POST master fader — so game-music pause sources (which ride _volumeProvider to 0, e.g. a
            // fullscreen theme overlay) never silence it. It carries its own per-input volume + overlay gate for its own
            // fades.
            _outputMixer = new MixingSampleProvider(MixerFormat) { ReadFully = true };
            _outputMixer.AddMixerInput(_volumeProvider);

            _outputDevice = new WaveOutEvent();
            _outputDevice.PlaybackStopped += OnPlaybackStopped;
            _outputDevice.Init(_outputClock);
            // The equalizer is the last stage, so it shapes game music and an effected Spotify source alike.
            _outputClock.Attach(new Equalizer(_outputMixer, () => _settingsService.Current), _outputDevice);
            _outputDevice.Play(); // Starts once, runs forever outputting silence until inputs added

            _persistentLayerInitialized = true;

            sw.Stop();
            _fileLogger?.Debug($"[NAudio] EnsurePersistentLayer: {sw.ElapsedMilliseconds}ms (mixer+volume+device+play)");
        }

        // Error recovery: tears down the persistent layer so next Load() rebuilds it
        private void TearDownPersistentLayer()
        {
            try
            {
                if (_outputDevice != null)
                {
                    _outputDevice.PlaybackStopped -= OnPlaybackStopped;
                    _outputDevice.Stop();
                    _outputDevice.Dispose();
                    _outputDevice = null;
                }
                _outputClock.Detach();
                _mixer = null;
                _outputMixer = null;
                _calmDownProcessor = null;
                _volumeProvider = null;
                _persistentLayerInitialized = false;
                _fileLogger?.Debug("[NAudio] TearDownPersistentLayer complete");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] Error tearing down persistent layer");
            }
        }

        // Controller rumble hears each song before its Live Effects, tagged with the song's provider so it follows only
        // the song being played (a crossfade reads two)
        private void TapForRumble(EffectsChain chain, VisualizationDataProvider song)
        {
            var clock = _outputClock;
            chain.Dry = (buffer, offset, samples, channels, rate) => BassKickTap.Process(song, clock, buffer, offset, samples, channels, rate);
        }

        // Creates the appropriate WaveStream reader based on file extension.
        // OGG uses OggFileReader (NVorbis); GME formats use GmeReader; PSF uses PsfReader; all others use AudioFileReader.
        internal static WaveStream CreateAudioReader(string filePath)
        {
            var ext = Path.GetExtension(filePath);
            if (ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase))
                return new OggFileReader(filePath);
            if (GmeNative.IsGmeExtension(ext))
                return new GmeReader(filePath);
            if (PsfFile.IsPsfExtension(ext))
                return new PsfReader(filePath);
            return new AudioFileReader(filePath);
        }

        // Readers that run an emulator rather than decode a stream. They advance in real time while
        // in the mixer and cannot seek back cheaply, so pause detaches them and resume re-attaches.
        private static bool IsEmulatedReader(WaveStream reader)
        {
            return reader is GmeReader || reader is PsfReader;
        }

        public void PreLoad(string filePath)
        {
            try
            {
                var sw = Stopwatch.StartNew();

                // Build OUTSIDE the lock — this is the expensive part and must not block Load().
                WaveStream reader = string.IsNullOrEmpty(filePath) ? null : CreateAudioReader(filePath);

                // Swap in under the lock, then dispose whatever it displaced outside it.
                WaveStream displaced;
                lock (_preloadLock)
                {
                    displaced = _preloadedAudioFile;
                    _preloadedAudioFile = reader;
                    _preloadedPath = reader != null ? filePath : null;
                }
                displaced?.Dispose();

                sw.Stop();
                _fileLogger?.Debug($"[NAudio] PreLoad: {sw.ElapsedMilliseconds}ms — {System.IO.Path.GetFileName(filePath)}");
            }
            catch (Exception ex)
            {
                // Preload is purely an optimisation: on any failure leave the slot empty and let
                // Load() build the reader itself.
                Logger.Error(ex, $"[{LogPrefix}] Failed to preload: {filePath}");
                WaveStream stale;
                lock (_preloadLock)
                {
                    stale = _preloadedAudioFile;
                    _preloadedAudioFile = null;
                    _preloadedPath = null;
                }
                stale?.Dispose();
            }
        }

        public void Load(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                Logger.Warn($"[{LogPrefix}] Load called with null or empty file path");
                return;
            }

            try
            {
                var sw = Stopwatch.StartNew();

                RemoveCurrentSongChain();
                long removeMs = sw.ElapsedMilliseconds;

                EnsurePersistentLayer();
                long persistMs = sw.ElapsedMilliseconds;

                // Use the preloaded reader if the path matches, otherwise load fresh. Claim it under
                // the lock so a worker-thread PreLoad landing at this exact moment can't be observed
                // half-swapped; the stale reader is disposed (and any fresh build happens) outside it.
                bool usedPreload = false;
                WaveStream stalePreload = null;
                lock (_preloadLock)
                {
                    if (_preloadedAudioFile != null && _preloadedPath == filePath)
                    {
                        _audioFile = _preloadedAudioFile;
                        usedPreload = true;
                    }
                    else
                    {
                        stalePreload = _preloadedAudioFile; // preloaded a different song (user moved on)
                    }
                    _preloadedAudioFile = null;
                    _preloadedPath = null;
                }
                stalePreload?.Dispose();
                if (!usedPreload) _audioFile = CreateAudioReader(filePath);
                long readerMs = sw.ElapsedMilliseconds;

                _effectsChain = new EffectsChain((ISampleProvider)_audioFile, _settingsService);
                long chainMs = sw.ElapsedMilliseconds;

                int fftSize = _settingsService.Current?.VizFftSize ?? 1024;
                _visualizationProvider = new VisualizationDataProvider(_effectsChain, fftSize, () => _settingsService.Current, _outputClock);
                var songReader = _audioFile;
                _visualizationProvider.SongPath = filePath;
                _visualizationProvider.SongPosition = () => songReader.CurrentTime.TotalSeconds;
                TapForRumble(_effectsChain, _visualizationProvider);
                if (!SuppressVisualizationProvider)
                    VisualizationDataProvider.Current = VisualizationDataProvider.Music = _visualizationProvider;
                long vizMs = sw.ElapsedMilliseconds;

                // Song end detection — fires when source returns fewer samples than requested
                _songEndDetector = new SongEndDetectorSampleProvider(_visualizationProvider);
                _songEndDetector.SongEnded += OnSongEnded;

                // Format normalization for mixer compatibility (44100Hz stereo float)
                ISampleProvider normalized = _songEndDetector;

                // Mono → stereo
                if (normalized.WaveFormat.Channels == 1)
                {
                    normalized = new MonoToStereoSampleProvider(normalized);
                }

                // Resample if sample rate doesn't match mixer
                if (normalized.WaveFormat.SampleRate != MixerFormat.SampleRate)
                {
                    normalized = new WdlResamplingSampleProvider(normalized, MixerFormat.SampleRate);
                }

                // When crossfade is enabled, wrap the normalized chain in a per-input volume provider so this song can be
                // ramped independently of any other mixer input. When crossfade is OFF this wrap is SKIPPED entirely —
                // the non-crossfade pipeline is untouched. This is the isolation contract.
                if (_settingsService.Current?.EnableTrueCrossfade == true)
                {
                    // Crossfade uses Linear ramps, NOT the user's fade-in/out curves. The user's curves are tuned for song
                    // start/end transitions where you want a gentle ease. DJ-style crossfade needs equal-volume overlap throughout
                    // the window, which Linear delivers. Cubic/Quadratic would keep primary near-full for most of the ramp and make
                    // the overlap inaudible until the last couple of seconds.
                    _primaryInputVolume = new SmoothVolumeSampleProvider(
                        normalized,
                        getFadeInCurve: () => FadeCurveType.Linear,
                        getFadeOutCurve: () => FadeCurveType.Linear);
                    _primaryInputVolume.Volume = 1.0f;  // Full volume — no ramp until crossfade fires.
                    _mixerInput = _primaryInputVolume;
                }
                else
                {
                    _primaryInputVolume = null;
                    _mixerInput = normalized;
                }
                long normalizeMs = sw.ElapsedMilliseconds;

                Source = filePath;
                IsLoaded = true;
                _logicallyPaused = false;

                sw.Stop();
                _fileLogger?.Debug($"[NAudio] Load: {sw.ElapsedMilliseconds}ms total (Remove={removeMs}, Persist={persistMs - removeMs}, Reader={readerMs - persistMs}{(usedPreload ? " PRELOADED" : "")}, Chain={chainMs - readerMs}, Viz={vizMs - chainMs}, Normalize={normalizeMs - vizMs}) — {System.IO.Path.GetFileName(filePath)}");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] Failed to load: {filePath}");
                RemoveCurrentSongChain();
                MediaFailed?.Invoke(this, null);
            }
        }

        public void Play()
        {
            try
            {
                if (_isDisposed || _mixerInput == null) return;
                EnsurePersistentLayer(); // reopens the device after an idle/lock/suspend release

                // If the audio has reached the end, seek back to the beginning (for looping)
                if (_audioFile != null && _audioFile.CurrentTime >= _audioFile.TotalTime - TimeSpan.FromMilliseconds(100))
                    _audioFile.CurrentTime = TimeSpan.Zero;

                AddSongToMixer();

                _isPlaying = true;
                _logicallyPaused = false;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] Failed to play");
                MediaFailed?.Invoke(this, null);
            }
        }

        public void Play(TimeSpan startFrom)
        {
            try
            {
                if (_audioFile != null)
                {
                    _audioFile.CurrentTime = startFrom;
                }
                Play();
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] Failed to play from {startFrom}");
                MediaFailed?.Invoke(this, null);
            }
        }

        // A PSF can only restart; GmeReader.CanSeek rules out Genesis (seconds per seek) and multi-track HES; a crossfade has
        // two songs to keep in step; an ended song is on its way out; during Resume's background GME seek the reader is
        // locked, so a seek would block the UI thread until it finished.
        public bool CanSeek => _audioFile != null && !(_audioFile is PsfReader)
                               && !(_audioFile is GmeReader gme && !gme.CanSeek)
                               && !IsCrossfading && (IsInMixer || _logicallyPaused) && !IsGmeSeekInFlight;

        private bool IsGmeSeekInFlight { get { lock (_seekStateLock) return _seekInFlightTarget.HasValue; } }

        // Safe while the song is in the mixer: the readers lock their position against the audio thread's reads
        // (AudioFileReader internally, OggFileReader and GmeReader with their own). A paused song resumes from
        // _pausedPosition, so that moves too; a paused chiptune is out of the mixer, so its emulator waits there.
        public void Seek(TimeSpan position)
        {
            if (!CanSeek) return;
            try
            {
                if (_logicallyPaused) _pausedPosition = position;
                _audioFile.CurrentTime = position;
            }
            catch (Exception ex)
            {
                _fileLogger?.Debug($"[NAudio] Seek to {position} failed: {ex.Message}");
            }
        }

        // Logical pause — song stays in mixer outputting silence (volume already 0 from fader).
        // Position is saved so resume can seek back (song advances at vol=0 otherwise).
        public void Pause()
        {
            // If a GME background seek is running, reading _audioFile.CurrentTime would block the UI thread on GmeReader's
            // internal lock until the seek finishes (hundreds of ms to seconds). Use the known seek target as the paused
            // position instead — when the seek completes the emu will be there anyway.
            TimeSpan? inFlightTarget;
            lock (_seekStateLock)
            {
                inFlightTarget = _seekInFlightTarget;
            }

            if (inFlightTarget.HasValue)
            {
                _pausedPosition = inFlightTarget.Value;
                _fileLogger?.Debug($"[NAudio] Pause() — logical pause (seek in flight), pos={_pausedPosition} (from seek target), isInMixer={IsInMixer}, isActive={IsActive}");
            }
            else
            {
                _pausedPosition = _audioFile?.CurrentTime ?? TimeSpan.Zero;
                var totalTime = _audioFile?.TotalTime ?? TimeSpan.Zero;
                var remaining = totalTime - _pausedPosition;
                bool atOrPastEof = _audioFile != null && remaining <= TimeSpan.FromMilliseconds(500);
                _fileLogger?.Debug($"[NAudio] Pause() — logical pause, pos={_pausedPosition}, total={totalTime}, remaining={remaining.TotalMilliseconds:F0}ms, atOrPastEof={atOrPastEof}, isInMixer={IsInMixer}, isActive={IsActive}, vol={_volumeProvider?.Volume:F4}, isRamping={_volumeProvider?.IsRamping}");
            }

            // For GME: detach the mixer input so the audio thread stops calling gme_play(). Without this, the emulator
            // keeps advancing at real-time speed during the pause, and Resume's gme_seek back to _pausedPosition becomes an
            // expensive backward-seek (rewind to track start + fast-forward — 6+ seconds on long tracks). Detaching
            // freezes the emu at _pausedPosition so Resume can re-add the input with no seek required (or a trivial no-op
            // seek).
            if (IsEmulatedReader(_audioFile))
            {
                RemoveSongFromMixer();
            }

            // If crossfading and secondary is also a GME reader, detach it too so its emulator freezes at the current
            // position rather than advancing during pause. Non-GME secondaries don't need this — NAudio's mixer just
            // stops reading them when logically paused (they'll resume naturally on Resume).
            if (IsCrossfading && IsEmulatedReader(_secondaryAudioFile) && _secondaryMixerInput != null && _mixer != null)
            {
                try { _mixer.RemoveMixerInput(_secondaryMixerInput); }
                catch (Exception ex)
                {
                    _fileLogger?.Debug($"[{LogPrefix}] Pause: failed to detach secondary GME mixer input: {ex.Message}");
                }
            }

            _logicallyPaused = true;
            _isPlaying = false;
        }

        // Logical resume — seeks back to saved position, then the fader ramps volume up.
        // If the song ended while paused (short track EOF), re-adds to mixer from saved position.
        //
        // For GmeReader the seek is offloaded to a background thread: gme_seek() replays emulation from track start to
        // the target position and can block the caller for many seconds on a long track — doing that on the UI thread
        // freezes Playnite. In that case this method returns immediately; onReady fires on the UI thread when the seek
        // completes and the mixer input is back in place.
        public void Resume(Action onReady = null)
        {
            // If the persistent audio device was released (idle/lock/suspend), the mixer + output were disposed
            // while the song reader (_audioFile) + its mixer input survived. Rebuild the device and re-add the input BEFORE
            // seeking/fading, otherwise the fade-in ramp runs against a null volume provider and stays stuck at 0 (silent
            // resume). Resumes at position.
            if (!_persistentLayerInitialized && _audioFile != null)
            {
                EnsurePersistentLayer();
                AddSongToMixer();
                _fileLogger?.Debug("[NAudio] Resume() — rebuilt persistent layer after device release (issue #81)");
            }

            var totalTimeBefore = _audioFile?.TotalTime ?? TimeSpan.Zero;
            var remainingBefore = totalTimeBefore - _pausedPosition;
            bool atOrPastEof = _audioFile != null && remainingBefore <= TimeSpan.FromMilliseconds(500);
            _fileLogger?.Debug($"[NAudio] Resume() — seeking to {_pausedPosition}, total={totalTimeBefore}, remaining={remainingBefore.TotalMilliseconds:F0}ms, atOrPastEof={atOrPastEof}, vol={_volumeProvider?.Volume:F4}, isRamping={_volumeProvider?.IsRamping}, isInMixer={IsInMixer}");

            if (_audioFile == null)
            {
                _logicallyPaused = false;
                _isPlaying = true;
                onReady?.Invoke();
                return;
            }

            // Fast path: non-GME readers seek instantly (buffer pointer update).
            if (!IsEmulatedReader(_audioFile))
            {
                _audioFile.CurrentTime = _pausedPosition;

                if (AddSongToMixer())
                    _fileLogger?.Debug("[NAudio] Resume() — re-added to mixer after EOF during pause");

                // If crossfading and secondary is GME, it was detached in Pause — re-attach.
                if (IsCrossfading && IsEmulatedReader(_secondaryAudioFile) && _secondaryMixerInput != null && _mixer != null)
                {
                    try { _mixer.AddMixerInput(_secondaryMixerInput); }
                    catch (Exception ex)
                    {
                        Logger.Error(ex, $"[{LogPrefix}] Resume: failed to re-attach secondary GME mixer input");
                    }
                }

                _fileLogger?.Debug($"[NAudio] Resume() — after seek: actualPos={_audioFile.CurrentTime}, isInMixer={IsInMixer}");
                _logicallyPaused = false;
                _isPlaying = true;
                onReady?.Invoke();
                return;
            }

            // GME path.
            var gmeReader = _audioFile;
            var targetPosition = _pausedPosition;
            var dispatcher = System.Windows.Application.Current?.Dispatcher;

            // Coalesce check first: if a seek to the same target is already in flight (rapid pause-resume-pause-resume
            // while GME is mid-seek), don't kick a second Task or try the fast-path (reading CurrentTime would block on the
            // GME lock anyway). Append onReady to the existing callback list.
            lock (_seekStateLock)
            {
                if (_seekInFlightTarget.HasValue && _seekInFlightTarget.Value == targetPosition)
                {
                    _logicallyPaused = false;
                    _isPlaying = true;
                    if (onReady != null)
                    {
                        if (_seekCallbacks == null)
                            _seekCallbacks = new System.Collections.Generic.List<Action>();
                        _seekCallbacks.Add(onReady);
                    }
                    _fileLogger?.Debug($"[NAudio] Resume() — GME seek to {targetPosition} already in flight, queuing onReady");
                    return;
                }
            }

            // Fast path: the emu is already at (or within 100ms of) the target. This is the common case because Pause()
            // detaches the mixer input — the emu was frozen at _pausedPosition, so no seek is needed. Just re-add to the
            // mixer and invoke onReady synchronously. No Task.Run, no UI stutter, no fade-in delay. Non-trivial seeks (user
            // scrub, future seek-to-position APIs) still fall through to the background path.
            var currentEmuPosition = gmeReader.CurrentTime;
            var drift = Math.Abs((currentEmuPosition - targetPosition).TotalMilliseconds);
            if (drift < 100)
            {
                AddSongToMixer();
                _logicallyPaused = false;
                _isPlaying = true;
                _fileLogger?.Debug($"[NAudio] Resume() — GME fast path: emu already at {currentEmuPosition} (target {targetPosition}, drift {drift:F0}ms), skipping seek");
                onReady?.Invoke();
                return;
            }

            // Slow path: an actual seek is needed (target is not where the emu currently
            // is). Pull the input out of the mixer, run gme_seek on a thread-pool thread,
            // then re-add on the UI thread and invoke onReady so the fader can start fade-in.
            lock (_seekStateLock)
            {
                if (_seekInFlightTarget.HasValue && _seekInFlightTarget.Value == targetPosition)
                {
                    _logicallyPaused = false;
                    _isPlaying = true;
                    if (onReady != null)
                    {
                        if (_seekCallbacks == null)
                            _seekCallbacks = new System.Collections.Generic.List<Action>();
                        _seekCallbacks.Add(onReady);
                    }
                    _fileLogger?.Debug($"[NAudio] Resume() — GME seek to {targetPosition} already in flight, queuing onReady");
                    return;
                }

                _seekInFlightTarget = targetPosition;
                if (_seekCallbacks == null)
                    _seekCallbacks = new System.Collections.Generic.List<Action>();
                if (onReady != null)
                    _seekCallbacks.Add(onReady);
            }

            var seekSw = Stopwatch.StartNew();

            RemoveSongFromMixer();
            _logicallyPaused = false;
            _isPlaying = true;

            _fileLogger?.Debug($"[NAudio] Resume() — GME detected, starting background seek to {targetPosition}");

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    gmeReader.CurrentTime = targetPosition;
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, $"[{LogPrefix}] Background GME seek failed");
                }

                Action finalize = () =>
                {
                    seekSw.Stop();
                    System.Collections.Generic.List<Action> callbacks;
                    lock (_seekStateLock)
                    {
                        _seekInFlightTarget = null;
                        callbacks = _seekCallbacks;
                        _seekCallbacks = null;
                    }

                    // If a Pause arrived during the seek, the queued onReady callbacks are stale — they belong to a Resume intent
                    // that has been superseded. Firing them would call the fader's FadeIn against a detached mixer input (no audio)
                    // and, worse, poison the fader's _isPaused state so the NEXT Resume takes the "reversing incomplete fade-out"
                    // branch and never actually re-adds the mixer input. Discard the callbacks and leave the player in the paused
                    // state — the next Resume will kick a fresh seek and its onReady will fire normally.
                    if (_logicallyPaused)
                    {
                        _fileLogger?.Debug($"[NAudio] Resume() — GME background seek done in {seekSw.ElapsedMilliseconds}ms but Pause arrived mid-seek; discarding {callbacks?.Count ?? 0} stale onReady callback(s), waiting for next Resume");
                        return;
                    }

                    try
                    {
                        AddSongToMixer();

                        // If crossfading and secondary is GME, it was detached in Pause — re-attach.
                        if (IsCrossfading && IsEmulatedReader(_secondaryAudioFile) && _secondaryMixerInput != null && _mixer != null)
                        {
                            try { _mixer.AddMixerInput(_secondaryMixerInput); }
                            catch (Exception ex)
                            {
                                Logger.Error(ex, $"[{LogPrefix}] Resume (GME path): failed to re-attach secondary GME mixer input");
                            }
                        }

                        _fileLogger?.Debug($"[NAudio] Resume() — GME background seek done in {seekSw.ElapsedMilliseconds}ms, actualPos={_audioFile?.CurrentTime}, isInMixer={IsInMixer}");
                    }
                    catch (Exception ex)
                    {
                        Logger.Error(ex, $"[{LogPrefix}] Error re-adding mixer input after GME seek");
                    }
                    finally
                    {
                        if (callbacks != null)
                        {
                            foreach (var cb in callbacks)
                            {
                                try { cb(); }
                                catch (Exception ex) { Logger.Error(ex, $"[{LogPrefix}] Resume onReady callback failed"); }
                            }
                        }
                    }
                };

                if (dispatcher != null)
                    dispatcher.BeginInvoke(finalize);
                else
                    finalize();
            });
        }

        public void Stop()
        {
            try
            {
                // If a crossfade is in progress, tear down the secondary input first
                // so it doesn't stay orphaned in the mixer after primary is removed.
                if (IsCrossfading)
                {
                    CancelCrossfade();
                }

                RemoveSongFromMixer();
                _isPlaying = false;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] Failed to stop");
            }
        }

        public void Close()
        {
            try
            {
                var sw = Stopwatch.StartNew();

                RemoveCurrentSongChain();

                sw.Stop();
                _fileLogger?.Debug($"[NAudio] Close: {sw.ElapsedMilliseconds}ms");

                IsLoaded = false;
                Source = null;
                _isPlaying = false;
                _logicallyPaused = false;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] Error during close");
            }
        }

        public void SetVolumeRamp(double targetVolume, double durationSeconds)
        {
            _fileLogger?.Debug($"[NAudio] SetVolumeRamp({targetVolume:F4}, {durationSeconds:F3}s) — before: {_volumeProvider?.DiagSnapshot}");
            _volumeProvider?.SetTargetWithRamp((float)targetVolume, (float)durationSeconds);
        }

        // Starts a crossfade from the currently-playing song into a new song. Builds the next song's full
        // chain, attaches it to the mixer, and starts opposite volume ramps on both inputs. Primary (current)
        // fades to 0; secondary (next) fades from 0 to full volume. Called by CrossfadeCoordinator when the
        // overlap window begins. Idempotent — if already crossfading, no-op.
        public void StartCrossfadeIntoNext(string nextPath, double durationSeconds)
        {
            if (_settingsService.Current?.EnableTrueCrossfade != true)
            {
                _fileLogger?.Warn($"[{LogPrefix}] StartCrossfadeIntoNext called but EnableTrueCrossfade is off — ignoring.");
                return;
            }

            if (IsCrossfading)
            {
                _fileLogger?.Debug($"[{LogPrefix}] Already crossfading — ignoring redundant start.");
                return;
            }

            if (_primaryInputVolume == null)
            {
                _fileLogger?.Warn($"[{LogPrefix}] Primary has no volume provider — cannot crossfade. Setting was likely toggled on after current song loaded.");
                return;
            }

            if (string.IsNullOrEmpty(nextPath) || !System.IO.File.Exists(nextPath))
            {
                _fileLogger?.Warn($"[{LogPrefix}] Cannot start crossfade: next path invalid ({nextPath}).");
                return;
            }

            try
            {
                var sw = Stopwatch.StartNew();

                // Build the secondary song chain — mirrors Load() structure but stores
                // in _secondary* fields instead of primary.
                _secondaryAudioFile = CreateAudioReader(nextPath);

                _secondaryEffectsChain = new EffectsChain((ISampleProvider)_secondaryAudioFile, _settingsService);

                int fftSize = _settingsService.Current?.VizFftSize ?? 1024;
                _secondaryVisualizationProvider = new VisualizationDataProvider(_secondaryEffectsChain, fftSize, () => _settingsService.Current, _outputClock);
                var secondaryReader = _secondaryAudioFile;
                _secondaryVisualizationProvider.SongPath = nextPath;
                _secondaryVisualizationProvider.SongPosition = () => secondaryReader.CurrentTime.TotalSeconds;
                TapForRumble(_secondaryEffectsChain, _secondaryVisualizationProvider);
                // Do NOT set VisualizationDataProvider.Current here — primary owns that slot
                // until promotion. Viz still gets combined audio via post-mix read on primary.

                _secondarySongEndDetector = new SongEndDetectorSampleProvider(_secondaryVisualizationProvider);
                // Do NOT subscribe to SongEnded on secondary — secondary's EOF is handled by
                // normal mixer auto-remove; promotion is triggered by PRIMARY's EOF.

                ISampleProvider secNormalized = _secondarySongEndDetector;
                if (secNormalized.WaveFormat.Channels == 1)
                    secNormalized = new MonoToStereoSampleProvider(secNormalized);
                if (secNormalized.WaveFormat.SampleRate != MixerFormat.SampleRate)
                    secNormalized = new WdlResamplingSampleProvider(secNormalized, MixerFormat.SampleRate);

                // Linear ramps for crossfade — see Load() for reasoning. User's fade curves
                // are deliberately ignored here so the overlap is audibly parallel.
                _secondaryInputVolume = new SmoothVolumeSampleProvider(
                    secNormalized,
                    getFadeInCurve: () => FadeCurveType.Linear,
                    getFadeOutCurve: () => FadeCurveType.Linear);
                _secondaryInputVolume.Volume = 0.0f;  // Start silent — ramp will fade in.
                _secondaryMixerInput = _secondaryInputVolume;
                _secondarySource = nextPath;

                // Attach secondary to mixer FIRST — it's silent so it can't be heard yet.
                _mixer.AddMixerInput(_secondaryMixerInput);

                // Kick off the opposite ramps simultaneously.
                _primaryInputVolume.SetTargetWithRamp(0.0f, (float)durationSeconds);
                _secondaryInputVolume.SetTargetWithRamp(1.0f, (float)durationSeconds);

                sw.Stop();
                _fileLogger?.Debug($"[{LogPrefix}] Started crossfade into {System.IO.Path.GetFileName(nextPath)} over {durationSeconds}s ({sw.ElapsedMilliseconds}ms setup)");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] StartCrossfadeIntoNext failed for {nextPath}");
                // Clean up any partial state — don't leave orphans in the mixer.
                CleanupSecondaryState(keepMixerReference: false);
            }
        }

        // Removes secondary state and disposes resources. Used by CancelCrossfade() and the
        // StartCrossfadeIntoNext() failure path; keepMixerReference skips the mixer removal.
        private void CleanupSecondaryState(bool keepMixerReference)
        {
            try
            {
                if (!keepMixerReference && _secondaryMixerInput != null)
                {
                    try { _mixer?.RemoveMixerInput(_secondaryMixerInput); } catch { /* mixer may have auto-removed */ }
                }
                if (_secondaryVisualizationProvider != null)
                {
                    _secondaryVisualizationProvider.Dispose();
                    _secondaryVisualizationProvider = null;
                }
                _secondaryEffectsChain = null;
                if (_secondaryAudioFile != null)
                {
                    _secondaryAudioFile.Dispose();
                    _secondaryAudioFile = null;
                }
                _secondarySongEndDetector = null;
                _secondaryInputVolume = null;
                _secondaryMixerInput = null;
                _secondarySource = null;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] CleanupSecondaryState error");
            }
        }

        // Cancels an in-progress crossfade by removing the secondary input from the mixer and disposing its
        // chain. Primary song keeps playing unchanged. No-op if not currently crossfading. Called by
        // manual-skip, game-switch, and Stop() paths.
        public void CancelCrossfade()
        {
            if (!IsCrossfading) return;
            _fileLogger?.Debug($"[{LogPrefix}] Cancelling in-progress crossfade.");
            CleanupSecondaryState(keepMixerReference: false);
        }

        // Removes current song chain from mixer and disposes per-song resources.
        // Does NOT touch the persistent layer (device/mixer/volume provider).
        private void RemoveCurrentSongChain()
        {
            // If a crossfade is in progress, tear down the secondary input first so it doesn't stay orphaned in the mixer
            // after primary is removed. This protects Close(), game- switch paths (fader.Switch -> stopAction -> Close),
            // and Load-replace paths that all funnel through here. Skip/Restart paths already call CancelCrossfade
            // explicitly.
            if (IsCrossfading)
            {
                CancelCrossfade();
            }

            RemoveSongFromMixer();

            if (_songEndDetector != null)
            {
                _songEndDetector.SongEnded -= OnSongEnded;
                _songEndDetector = null;
            }

            _effectsChain = null;

            if (VisualizationDataProvider.Music == _visualizationProvider)
                VisualizationDataProvider.Music = null;
            if (VisualizationDataProvider.Current == _visualizationProvider)
                VisualizationDataProvider.Current = null;
            _visualizationProvider?.Dispose();
            _visualizationProvider = null;

            _mixerInput = null;
            _primaryInputVolume = null;

            if (_audioFile != null)
            {
                _audioFile.Dispose();
                _audioFile = null;
            }
        }

        // Builds the effect/viz chain around an external live source (e.g. Spotify capture) and
        // adds it to the SAME persistent mixer as game music — identical EffectsChain/viz and the
        // same SmoothVolumeSampleProvider fader, so fades, transitions, and pause-gating behave
        // exactly like a file. The external input carries its OWN per-input volume (so it's audible
        // regardless of the master fader, which game music drives and radio mode leaves at rest);
        // a thin gate wrapper drives that volume's ramp from MusicVolume and the overlay/video
        // flags. No SongEndDetector (a live stream doesn't EOF).
        public void LoadExternalSource(ISampleProvider source)
        {
            if (_isDisposed) return;
            StopExternalSource();
            EnsurePersistentLayer();

            _externalEffects = new EffectsChain(source, _settingsService);
            int fftSize = _settingsService.Current?.VizFftSize ?? 1024;
            _externalViz = new VisualizationDataProvider(_externalEffects, fftSize, () => _settingsService.Current, _outputClock);
            if (!SuppressVisualizationProvider)
                VisualizationDataProvider.Current = _externalViz;

            ISampleProvider tail = _externalViz;
            if (tail.WaveFormat.Channels == 1)
                tail = new MonoToStereoSampleProvider(tail);
            if (tail.WaveFormat.SampleRate != MixerFormat.SampleRate)
                tail = new WdlResamplingSampleProvider(tail, MixerFormat.SampleRate);

            // Own CalmDownProcessor so Calm Down Mode applies to Spotify too. The game-music one is
            // pre-master (which the external source bypasses), so it needs its own instance here.
            _externalCalmDown = new CalmDownProcessor(tail, _settingsService);

            // Per-input volume, ramped by the same class game music uses. Starts at 0 and fades in.
            _externalVolume = new SmoothVolumeSampleProvider(
                _externalCalmDown,
                getFadeInCurve: () => _settingsService.Current?.NaudioFadeInCurve ?? FadeCurveType.Quadratic,
                getFadeOutCurve: () => _settingsService.Current?.NaudioFadeOutCurve ?? FadeCurveType.Cubic);
            _externalVolume.Volume = 0f;

            // Gate wrapper: drives _externalVolume's ramp from MusicVolume + overlay/video, and
            // keeps returning `count` (zero-fill) so the mixer never auto-removes a live input.
            _externalInput = new ExternalGateProvider(_externalVolume, this);

            // Added to the OUTPUT mixer (post master fader), so game-music pause sources riding the
            // master to 0 (fullscreen theme overlays especially) can't silence it. Its own per-input
            // volume + overlay gate are its only knobs.
            _outputMixer.AddMixerInput(_externalInput);
            // Fade in over the user's configured fade-in duration (same as game music).
            _externalVolume.SetTargetWithRamp(TargetExternalVolume(), (float)ExternalFadeInSeconds());
            _fileLogger?.Debug($"[NAudio] External source added to output mixer ({tail.WaveFormat.SampleRate}/{tail.WaveFormat.Channels})");
        }

        // Stops the external source with a real fade: ramp the per-input volume to 0, then remove
        // it from the mixer off-thread once the ramp has drained. Fields clear immediately so a new
        // source can load right away (brief overlap = a natural crossfade, same as game switching).
        public void StopExternalSource()
        {
            if (_isDisposed) return;
            var input = _externalInput;
            var volume = _externalVolume;
            var viz = _externalViz;
            _externalInput = null;
            _externalVolume = null;
            _externalEffects = null;
            _externalViz = null;
            VisualizationDataProvider.Release(viz);   // the visualizer goes back to the game music, not a dead source

            if (input == null || _outputMixer == null)
            {
                viz?.Dispose();
                return;
            }

            // Fade out over the user's configured fade-out duration (same as game music).
            float fadeOut = (float)ExternalFadeOutSeconds();
            volume?.SetTargetWithRamp(0f, fadeOut);
            var mixer = _outputMixer;
            int waitMs = (int)(fadeOut * 1000) + 120; // ramp + small margin
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                System.Threading.Thread.Sleep(waitMs);
                try { mixer.RemoveMixerInput(input); } catch { }
                try { viz?.Dispose(); } catch { }
            });
        }

        // The user's music volume 0..1, or 0 while a theme overlay / video is active (the gate the
        // shared fader gives game music for free). The external gate wrapper polls this each buffer.
        // Playnite's fullscreen Background Volume (times the user's boost), handed down by
        // MusicPlaybackService.SetVolumeMultiplier.
        //
        // The external input is added to the OUTPUT mixer, deliberately past the master fader that
        // carries this player's Volume - that is what keeps theme overlays from silencing Spotify.
        // The cost is that the fullscreen multiplier on Volume never reaches it, so it is applied here;
        // otherwise Fullscreen's Background Volume slider would not move Spotify at all.
        public double ExternalVolumeMultiplier { get; set; } = 1.0;

        private float TargetExternalVolume()
        {
            var s = _settingsService.Current;
            if (s?.ThemeOverlayActive == true || s?.VideoIsPlaying == true) return 0f;

            double multiplier = Math.Max(0.0, Math.Min(1.0, ExternalVolumeMultiplier));
            return (float)((s?.MusicVolume ?? Constants.DefaultMusicVolume) / Constants.VolumeDivisor * multiplier);
        }

        // External fades use the same user-configured durations as game music.
        private double ExternalFadeInSeconds() => Math.Max(0.05, _settingsService.Current?.FadeInDuration ?? 0.85);
        private double ExternalFadeOutSeconds() => Math.Max(0.05, _settingsService.Current?.FadeOutDuration ?? 0.7);

        // True while the external per-input volume is mid-ramp — the gate must not re-target then.
        internal bool ExternalVolumeRamping => _externalVolume?.IsRamping ?? false;

        // Wraps the external per-input volume: re-targets its ramp whenever MusicVolume or the
        // overlay/video gate changes, and guarantees a full `count` (zero-fill) so the mixer's
        // partial-read auto-removal never drops a live stream.
        private class ExternalGateProvider : ISampleProvider
        {
            private readonly SmoothVolumeSampleProvider _volume;
            private readonly NAudioMusicPlayer _owner;
            private float _rampedTarget = -1f; // the target of the ramp currently in flight

            public ExternalGateProvider(SmoothVolumeSampleProvider volume, NAudioMusicPlayer owner)
            {
                _volume = volume;
                _owner = owner;
            }

            public WaveFormat WaveFormat => _volume.WaveFormat;

            public int Read(float[] buffer, int offset, int count)
            {
                // Track the desired target every buffer. Start a new ramp toward it once the previous ramp settles (starting
                // one mid-ramp would restart from the current partial volume — this instead lets an overlay/volume change
                // that arrived mid-fade apply cleanly the instant the fade finishes). Uses the user's fade-out duration for
                // gate silences (overlay/video) and a short glide for volume-slider edits.
                float target = _owner.TargetExternalVolume();
                if (!_volume.IsRamping && target != _rampedTarget)
                {
                    // Silence (overlay/video) uses the fade-out curve+length; un-silence / volume
                    // edits use a quick 0.2s glide so slider drags feel responsive.
                    float dur = target <= 0.0001f ? (float)_owner.ExternalFadeOutSeconds() : 0.2f;
                    _volume.SetTargetWithRamp(target, dur);
                    _rampedTarget = target;
                }

                int read = _volume.Read(buffer, offset, count);
                for (int i = read; i < count; i++) buffer[offset + i] = 0f; // keep the mixer input alive
                return count;
            }
        }

        // Adds the current song to the live mixer unless it is already there; false when nothing was added. Rewinds the
        // end detector, so a song re-added after its EOF can end again instead of being dropped silently.
        private bool AddSongToMixer()
        {
            if (IsInMixer || _mixerInput == null || _mixer == null) return false;
            _songEndDetector?.Reset();
            _mixer.AddMixerInput(_mixerInput);
            _mixerHoldingSong = _mixer;
            return true;
        }

        // Guarded removal from mixer — only calls RemoveMixerInput if actually in mixer
        private void RemoveSongFromMixer()
        {
            if (IsInMixer && _mixerInput != null)
            {
                try
                {
                    _mixer.RemoveMixerInput(_mixerInput);
                }
                catch (Exception ex)
                {
                    _fileLogger?.Debug($"[NAudio] RemoveSongFromMixer: {ex.Message}");
                }
            }
            _mixerHoldingSong = null;
        }

        // Called on the audio thread when song reaches EOF. MixingSampleProvider auto-removes the input on partial read
        // (read < count), so the song is marked out of the mixer here. MediaEnded is marshaled to the UI thread. Also clears
        // _logicallyPaused so IsActive returns false — this lets the fader's stall detection kick in if the song
        // ended during a fade-out pause.
        //
        // When a crossfade is in progress (secondary is playing concurrently), this is the PRIMARY song's EOF. Instead
        // of raising MediaEnded (which would trigger auto-advance and pick ANOTHER next song), we promote the secondary
        // to primary via Dispatcher and emit CrossfadePromoted for MusicPlaybackService to refresh its state.
        private void OnSongEnded()
        {
            _mixerHoldingSong = null;
            _isPlaying = false;
            _logicallyPaused = false;

            try
            {
                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher != null)
                {
                    if (IsCrossfading)
                    {
                        // Crossfade path: promote secondary to primary on UI thread.
                        dispatcher.BeginInvoke(new Action(PromoteSecondaryToPrimary));
                    }
                    else
                    {
                        // Normal path: raise MediaEnded on the UI thread.
                        dispatcher.BeginInvoke(new Action(() =>
                        {
                            MediaEnded?.Invoke(this, EventArgs.Empty);
                        }));
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] Error dispatching MediaEnded from SongEndDetector");
            }
        }

        // UI-thread promotion: secondary becomes the new primary. Called after primary's SongEndDetector fires
        // (MixingSampleProvider has already auto-removed primary). Field swaps secondary → primary, re-wires
        // SongEndDetector subscription, takes over the visualizer slot, and emits CrossfadePromoted for
        // MusicPlaybackService to refresh its state.
        private void PromoteSecondaryToPrimary()
        {
            try
            {
                if (_secondaryAudioFile == null)
                {
                    _fileLogger?.Warn($"[{LogPrefix}] PromoteSecondaryToPrimary called but no secondary state — ignoring.");
                    return;
                }

                _fileLogger?.Debug($"[{LogPrefix}] Promoting secondary '{System.IO.Path.GetFileName(_secondarySource)}' to primary.");

                // Dispose primary's chain (mixer already auto-removed primary's input on partial read).
                if (_songEndDetector != null)
                {
                    _songEndDetector.SongEnded -= OnSongEnded;
                }
                if (_visualizationProvider != null)
                {
                    if (VisualizationDataProvider.Music == _visualizationProvider)
                        VisualizationDataProvider.Music = null;
                    if (VisualizationDataProvider.Current == _visualizationProvider)
                        VisualizationDataProvider.Current = null;
                    try { _visualizationProvider.Dispose(); } catch { /* best-effort */ }
                }
                _effectsChain = null;  // Mirror RemoveCurrentSongChain: nulled without disposing.
                if (_audioFile != null)
                {
                    try { _audioFile.Dispose(); } catch { /* best-effort */ }
                }

                // Promote secondary → primary. Field swaps.
                _audioFile = _secondaryAudioFile;
                _effectsChain = _secondaryEffectsChain;
                _visualizationProvider = _secondaryVisualizationProvider;
                _songEndDetector = _secondarySongEndDetector;
                _primaryInputVolume = _secondaryInputVolume;
                _mixerInput = _secondaryMixerInput;
                Source = _secondarySource;

                // Secondary is already in the mixer from StartCrossfadeIntoNext —
                // we're just relabeling ownership.
                _mixerHoldingSong = _mixer;
                _isPlaying = true;

                // Rewire SongEndDetector for the NEW primary's EOF.
                if (_songEndDetector != null)
                {
                    _songEndDetector.SongEnded += OnSongEnded;
                }

                // Take over the visualizer slot if we own it normally.
                if (!SuppressVisualizationProvider && _visualizationProvider != null)
                {
                    VisualizationDataProvider.Current = VisualizationDataProvider.Music = _visualizationProvider;
                }

                // Clear secondary fields (without removing from mixer — it's the new primary now).
                _secondaryAudioFile = null;
                _secondaryEffectsChain = null;
                _secondaryVisualizationProvider = null;
                _secondarySongEndDetector = null;
                _secondaryInputVolume = null;
                _secondaryMixerInput = null;
                _secondarySource = null;

                // Notify MusicPlaybackService that the promoted song is now current.
                CrossfadePromoted?.Invoke(this, EventArgs.Empty);

                // A song shorter than the overlap (a chiptune jingle) already ended as the secondary, unwatched, and the
                // mixer dropped it. Its EOF will never fire again, so end it now or playback sits silent until a skip.
                if (_songEndDetector?.HasEnded == true)
                {
                    _fileLogger?.Debug($"[{LogPrefix}] Promoted song already ended during the crossfade — advancing.");
                    _mixerHoldingSong = null;
                    _isPlaying = false;
                    MediaEnded?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, $"[{LogPrefix}] PromoteSecondaryToPrimary error");
            }
        }

        // Raised on the UI thread after a crossfade completes and the secondary song has been promoted to primary.
        // MusicPlaybackService subscribes to update its current-song state and schedule the NEXT crossfade. Different
        // from MediaEnded: MediaEnded means "pick next song"; CrossfadePromoted means "the already-picked next song has
        // taken over."
        public event EventHandler CrossfadePromoted;

        // Device-level error (hardware disconnect, driver crash, etc.)
        // Tears down persistent layer so next Load() rebuilds it fresh.
        private void OnPlaybackStopped(object sender, StoppedEventArgs e)
        {
            if (e.Exception != null)
            {
                Logger.Error(e.Exception, $"[{LogPrefix}] Playback stopped with error — tearing down persistent layer");
                TearDownPersistentLayer();
                MediaFailed?.Invoke(this, null);
            }
        }

        // --- IAudioDeviceHolder ---

        public bool IsAudioDeviceOpen => _persistentLayerInitialized;

        public string AudioDeviceLabel => "MainPlayer(NAudio)";

        // Opens the persistent audio device ahead of a first Load()/Play() so that first jingle
        // doesn't pay the ~700ms cold endpoint-open. Idempotent (no-op if already open). No song loaded.
        public void PrewarmAudioDevice()
        {
            try
            {
                if (_isDisposed || _persistentLayerInitialized) return;
                EnsurePersistentLayer();
                _fileLogger?.Debug("[NAudio] PrewarmAudioDevice() — persistent layer opened ahead of first play");
            }
            catch (Exception ex)
            {
                _fileLogger?.Debug($"[Sleep]   {LogPrefix} PrewarmAudioDevice failed: {ex.Message}");
                Logger.Warn($"[{LogPrefix}] PrewarmAudioDevice failed: {ex.Message}");
            }
        }

        // Releases the persistent audio device immediately (idle/lock/suspend) so Windows can
        // sleep. Idempotent; no-op if not open. The device rebuilds lazily on the next Load()/Play().
        public void ReleaseAudioDevice()
        {
            try
            {
                if (_isDisposed || !_persistentLayerInitialized) return;

                // Leave the player in a clean paused-at-position state before tearing the
                // device down, mirroring Pause(). If a song was actively playing (not already logically
                // paused), save its position and mark it paused so the later Resume()/self-heal knows to
                // rebuild the device and seek back — otherwise resume-after-suspend comes back silent.
                // (SoundKeeper's model: a sleep-reason fully Stop()s the stream; resume fully restarts it.)
                if (_isPlaying && !_logicallyPaused && _audioFile != null)
                {
                    _pausedPosition = _audioFile.CurrentTime;
                    _logicallyPaused = true;
                    _isPlaying = false;
                    _fileLogger?.Debug($"[NAudio] ReleaseAudioDevice() — saved resume pos={_pausedPosition} before teardown (issue #81)");
                }

                TearDownPersistentLayer();
            }
            catch (Exception ex)
            {
                _fileLogger?.Debug($"[Sleep]   {LogPrefix} ReleaseAudioDevice failed: {ex.Message}");
                Logger.Warn($"[{LogPrefix}] ReleaseAudioDevice failed: {ex.Message}");
            }
        }

        public void Dispose()
        {
            if (!_isDisposed)
            {
                StopExternalSource(); // before _isDisposed flips — its guard would no-op after
                RemoveCurrentSongChain();
                TearDownPersistentLayer();

                if (_preloadedAudioFile != null)
                {
                    _preloadedAudioFile.Dispose();
                    _preloadedAudioFile = null;
                    _preloadedPath = null;
                }

                _isDisposed = true;
            }
        }

        // Thin wrapper that detects when the source returns fewer samples than requested (EOF).
        // MixingSampleProvider auto-removes inputs on partial reads (read < count), NOT on read == 0.
        // So the detector must fire on the partial read — the zero-read is unreachable after removal.
        private class SongEndDetectorSampleProvider : ISampleProvider
        {
            private readonly ISampleProvider _source;
            private bool _ended;
            public event Action SongEnded;
            public bool HasEnded => _ended;
            public WaveFormat WaveFormat => _source.WaveFormat;

            public SongEndDetectorSampleProvider(ISampleProvider source)
            {
                _source = source ?? throw new ArgumentNullException(nameof(source));
            }

            // Reset for looping — allows the detector to fire again on next EOF
            public void Reset() { _ended = false; }

            public int Read(float[] buffer, int offset, int count)
            {
                if (_ended) return 0;
                int read = _source.Read(buffer, offset, count);
                if (read < count && !_ended)
                {
                    _ended = true;
                    SongEnded?.Invoke();
                }
                return read;
            }
        }
    }
}
