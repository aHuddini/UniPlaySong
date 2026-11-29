using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UniPlaySong.Common;

namespace UniPlaySong.Audio
{
    // Which song the background analysis takes next: the one playing, then radio's Up Next queue in order (each queued
    // song is matched to the one before it, so all of them need a tempo); skipping ones that don't need it (already
    // analysed, not a file, an emulated format) and ones that failed this session. Pure.
    internal static class SongAnalysisPlan
    {
        public static string Next(string playing, IReadOnlyList<string> upNext, Func<string, bool> needsAnalysis, ISet<string> failed)
        {
            if (Wanted(playing, needsAnalysis, failed)) return playing;
            if (upNext != null)
                foreach (var song in upNext)
                    if (Wanted(song, needsAnalysis, failed)) return song;
            return null;
        }

        private static bool Wanted(string song, Func<string, bool> needsAnalysis, ISet<string> failed)
            => !string.IsNullOrEmpty(song) && !failed.Contains(song) && needsAnalysis(song);
    }

    // Analyses the songs about to play in the background, into the visualizer's own files (VisualAnalysis\*.vab), so the
    // visualizer, radio's transitions and controller rumble share one analysis and the library fills up as music is
    // heard. One song at a time, off the UI thread: the same decode as the visualizer (DecodeToFile), the shipped
    // renderer's headless --analyze (below-normal priority, killed after TimeoutSeconds), then VabWriter.
    // A song whose file changes while it is analysed gets no file (it is taken again, as it now is); a failure isn't
    // retried until Playnite restarts. Songs already analysed are read into SongAnalysisCache instead.
    internal sealed class SongAnalysisQueue : IDisposable
    {
        // Tuning
        private const int TimeoutSeconds = 60;   // the renderer is killed after this (a song takes ~1-3 s)

        private readonly string _renderer;
        private readonly string _otherMusicFolder;
        private readonly FileLogger _log;
        private readonly object _lock = new object();
        private readonly HashSet<string> _failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // worker only
        private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
        private string _playing;
        private IReadOnlyList<string> _upNext = new string[0];
        private bool _running, _disposed, _rendererMissingLogged;
        private volatile Process _renderer_;   // the renderer run in flight, for Dispose to stop

        public SongAnalysisQueue(string rendererPath, string otherMusicFolder, FileLogger log)
        {
            _renderer = rendererPath;
            _otherMusicFolder = otherMusicFolder;
            _log = log;
            Task.Run(() => SweepLeftovers());
        }

