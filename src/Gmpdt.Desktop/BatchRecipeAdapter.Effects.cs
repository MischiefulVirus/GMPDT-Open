// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;

namespace PaintClone;

internal static partial class BatchRecipeAdapter
{
    static partial void Register(ref Func<Stream, Func<int[], int, int, int[]>> open)
    {
        open = stream =>
        {
            var recipe = EffectRecipe.Read(stream);
            return (pixels, width, height) => recipe.Render(pixels, width, height);
        };
    }
}
