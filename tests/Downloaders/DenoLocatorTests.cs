using System.IO;
using NUnit.Framework;
using UniPlaySong.Downloaders;

namespace UniPlaySong.Tests.Downloaders
{
    [TestFixture]
    public class DenoLocatorTests
    {
        private string _root, _tools, _onPath;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ups-deno-" + Path.GetRandomFileName());
            _tools = Directory.CreateDirectory(Path.Combine(_root, "tools")).FullName;
            _onPath = Directory.CreateDirectory(Path.Combine(_root, "onpath")).FullName;
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, true);

        private string YtDlp => Path.Combine(_tools, "yt-dlp.exe");

        private static string AddDeno(string folder)
        {
            var path = Path.Combine(folder, "deno.exe");
            File.WriteAllText(path, "");
            return path;
        }

        [Test]
        public void NextToYtDlp_WinsOverPath()
        {
            AddDeno(_onPath);
            var beside = AddDeno(_tools);
            Assert.AreEqual(beside, DenoLocator.Find(YtDlp, _onPath));
        }

        // Real PATHs hold empty, quoted and malformed entries; none may hide a good one or throw.
        [Test]
        public void FoundOnAMessyPath()
        {
            var deno = AddDeno(_onPath);
            Assert.AreEqual(deno, DenoLocator.Find(YtDlp, $";C:\\bad|entry;\"{_onPath}\""));
        }

        [TestCase(null)]
        [TestCase("")]
        public void Missing_IsNull(string pathVariable)
        {
            Assert.IsNull(DenoLocator.Find(YtDlp, pathVariable));
            Assert.IsNull(DenoLocator.Find(null, pathVariable));
        }
    }
}
