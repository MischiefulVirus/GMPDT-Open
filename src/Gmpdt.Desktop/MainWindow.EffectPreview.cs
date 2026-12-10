// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static readonly TimeSpan EffectPreviewDebounce = TimeSpan.FromMilliseconds(33);
        private static readonly TimeSpan ExactPreviewSettle = TimeSpan.FromMilliseconds(160);
        // Some CPU effects cannot stop mid-pass. Keep one preview worker per editor even
        // if a user cancels a dialog and immediately opens another.
        private readonly SemaphoreSlim effectPreviewRenderSlot = new(1, 1);

        // WinForms keeps the last effect that actually committed, together with the exact
        // values that produced the accepted pixels. Quick/default/parameterless runs retain
        // an empty (or resolved-default) array; cancelled, failed or stale previews never
        // reach RememberCommittedEffect.
        private Effect lastEffect;
        private double[] lastEffectValues;

        /// <summary>Raised whenever the repeat target changes so the owning menu can resync.</summary>
        internal event Action RepeatEffectStateChanged;

        internal bool HasRepeatableEffect => lastEffect != null && lastEffectValues != null;

        internal string RepeatEffectMenuHeader =>
            lastEffect == null ? "Repeat Last Effect" : "Repeat " + lastEffect.Name;

        internal Effect RepeatableEffect => lastEffect;

        internal double[] RepeatableEffectValues => (double[])lastEffectValues?.Clone();

        /// <summary>
        /// Field/menu sync contract: after wiring the repeat menu item the host calls this to
        /// mirror the retained state, and again from <see cref="RepeatEffectStateChanged"/>.
        /// </summary>
        internal void SyncRepeatEffectMenu(MenuItem menuItem)
        {
            if (menuItem == null) return;
            menuItem.Header = RepeatEffectMenuHeader;
            menuItem.IsEnabled = HasRepeatableEffect;
        }

        /// <summary>
        /// Resolves a parameter's effective default for the current palette. Color-slot
        /// parameters borrow the live primary/secondary ARGB; the canonical Effect definition
        /// is never mutated.
        /// </summary>
        private double ResolveEffectDefault(Param parameter) =>
            parameter.ColorSlot == 0 ? parameter.Def : (parameter.ColorSlot == 1 ? primary : secondary).ToArgb();

        internal double[] ResolveEffectDefaults(Effect effect)
        {
            var defaults = new double[effect.Ps.Length];
            for (int index = 0; index < defaults.Length; index++)
                defaults[index] = ResolveEffectDefault(effect.Ps[index]);
            return defaults;
        }

        private void RememberCommittedEffect(Effect effect, double[] values)
        {
            // Special rows (Random/Meme/Paste Alpha/Apply Mask) have their own flows and are
            // not repeat targets.
            if (effect == null || effect.Run == null || effect.Special != null) return;
            lastEffect = effect;
            lastEffectValues = values != null ? (double[])values.Clone() : Array.Empty<double>();
            RememberRecentEffect(effect);
            RepeatEffectStateChanged?.Invoke();
        }

        /// <summary>
        /// Quick/default entry point: applies an effect straight to the active layer using the
        /// palette-resolved defaults without showing the parameter dialog.
        /// </summary>
        internal async Task ApplyEffectDefaultsAsync(Effect effect)
        {
            var tab = activeTab;
            if (tab == null || effect == null || effect.Run == null || effect.Special != null) return;
            if (!await PrepareEffectCommandAsync(tab)) return;
            await ApplyEffectImmediately(tab, effect, ResolveEffectDefaults(effect));
        }

        /// <summary>
        /// Repeat Last Effect: re-runs the retained regular effect on the current document using
        /// its exact accepted values, without a dialog, as a single undoable edit.
        /// </summary>
        internal async Task RepeatLastEffectAsync()
        {
            var effect = lastEffect;
            var values = lastEffectValues;
            var tab = activeTab;
            if (effect == null || values == null || effect.Run == null || tab == null) return;
            if (values.Length != effect.Ps.Length) return;
            if (!await PrepareEffectCommandAsync(tab, regularRasterOnly: effect is CustomPixelFilter.AuthoredEffect)) return;
            await ApplyEffectImmediately(tab, effect, (double[])values.Clone());
        }

        /// <summary>
        /// Finishes pending canvas work and revalidates the target before a dialog-free effect
        /// command, matching the guard the parameter path performs before capturing the source.
        /// </summary>
        private async Task<bool> PrepareEffectCommandAsync(EditorTab tab, bool regularRasterOnly = false)
        {
            EndInteractions();
            FinishCanvasDraft();
            if (!documents.Contains(tab)) return false;
            if (tab.Document.Active.Settings.Adjustment != null)
            {
                await Dialogs.Info(this, "Adjustment layer",
                    "Edit this layer's adjustment settings, or choose a raster layer.");
                return false;
            }
            if (regularRasterOnly)
            {
                var document = tab.Document;
                var layer = document.Active;
                if (layer.Ink != null || layer.Settings.Text != null || layer.Settings.Shape != null || layer.Settings.ComicPanels != null || layer.Settings.VectorInk != null)
                {
                    await Dialogs.Info(this, "Regular raster layer required",
                        "Select a regular raster layer or rasterize a copy of the active layer first.");
                    return false;
                }
                if ((long)document.W * document.H > CustomPixelFilter.MaxPixels)
                {
                    await Dialogs.Info(this, "Image too large for Custom Pixel Filter",
                        "Custom Pixel Filter supports images up to 16,777,216 pixels. Try a smaller copy.");
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Applies an effect directly to the active layer. When <paramref name="values"/> is
        /// null the palette-resolved defaults are used. The immutable source snapshot, render
        /// target and alpha-lock checks are shared with the live-preview path.
        /// </summary>
        private async Task ApplyEffectImmediately(EditorTab tab, Effect effect, double[] values = null)
        {
            var document = tab.Document;
            var layer = document.Active;
            int layerIndex = document.Cur;
            int width = document.W, height = document.H;
            var snapshot = document.Hist[document.HI];
            var source = Px.Get(layer.Bmp);
            var mask = document.Mask;
            bool alphaLock = layer.Settings.AlphaLock;
            var acceptedValues = values ?? ResolveEffectDefaults(effect);

            this.FindControl<TextBlock>("StatusLeft").Text = $"Applying {effect.Name}…";
            try
            {
                var result = await Task.Run(() => RenderEffectPixels(effect, source, width, height,
                    acceptedValues, mask, alphaLock, CancellationToken.None));
                if (!EffectTargetIsCurrent(tab, document, layer, layerIndex, width, height, snapshot))
                    return;
                Px.Set(layer.Bmp, result);
                document.Commit(effect.Name, preserveLayerAlpha: false);
                RememberCommittedEffect(effect, acceptedValues);
                if (activeTab != tab) RefreshDocumentTab(tab);
            }
            catch (Exception error)
            {
                if (!windowClosed) await Dialogs.Info(this, "Effect Failed", error.Message);
            }
            finally
            {
                UpdateStatus();
            }
        }

        /// <summary>
        /// Shows the parameter dialog and renders each parameter change as a non-mutating
        /// overlay on the canvas. The document raster, history and dirty flag stay untouched
        /// until the user confirms the latest successful preview.
        /// </summary>
        private async Task ShowEffectPreview(EditorTab tab, Effect effect,
            EffectParameterDialog dialog = null, Func<Effect> captureEffect = null)
        {
            var document = tab.Document;
            var layer = document.Active;
            int layerIndex = document.Cur;
            int width = document.W, height = document.H;
            var snapshot = document.Hist[document.HI];
            var source = Px.Get(layer.Bmp);
            var mask = document.Mask;
            bool alphaLock = layer.Settings.AlphaLock;

            dialog ??= Dialogs.CreateEffectParameters(effect, ResolveEffectDefaults(effect));
            var window = dialog.Window;
            var apply = dialog.Apply;
            var status = dialog.Status;
            AutomationProperties.SetAutomationId(status, "EffectPreviewStatus");
            var (showOriginal, wipe) = AddEffectComparisonControls(window);

            bool closed = false;
            int version = 0;
            int renderedVersion = -1;
            int[] rendered = null;
            double[] renderedValues = null;
            Effect renderedEffect = null;
            CancellationTokenSource activePreview = null, debounce = null;
            bool proxyEnabled = captureEffect == null && EffectDragPreviewPolicy.CanUse(effect);
            bool proxyRunning = false, proxyShowing = false, proxyFailed = false;
            int proxyVersion = -1;
            EffectDragPreviewBuffer proxySource = null;
            using var proxyLifetime = new CancellationTokenSource();
            var proxyToken = proxyLifetime.Token;

            bool StillValid() =>
                EffectTargetIsCurrent(tab, document, layer, layerIndex, width, height, snapshot);

            void UpdateComparison()
            {
                if (closed) return;
                // Older or reduced-resolution frames are display-only; only a current,
                // full-size result may enable Apply.
                if ((!proxyShowing && (rendered == null || renderedVersion != version)) || !StillValid())
                {
                    wipe.IsEnabled = false;
                    view.ClearEditFrame();
                    return;
                }

                bool allOriginal = showOriginal.IsChecked == true;
                wipe.IsEnabled = !allOriginal && !proxyShowing;
                view.SetEditFrameWipe(allOriginal ? 1.0 : wipe.Value / wipe.Maximum);
                status.Text = proxyShowing
                    ? (allOriginal ? "Fast preview. Showing original." : "Fast preview. Pause for full quality.")
                    : (allOriginal ? "Preview ready. Showing original; Apply uses the effect." : "Preview ready");
            }

            showOriginal.IsCheckedChanged += (_, _) => UpdateComparison();
            wipe.ValueChanged += (_, _) => UpdateComparison();

            async Task ShowInteractiveFramesAsync()
            {
                if (!proxyEnabled || proxyRunning || proxyFailed || closed) return;
                proxyRunning = true;
                try
                {
                    // An in-flight proxy frame may finish even as the pointer moves.
                    // Retain that frame until its replacement, but never use it for Apply.
                    while (!closed && proxyVersion != version && renderedVersion != version && StillValid())
                    {
                        await effectPreviewRenderSlot.WaitAsync(proxyToken);
                        try
                        {
                            if (closed || renderedVersion == version || !StillValid()) return;
                            int requested = version;
                            var values = dialog.ReadValues();
                            var (input, pixels) = await Task.Run(() =>
                            {
                                var sample = proxySource ?? new EffectDragPreviewBuffer(source, mask, width, height, proxyToken);
                                var previewValues = sample.IsFullSize ? values :
                                    EffectDragPreviewPolicy.ScaleValues(effect, values, sample.Scale);
                                return (sample, RenderEffectPixels(effect, sample.Pixels, sample.Width, sample.Height,
                                    previewValues, sample.Mask, alphaLock, proxyToken));
                            }, proxyToken);
                            if (closed || renderedVersion == version || !StillValid()) return;
                            proxySource = input;
                            proxyVersion = requested;
                            if (input.IsFullSize && requested == version)
                            {
                                // Small layers can publish exact current pixels immediately.
                                PublishExact(pixels, values, effect, requested);
                            }
                            else
                            {
                                proxyShowing = true;
                                ShowEffectPreviewFrame(document, layer, pixels, width, height,
                                    dragPreview: input.IsFullSize ? null : input);
                                UpdateComparison();
                            }
                        }
                        finally { effectPreviewRenderSlot.Release(); }
                        if (proxyVersion != version) await Task.Delay(16, proxyToken);
                    }
                }
                catch (OperationCanceledException) when (proxyToken.IsCancellationRequested) { }
                catch (Exception)
                {
                    // The optional proxy is disposable. The exact path still reports
                    // render errors and can complete without it.
                    proxyFailed = true;
                    proxyShowing = false;
                    if (!closed) UpdateComparison();
                }
                finally { proxyRunning = false; }
            }

            void PublishExact(int[] pixels, double[] values, Effect definition, int requested)
            {
                rendered = pixels;
                renderedValues = values;
                renderedEffect = definition;
                renderedVersion = requested;
                proxyShowing = false;
                ShowEffectPreviewFrame(document, layer, pixels, width, height);
                UpdateComparison();
                apply.IsEnabled = true;
            }

            async Task PreviewLatest()
            {
                if (closed) return;
                activePreview?.Cancel();
                var cancellation = new CancellationTokenSource();
                activePreview = cancellation;
                int requested = version;
                bool holdsSlot = false;
                try
                {
                    // Cancelled waiters leave immediately. Only the newest version can
                    // capture values and start after a non-cooperative render drains.
                    await effectPreviewRenderSlot.WaitAsync(cancellation.Token);
                    holdsSlot = true;
                    if (closed || requested != version || renderedVersion == requested ||
                        cancellation.IsCancellationRequested) return;
                    if (!StillValid()) throw new InvalidOperationException("The document changed while the preview was running.");
                    var values = dialog.ReadValues();
                    // Capture authored formulas once on the UI thread. The worker
                    // owns only immutable code, values, and the frozen source.
                    var requestedEffect = captureEffect == null ? effect : captureEffect();
                    var result = await Task.Run(() => RenderEffectPixels(requestedEffect, source, width, height,
                        values, mask, alphaLock, cancellation.Token), cancellation.Token);
                    if (closed || requested != version) return;
                    if (!StillValid())
                    {
                        apply.IsEnabled = false;
                        status.Text = "Preview unavailable: the document changed.";
                        return;
                    }

                    PublishExact(result, values, requestedEffect, requested);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                }
                catch (Exception error)
                {
                    if (!closed && requested == version)
                    {
                        apply.IsEnabled = false;
                        wipe.IsEnabled = false;
                        renderedVersion = -1;
                        proxyShowing = false;
                        view.ClearEditFrame();
                        status.Text = "Preview failed: " + error.Message;
                    }
                }
                finally
                {
                    if (holdsSlot) effectPreviewRenderSlot.Release();
                    if (ReferenceEquals(activePreview, cancellation)) activePreview = null;
                    cancellation.Dispose();
                }
            }

            async void SchedulePreview()
            {
                bool hadCurrentPreview = renderedVersion == version;
                version++;
                apply.IsEnabled = false;
                if (hadCurrentPreview)
                {
                    if (proxyEnabled && !proxyFailed) proxyShowing = true;
                    else view.ClearEditFrame();
                    rendered = null;
                    renderedValues = null;
                    renderedEffect = null;
                }
                if (!proxyShowing)
                {
                    wipe.IsEnabled = false;
                    if (status.Text != "Rendering preview…") status.Text = "Rendering preview…";
                }
                else UpdateComparison();
                activePreview?.Cancel();
                if (proxyEnabled && !proxyFailed)
                {
                    _ = ShowInteractiveFramesAsync();
                    // A full-size job would compete with the drag; refine after a pause.
                    debounce?.Cancel();
                }
                // Other effects keep their existing fixed refresh cadence.
                else if (debounce != null) return;
                using var delay = new CancellationTokenSource();
                debounce = delay;
                try
                {
                    await Task.Delay(proxyEnabled && !proxyFailed ? ExactPreviewSettle : EffectPreviewDebounce, delay.Token);
                    if (ReferenceEquals(debounce, delay)) debounce = null;
                    if (!closed) await PreviewLatest();
                }
                catch (OperationCanceledException) when (delay.IsCancellationRequested) { }
                finally
                {
                    if (ReferenceEquals(debounce, delay)) debounce = null;
                }
            }

            dialog.Changed += SchedulePreview;
            window.Opened += async (_, _) =>
            {
                apply.IsEnabled = false;
                status.Text = "Rendering preview…";
                if (proxyEnabled) SchedulePreview();
                else await PreviewLatest();
            };

            bool accepted;
            try
            {
                await window.ShowDialog(this);
                accepted = dialog.Accepted;
            }
            finally
            {
                closed = true;
                proxyLifetime.Cancel();
                debounce?.Cancel();
                activePreview?.Cancel();
                activePreview = null;
                view.ClearEditFrame();
            }

            if (accepted && rendered != null && renderedVersion == version && StillValid())
            {
                Px.Set(layer.Bmp, rendered);
                // Alpha lock was already honoured against the immutable source while rendering.
                document.Commit(renderedEffect.Name, preserveLayerAlpha: false);
                RememberCommittedEffect(renderedEffect, renderedValues);
                if (activeTab != tab) RefreshDocumentTab(tab);
            }
            else if (accepted && !windowClosed && rendered != null && !StillValid())
            {
                await Dialogs.Info(this, "Effect Cancelled", "The document changed while the effect was running.");
            }

            UpdateStatus();
        }

        private static (CheckBox Original, Slider Wipe) AddEffectComparisonControls(Window window)
        {
            // The owner is modal-disabled while this dialog is open; put its draggable
            // comparison control here rather than taking pointer input from the canvas.
            var original = new CheckBox
            {
                Name = "EffectShowOriginal",
                Content = "Show original (before)",
                TabIndex = 0,
            };
            ToolTip.SetTip(original, "Compare the canvas before and after this effect. Apply always uses the latest effect preview.");
            var wipe = new Slider
            {
                Name = "EffectComparisonWipe",
                Minimum = 0, Maximum = 100, Value = 0, TickFrequency = 1,
                SmallChange = 5, LargeChange = 25, IsSnapToTickEnabled = true,
                MinWidth = 110, IsEnabled = false, TabIndex = 1,
            };
            AutomationProperties.SetName(wipe, "Before/after split");
            ToolTip.SetTip(wipe, "Drag the divider or use the arrow keys. Original on the left, preview on the right.");
            var wipeLabel = new TextBlock
            {
                Text = "Before/after split",
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            var comparison = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"),
                ColumnSpacing = 12, Margin = new Thickness(18, 6, 18, 0),
                Children = { original, wipeLabel, wipe },
            };
            Grid.SetColumn(wipeLabel, 1);
            Grid.SetColumn(wipe, 2);
            var parameters = (Control)window.Content;
            window.Content = null;
            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            Grid.SetRow(parameters, 1);
            layout.Children.Add(parameters);
            layout.Children.Add(comparison);
            window.Content = layout;
            return (original, wipe);
        }

        private static int[] RenderEffectPixels(Effect effect, int[] source, int width, int height,
            double[] values, byte[] mask, bool alphaLock, CancellationToken cancellation)
        {
            // Hand every render a private copy so the captured source stays immutable even
            // if an effect writes into its input buffer.
            cancellation.ThrowIfCancellationRequested();
            using var backgroundEffect = EffectComputeContext.BeginBackgroundEffect();
            var result = Fx.RenderEffect(effect, (int[])source.Clone(), width, height, values, mask, cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (result == null || result.Length != source.Length)
                throw new InvalidOperationException("The effect did not produce a full-size image.");
            if (alphaLock)
                for (int index = 0; index < result.Length; index++)
                    result[index] = Px.WithOriginalAlpha(source[index], result[index]);
            return result;
        }

        private bool EffectTargetIsCurrent(EditorTab tab, Document document, Layer layer, int layerIndex,
            int width, int height, Snapshot snapshot) =>
            !windowClosed && documents.Contains(tab) && activeTab == tab &&
            ReferenceEquals(tab.Document, document) &&
            document.Cur == layerIndex && ReferenceEquals(document.Active, layer) &&
            document.W == width && document.H == height &&
            document.HI >= 0 && ReferenceEquals(document.Hist[document.HI], snapshot);

        /// <summary>
        /// Composites the previewed layer with every other layer into the view's edit frame.
        /// Only the viewport-sized overlay is written; document bitmaps stay read-only.
        /// </summary>
        private void ShowEffectPreviewFrame(Document document, Layer layer, int[] pixels, int width, int height,
            bool pixelsIncludeLayerEffects = false, EffectDragPreviewBuffer dragPreview = null)
        {
            if (!view.TryEditPreviewViewport(out var bounds, out var size))
            {
                view.ClearEditFrame();
                return;
            }

            var previewLayers = new List<Layer>();
            try
            {
                foreach (var current in document.Layers)
                {
                    var sample = current == layer
                        ? (dragPreview == null
                            ? EffectPreviewArgbSampler.Sample(pixels, width, height, bounds, size)
                            : dragPreview.Sample(pixels, width, height, bounds, size))
                        : CanvasViewport.Sample(current.Bmp, bounds, size);
                    var previewLayer = current.View(sample, bounds);
                    if (pixelsIncludeLayerEffects && current == layer)
                        previewLayer.Settings = previewLayer.Settings with { LayerEffect = null, EffectStack = null };
                    previewLayers.Add(previewLayer);
                }
                using var frame = Document.Compose(previewLayers, size.Width, size.Height);
                view.SetEditFrame(frame, bounds);
            }
            finally
            {
                foreach (var previewLayer in previewLayers) previewLayer.Bmp.Dispose();
            }
        }
    }
}
