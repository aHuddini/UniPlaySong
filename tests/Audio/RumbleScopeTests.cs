using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // Rumble only for the selected game's own music: a song in that game's folder, not radio's pick from another game,
    // default music, or Spotify (no song file)
    [TestFixture]
    public class RumbleScopeTests
    {
        private const string Game = @"C:\Music\Games\1111";

        [Test]
        public void IsGameMusic_SongInTheSelectedGamesFolder()
        {
            Assert.IsTrue(BeatRumbleDriver.IsGameMusic(@"C:\Music\Games\1111\theme.mp3", Game));
            Assert.IsTrue(BeatRumbleDriver.IsGameMusic(@"c:\music\games\1111\theme.mp3", Game + @"\"));
        }

        [Test]
        public void IsGameMusic_NotAnotherGameDefaultMusicOrSpotify()
        {
            Assert.IsFalse(BeatRumbleDriver.IsGameMusic(@"C:\Music\Games\2222\theme.mp3", Game));
            Assert.IsFalse(BeatRumbleDriver.IsGameMusic(@"C:\Music\Games\11112\theme.mp3", Game));   // a prefix isn't the folder
            Assert.IsFalse(BeatRumbleDriver.IsGameMusic(@"C:\Music\Default\ambient.mp3", Game));
            Assert.IsFalse(BeatRumbleDriver.IsGameMusic(null, Game));
            Assert.IsFalse(BeatRumbleDriver.IsGameMusic(@"C:\Music\Games\1111\theme.mp3", null));   // no game selected
        }
    }
}
