using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using NUnit.Framework;
using UniPlaySong.Features.MusicInfoCard;

namespace UniPlaySong.Tests.Features
{
    // Issue #103: the Fullscreen game-menu entry must look like the theme's own rows. Solaris wraps the icon in a
    // styled badge Border and styles both TextBlocks; the entry uses the theme's template and swaps only the glyph.
    [TestFixture]
    public class MusicInfoCardMenuEntryTemplateTests
    {
        private const string SolarisLike = @"
<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>
  <StackPanel Orientation='Horizontal'>
    <Border Tag='badge' Padding='6'>
      <TextBlock Text='&#xea86;' FontSize='31' Foreground='Gold'/>
    </Border>
    <TextBlock Text='{Binding}' VerticalAlignment='Center'/>
  </StackPanel>
</DataTemplate>";

        [Test, Apartment(System.Threading.ApartmentState.STA)]
        public void ThemedTemplate_KeepsTheThemesRowAndSwapsOnlyTheGlyph()
        {
            var theme = (DataTemplate)XamlReader.Parse(SolarisLike);
            var host = new ContentControl { Content = "Music Info Card", ContentTemplate = MusicInfoCardMenuEntries.ThemedTemplate(theme, "") };
            var window = new Window { Content = host, SizeToContent = SizeToContent.WidthAndHeight, Left = -5000, ShowInTaskbar = false };
            try
            {
                window.Show();
                var texts = Descendants(host).OfType<TextBlock>().ToList();
                Assert.AreEqual("", texts[0].Text, "icon swapped");
                Assert.AreEqual(31, texts[0].FontSize, "the theme's icon styling stays");
                Assert.AreEqual("Music Info Card", texts[1].Text, "title still bound");
                Assert.IsTrue(Descendants(host).OfType<Border>().Any(b => (b.Tag as string) == "badge"), "the theme's badge stays");
            }
            finally { window.Close(); }
        }

        private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var d in Descendants(child)) yield return d;
            }
        }
    }
}
