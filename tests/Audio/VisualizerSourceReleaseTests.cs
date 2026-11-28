using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using NUnit.Framework;
using UniPlaySong.Audio;

namespace UniPlaySong.Tests.Audio
{
    // Spotify's source taking the visualizer over, then going away (radio turned off): the visualizer returns to the
    // game music that is playing, not to nothing - which froze it until the next song
    [TestFixture]
    public class VisualizerSourceReleaseTests
    {
        [Test]
        public void Release_ReturnsToTheGameMusic_OnlyWhenItWasCurrent()
        {
            using (var music = new VisualizationDataProvider(new SignalGenerator(48000, 2)))
            using (var spotify = new VisualizationDataProvider(new SignalGenerator(48000, 2)))
            using (var other = new VisualizationDataProvider(new SignalGenerator(48000, 2)))
            {
                try
                {
                    VisualizationDataProvider.Music = music;
                    VisualizationDataProvider.Current = spotify;
                    VisualizationDataProvider.Release(spotify);
                    Assert.AreSame(music, VisualizationDataProvider.Current);

                    VisualizationDataProvider.Release(other);            // not current: nothing changes
                    Assert.AreSame(music, VisualizationDataProvider.Current);

                    VisualizationDataProvider.Music = null;               // no game music playing
                    VisualizationDataProvider.Current = spotify;
                    VisualizationDataProvider.Release(spotify);
                    Assert.IsNull(VisualizationDataProvider.Current);
                }
                finally
                {
                    VisualizationDataProvider.Music = null;
                    VisualizationDataProvider.Current = null;
                }
            }
        }
    }
}
