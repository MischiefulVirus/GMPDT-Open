// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using SkiaSharp;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private sealed class PendingText(Document document, SD.PointF origin, bool reverse, bool editable, bool existing)
        {
            internal Document Document { get; } = document;
            internal Layer Layer { get; } = document.Active;
            internal SD.PointF Origin { get; set; } = origin;
            internal bool Reverse { get; } = reverse;
            internal bool Editable { get; } = editable;
            internal bool Existing { get; } = existing;
            internal IPointer Pointer { get; set; }
            internal PointerUpdateKind ReleaseButton { get; set; }
            internal SD.PointF LastPoint { get; set; }
            internal TextLayerData Data { get; set; }
            internal DesktopTextLayout Layout { get; set; }
        }

        private static readonly IPen TextGuideBorder = new Pen(Brushes.Black, 3);
        private static readonly IPen TextGuideDash = new Pen(Brushes.White, 1, DashStyle.Dash);
        private static readonly IPen TextCaretLight = new Pen(Brushes.White, 1);

        private PendingText textDraft;
        private ContentControl textOptionsHost;
        private TextBox canvasTextInput;
        private ComboBox textFamily, textAlignment;
        private NumericUpDown textFontSize;
        private readonly List<(SD.FontStyle Flag, ToggleButton Toggle)> textStyleToggles = new();
        private readonly HashSet<string> unlistedTextFonts = new(StringComparer.OrdinalIgnoreCase);
        private ToggleButton editableText, textVertical, textColumnsRtl, textAntialias;
        private float textCharacterSpacing, textLineSpacing, textOutlineWidth;
        private bool textOptionsUpdating;

        private bool HasTextDraft => textDraft != null;

        private TextBlock TextFontLabel(string family)
        {
            bool unlisted = family != null && unlistedTextFonts.Contains(family);
            var label = new TextBlock
            {
                Text = unlisted ? $"{family} (not installed)" : family ?? string.Empty,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            if (unlisted)
                ToolTip.SetTip(label, "This document requests a font missing from the local font list. The editor may use a fallback when you change the text.");
            return label;
        }

        private bool IsFontPickerLetterKey(KeyEventArgs e) =>
            textFamily != null &&
            (textFamily.IsDropDownOpen || textFamily.IsKeyboardFocusWithin || ReferenceEquals(e.Source, textFamily)) &&
            e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift &&
            (int)e.Key >= (int)Key.A && (int)e.Key <= (int)Key.Z;

        private void InitializeTextTool()
        {
            textOptionsHost = this.FindControl<ContentControl>("TextOptionsHost");
            if (textOptionsHost == null) return;

            using var installed = new System.Drawing.Text.InstalledFontCollection();
            string[] fonts = installed.Families.Select(family => family.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name)).Append("Arial")
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            textFamily = new ComboBox
            {
                Width = 139, ItemsSource = fonts, SelectedItem = "Arial", IsTextSearchEnabled = true,
                ItemTemplate = new FuncDataTemplate<string>((family, _) =>
                {
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("165,8,*"), MinHeight = 24 };
                    row.Children.Add(TextFontLabel(family));
                    var sample = new FontPickerPreview(family);
                    Grid.SetColumn(sample, 2);
                    row.Children.Add(sample);
                    return row;
                }),
                SelectionBoxItemTemplate = new FuncDataTemplate<string>((family, _) => TextFontLabel(family)),
            };
            textFamily.TemplateApplied += (_, args) =>
            {
                if (args.NameScope.Find<Popup>("PART_Popup")?.Child is Control surface)
                    surface.MinWidth = 380;
            };
            AutomationProperties.SetName(textFamily, "Font family");
            textFamily.SelectionChanged += (_, _) => UpdateTextFromControl();

            textFontSize = TextNumber("Font size in points", 24, 1, 500);
            textFontSize.Width = 52;
            textFontSize.ShowButtonSpinner = false;
            textFontSize.ValueChanged += (_, _) => RefreshTextDraft();

            var options = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center,
            };
            options.Children.Add(textFamily);
            options.Children.Add(textFontSize);

            foreach (var (style, name, label) in new[]
            {
                (SD.FontStyle.Bold, "Bold", "B"), (SD.FontStyle.Italic, "Italic", "I"),
                (SD.FontStyle.Underline, "Underline", "U"), (SD.FontStyle.Strikeout, "Strikeout", "S"),
            })
            {
                var toggle = TextToggle(name, label, false);
                textStyleToggles.Add((style, toggle));
                options.Children.Add(toggle);
            }

            textAlignment = new ComboBox
            {
                Width = 98, ItemsSource = new[] { "Align left", "Center", "Align right" }, SelectedIndex = 0,
            };
            AutomationProperties.SetName(textAlignment, "Text alignment");
            textAlignment.SelectionChanged += (_, _) => UpdateTextFromControl();
            options.Children.Add(textAlignment);

            editableText = TextToggle("Editable text", "Editable", true, 68);
            textVertical = TextToggle("Vertical text", "Vert", false, 37);
            textColumnsRtl = TextToggle("Right-to-left vertical columns", "RTL cols", false, 65);
            ToolTip.SetTip(textColumnsRtl, "Start the first vertical column here and place each new column to its left.");
            textColumnsRtl.IsVisible = false;
            textVertical.IsCheckedChanged += (_, _) => textColumnsRtl.IsVisible = textVertical.IsChecked == true;
            var sharedAA = this.FindControl<ToggleButton>("BrushAntialias");
            textAntialias = TextToggle("Text antialiasing", "AA", sharedAA?.IsChecked != false, 34);
            if (sharedAA != null)
            {
                textAntialias.IsCheckedChanged += (_, _) => sharedAA.IsChecked = textAntialias.IsChecked;
                sharedAA.IsCheckedChanged += (_, _) => textAntialias.IsChecked = sharedAA.IsChecked;
            }
            options.Children.Add(editableText);
            options.Children.Add(textVertical);
            options.Children.Add(textColumnsRtl);
            options.Children.Add(textAntialias);

            var spacing = new Button { Content = "Spacing / outline", Padding = new Thickness(5, 2) };
            AutomationProperties.SetName(spacing, "Text spacing / outline");
            spacing.Click += async (_, _) => await ShowTextSpacingDialog();
            options.Children.Add(spacing);

            // Keep the original canvas-first presentation. A real TextBox still owns native
            // typing, selection, clipboard shortcuts and IME input; the canvas renders its data.
            canvasTextInput = new TextBox
            {
                AcceptsReturn = true, MaxLength = 32767, IsTabStop = false, IsVisible = false,
                Width = 1, Height = 1, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
                Opacity = 0, IsHitTestVisible = false,
            };
            AutomationProperties.SetName(canvasTextInput, "Canvas text");
            canvasTextInput.TextChanged += (_, _) => RefreshTextDraft();
            canvasTextInput.PropertyChanged += (_, change) =>
            {
                if (change.Property == TextBox.CaretIndexProperty || change.Property == IsFocusedProperty)
                    view.InvalidateVisual();
            };
            canvasTextInput.AddHandler(KeyDownEvent, OnCanvasTextKeyDown, RoutingStrategies.Tunnel);
            options.Children.Add(canvasTextInput);
            textOptionsHost.Content = options;
            view.RenderTextGuide = DrawTextGuide;
            view.FitCompleted += RefreshTextDraft;
            UpdateTextToolVisibility();
        }

        private ToggleButton TextToggle(string name, string label, bool initial, double width = 27)
        {
            var toggle = new ToggleButton
            {
                Content = label, Width = width, IsChecked = initial,
                Padding = new Thickness(2), HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            AutomationProperties.SetName(toggle, name);
            ToolTip.SetTip(toggle, name);
            toggle.IsCheckedChanged += (_, _) => UpdateTextFromControl();
            return toggle;
        }

        private static NumericUpDown TextNumber(string name, decimal value, decimal min, decimal max)
        {
            var field = new NumericUpDown
            {
                Minimum = min, Maximum = max, Value = value, Increment = .1m,
                FormatString = "0.#", ClipValueToMinMax = true, Padding = new Thickness(4, 2),
            };
            AutomationProperties.SetName(field, name);
            return field;
        }

        private async System.Threading.Tasks.Task ShowTextSpacingDialog()
        {
            var character = TextNumber("Character spacing", (decimal)textCharacterSpacing, -10, 100);
            var line = TextNumber("Extra line spacing", (decimal)textLineSpacing, -10, 200);
            var outline = TextNumber("Outline (secondary color)", (decimal)textOutlineWidth, 0, 40);
            var dialog = new Window
            {
                Title = "Text spacing and outline", Width = 370, SizeToContent = SizeToContent.Height,
                ShowInTaskbar = false, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            };
            var grid = new Grid
            {
                Margin = new Thickness(14), ColumnDefinitions = new ColumnDefinitions("*,110"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto"), RowSpacing = 8, ColumnSpacing = 8,
            };
            AddField("Character spacing", character, 0);
            AddField("Extra line spacing", line, 1);
            AddField("Outline (secondary color)", outline, 2);
            var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 70 };
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 70 };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);
            Grid.SetRow(buttons, 3);
            Grid.SetColumnSpan(buttons, 2);
            grid.Children.Add(buttons);
            dialog.Content = grid;
            ok.Click += (_, _) => dialog.Close(true);
            cancel.Click += (_, _) => dialog.Close(false);
            if (await dialog.ShowDialog<bool>(this) && !windowClosed)
            {
                textCharacterSpacing = (float)character.Value.GetValueOrDefault();
                textLineSpacing = (float)line.Value.GetValueOrDefault();
                textOutlineWidth = (float)outline.Value.GetValueOrDefault();
            }
            UpdateTextFromControl();

            void AddField(string label, NumericUpDown input, int row)
            {
                var caption = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(caption, row);
                Grid.SetRow(input, row);
                Grid.SetColumn(input, 1);
                grid.Children.Add(caption);
                grid.Children.Add(input);
            }
        }

        private void UpdateTextFromControl()
        {
            if (textOptionsUpdating || !HasTextDraft) return;
            RefreshTextDraft();
            canvasTextInput.Focus();
        }

        private void UpdateTextToolVisibility()
        {
            if (textOptionsHost != null) textOptionsHost.IsVisible = tool == PaintTool.Text;
        }

        private void BeginTextDraft(SD.PointF origin, bool reverse)
        {
            if (doc == null || canvasTextInput == null) return;
            var current = doc;
            FinishCanvasDraft();
            if (doc != current) return;
            StartTextEditor(new PendingText(current, origin, reverse,
                editableText.IsChecked == true || current.Active.Settings.Adjustment != null, existing: false), "");
        }

        private void StartTextEditor(PendingText draft, string content)
        {
            textDraft = draft;
            textOptionsUpdating = true;
            try
            {
                canvasTextInput.Text = content ?? "";
                canvasTextInput.IsVisible = true;
                canvasTextInput.CaretIndex = canvasTextInput.Text.Length;
                canvasTextInput.ClearSelection();
            }
            finally { textOptionsUpdating = false; }
            SyncCanvasEditActions();
            canvasTextInput.Focus();
            RefreshTextDraft();
        }

        private void OnEditTextLayer(object sender, RoutedEventArgs e)
        {
            FinishCanvasDraft();
            if (doc?.Active.Settings.Text is not { } data || canvasTextInput == null) return;
            SelectTool((int)PaintTool.Text);
            textOptionsUpdating = true;
            try
            {
                string family = string.IsNullOrWhiteSpace(data.Family) ? "Arial" : data.Family;
                var fonts = textFamily.Items.OfType<string>().ToArray();
                string matchingItem = fonts.FirstOrDefault(item => StringComparer.OrdinalIgnoreCase.Equals(item, family));
                if (matchingItem == null)
                {
                    unlistedTextFonts.Add(family);
                    textFamily.ItemsSource = fonts.Append(family).OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToArray();
                    matchingItem = family;
                }
                textFamily.SelectedItem = matchingItem;
                textFontSize.Value = (decimal)Math.Clamp(float.IsFinite(data.Size) ? data.Size : 24, 1, 500);
                textAlignment.SelectedIndex = Math.Clamp(data.Alignment, 0, 2);
                foreach (var (flag, toggle) in textStyleToggles)
                    toggle.IsChecked = ((SD.FontStyle)data.Style & flag) != 0;
                textVertical.IsChecked = data.Vertical;
                textColumnsRtl.IsChecked = data.RightToLeftColumns;
                textAntialias.IsChecked = data.Antialias;
                textCharacterSpacing = ClampTextOption(data.LetterSpacing, -10, 100);
                textLineSpacing = ClampTextOption(data.LineSpacing, -10, 200);
                textOutlineWidth = ClampTextOption(data.OutlineWidth, 0, 40);
                primary = SD.Color.FromArgb(data.Color);
                secondary = SD.Color.FromArgb(data.OutlineColor);
                UpdateSwatches();
            }
            finally { textOptionsUpdating = false; }

            StartTextEditor(new PendingText(doc, new SD.PointF(data.X, data.Y),
                reverse: false, editable: true, existing: true), data.Content);
        }

        private static float ClampTextOption(float value, float min, float max) =>
            Math.Clamp(float.IsFinite(value) ? value : 0, min, max);

        private void OnCanvasTextKeyDown(object sender, KeyEventArgs e)
        {
            if (!HasTextDraft) return;
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Shift)
            {
                e.Handled = true;
                canvasTextInput.SelectedText = "\n";
            }
            else if (e.KeyModifiers == KeyModifiers.None && e.Key is Key.Enter or Key.Escape)
            {
                e.Handled = true;
                if (e.Key == Key.Enter) FinishTextDraft();
                else CancelTextDraft();
                view.Focus();
            }
        }

        private bool HandleTextPointerPressed(PointerPressedEventArgs e)
        {
            if (textDraft is not { } current) return false;
            var properties = e.GetCurrentPoint(view).Properties;
            if (properties.PointerUpdateKind is not (PointerUpdateKind.LeftButtonPressed or PointerUpdateKind.RightButtonPressed))
                return false;
            if (current.Pointer != null) return true;
            var position = view.ToImageUnclamped(e.GetPosition(view));
            var bounds = current.Layout?.Bounds ?? new SD.RectangleF(current.Origin, new SD.SizeF(12, 14));
            bounds.Inflate((float)(8 / view.Zoom), (float)(8 / view.Zoom));
            if (!bounds.Contains(position))
            {
                FinishTextDraft();
                return false; // A Text click outside the old draft starts a new one.
            }
            current.LastPoint = position;
            current.Pointer = e.Pointer;
            current.ReleaseButton = properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed
                ? PointerUpdateKind.RightButtonReleased : PointerUpdateKind.LeftButtonReleased;
            e.Pointer.Capture(view);
            canvasTextInput.Focus();
            return true;
        }

        private bool MoveTextPointer(PointerEventArgs e)
        {
            if (textDraft is not { } current || current.Pointer != e.Pointer) return false;
            var position = view.ToImageUnclamped(e.GetPosition(view));
            current.Origin = new SD.PointF(current.Origin.X + position.X - current.LastPoint.X,
                current.Origin.Y + position.Y - current.LastPoint.Y);
            current.LastPoint = position;
            RefreshTextDraft();
            return true;
        }

        private bool ReleaseTextPointer(PointerReleasedEventArgs e)
        {
            if (textDraft is not { } current || current.Pointer != e.Pointer ||
                current.ReleaseButton != e.GetCurrentPoint(view).Properties.PointerUpdateKind) return false;
            MoveTextPointer(e);
            current.Pointer = null;
            e.Pointer.Capture(null);
            canvasTextInput.Focus();
            return true;
        }

        private void ReleaseTextPointerCapture()
        {
            if (textDraft != null) textDraft.Pointer = null;
        }

        private TextLayerData ReadTextDraft(PendingText draft)
        {
            var style = textStyleToggles.Aggregate(SD.FontStyle.Regular,
                (flags, entry) => entry.Toggle.IsChecked == true ? flags | entry.Flag : flags);
            string family = (string)textFamily.SelectedItem ?? "Arial";
            if (draft.Existing && draft.Layer.Settings.Text is { } original &&
                StringComparer.OrdinalIgnoreCase.Equals(original.Family, family))
                family = original.Family; // Keep the document spelling, not the catalog spelling.
            return new TextLayerData(canvasTextInput.Text ?? "", draft.Origin.X, draft.Origin.Y,
                family, (float)(textFontSize.Value ?? 24),
                (int)style, Math.Max(0, textAlignment.SelectedIndex),
                (draft.Reverse ? secondary : primary).ToArgb(), textAntialias.IsChecked == true,
                textOutlineWidth, (draft.Reverse ? primary : secondary).ToArgb(),
                textCharacterSpacing, textLineSpacing, textVertical.IsChecked == true)
            { RightToLeftColumns = textVertical.IsChecked == true && textColumnsRtl.IsChecked == true };
        }

        private void RefreshTextDraft()
        {
            if (textOptionsUpdating || textDraft is not { } current || doc != current.Document || doc.Active != current.Layer)
                return;
            var data = ReadTextDraft(current);
            if (current.Data != data || current.Layout == null)
            {
                var layout = new DesktopTextLayout(data);
                current.Layout?.Dispose();
                current.Layout = layout;
                current.Data = data;
            }

            if (!view.TryEditPreviewViewport(out var bounds, out var size) ||
                (data.Content.Length == 0 && !current.Existing))
            {
                view.ClearEditFrame();
                return;
            }

            var layers = new List<Layer>();
            try
            {
                foreach (var layer in doc.Layers)
                {
                    var active = layer == current.Layer;
                    var bitmap = active && current.Existing
                        ? Px.Make(size.Width, size.Height)
                        : CanvasViewport.Sample(layer.Bmp, bounds, size);
                    layers.Add(layer.View(bitmap, bounds));

                    if (!active) continue;
                    if (current.Editable && !current.Existing)
                    {
                        bitmap = Px.Make(size.Width, size.Height);
                        layers.Add(new Layer(bitmap, "Text")
                        {
                            Settings = new LayerSettings(FolderId: layer.Settings.FolderId, FolderName: layer.Settings.FolderName),
                        });
                    }

                    bool raster = !current.Editable;
                    var mask = raster ? GradientPreview.SampleMask(doc, bounds, size) : null;
                    bool alphaLock = raster && layer.Settings.AlphaLock;
                    var original = mask != null || alphaLock ? Px.Get(bitmap) : null;
                    current.Layout.Draw(bitmap, bounds, size);
                    if (original != null)
                    {
                        var painted = Px.Get(bitmap);
                        for (int i = 0; i < painted.Length; i++)
                        {
                            if (mask != null && mask[i] != 255) painted[i] = Px.Lerp(original[i], painted[i], mask[i]);
                            if (alphaLock) painted[i] = Px.WithOriginalAlpha(original[i], painted[i]);
                        }
                        Px.Set(bitmap, painted);
                    }
                }

                using var composed = Document.Compose(layers, size.Width, size.Height);
                view.SetEditFrame(composed, bounds);
            }
            finally
            {
                foreach (var layer in layers) layer.Bmp.Dispose();
            }
        }

        private void DrawTextGuide(DrawingContext context)
        {
            if (textDraft?.Layout is not { } layout) return;
            var box = layout.Bounds;
            var rect = new Rect(TextToView(box.Location), new Size(box.Width * view.Zoom, box.Height * view.Zoom));
            context.DrawRectangle(null, TextGuideBorder, rect);
            context.DrawRectangle(null, TextGuideDash, rect);
            if (!canvasTextInput.IsFocused || !layout.TryCaret(canvasTextInput.CaretIndex, out var a, out var b)) return;
            var start = TextToView(a);
            var end = TextToView(b);
            context.DrawLine(TextGuideBorder, start, end);
            context.DrawLine(TextCaretLight, start, end);
        }

        private Point TextToView(SD.PointF p) => new(view.PanX + p.X * view.Zoom, view.PanY + p.Y * view.Zoom);

        private PendingText TakeTextDraft()
        {
            var draft = textDraft;
            if (draft == null) return null;
            textDraft = null;
            canvasTextInput.IsVisible = false;
            view.ClearEditFrame();
            SyncCanvasEditActions();
            if (draft.Pointer?.Captured == view) draft.Pointer.Capture(null);
            return draft;
        }

        private void CancelTextDraft() => TakeTextDraft()?.Layout?.Dispose();

        private void FinishTextDraft()
        {
            if (textDraft is not { } current) return;
            var data = ReadTextDraft(current);
            TakeTextDraft();
            try
            {
                if (doc != current.Document || doc.Active != current.Layer ||
                    (data.Content.Length == 0 && !current.Existing) ||
                    (current.Existing && current.Layer.Settings.Text == data)) return;

                // Opening and accepting unchanged text must not replace its stored pixels,
                // especially when the original project used a font missing on this machine.
                using var layout = new DesktopTextLayout(data);
                var documentBounds = new SD.Rectangle(0, 0, doc.W, doc.H);
                if (current.Editable)
                {
                    var bitmap = Px.Make(doc.W, doc.H);
                    try { layout.Draw(bitmap, documentBounds, documentBounds.Size); }
                    catch { bitmap.Dispose(); throw; }

                    if (current.Existing)
                    {
                        var original = current.Layer.Bmp;
                        current.Layer.Bmp = bitmap;
                        original.Dispose();
                    }
                    else
                    {
                        var firstLine = data.Content.Replace("\r", "").Split('\n')[0];
                        var name = firstLine.Length == 0 ? "Text" : firstLine[..Math.Min(firstLine.Length, 35)];
                        doc.Layers.Insert(++doc.Cur, new Layer(bitmap, name)
                        {
                            Settings = new LayerSettings(FolderId: current.Layer.Settings.FolderId,
                                FolderName: current.Layer.Settings.FolderName),
                        });
                    }
                    doc.Active.Settings = doc.Active.Settings with { Text = data };
                }
                else
                {
                    var before = doc.HasSel ? Px.Get(doc.Active.Bmp) : null;
                    layout.Draw(doc.Active.Bmp, documentBounds, documentBounds.Size);
                    if (before != null) doc.ClipRestore(before, documentBounds);
                }
                doc.Commit("Text", preserveLayerAlpha: !current.Editable, keepText: current.Editable);
                view.Refresh();
            }
            finally { current.Layout?.Dispose(); }
        }

        // GDI and Skia position paths differently. Use the Linux font metrics consistently for
        // bounds, glyph baselines, underline/strikeout and antialiasing; persist the exact same
        // TextLayerData model as WinForms for OpenRaster import/export and reopening.
        private sealed class DesktopTextLayout : IDisposable
        {
            private readonly TextLayerData data;
            private readonly SKPaint measure;
            private readonly SKPath path = new() { FillType = SKPathFillType.Winding };
            private readonly string[] lines;
            private readonly float lineAdvance;
            internal SD.RectangleF Bounds { get; }

            internal DesktopTextLayout(TextLayerData data)
            {
                this.data = data;
                using var font = data.OpenFont();
                measure = new SKPaint { Typeface = font.GetTypeface(), TextSize = font.PixelSize };
                var metrics = measure.FontMetrics;
                float height = font.GetHeight();
                lineAdvance = Math.Max(1, height + data.LineSpacing);
                lines = data.Content.Replace("\r", "").Split('\n');
                float width = 0;
                float totalHeight = height;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (data.Vertical)
                    {
                        float x = data.ColumnX(i, lineAdvance);
                        float y = data.Y;
                        foreach (var element in TextElements(lines[i]))
                        {
                            DrawRun(element, x, y);
                            y += Math.Max(1, height + data.LetterSpacing);
                        }
                        width = Math.Max(width, (i + 1) * lineAdvance);
                        totalHeight = Math.Max(totalHeight, y - data.Y);
                    }
                    else
                    {
                        float measured = LineWidth(lines[i]);
                        float x = Left(measured);
                        float y = data.Y + i * lineAdvance;
                        if (data.LetterSpacing != 0)
                        {
                            foreach (var element in TextElements(lines[i]))
                            {
                                DrawRun(element, x, y);
                                x += Math.Max(0, measure.MeasureText(element) + data.LetterSpacing);
                            }
                        }
                        else DrawRun(lines[i], x, y);
                        width = Math.Max(width, measured);
                        totalHeight = Math.Max(totalHeight, (i + 1) * lineAdvance);
                    }
                }
                Bounds = new SD.RectangleF(data.Vertical ? data.ColumnsLeft(lines.Length, lineAdvance) : Left(width), data.Y,
                    Math.Max(width, 12), Math.Max(totalHeight, 14));

                void DrawRun(string value, float x, float y)
                {
                    if (value.Length == 0) return;
                    float baseline = y - metrics.Ascent;
                    using var glyphs = measure.GetTextPath(value, x, baseline);
                    if (glyphs != null) path.AddPath(glyphs);
                    float right = x + measure.MeasureText(value);
                    if (font.Underline)
                        AddDecoration(metrics.UnderlinePosition ?? measure.TextSize * .075f,
                            metrics.UnderlineThickness ?? measure.TextSize * .055f);
                    if (font.Strikeout)
                        AddDecoration(metrics.StrikeoutPosition ?? -measure.TextSize * .29f,
                            metrics.StrikeoutThickness ?? measure.TextSize * .055f);
                    void AddDecoration(float position, float thickness)
                    {
                        float top = baseline + position;
                        if (right > x) path.AddRect(new SKRect(x, top, right, top + Math.Max(1, thickness)));
                    }
                }
            }

            private float Left(float width) => data.X - (data.Alignment == 1 ? width / 2 : data.Alignment == 2 ? width : 0);

            private float LineWidth(string line) => data.LetterSpacing == 0
                ? measure.MeasureText(line)
                : TextElements(line).Sum(element => Math.Max(0, measure.MeasureText(element) + data.LetterSpacing));

            internal bool TryCaret(int index, out SD.PointF start, out SD.PointF end)
            {
                start = end = default;
                // The original deliberately hides its canvas caret in these two modes.
                if (data.Vertical || data.LetterSpacing != 0) return false;
                var prefix = data.Content[..Math.Clamp(index, 0, data.Content.Length)].Replace("\r", "").Split('\n');
                var line = Math.Min(prefix.Length - 1, lines.Length - 1);
                float x = Left(LineWidth(lines[line])) + measure.MeasureText(prefix[^1]);
                float y = data.Y + line * lineAdvance;
                start = new SD.PointF(x, y);
                end = new SD.PointF(x, y + lineAdvance);
                return true;
            }

            internal void Draw(SD.Bitmap target, SD.Rectangle bounds, SD.Size size)
            {
                if (path.IsEmpty) return;
                using var canvas = new SKCanvas(target.Pixels);
                float sx = (float)size.Width / bounds.Width, sy = (float)size.Height / bounds.Height;
                canvas.SetMatrix(new SKMatrix { ScaleX = sx, ScaleY = sy, TransX = -bounds.X * sx,
                    TransY = -bounds.Y * sy, Persp2 = 1 });
                if (data.OutlineWidth > 0)
                {
                    using var outline = new SKPaint
                    {
                        Color = new SKColor(unchecked((uint)data.OutlineColor)), IsAntialias = data.Antialias,
                        Style = SKPaintStyle.Stroke, StrokeWidth = data.OutlineWidth * 2,
                        StrokeJoin = SKStrokeJoin.Round,
                    };
                    canvas.DrawPath(path, outline);
                }
                using var fill = new SKPaint { Color = new SKColor(unchecked((uint)data.Color)), IsAntialias = data.Antialias };
                canvas.DrawPath(path, fill);
                canvas.Flush();
            }

            private static IEnumerable<string> TextElements(string line)
            {
                var elements = StringInfo.GetTextElementEnumerator(line);
                while (elements.MoveNext()) yield return elements.GetTextElement();
            }

            public void Dispose()
            {
                measure.Dispose();
                path.Dispose();
            }
        }
    }
}
