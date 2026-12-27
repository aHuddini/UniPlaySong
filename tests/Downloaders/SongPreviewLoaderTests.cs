using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UniPlaySong.Downloaders;
using UniPlaySong.Models;

namespace UniPlaySong.Tests.Downloaders
{
    // Issue #106: previews stacked, because a download that finished late still played. The test thread plays the UI
    // thread, and a download finishes only when the test lets it.
    [TestFixture]
    public class SongPreviewLoaderTests
    {
        private const int TimeoutMs = 10000;

        private string _folder;
        private BlockingCollection<Action> _ui;
        private BlockingCollection<string> _started;
        private ConcurrentDictionary<string, ManualResetEventSlim> _finish;
        private List<string> _events;
        private bool _succeed;
        private SongPreviewLoader _loader;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "ups-preview-" + Path.GetRandomFileName());
            _ui = new BlockingCollection<Action>();
            _started = new BlockingCollection<string>();
            _finish = new ConcurrentDictionary<string, ManualResetEventSlim>();
            _events = new List<string>();
            _succeed = true;
            _loader = new SongPreviewLoader(Download, _folder, _ui.Add);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        // Ignores the token on purpose: a source that can't be cancelled must not be heard either.
        private bool Download(Song song, string path, CancellationToken token)
        {
            _started.Add(song.Id);
            Finish(song.Id).Wait(TimeoutMs);
            File.WriteAllText(path, song.Id);
            return _succeed;
        }

        private ManualResetEventSlim Finish(string id) => _finish.GetOrAdd(id, _ => new ManualResetEventSlim());

        private static Song Named(string id) => new Song { Id = id, Name = id, Source = Source.YouTube };

        private void Start(string id) => _loader.Start(Named(id),
            () => _events.Add("loading " + id), _ => _events.Add("play " + id), _ => _events.Add("failed " + id));

        private void WaitUntilStarted(string id)
        {
            Assert.IsTrue(_started.TryTake(out var started, TimeoutMs), $"{id} never started");
            Assert.AreEqual(id, started);
        }

        private void RunNextUiAction()
        {
            Assert.IsTrue(_ui.TryTake(out var action, TimeoutMs), "nothing reached the UI thread");
            action();
        }

        private void LoadToTheEnd(string id)
        {
            Start(id);
            WaitUntilStarted(id);
            Finish(id).Set();
            RunNextUiAction();
        }

        [Test]
        public void ADownloadThatFinishesAfterAnotherWasStarted_IsNeverHeard_AndLeavesNoFile()
        {
            Start("A");
            WaitUntilStarted("A");
            Start("B");
            WaitUntilStarted("B");

            Finish("A").Set();
            RunNextUiAction();
            Finish("B").Set();
            RunNextUiAction();

            CollectionAssert.AreEqual(new[] { "loading A", "loading B", "play B" }, _events);
            Assert.AreEqual("B", File.ReadAllText(Directory.GetFiles(_folder).Single()));
        }

        [Test]
        public void StoppingWhileLoading_IsSilent()
        {
            Start("A");
            WaitUntilStarted("A");
            _loader.Stop();
            _succeed = false; // a killed download reports failure; that must not become an error message
            Finish("A").Set();
            RunNextUiAction();

            Assert.IsFalse(_loader.IsCurrent(Named("A")));
            CollectionAssert.AreEqual(new[] { "loading A" }, _events);
        }

        [Test]
        public void ABurstOfClicks_AsksTheServerOnlyForTheLast()
        {
            Start("A");
            Start("B");
            Start("C");
            WaitUntilStarted("C");
            Assert.IsFalse(_started.Any());
        }

        [Test]
        public void ASongPlayedBefore_IsNotDownloadedAgain()
        {
            LoadToTheEnd("A");
            _loader.Stop();
            Start("A");
            CollectionAssert.AreEqual(new[] { "loading A", "play A", "play A" }, _events);
        }

        [Test]
        public void AFailure_LetsTheNextClickTryAgain()
        {
            _succeed = false;
            LoadToTheEnd("A");
            Assert.IsFalse(_loader.IsCurrent(Named("A")));
            CollectionAssert.AreEqual(new[] { "loading A", "failed A" }, _events);
        }

        [Test]
        public void Clear_DeletesEveryPreview()
        {
            LoadToTheEnd("A");
            LoadToTheEnd("B");
            _loader.Clear();
            Assert.IsEmpty(Directory.GetFiles(_folder));
        }
    }
}
