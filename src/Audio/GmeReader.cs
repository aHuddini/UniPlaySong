using System;
using System.Collections.Generic;
using System.IO;
using NAudio.Wave;

namespace UniPlaySong.Audio
{
    // WaveStream + ISampleProvider wrapper around Game Music Emu for retro game music playback.
    // Converts GME's int16 stereo PCM output to IEEE float32 for the NAudio pipeline.
    // Drop-in replacement for AudioFileReader when the file is a GME-supported format.
    public class GmeReader : WaveStream, ISampleProvider
    {
        private const int SampleRate = 44100;
        private const int Channels = 2;
        private const float OutputGain = 1.5f; // Retro chip output is quieter than modern mastered audio
        private const int DefaultLengthMs = 150000; // GME's own default when a file carries no length: 2.5 minutes

        // A GME seek re-emulates from the track start. Measured 2026-12-01 on libgme 0.6.6, seeking back from 2:30:
        // NSF/HES ~25 ms, SPC ~130 ms, but YM2612 files (Genesis) 11-12 s - the Nuked core runs at ~12x real time.
        // ponytail: by extension; an SN76489-only VGM (Master System) would seek fast too, VgmHeaderSniffer could tell.
        private static readonly HashSet<string> SlowSeekExtensions =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".vgm", ".vgz", ".gym" };

        private readonly bool _seeksQuickly;

        // Not a multi-track HES either: its seek bar spans every M3U tune at once, which reads as broken (owner, 2026-12-01).
        public bool CanSeek => _seeksQuickly && (_hesTracks == null || _hesTracks.Count == 0);

        private IntPtr _emu;
        private readonly WaveFormat _waveFormat;
        private int _playLengthMs;
        private readonly long _totalSamples;
        // Lowered below _playLengthMs when GME signals an explicit track end
        // (short NSFs with end markers). Initialized to _playLengthMs in ctor.
        private int _effectiveEndMs;
        private short[] _shortBuffer;
        private bool _disposed;

        // Multi-track HES support. When the file is .hes AND a sibling .m3u sidecar exists, _hesTracks holds the parsed
        // track list and Read() auto-advances through them in M3U order, so the entire file plays as one continuous
        // stream that NAudio sees as a single song. Empty/null for non-HES paths and HES files without a sidecar
        // (legacy single-track behavior).
        private List<HesTrackEntry> _hesTracks;
        private int _hesCurrentIndex;     // position within _hesTracks
        // Accumulated playtime in ms from prior HES tracks (for global Position reporting).
        // gme_tell resets to 0 after each gme_start_track call, so we add this offset
        // to convert "current track pos" → "position into the whole file".
        private int _hesPriorTracksMs;

        // GME's C API is NOT thread-safe on a single emu handle. The audio thread calls Read() -> gme_play() while the
        // UI thread can call Position/CurrentTime setters -> gme_seek() (expensive: GME rewinds and fast-forwards from
        // track start, can take hundreds of milliseconds). Without a lock, concurrent gme_play/gme_seek on the same
        // handle corrupts emulator state and leaves the reader silent.
        private readonly object _gmeLock = new object();

