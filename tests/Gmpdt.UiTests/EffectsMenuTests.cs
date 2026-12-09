using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class EffectsMenuTests
{
    [AvaloniaFact]
    public void EffectsMenuMatchesWinFormsCategoryOrderAndGlitchHierarchy()
    {
        var window = new MainWindow();
        try
        {
            var effects = window.FindControl<MenuItem>("EffectsMenu")!;
            var repeat = Assert.IsType<MenuItem>(effects.Items[0]);
            Assert.Equal("RepeatEffectMenu", repeat.Name);
            Assert.IsType<Separator>(effects.Items[1]);
            var categories = effects.Items.OfType<MenuItem>().Where(item => item != repeat && !item.Classes.Contains("pluginEffectMenu")).ToArray();
            var expected = Fx.Effects.GroupBy(effect => effect.Cat.Split('/')[0]).OrderBy(group => group.Key);
            Assert.Equal(expected.Select(group => group.Key), categories.Select(item => (string)item.Header!));
            var glitch = Assert.Single(categories, item => (string)item.Header! == "Glitch");
            var compression = Assert.Single(glitch.Items.OfType<MenuItem>(), item => (string)item.Header! == "Compression");
            Assert.Equal(Fx.Effects.Where(effect => effect.Cat == "Glitch/Compression").Select(effect => effect.Name),
                compression.Items.OfType<MenuItem>().Select(item => (string)item.Header!));
            foreach (var category in categories)
                Assert.DoesNotContain('/', (string)category.Header!);
        }
        finally { window.Close(); }
    }
    [AvaloniaFact]
    public void Every_Registered_Effect_And_Adjustment_Displays_The_Original_Artwork()
    {
        var window = new MainWindow();
        try
        {
            var effectItems = LeafItems(window.FindControl<MenuItem>("EffectsMenu")!).Where(item => item.Name != "RepeatEffectMenu").ToArray();
            var adjustments = LeafItems(window.FindControl<MenuItem>("AdjustMenu")!).ToArray();
            Assert.Equal(Fx.Effects.Count(), effectItems.Length);
            Assert.Equal(Fx.Adjust.Count(), adjustments.Length);
            foreach (var item in effectItems.Concat(adjustments))
            {
                var actual = Assert.IsType<Image>(item.Icon);
                var icon = Assert.IsAssignableFrom<Avalonia.Media.Imaging.Bitmap>(actual.Source);
                using var nativeImage = new System.IO.MemoryStream();
                icon.Save(nativeImage, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                nativeImage.Position = 0;
                using var decoded = new System.Drawing.Bitmap(nativeImage);
                var expected = Px.Get(EditorIcons.ForEffect((string)item.Header!));
                var actualPixels = Px.Get(decoded);
                Assert.Equal((20, 20), (decoded.Width, decoded.Height));
                Assert.Contains(actualPixels, pixel => (uint)pixel >> 24 != 0);
                // Different platform alpha premultiplication may round color channels on edges.
                Assert.Equal(expected.Select(pixel => (uint)pixel >> 24), actualPixels.Select(pixel => (uint)pixel >> 24));
            }
            Assert.NotSame(
                Assert.IsType<Image>(effectItems.Single(item => (string)item.Header! == "Datamosh Motion Vectors").Icon).Source,
                Assert.IsType<Image>(effectItems.Single(item => (string)item.Header! == "JPEG DCT Damage").Icon).Source);
        }
        finally { window.Close(); }
    }

    private static System.Collections.Generic.IEnumerable<MenuItem> LeafItems(MenuItem menu) =>
        menu.Items.OfType<MenuItem>().Where(child => !child.Classes.Contains("pluginEffectMenu")).SelectMany(child => child.Items.Count == 0 ? new[] { child } : LeafItems(child));

}
