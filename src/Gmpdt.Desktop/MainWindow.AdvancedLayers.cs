// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        // ------------------------------------------------------------ menu handlers
        private async void OnAddAdjustmentLayer(object sender, RoutedEventArgs e) => await EditAdjustment(true);
        private async void OnEditAdjustmentLayer(object sender, RoutedEventArgs e) => await EditAdjustment(false);
        private async void OnSetEditableLayerEffect(object sender, RoutedEventArgs e) => await EditLayerEffect();
        private void OnRemoveEditableLayerEffect(object sender, RoutedEventArgs e) => RemoveLayerEffect();
        private void OnToggleClipping(object sender, RoutedEventArgs e) => ToggleClipping();
        private void OnToggleAlphaLock(object sender, RoutedEventArgs e) => ToggleAlphaLock();
        private async void OnRasterizeActiveLayer(object sender, RoutedEventArgs e) => await RasterizeSpecialLayer();

        // ------------------------------------------------------------ adjustment layers
        // The original menu offers only effects that can run live against the composited
        // stack, ordered by display name so the selector stays stable across runs.
        internal static Effect[] AdjustmentChoices() => Fx.AllEffects
            .Where(fx => fx.Run != null && fx.SupportsLiveLayers)
            .OrderBy(fx => fx.Name)
            .ToArray();

        // ColorSlot parameters follow the live palette: 1 = primary, anything else = secondary.
        internal Param EffectParameter(Param p)
        {
            if (p.ColorSlot == 0) return p;
            return new Param
            {
                Name = p.Name, Min = p.Min, Max = p.Max, Int = p.Int, Color = p.Color,
                ColorSlot = p.ColorSlot, Choices = p.Choices,
                Def = (p.ColorSlot == 1 ? primary : secondary).ToArgb(),
            };
        }

        private static Param CopyParameter(Param p, double value) => new Param
        {
            Name = p.Name, Min = p.Min, Max = p.Max, Int = p.Int, Color = p.Color,
            ColorSlot = p.ColorSlot, Choices = p.Choices, Def = value,
        };

        // Reuse the stored value only when the effect and every parameter still validate;
        // otherwise fall back to the effect default (resolving ColorSlot defaults).
        private double InitialParameterValue(Effect effect, LiveAdjustment current, Param p, int index)
        {
            if (current != null && string.Equals(current.Effect, effect.Key, StringComparison.Ordinal) &&
                current.Values != null && current.Values.Length == effect.Ps.Length &&
                Fx.IsValidParameter(p, current.Values[index]))
                return current.Values[index];
            return EffectParameter(p).Def;
        }

        /// <summary>
        /// Mirrors the WinForms ChooseAdjustment flow: a plain effect selector followed by a
        /// parameter dialog. Neither dialog previews the canvas; the result is only applied
        /// after confirmation.
        /// </summary>
        private async Task<LiveAdjustment> ChooseAdjustment(string title, LiveAdjustment current, string defaultEffect,
            Window owner = null, Effect[] allowed = null, Effect fixedEffect = null,
            Action<LiveAdjustment> preview = null)
        {
            var options = allowed ?? AdjustmentChoices();
            if (options.Length == 0) return null;

            int initial = Array.FindIndex(options,
                fx => string.Equals(fx.Key, current?.Effect ?? defaultEffect, StringComparison.Ordinal));
            int selected = fixedEffect == null
                ? await ShowEffectSelector(title, options, Math.Max(0, initial), owner)
                : Array.IndexOf(options, fixedEffect);
            if (selected < 0) return null;

            var effect = options[selected];
            if (effect.Ps.Length == 0)
                return new LiveAdjustment(effect.Key, Array.Empty<double>());

            var parameters = effect.Ps
                .Select((p, i) => CopyParameter(p, InitialParameterValue(effect, current, p, i)))
                .ToArray();
            var dialogEffect = new Effect { Name = effect.Name, Cat = effect.Cat, Ps = parameters, Run = effect.Run };

            var dialog = Dialogs.CreateEffectParameters(dialogEffect);
            // This flow never uses the live preview pane, so present the shared parameter
            // controls as a plain OK/Cancel form.
            dialog.Apply.Content = "OK";
            dialog.Apply.IsEnabled = true;
            dialog.Status.IsVisible = false;
            if (preview != null)
            {
                void EmitPreview() => preview(new LiveAdjustment(effect.Key, dialog.ReadValues()));
                dialog.Window.Opened += (_, _) => EmitPreview();
                dialog.Changed += EmitPreview;
            }
            await dialog.Window.ShowDialog(owner ?? this);
            if (!dialog.Accepted) return null;
            return new LiveAdjustment(effect.Key, dialog.ReadValues());
        }

        private async Task<int> ShowEffectSelector(string title, Effect[] options, int selected, Window owner)
        {
            var window = new Window
            {
                Title = title,
                Width = 420,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.Parse("#252525")),
            };

            var selector = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = options.Select(fx => fx.PluginEffectId == null
                    ? fx.Name
                    : fx.Name + " (" + fx.PluginPackageId + ")").ToArray(),
                SelectedIndex = Math.Clamp(selected, 0, options.Length - 1),
            };
            AutomationProperties.SetName(selector, "Effect");

            var ok = new Button
            {
                Content = "OK", MinWidth = 84, IsDefault = true,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };
            var cancel = new Button
            {
                Content = "Cancel", MinWidth = 84, IsCancel = true,
                HorizontalContentAlignment = HorizontalAlignment.Center,
            };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                RowDefinitions = new RowDefinitions("Auto"),
                ColumnSpacing = 10,
            };
            grid.Children.Add(new TextBlock { Text = "Effect", VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(selector, 1);
            grid.Children.Add(selector);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Margin = new Thickness(0, 8, 0, 0),
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(ok);

            var panel = new StackPanel { Spacing = 14, Margin = new Thickness(18) };
            panel.Children.Add(grid);
            panel.Children.Add(buttons);
            window.Content = panel;

            int result = -1;
            ok.Click += (_, _) => { result = selector.SelectedIndex; window.Close(); };
            cancel.Click += (_, _) => window.Close();
            window.KeyDown += (_, args) =>
            {
                if (args.Key != Avalonia.Input.Key.Escape) return;
                args.Handled = true;
                window.Close();
            };
            window.Opened += (_, _) => selector.Focus();

            await window.ShowDialog(owner ?? this);
            return result;
        }

        internal async Task EditAdjustment(bool create)
        {
            var tab = activeTab;
            var document = tab?.Document;
            if (document == null || document.Layers.Count == 0 || document.HI < 0) return;

            int layerIndex = document.Cur;
            var layer = document.Active;
            if (!create && layer.Settings.Adjustment == null) return;

            var selected = await ChooseAdjustment(
                create ? "Add adjustment layer" : "Edit adjustment layer",
                create ? null : layer.Settings.Adjustment,
                "Color Balance");
            if (selected == null) return;
            if (!ActiveLayerStillCurrent(tab, document, layer, layerIndex)) return;
            if (!create && document.Active.Settings.Adjustment == null) return;

            FinishCanvasDraft();
            if (!ActiveLayerStillCurrent(tab, document, layer, layerIndex)) return;
            PutAdjustment(document, selected, create);
            view.Refresh();
        }

        private static void PutAdjustment(Document document, LiveAdjustment adjustment, bool create)
        {
            if (create)
            {
                var folder = document.Active.Settings;
                document.AddLayer(false);
                document.Active.Settings = new LayerSettings(FolderId: folder.FolderId, FolderName: folder.FolderName);
            }
            document.Active.Name = adjustment.Resolve()?.Name ?? adjustment.Effect;
            document.Active.Settings = document.Active.Settings with
            {
                Adjustment = adjustment,
                Text = null,
                Shape = null,
                AlphaLock = false,
            };
            document.Commit(create ? "Add Adjustment Layer" : "Edit Adjustment Layer", false);
        }

        // ------------------------------------------------------------ editable layer effects
        internal async Task EditLayerEffect()
        {
            var tab = activeTab;
            var document = tab?.Document;
            if (document == null || document.Layers.Count == 0) return;

            int layerIndex = document.Cur;
            var layer = document.Active;
            if (layer.Settings.Adjustment != null) return;

            if (layer.Settings.EffectStack != null) { await EditLayerEffectStack(); return; }

            var selected = await ChooseAdjustment("Editable effect on layer", layer.Settings.LayerEffect, "Outer Glow");
            if (selected == null) return;
            if (!ActiveLayerStillCurrent(tab, document, layer, layerIndex)) return;
            if (document.Active.Settings.Adjustment != null) return;

            FinishCanvasDraft();
            if (!ActiveLayerStillCurrent(tab, document, layer, layerIndex)) return;
            document.Active.Settings = document.Active.Settings with { LayerEffect = selected };
            document.Commit("Set Editable Layer Effect", false);
            view.Refresh();
        }

        internal void RemoveLayerEffect()
        {
            var document = doc;
            if (document == null) return;
            FinishCanvasDraft();
            document = doc;
            if (document == null || (document.Active.Settings.LayerEffect == null && document.Active.Settings.EffectStack == null)) return;
            document.Active.Settings = document.Active.Settings with { LayerEffect = null, EffectStack = null };
            document.Commit("Remove Editable Layer Effect", false);
            view.Refresh();
        }

        // ------------------------------------------------------------ layer flags
        internal void ToggleClipping()
        {
            var document = doc;
            // The bottom layer has nothing below it to clip against.
            if (document == null || document.Cur == 0) return;
            FinishCanvasDraft();
            document = doc;
            if (document == null || document.Cur == 0) return;

            var layer = document.Active;
            if (layer.HasClippedCoverage) return; // A mask/stencil always belongs to a clipping group.
            layer.Settings = layer.Settings with { Clipped = !layer.Settings.Clipped };
            document.Commit("Layer Clipping", false);
            view.Refresh();
        }

        internal void ToggleAlphaLock()
        {
            var document = doc;
            // Adjustment layers have no raster of their own to lock.
            if (document == null || document.Active.Settings.Adjustment != null) return;
            FinishCanvasDraft();
            document = doc;
            if (document == null || document.Active.Settings.Adjustment != null) return;

            var layer = document.Active;
            layer.Settings = layer.Settings with { AlphaLock = !layer.Settings.AlphaLock };
            document.Commit("Alpha Lock", false);
            view.Refresh();
        }

        // ------------------------------------------------------------ rasterize
        internal async Task RasterizeSpecialLayer()
        {
            var document = doc;
            var layer = document?.Active;
            if (layer == null) return;
            FinishCanvasDraft();
            document = doc;
            layer = document?.Active;
            if (layer == null) return;

            if (layer.Settings.Text != null || layer.Settings.Shape != null || layer.Settings.ComicPanels != null || layer.Settings.VectorInk != null)
            {
                // The raster is already painted; drop the editable metadata only.
                layer.Settings = layer.Settings with { Text = null, Shape = null, ComicPanels = null, VectorInk = null };
                document.Commit("Rasterize Layer", false);
                view.Refresh();
                return;
            }

            if (layer.Settings.Adjustment == null || document.Cur == 0) return;
            await Dialogs.Info(this, "Adjustment layer",
                "Use Merge Layer Down to bake an adjustment into the layer below.");
        }

        private bool ActiveLayerStillCurrent(EditorTab tab, Document document, Layer layer, int layerIndex) =>
            !windowClosed && tab != null && documents.Contains(tab) && activeTab == tab &&
            ReferenceEquals(tab.Document, document) && ReferenceEquals(doc, document) &&
            document.Cur == layerIndex && ReferenceEquals(document.Active, layer);
    }
}
