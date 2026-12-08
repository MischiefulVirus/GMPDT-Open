// SPDX-License-Identifier: GPL-3.0-or-later
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Gmpdt.Drawing
{
    /// <summary>Bridge for callers that cannot construct LinearGradientBrush directly.</summary>
    public static class GradientPainter
    {
        public static void Fill(Graphics graphics, Rectangle bounds, Color first, Color second, float angleDegrees)
        {
            using var brush = new LinearGradientBrush(bounds, first, second, angleDegrees);
            graphics.FillRectangle(brush, bounds);
        }
    }
}
