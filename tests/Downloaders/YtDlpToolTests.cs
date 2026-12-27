using System;
using NUnit.Framework;
using UniPlaySong.Downloaders;

namespace UniPlaySong.Tests.Downloaders
{
    [TestFixture]
    public class YtDlpToolTests
    {
        [TestCase("2026.03.17", true)]
        [TestCase("2026.09.27", false)]         // 90 days: not yet
        [TestCase("2026.09.26", true)]
        [TestCase("2026.12.12.232323", false)]  // nightly
        [TestCase("2026.03.17.232323", true)]
        [TestCase("custom build", false)]       // unknown is not a reason to warn
        [TestCase(null, false)]
        public void IsOutdated(string version, bool expected)
        {
            Assert.AreEqual(expected, YtDlpTool.IsOutdated(version, new DateTime(2026, 12, 26)));
        }
    }
}
