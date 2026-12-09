// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        // ------------------------------------------------------------ special effects
        //
        // The four WinForms "special" effect rows do not have an Effect.Run handler.
        // Each one needs a bespoke dialog and a document-level commit, so they are
        // dispatched here instead of through the generic parameter/preview flow:
        //
        //   Random Effect -> pick an ordinary effect and route the existing preview
        //   Meme Maker    -> caption dialog, then Fx.AddMemeText + CommitSpecialEffect
        //   Paste Alpha   -> clipboard dialog, then Fx.PasteAlpha + CommitSpecialEffect
        //   Apply Mask    -> source/threshold dialog, then Fx.ApplySelectionMask + Commit
        //
        // Dispatched before the generic Run check. Like WinForms, these dialogs
        // show no live canvas preview and do not replace the repeat target.

        /// <summary>
        /// Routes the four WinForms special rows. Returns <c>true</c> when
        /// <paramref name="effect"/> is a special effect that this method handled, so the
        /// caller can stop; <c>false</c> for ordinary effects.
        /// </summary>
        internal Task<bool> TryRunSpecialEffectAsync(Effect effect) =>
            TryRunSpecialEffectAsync(effect, Random.Shared);

        internal async Task<bool> TryRunSpecialEffectAsync(Effect effect, Random random)
        {
            switch (effect?.Special)
            {
                case "Random":
                    await RunRandomEffectAsync(random);
                    return true;
                case "Meme":
                    await RunMemeMakerAsync();
                    return true;
                case "PasteAlpha":
                    await RunPasteAlphaAsync();
                    return true;
                case "ApplyMask":
                    await RunApplyMaskAsync();
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>WinForms Random Effect candidate set: ordinary, non-Random effects.</summary>
        internal static Effect[] RandomEffectChoices() =>
            Fx.Effects.Where(effect => effect.Special == null && effect.Name != "Random Effect").ToArray();

        internal static Effect ChooseRandomEffect(Random random)
        {
            var choices = RandomEffectChoices();
            return choices[random.Next(choices.Length)];
        }

        private Task RunRandomEffectAsync(Random random)
        {
            // Random never selects another special row; it routes the chosen ordinary
            // effect through the existing parameter/preview flow.
            return ApplyEffect(ChooseRandomEffect(random));
        }

        private async Task RunMemeMakerAsync()
        {
            if (CaptureSpecialTarget() is not { } target) return;
            var document = target.Document;

            var top = new TextBox { Text = "TOP TEXT", Width = 300 };
            var bottom = new TextBox { Text = "BOTTOM TEXT", Width = 300 };
            var size = SpecialNumber("Font size", 48, 8, 200);
            var stroke = SpecialNumber("Outline width", 4, 0, 20);
            AutomationProperties.SetName(top, "Top caption");
            AutomationProperties.SetName(bottom, "Bottom caption");

            var (window, body) = SpecialShell("Meme Maker");
            AddSpecialRow(body, "Top caption", top);
            AddSpecialRow(body, "Bottom caption", bottom);
            AddSpecialRow(body, "Font size", size);
            AddSpecialRow(body, "Outline width", stroke);
            var ok = SpecialButton("OK", primary: true);
            var cancel = SpecialButton("Cancel");
            body.Children.Add(SpecialButtonRow(ok, cancel));

            bool accepted = false;
            ok.Click += (_, _) => { accepted = true; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            await window.ShowDialog(this);
            if (!accepted || windowClosed) return;

            if (string.IsNullOrWhiteSpace(top.Text) && string.IsNullOrWhiteSpace(bottom.Text))
            {
                await Dialogs.Info(this, "Meme Maker", "Enter at least one caption.");
                return;
            }
            if (!TargetStillCurrent(target)) return;

            try
            {
                var source = Px.Get(document.Active.Bmp);
                var result = Fx.AddMemeText(source, document.W, document.H, top.Text, bottom.Text,
                    (double)(size.Value ?? 48m), (double)(stroke.Value ?? 4m));
                CommitSpecialEffect(target, "Meme Maker", source, result);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Effect failed", error.Message);
            }
        }

        private async Task RunPasteAlphaAsync()
        {
            if (CaptureSpecialTarget() is not { } target) return;
            var document = target.Document;

            ClipboardImage clipboard;
            try { clipboard = await ActiveClipboard.ReadImageAsync(); }
            catch (Exception) { clipboard = null; }
            if (windowClosed) return;
            if (clipboard == null || clipboard.Width <= 0 || clipboard.Height <= 0)
            {
                await Dialogs.Info(this, "Paste Alpha", "Copy an image to the clipboard first.");
                return;
            }

            // Same centering rule as the Windows dialog, including sign of the division.
            int x = (document.W - clipboard.Width) / 2, y = (document.H - clipboard.Height) / 2;
            var ox = SpecialNumber("Offset X", x, -20000, 20000);
            var oy = SpecialNumber("Offset Y", y, -20000, 20000);
            var fit = new CheckBox { Content = "Stretch to canvas", IsChecked = false };
            var invert = new CheckBox { Content = "Invert alpha", IsChecked = false };
            AutomationProperties.SetName(fit, "Stretch to canvas");
            AutomationProperties.SetName(invert, "Invert alpha");

            var (window, body) = SpecialShell("Paste Alpha");
            AddSpecialRow(body, "Offset X", ox);
            AddSpecialRow(body, "Offset Y", oy);
            AddSpecialRow(body, null, fit);
            AddSpecialRow(body, null, invert);
            var ok = SpecialButton("OK", primary: true);
            var cancel = SpecialButton("Cancel");
            body.Children.Add(SpecialButtonRow(ok, cancel));

            bool accepted = false;
            ok.Click += (_, _) => { accepted = true; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            await window.ShowDialog(this);
            if (!accepted || windowClosed || !TargetStillCurrent(target)) return;

            try
            {
                var source = Px.Get(document.Active.Bmp);
                int[] pasted;
                int pw, ph, px, py;
                if (fit.IsChecked == true)
                {
                    pasted = Fx.ResizePixels(clipboard.Pixels, clipboard.Width, clipboard.Height, document.W, document.H);
                    pw = document.W; ph = document.H; px = 0; py = 0;
                }
                else
                {
                    pasted = clipboard.Pixels; pw = clipboard.Width; ph = clipboard.Height;
                    px = (int)(ox.Value ?? 0m); py = (int)(oy.Value ?? 0m);
                }
                var result = Fx.PasteAlpha(source, pasted, document.W, document.H, pw, ph, px, py,
                    invert.IsChecked == true);
                CommitSpecialEffect(target, "Paste Alpha", source, result);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Effect failed", error.Message);
            }
        }

        private async Task RunApplyMaskAsync()
        {
            if (CaptureSpecialTarget() is not { } target) return;
            var document = target.Document;

            var sourceMode = new ComboBox
            {
                ItemsSource = new[] { "Active selection", "Layer luminance", "Layer alpha" },
                SelectedIndex = document.Mask == null ? 1 : 0,
                Width = 220,
            };
            AutomationProperties.SetName(sourceMode, "Mask source");
            var threshold = SpecialNumber("Threshold", 128, 0, 255);
            var softness = SpecialNumber("Softness", 0, 0, 40);
            var invert = new CheckBox { Content = "Invert mask", IsChecked = false };
            AutomationProperties.SetName(invert, "Invert mask");

            var (window, body) = SpecialShell("Apply Mask");
            AddSpecialRow(body, "Mask source", sourceMode);
            AddSpecialRow(body, "Threshold", threshold);
            AddSpecialRow(body, "Softness", softness);
            AddSpecialRow(body, null, invert);
            var ok = SpecialButton("OK", primary: true);
            var cancel = SpecialButton("Cancel");
            body.Children.Add(SpecialButtonRow(ok, cancel));

            bool accepted = false;
            ok.Click += (_, _) => { accepted = true; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            await window.ShowDialog(this);
            if (!accepted || windowClosed || !TargetStillCurrent(target)) return;

            int mode = sourceMode.SelectedIndex;
            if (mode == 0 && document.Mask == null)
            {
                await Dialogs.Info(this, "Apply Mask", "Create a selection or choose another mask source.");
                return;
            }

            try
            {
                var source = Px.Get(document.Active.Bmp);
                var mask = new byte[source.Length];
                for (int i = 0; i < mask.Length; i++)
                {
                    int c = source[i];
                    mask[i] = mode switch
                    {
                        0 => document.Mask[i],
                        1 => (byte)Math.Clamp((int)Math.Round(
                            .299 * ((c >> 16) & 255) + .587 * ((c >> 8) & 255) + .114 * (c & 255)), 0, 255),
                        _ => (byte)((c >> 24) & 255),
                    };
                }
                var result = Fx.ApplySelectionMask(source, document.W, document.H, mask,
                    (double)(threshold.Value ?? 128m), (double)(softness.Value ?? 0m), invert.IsChecked == true);
                Px.Set(document.Active.Bmp, result);
                document.Touch();
                document.Commit("Apply Mask");
                view.Focus();
                if (!windowClosed) UpdateStatus();
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Effect failed", error.Message);
            }
        }

        /// <summary>
        /// Windows-equivalent selective commit: blend the effect result back through the
        /// active selection, then commit once. <see cref="Document.Commit"/> keeps
        /// its default alpha-lock handling so the frozen layer alpha is preserved.
        /// </summary>
        private void CommitSpecialEffect(SpecialTarget target, string name, int[] source, int[] result)
        {
            var document = target.Document;
            if (document.Mask != null)
                for (int i = 0; i < result.Length; i++)
                    if (document.Mask[i] != 255)
                        result[i] = Px.Lerp(source[i], result[i], document.Mask[i]);
            Px.Set(document.Active.Bmp, result);
            document.Touch();
            document.Commit(name);
            view.Focus();
            if (!windowClosed) UpdateStatus();
        }

        private sealed record SpecialTarget(EditorTab Tab, Document Document, Layer Layer, int LayerIndex,
            int Width, int Height, Snapshot Snapshot);

        private SpecialTarget CaptureSpecialTarget()
        {
            var tab = activeTab;
            var document = doc;
            if (tab == null || document == null || windowClosed || !documents.Contains(tab)) return null;
            return new SpecialTarget(tab, document, document.Active, document.Cur, document.W, document.H,
                document.HI >= 0 ? document.Hist[document.HI] : null);
        }

        private bool TargetStillCurrent(SpecialTarget target) =>
            EffectTargetIsCurrent(target.Tab, target.Document, target.Layer, target.LayerIndex,
                target.Width, target.Height, target.Snapshot);

        // ------------------------------------------------------------ dialog plumbing

        private static (Window Window, StackPanel Body) SpecialShell(string title)
        {
            var window = new Window
            {
                Title = title,
                Width = 400,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };
            var body = new StackPanel { Spacing = 10, Margin = new Thickness(18) };
            window.Content = body;
            return (window, body);
        }

        private static void AddSpecialRow(StackPanel body, string label, Control control)
        {
            if (!string.IsNullOrEmpty(label))
                body.Children.Add(new TextBlock { Text = label, FontSize = 12 });
            body.Children.Add(control);
        }

        private static NumericUpDown SpecialNumber(string name, int value, int min, int max)
        {
            var input = new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                Value = Math.Clamp(value, min, max),
                Increment = 1,
                FormatString = "0",
                ParsingNumberStyle = System.Globalization.NumberStyles.Integer,
                ClipValueToMinMax = true,
                Width = 140,
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            AutomationProperties.SetName(input, name);
            return input;
        }

        private static Button SpecialButton(string text, bool primary = false)
        {
            var button = new Button
            {
                Content = text,
                MinWidth = 84,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            if (primary) button.IsDefault = true;
            else button.IsCancel = true;
            return button;
        }

        private static StackPanel SpecialButtonRow(Button ok, Button cancel) => new()
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 6, 0, 0),
            Children = { cancel, ok },
        };
    }
}
