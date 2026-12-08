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
            var categories = effects.Items.OfType<MenuItem>().ToArray();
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
}
