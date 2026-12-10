// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;
using SD = System.Drawing;

namespace Gmpdt.UiTests;

public sealed class CreativeWorkflowIntegrationTests
{
    [Fact]
    public void Artwork_And_Recipe_Persist_Together_And_Merge_Down_Drops_Baked_Metadata()
    {
        string path = Temp(".ora");
        try
        {
            using var doc = new Document(12, 12, true);
            var frame = ArtworkFrame.FromBounds(new SD.Rectangle(0, 0, 12, 12));
            doc.Active.Settings = doc.Active.Settings with { Artwork = frame, EffectStack = EffectRecipe.VhsCover };
            doc.Commit("Recipe template", pixels: false);
            doc.AddLayer(commit: false);
            doc.Active.Settings = doc.Active.Settings with { VectorInk = VectorInkLayerData.Empty };
            doc.Commit("Ink overlay", pixels: false);

            // Composite on either side of reopening specifies both portable
            // rendering and preservation of each independently editable source.
            var combined = Px.Get(doc.Composite());
            DocumentIo.Save(doc, path);
            using var restored = DocumentIo.Open(path);
            Assert.Equal(frame, restored.Layers[0].Settings.Artwork);
            Assert.Equal(EffectRecipe.VhsCover.Name, restored.Layers[0].Settings.EffectStack?.Name);
            Assert.NotNull(restored.Layers[1].Settings.VectorInk);
            Assert.True(combined.SequenceEqual(Px.Get(restored.Composite())));
            restored.MergeDown();
            Assert.Single(restored.Layers);
            Assert.False(restored.Active.Settings.HasNativeCreativeMetadata);
            Assert.True(combined.SequenceEqual(Px.Get(restored.Composite())));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Ambiguous_Editable_Archive_Keeps_Valid_Ink_And_Pixels_But_Drops_Artwork_Frame()
    {
        string path = Temp(".ora");
        try
        {
            using var ambiguous = new Document(8, 8, true);
            ambiguous.Active.Settings = ambiguous.Active.Settings with
            {
                Artwork = ArtworkFrame.FromBounds(new SD.Rectangle(0, 0, 8, 8)),
                VectorInk = VectorInkLayerData.Empty
            };
            var pixels = Px.Get(ambiguous.Active.Bmp);
            DocumentIo.Save(ambiguous, path);
            using var restored = DocumentIo.Open(path);
            Assert.Null(restored.Active.Settings.Artwork);
            Assert.NotNull(restored.Active.Settings.VectorInk);
            Assert.True(pixels.SequenceEqual(Px.Get(restored.Active.Bmp)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Native_Save_Rejects_Flattening_Editable_Ink_And_Disabled_Recipes()
    {
        string path = Temp(".png");
        try
        {
            using var doc = new Document(8, 8, true);
            doc.Active.Settings = doc.Active.Settings with { VectorInk = VectorInkLayerData.Empty };
            Assert.Throws<InvalidOperationException>(() => DocumentIo.Save(doc, path));
            Assert.False(File.Exists(path));
            var disabled = EffectRecipe.VhsCover with
            {
                Steps = EffectRecipe.VhsCover.Steps.SetItem(0, EffectRecipe.VhsCover.Steps[0] with { Enabled = false })
                    .SetItem(1, EffectRecipe.VhsCover.Steps[1] with { Enabled = false })
                    .SetItem(2, EffectRecipe.VhsCover.Steps[2] with { Enabled = false })
            };
            doc.Active.Settings = doc.Active.Settings with { VectorInk = null, EffectStack = disabled };
            Assert.False(doc.Active.Settings.HasLayerEffects);
            Assert.Throws<InvalidOperationException>(() => DocumentIo.Save(doc, path));
            Assert.False(File.Exists(path));
            DocumentIo.Export(doc.Composite(), path);
            Assert.True(File.Exists(path));
        }
        finally { File.Delete(path); }
    }

    private static string Temp(string extension) =>
        Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + extension);
}
