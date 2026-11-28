using System;
using NUnit.Framework;
using UniPlaySong.Features.MusicInfoCard.Player;

namespace UniPlaySong.Tests.Features.MusicInfoCard
{
    // The Music Info Card's header line: when the GAME was last launched (Playnite's last activity), worded so it can't
    // be read as the Details page's "since last heard" (the music)
    [TestFixture]
    public class GameActivityTextTests
    {
        private static readonly DateTime Now = new DateTime(2026, 11, 28, 14, 0, 0);

        [TestCase(null, "Game never played")]
        [TestCase(0, "Game played today")]
        [TestCase(1, "Game last played yesterday")]
        [TestCase(5, "Game last played 5 days ago")]
        [TestCase(20, "Game last played 2 weeks ago")]
        [TestCase(70, "Game last played 2 months ago")]
        [TestCase(800, "Game last played 2 years ago")]
        public void Line(int? daysAgo, string expected)
        {
            DateTime? last = daysAgo == null ? (DateTime?)null : Now.AddDays(-daysAgo.Value);
            Assert.AreEqual(expected, GameActivityText.Line(last, Now));
        }
    }
}
