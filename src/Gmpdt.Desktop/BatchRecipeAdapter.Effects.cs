// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;

namespace PaintClone;

internal static partial class BatchRecipeAdapter
{
    static partial void Register(ref Func<Stream, BatchRecipeRenderer> open)
    {
        open = stream =>
        {
            var recipe = EffectRecipe.Read(stream);
            return recipe.RenderBackground;
        };
    }
}