        public GmeReader(string fileName)
        {
            // Pre-flight: for .vgm / .vgz, peek the header and reject files whose chip references GME can't emulate (e.g.
            // YM2610 Neo Geo, YM2151 arcade). Without this check, GME opens the file successfully but produces silence
            // because it has no emulator for those chips. Failing fast lets the playback service log a clear reason and
            // skip the track.
            var ext = Path.GetExtension(fileName);
            _seeksQuickly = ext == null || !SlowSeekExtensions.Contains(ext);
            if (ext != null &&
                (ext.Equals(".vgm", StringComparison.OrdinalIgnoreCase) ||
                 ext.Equals(".vgz", StringComparison.OrdinalIgnoreCase)))
            {
                var sniff = VgmHeaderSniffer.Inspect(fileName);
                if (sniff.IsValidVgm && sniff.UnsupportedChip != null)
                {
                    throw new InvalidOperationException(
                        $"GME cannot play this VGM/VGZ file: it uses {sniff.UnsupportedChip}. " +
                        $"GME only emulates SN76489, YM2413, and YM2612 chips " +
                        $"(Sega Genesis / Master System / Game Gear). See docs/dev_docs/SUPPORTED_FILE_FORMATS.md.");
                }
            }

            // For NSF files, honor the header's starting_song byte (offset 7, 1-based). This is how single-track mini-NSFs
            // produced by NsfHeaderPatcher signal which song in the shared 6502 code blob to play. GME's gme_start_track
            // overrides the header default, so we must explicitly pass the patched index.
            //
            // For HES files, two sub-cases:
            //   1) Multi-track mode: a sibling .m3u sidecar exists. Parse it into an
            //      ordered track list and start at the first M3U entry. Read() then
            //      auto-advances through the M3U so all 26+ scattered tracks play
            //      sequentially as one logical song.
            //   2) Single-track mini-HES: no sidecar, but the header's first_track
            //      byte (offset 5) was patched by HesHeaderPatcher to point at a
            //      specific song. Honor that byte the same way we honor NSF's
            //      starting_song. Without this, GME would default to track 0 and
            //      every mini-HES would sound identical.
            //
            // Other chiptune formats (VGM, SPC, GBS, KSS, SAP, AY, NSFE, GYM) always
            // start at track 0.
            int trackIndex = 0;
            if (ext != null && ext.Equals(".hes", StringComparison.OrdinalIgnoreCase))
            {
                _hesTracks = HesM3uParser.LoadFor(fileName);
                if (_hesTracks != null && _hesTracks.Count > 0)
                {
                    _hesCurrentIndex = 0;
                    _hesPriorTracksMs = 0;
                    trackIndex = _hesTracks[0].TrackIndex;
                }
                else
                {
                    // Single-track mini-HES path: read first_track from header byte 5.
                    try
                    {
                        var hesHeader = new byte[6];
                        using (var fs = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            int read = fs.Read(hesHeader, 0, 6);
                            if (read == 6 &&
                                hesHeader[0] == 0x48 && hesHeader[1] == 0x45 &&
                                hesHeader[2] == 0x53 && hesHeader[3] == 0x4D)
                            {
                                trackIndex = hesHeader[5]; // first_track is 0-based for HES
                            }
                        }
                    }
                    catch
                    {
                        // Header read failed; fall through to track 0. GME will either
                        // open the file successfully or report a clearer error below.
                    }
                }
            }
            if (ext != null && ext.Equals(".nsf", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var headerBytes = new byte[8];
                    using (var fs = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        int read = fs.Read(headerBytes, 0, 8);
                        if (read == 8 &&
                            headerBytes[0] == 0x4E && headerBytes[1] == 0x45 &&
                            headerBytes[2] == 0x53 && headerBytes[3] == 0x4D &&
                            headerBytes[4] == 0x1A)
                        {
                            int startingSong = headerBytes[7]; // 1-based in NSF header
                            if (startingSong >= 1)
                                trackIndex = startingSong - 1;
                        }
                    }
                }
                catch
                {
                    // If the header read fails, fall through to track 0 — GME will either
                    // open and play track 0 successfully, or gme_open_file below will fail
                    // with a clearer error.
                }
            }

            IntPtr emu;
            string err = GmeNative.GetError(GmeNative.gme_open_file(fileName, out emu, SampleRate));
            if (err != null)
                throw new InvalidOperationException($"GME failed to open '{fileName}': {err}");
            _emu = emu;

            _waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels);

            // Get track duration from metadata for the actual track we'll play.
            IntPtr info;
            err = GmeNative.GetError(GmeNative.gme_track_info(_emu, out info, trackIndex));
            if (err == null && info != IntPtr.Zero)
            {
                _playLengthMs = GmeNative.GetPlayLength(info);
                GmeNative.gme_free_info(info);
            }
            else
            {
                _playLengthMs = DefaultLengthMs;
            }

            // For NSF files, check nsf-loops.json in the containing folder for a
            // per-file override. Applies only when the user has explicitly saved one
            // via the NSF Manager's Edit Loops tab. Silent fallback on any error.
            if (ext != null && ext.Equals(".nsf", StringComparison.OrdinalIgnoreCase))
            {
                int? overrideMs = NsfLoopManifest.ReadMillisecondsFor(fileName);
                if (overrideMs.HasValue)
                    _playLengthMs = overrideMs.Value;
            }

