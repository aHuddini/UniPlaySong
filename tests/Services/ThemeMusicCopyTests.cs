using System;
using System.IO;
using System.Linq;
using Moq;
using NUnit.Framework;
using Playnite.SDK;
using Playnite.SDK.Events;
using UniPlaySong.Common;
using UniPlaySong.Services;
using UniPlaySong.Services.ActiveMedia;

namespace UniPlaySong.Tests.Services
{
    // Theme pack music: a pack writes UPS_ThemePackBGAudio*.* into the theme at runtime. UPS picks the one that arrived
    // last and plays a private copy, so a pack overwriting its file is never blocked and a change shows as a new path.
    [TestFixture]
    public class ThemeMusicCopyTests
    {
        private string _root;
        private string _source;
        private ThemeMusicCopy _copy;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "UPS_ThemeMusicCopyTests_" + Path.GetRandomFileName());
            Directory.CreateDirectory(_root);
            _source = Path.Combine(_root, "UPS_ThemePackBGAudio.mp3");
            File.WriteAllBytes(_source, new byte[] { 1, 2, 3 });
            _copy = new ThemeMusicCopy(Path.Combine(_root, "cache"));
        }

        [TearDown]
        public void TearDown()
        {
            PlayniteThemeHelper.Initialize(null);
            Directory.Delete(_root, recursive: true);
        }

        // thememusic only accepts files inside Playnite's data folder; the test folder stands in for it
        private void UseRootAsPlayniteData()
        {
            var paths = new Mock<IPlaynitePathsAPI>();
            paths.SetupGet(p => p.ConfigurationPath).Returns(_root);
            var api = new Mock<IPlayniteAPI>();
            api.SetupGet(a => a.Paths).Returns(paths.Object);
            PlayniteThemeHelper.Initialize(api.Object);
        }

        private string[] CacheFiles() => Directory.GetFiles(Path.Combine(_root, "cache"));

        [Test]
        public void UnchangedSource_KeepsTheSameCopy()
        {
            var first = _copy.Refresh(_source);

            Assert.That(_copy.Refresh(_source), Is.EqualTo(first));
            Assert.That(CacheFiles(), Is.EquivalentTo(new[] { first }));
        }

        [Test]
        public void ChangedSource_GivesANewCopy_AndDropsTheOld()
        {
            var first = _copy.Refresh(_source);
            File.WriteAllBytes(_source, new byte[] { 9, 9, 9, 9, 9 });

            var second = _copy.Refresh(_source);

            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(File.ReadAllBytes(second), Is.EqualTo(new byte[] { 9, 9, 9, 9, 9 }));
            Assert.That(CacheFiles(), Is.EquivalentTo(new[] { second }));
        }

        [Test]
        public void SourceStillBeingWritten_KeepsThePreviousCopy()
        {
            var first = _copy.Refresh(_source);
            File.WriteAllBytes(_source, new byte[] { 9, 9, 9, 9, 9 });

            using (new FileStream(_source, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(_copy.Refresh(_source), Is.EqualTo(first));
            }
        }

        // File.Copy keeps the source's write time, so a pack file copied in today can carry an older one than a
        // leftover from the previous pack; its creation time is what says it arrived last.
        [Test]
        public void PackAudio_TheFileThatArrivedLastWins_AndOtherNamesAreIgnored()
        {
            var leftover = Path.Combine(_root, "UPS_ThemePackBGAudio_Old.ogg");
            var copiedIn = Path.Combine(_root, "UPS_ThemePackBGAudio_Dreamcast.mp3");
            File.WriteAllBytes(leftover, new byte[] { 1 });
            File.WriteAllBytes(copiedIn, new byte[] { 2 });
            File.WriteAllBytes(Path.Combine(_root, "UPS_ThemePackBGAudio_Notes.txt"), new byte[] { 3 });
            File.WriteAllBytes(Path.Combine(_root, "UPS_BackgroundAudio.mp3"), new byte[] { 4 });

            var now = DateTime.UtcNow;
            foreach (var f in new[] { _source, leftover })
            {
                File.SetCreationTimeUtc(f, now.AddDays(-2));
                File.SetLastWriteTimeUtc(f, now.AddDays(-1));
            }
            File.SetCreationTimeUtc(copiedIn, now);
            File.SetLastWriteTimeUtc(copiedIn, now.AddYears(-1));

            Assert.That(PlayniteThemeHelper.FindNewestPackAudio(_root), Is.EqualTo(copiedIn));
            Assert.That(PlayniteThemeHelper.FindNewestPackAudio(Path.Combine(_root, "missing")), Is.Null);
        }

        [Test]
        public void Watcher_Reports_WhenAPackWritesItsMusic()
        {
            using (var fired = new System.Threading.ManualResetEventSlim())
            using (var watcher = new ThemePackAudioWatcher(() => fired.Set()))
            {
                watcher.Watch(_root, PlayniteThemeHelper.ThemePackAudioBaseName + "*");

                File.WriteAllBytes(Path.Combine(_root, "UPS_ThemePackBGAudio_New.mp3"), new byte[] { 1, 2, 3 });

                Assert.That(fired.Wait(5000), Is.True, "no report after a pack wrote its music");
            }
        }

        private (ExternalControlService Service, System.Collections.Generic.List<string> Picks, Mock<INotificationsAPI> Notifications) ThemeMusicUri()
        {
            UseRootAsPlayniteData();
            var picks = new System.Collections.Generic.List<string>();
            var notifications = new Mock<INotificationsAPI>();
            var api = new Mock<IPlayniteAPI>();
            api.SetupGet(a => a.Notifications).Returns(notifications.Object);
            var service = new ExternalControlService(new Mock<IMusicPlaybackService>().Object, new Mock<IActiveMediaService>().Object,
                api.Object, null, () => new UniPlaySongSettings(), null, picks.Add);
            return (service, picks, notifications);
        }

        [Test]
        public void ThemeMusicUri_PassesAnEncodedPath_ClearAndAPathSplitOnSlashes()
        {
            var (service, picks, notifications) = ThemeMusicUri();

            service.HandleCommand(new PlayniteUriEventArgs { Arguments = new[] { "thememusic", System.Uri.EscapeDataString(_source) } });
            service.HandleCommand(new PlayniteUriEventArgs { Arguments = new[] { "thememusic", "clear" } });
            // Playnite splits on '/', so forward slashes in the path arrive as separate segments
            service.HandleCommand(new PlayniteUriEventArgs { Arguments = new[] { "thememusic" }.Concat(_source.Replace('\\', '/').Split('/')).ToArray() });

            Assert.That(picks, Is.EqualTo(new[] { _source, null, _source.Replace('\\', '/') }));
            notifications.Verify(n => n.Add(It.IsAny<NotificationMessage>()), Times.Never);
        }

        [Test]
        public void ThemeMusicUri_RejectsMissingFilesRelativePathsAndNonAudio()
        {
            var (service, picks, notifications) = ThemeMusicUri();
            var text = Path.Combine(_root, "notes.txt");
            File.WriteAllText(text, "x");
            // A real audio file outside Playnite's data, like one a browser just saved to Downloads
            var outside = Path.Combine(Path.GetTempPath(), "UPS_ThemeMusicOutside_" + Path.GetRandomFileName() + ".mp3");
            File.WriteAllBytes(outside, new byte[] { 1, 2, 3 });

            service.HandleCommand(new PlayniteUriEventArgs { Arguments = new[] { "thememusic" } });
            service.HandleCommand(new PlayniteUriEventArgs { Arguments = new[] { "thememusic", System.Uri.EscapeDataString(Path.Combine(_root, "gone.mp3")) } });
            service.HandleCommand(new PlayniteUriEventArgs { Arguments = new[] { "thememusic", "UPS_ThemePackBGAudio.mp3" } });
            service.HandleCommand(new PlayniteUriEventArgs { Arguments = new[] { "thememusic", System.Uri.EscapeDataString(text) } });
            service.HandleCommand(new PlayniteUriEventArgs { Arguments = new[] { "thememusic", System.Uri.EscapeDataString(outside) } });
            File.Delete(outside);

            Assert.That(picks, Is.Empty);
            notifications.Verify(n => n.Add(It.IsAny<NotificationMessage>()), Times.Exactly(5));
        }

        // playfile goes by file type, wherever the file is; only the path shapes that would contact a server are refused
        [Test]
        public void PlayFileUri_GoesByFileType_AndRefusesNetworkShares()
        {
            var song = Path.Combine(_root, "50% off #1.m4a"); // characters a URI must carry encoded; not in Playnite's data
            var chiptune = Path.Combine(_root, "game.nsf");
            var program = Path.Combine(_root, "setup.exe");
            foreach (var f in new[] { song, chiptune, program }) File.WriteAllBytes(f, new byte[] { 1 });

            var played = new System.Collections.Generic.List<string>();
            var notifications = new Mock<INotificationsAPI>();
            var api = new Mock<IPlayniteAPI>();
            api.SetupGet(a => a.Notifications).Returns(notifications.Object);
            bool paused = false;
            var service = new ExternalControlService(new Mock<IMusicPlaybackService>().Object, new Mock<IActiveMediaService>().Object, api.Object,
                null, () => new UniPlaySongSettings(), null, null, p => { played.Add(p); return !paused; });
            void Send(string path) => service.HandleCommand(new PlayniteUriEventArgs { Arguments = new[] { "playfile", System.Uri.EscapeDataString(path) } });

            Send(_source);
            Send(song);
            Assert.That(played, Is.EqualTo(new[] { _source, song }));
            notifications.Verify(n => n.Add(It.IsAny<NotificationMessage>()), Times.Never);

            Send(program);
            Send(chiptune);
            Send(Path.Combine(_root, "gone.mp3"));
            Send("song.mp3"); // relative
            Send(@"\\attacker.invalid\share\music.mp3");
            Assert.That(played, Has.Count.EqualTo(2));

            paused = true;
            Send(song);
            notifications.Verify(n => n.Add(It.IsAny<NotificationMessage>()), Times.Exactly(6), "every refusal says why");
        }

        // File.Exists on a UNC path opens an SMB connection that sends the user's NTLM credentials, so these must be
        // refused on their shape alone. The hosts don't resolve; the check must not depend on that.
        [TestCase(@"\\attacker.invalid\share\music.mp3")]
        [TestCase("//attacker.invalid/share/music.mp3")]
        [TestCase(@"\\?\UNC\attacker.invalid\share\music.mp3")]
        [TestCase(@"\\?\C:\music.mp3")]
        [TestCase("C:music.mp3")]
        public void ThemeMusicFile_RefusesNetworkDeviceAndDriveRelativePaths(string path)
        {
            Assert.That(PlayniteThemeHelper.IsThemeMusicFile(path), Is.False);
        }

        [Test]
        public void ReloadUri_ReachesThePlaybackService()
        {
            var playback = new Mock<IMusicPlaybackService>();
            var notifications = new Mock<INotificationsAPI>();
            var api = new Mock<IPlayniteAPI>();
            api.SetupGet(a => a.Notifications).Returns(notifications.Object);
            var service = new ExternalControlService(playback.Object, new Mock<IActiveMediaService>().Object, api.Object, null,
                () => new UniPlaySongSettings());

            service.HandleCommand(new PlayniteUriEventArgs { Arguments = new[] { "reloadthememusic" } });

            playback.Verify(p => p.ReloadThemeMusic(), Times.Once);
            notifications.Verify(n => n.Add(It.IsAny<NotificationMessage>()), Times.Never);
        }
    }
}
