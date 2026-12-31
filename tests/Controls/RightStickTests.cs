using NUnit.Framework;
using UniPlaySong.Controls;

namespace UniPlaySong.Tests.Controls
{
    [TestFixture]
    public class RightStickTests
    {
        [Test]
        public void IdleControllerListedFirst_DoesNotHideTheOneInUse()
        {
            var sticks = new (short X, short Y)[] { (300, -200), (-32768, 0), (0, 0) };

            Assert.IsTrue(RightStick.TryFurthest(sticks, out double x, out double y));
            Assert.AreEqual(-1, x);
            Assert.AreEqual(0, y);
        }

        [Test]
        public void NoReadableStick_IsNotAReading()
        {
            Assert.IsFalse(RightStick.TryFurthest(new (short X, short Y)[0], out _, out _));
        }
    }
}