            // For multi-track HES, _playLengthMs reported above came from gme_track_info for just the first track. Replace
            // with the sum of all M3U track durations so NAudio's Length/TotalTime reflect the actual file playtime. Tracks
            // without a duration in the M3U fall back to the GME default (2.5 minutes).
            if (_hesTracks != null && _hesTracks.Count > 0)
            {
                int total = 0;
                foreach (var t in _hesTracks)
                {
                    total += t.DurationMs ?? DefaultLengthMs;
                }
                _playLengthMs = total;
                _effectiveEndMs = _hesTracks[0].DurationMs ?? DefaultLengthMs;
            }
            else
            {
                _effectiveEndMs = _playLengthMs;
            }

            _totalSamples = (long)SampleRate * _playLengthMs / 1000;

            // Don't use GME's internal fade — let NAudio's SongEndFade and fader handle transitions.
            // GME's gme_set_fade overlaps with our fader and can cause silent next-track issues.

            err = GmeNative.GetError(GmeNative.gme_start_track(_emu, trackIndex));
            if (err != null)
                throw new InvalidOperationException($"GME failed to start track: {err}");
        }

        public override WaveFormat WaveFormat => _waveFormat;

        // Length in bytes (float32 samples × sizeof(float))
        public override long Length => _totalSamples * Channels * sizeof(float);

        public override long Position
        {
            get
            {
                lock (_gmeLock)
                {
                    if (_emu == IntPtr.Zero) return 0;
                    // For multi-track HES, add the accumulated duration of finished
                    // tracks so the reported position is monotonic across the whole file.
                    int ms = GmeNative.gme_tell(_emu) + _hesPriorTracksMs;
                    return (long)ms * SampleRate / 1000 * Channels * sizeof(float);
                }
            }
            set => SeekTo((int)(value * 1000 / (SampleRate * Channels * sizeof(float))));
        }

        public override TimeSpan TotalTime => TimeSpan.FromMilliseconds(_playLengthMs);

        public override TimeSpan CurrentTime
        {
            get
            {
                lock (_gmeLock)
                {
                    if (_emu == IntPtr.Zero) return TimeSpan.Zero;
                    return TimeSpan.FromMilliseconds(GmeNative.gme_tell(_emu) + _hesPriorTracksMs);
                }
            }
            set => SeekTo((int)value.TotalMilliseconds);
        }

        // Position in ms across the whole file. A multi-track HES first switches to the M3U track holding it.
        private void SeekTo(int ms)
        {
            lock (_gmeLock)
            {
                if (_emu == IntPtr.Zero) return;
                ms = Math.Max(0, ms);
                if (_hesTracks != null && _hesTracks.Count > 0)
                {
                    int index = HesTrackAt(_hesTracks, ms, out int priorMs);
                    if (index != _hesCurrentIndex
                        && GmeNative.GetError(GmeNative.gme_start_track(_emu, _hesTracks[index].TrackIndex)) != null)
                        return;
                    _hesCurrentIndex = index;
                    _hesPriorTracksMs = priorMs;
                    _effectiveEndMs = _hesTracks[index].DurationMs ?? DefaultLengthMs;
                }
                GmeNative.gme_seek(_emu, ms - _hesPriorTracksMs);
            }
        }

        // The M3U track holding a whole-file position, and the summed length of the tracks before it.
        // Past the end: the last track.
        internal static int HesTrackAt(IList<HesTrackEntry> tracks, int ms, out int priorMs)
        {
            priorMs = 0;
            for (int i = 0; i < tracks.Count - 1; i++)
            {
                int length = tracks[i].DurationMs ?? DefaultLengthMs;
                if (ms < priorMs + length) return i;
                priorMs += length;
            }
            return tracks.Count - 1;
        }

        // ISampleProvider.Read — the hot path used by NAudio's mixer pipeline. Generates int16 samples from GME,
        // converts to float32 in-place. EOF is signaled by returning 0 when play_length is reached OR GME reports an
        // explicit track-end (short NSF jingles, tracks with end markers).
        //
        // CRITICAL: NAudio's MixingSampleProvider auto-removes any input that returns
        // fewer samples than requested (`read < count`), assuming it has hit EOF. For multi-track HES we MUST keep
        // filling the buffer across track boundaries — never return a partial read while more tracks remain in the
        // M3U. The loop below advances to the next M3U track inside the same Read() call and continues filling, so the
        // mixer always sees a fully-populated buffer until the very last track ends.
        public int Read(float[] buffer, int offset, int count)
        {
            lock (_gmeLock)
            {
                if (_emu == IntPtr.Zero)
                    return 0;

                int totalProduced = 0;

                while (totalProduced < count)
                {
                    int posMs = GmeNative.gme_tell(_emu);

                    // Reached the end of the current segment (per-track for HES, or
                    // play_length for everything else)?
                    if (posMs >= _effectiveEndMs)
                    {
                        // Try to advance to the next HES track inside the same Read call so the mixer sees a continuous stream. If
                        // TryAdvance returns false, the file is genuinely done — break and return whatever we've already produced
                        // (which may be a partial read; that's the real EOF signal).
                        if (!TryAdvanceHesTrack())
                            break;

                        // After advancing, gme_tell on the new track is 0; loop continues
                        // and the next iteration will fill from the new track.
                        continue;
                    }

                    // How many samples we can read without overshooting the current
                    // segment's effective end.
                    int remainingMs = _effectiveEndMs - posMs;
                    long remainingSamples = (long)remainingMs * SampleRate * Channels / 1000;
                    int sampleSpace = count - totalProduced;
                    int toRead = (int)Math.Min(sampleSpace, remainingSamples);
                    if (toRead <= 0) break;

                    // Reuse short buffer if possible
                    if (_shortBuffer == null || _shortBuffer.Length < toRead)
                        _shortBuffer = new short[toRead];

                    string err = GmeNative.GetError(GmeNative.gme_play(_emu, toRead, _shortBuffer));
                    if (err != null)
                        break;

                    // Convert int16 → float32 with gain boost
                    for (int i = 0; i < toRead; i++)
                        buffer[offset + totalProduced + i] = _shortBuffer[i] / 32768f * OutputGain;

                    totalProduced += toRead;

                    // Honor GME's internal track-end signal for short NSFs with explicit end markers. Guarded by a 2-second minimum
                    // to avoid false EOF during chip-init silence. For HES this collapses _effectiveEndMs early so the next loop
                    // iteration triggers the auto-advance branch above.
                    if (posMs >= 2000 && GmeNative.gme_track_ended(_emu) != 0)
                        _effectiveEndMs = GmeNative.gme_tell(_emu);
                }

                return totalProduced;
            }
        }

        // For multi-track HES files with an M3U sidecar: when the current track ends, start the next M3U entry,
        // accumulate its duration into the global offset, and reset _effectiveEndMs to the new track's duration.
        // Returns true while there are more tracks to play, false after the last one (real EOF). Caller MUST hold
        // _gmeLock.
        private bool TryAdvanceHesTrack()
        {
            if (_hesTracks == null || _hesTracks.Count == 0) return false;
            if (_hesCurrentIndex + 1 >= _hesTracks.Count) return false;
            if (_emu == IntPtr.Zero) return false;

            // Bank the duration of the track we just finished into the global offset
            // so Position/CurrentTime keep advancing monotonically across the whole file.
            var finishedTrack = _hesTracks[_hesCurrentIndex];
            _hesPriorTracksMs += finishedTrack.DurationMs ?? DefaultLengthMs;

            _hesCurrentIndex++;
            var next = _hesTracks[_hesCurrentIndex];

            string err = GmeNative.GetError(GmeNative.gme_start_track(_emu, next.TrackIndex));
            if (err != null)
            {
                // Couldn't start the next track. Treat as EOF so we don't loop forever
                // on a broken sidecar entry. The user will hear the file end early but
                // won't lose playback entirely.
                return false;
            }

            // gme_tell now reads 0 (start of new track). Set the effective-end window
            // to this track's duration; Read() will compare against gme_tell directly.
            _effectiveEndMs = next.DurationMs ?? DefaultLengthMs;
            return true;
        }

        // WaveStream.Read — required by abstract base, not used in ISampleProvider pipeline
        public override int Read(byte[] buffer, int offset, int count)
        {
            var floatCount = count / sizeof(float);
            var floatBuffer = new float[floatCount];
            int samplesRead = Read(floatBuffer, 0, floatCount);
            Buffer.BlockCopy(floatBuffer, 0, buffer, offset, samplesRead * sizeof(float));
            return samplesRead * sizeof(float);
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                lock (_gmeLock)
                {
                    if (_emu != IntPtr.Zero)
                    {
                        GmeNative.gme_delete(_emu);
                        _emu = IntPtr.Zero;
                    }
                    _shortBuffer = null;
                    _disposed = true;
                }
            }
            base.Dispose(disposing);
        }
    }
}
