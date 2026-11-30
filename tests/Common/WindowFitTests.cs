using System.Windows;
using NUnit.Framework;
using UniPlaySong.Common;

namespace UniPlaySong.Tests.Common
{
    // Playnite opens plugin settings at a fixed 700x600; on a small or high-scaling screen that runs past the work
    // area and Save ends up out of reach
    [TestFixture]
    public class WindowFitTests
    {
        private static readonly Rect Screen = new Rect(0, 0, 910, 512);   // 1366x768 at 150%, taskbar excluded

        [Test]
        public void Fit_AWindowThatFits_IsLeftAlone()
        {
            var window = new Rect(100, 50, 700, 400);
            Assert.AreEqual(window, WindowFit.Fit(window, Screen));
        }

        [Test]
        public void Fit_TallerThanTheScreen_ShrinksAndStartsAtTheTop()
        {
            Assert.AreEqual(new Rect(105, 0, 700, 512), WindowFit.Fit(new Rect(105, -44, 700, 600), Screen));
        }

        [Test]
        public void Fit_HangingOffAnEdge_MovesBackOn()
        {
            Assert.AreEqual(new Rect(210, 12, 700, 500), WindowFit.Fit(new Rect(400, 100, 700, 500), Screen));
        }

        [Test]
        public void Fit_OnASecondMonitor_StaysOnThatMonitor()
        {
            var right = new Rect(1920, 0, 1280, 680);
            Assert.AreEqual(new Rect(1920, 40, 700, 600), WindowFit.Fit(new Rect(1900, 40, 700, 600), right));
        }
    }
}