        // Decodes left by an earlier session that ended mid-job (Playnite closed while a song was being analysed)
        private static void SweepLeftovers()
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), Constants.ExtensionFolderName);
                if (!Directory.Exists(dir)) return;
                string mine = $"vis_{Process.GetCurrentProcess().Id}_";
                foreach (var file in Directory.EnumerateFiles(dir, "vis_*_bg_*"))
                    if (!Path.GetFileName(file).StartsWith(mine, StringComparison.Ordinal)) TryDelete(file);
            }
            catch (Exception) { }
        }

        // Cheap and safe on the UI thread: records what matters now and wakes the worker if it is idle
        public void Want(string playing, IReadOnlyList<string> upNext)
        {
            lock (_lock)
            {
                _playing = playing;
                _upNext = upNext ?? new string[0];
                if (_running || _disposed) return;
                _running = true;
            }
            Task.Run(Work);
        }

        private void Work()
        {
            try
            {
                while (true)
                {
                    string playing;
                    IReadOnlyList<string> upNext;
                    lock (_lock)
                    {
                        if (_disposed) { _running = false; return; }
                        playing = _playing;
                        upNext = _upNext;
                    }
                    string song = SongAnalysisPlan.Next(playing, upNext, NeedsAnalysis, _failed);
                    if (song == null)
                    {
                        lock (_lock)
                        {
                            // done, unless Want changed what matters while this pass ran
                            if (_disposed || (playing == _playing && upNext == _upNext)) { _running = false; return; }
                        }
                        continue;
                    }
                    Analyse(song);
                }
            }
            catch (Exception ex)
            {
                _log?.Debug($"[Analysis] stopped: {ex.Message}");
                lock (_lock) _running = false;
            }
        }

        // Worker thread (file IO). An already-current analysis is read into the cache instead. A song whose file can't be
        // examined (a bad path, gone meanwhile) counts as failed, so it can't stall the rest of the queue.
        private bool NeedsAnalysis(string song)
        {
            try
            {
                if (!VisualizerSongAnalysis.Analysable(song)) return false;
                var info = new FileInfo(song);
                if (!info.Exists) return false;
                if (!IsCurrent(song, info)) { SongAnalysisCache.Forget(song); return true; }   // a changed song's old analysis no longer fits
                if (!SongAnalysisCache.TryGetCached(song, out _)) SongAnalysisCache.Load(song);
                return false;
            }
            catch (Exception)
            {
                _failed.Add(song);
                return false;
            }
        }

        private bool IsCurrent(string song, FileInfo info) =>
            VisualizerSongAnalysis.IsCurrent(VisualizerSongAnalysis.AnalysisPath(song, _otherMusicFolder), info.Length, info.LastWriteTimeUtc.ToFileTimeUtc());

        // Still the song playing or one in Up Next? (Scrolling the library moves on before a job gets to it.)
        private bool StillWanted(string song)
        {
            lock (_lock)
            {
                if (string.Equals(song, _playing, StringComparison.OrdinalIgnoreCase)) return true;
                foreach (var queued in _upNext) if (string.Equals(song, queued, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
        }

        private void Analyse(string song)
        {
            if (!File.Exists(_renderer))
            {
                if (!_rendererMissingLogged) { _rendererMissingLogged = true; _log?.Debug($"[Analysis] the visualizer renderer isn't installed ({_renderer}): no background analysis"); }
                _failed.Add(song);
                return;
            }
            string copy = null, pcm = null, json = null;
            var watch = Stopwatch.StartNew();
            try
            {
                var info = new FileInfo(song);
                long bytes = info.Length, time = info.LastWriteTimeUtc.ToFileTimeUtc();
                // Decoded from a copy, taken through a handle that lets others move or delete the song meanwhile: a
                // normalize, trim or delete of an Up Next song never fails with "in use" (the checks after catch a change)
                string tag = "bg_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                copy = Path.Combine(Path.GetTempPath(), Constants.ExtensionFolderName, $"vis_{Process.GetCurrentProcess().Id}_{tag}_src{Path.GetExtension(song)}");
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                using (var source = OpenShared(song))
                using (var target = File.Create(copy)) source.CopyTo(target);
                pcm = VisualizerSongAnalysis.DecodeToFile(copy, tag, _cancel.Token);
                json = pcm + ".json";
                // The visualizer may have analysed it meanwhile; or the library moved on to other songs
                if (IsCurrent(song, info)) { SongAnalysisCache.Load(song); return; }
                if (!StillWanted(song)) return;
                var start = new ProcessStartInfo(_renderer, $"--analyze \"{pcm}\" \"{json}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var process = Process.Start(start))
                {
                    _renderer_ = process;
                    try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { /* it may have finished already */ }
                    process.StandardOutput.ReadToEndAsync();
                    process.StandardError.ReadToEndAsync();
                    bool finished = process.WaitForExit(TimeoutSeconds * 1000);
                    _renderer_ = null;
                    if (!finished)
                    {
                        try { process.Kill(); process.WaitForExit(2000); } catch (Exception) { }   // let go of the temp files first
                        throw new TimeoutException($"no result after {TimeoutSeconds} s");
                    }
                    if (_cancel.IsCancellationRequested) return;
                    if (process.ExitCode != 0) throw new InvalidOperationException($"the renderer exited with {process.ExitCode}");
                }

                var after = new FileInfo(song);
                if (!after.Exists || after.Length != bytes || after.LastWriteTimeUtc.ToFileTimeUtc() != time)
                {
                    _log?.Debug($"[Analysis] {Path.GetFileName(song)} changed while it was analysed: not saved");
                    return;
                }
                var analysis = SongAnalysisJson.Parse(File.ReadAllText(json));
                if (!VabWriter.Write(VisualizerSongAnalysis.AnalysisPath(song, _otherMusicFolder), analysis, bytes, time))
                {
                    // the visualizer writing the same song's file at the same moment: its file is as good as ours
                    if (IsCurrent(song, new FileInfo(song))) { SongAnalysisCache.Load(song); return; }
                    throw new IOException("the analysis file couldn't be written");
                }
                SongAnalysisCache.Load(song);
                _log?.Debug($"[Analysis] {Path.GetFileName(song)}: analysed in {watch.ElapsedMilliseconds} ms");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                _failed.Add(song);
                _log?.Debug($"[Analysis] {Path.GetFileName(song)}: not analysed ({ex.Message})");
            }
            finally
            {
                TryDelete(copy);
                TryDelete(pcm);
                TryDelete(json);
            }
        }

        // Read-only, and moving or deleting the file stays possible while it is open
        internal static FileStream OpenShared(string path) =>
            new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        private static void TryDelete(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public void Dispose()
        {
            lock (_lock) _disposed = true;
            _cancel.Cancel();
            try { _renderer_?.Kill(); } catch (Exception) { /* finished meanwhile */ }
        }
    }
}
