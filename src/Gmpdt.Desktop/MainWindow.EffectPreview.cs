// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static readonly TimeSpan EffectPreviewDebounce = TimeSpan.FromMilliseconds(33);

        /// <summary>
        /// Applies a parameterless built-in effect immediately. This mirrors the WinForms
        /// quick-apply row: no configuration dialog and no confirmation window.
        /// </summary>
        private async Task ApplyEffectImmediately(EditorTab tab, Effect effect)
        {
            var document = tab.Document;
            var layer = document.Active;
            int layerIndex = document.Cur;
            int width = document.W, height = document.H;
            var snapshot = document.Hist[document.HI];
            var source = Px.Get(layer.Bmp);
            var mask = document.Mask;
            bool alphaLock = layer.Settings.AlphaLock;

            this.FindControl<TextBlock>("StatusLeft").Text = $"Applying {effect.Name}…";
            try
            {
                var result = await Task.Run(() => RenderEffectPixels(effect, source, width, height,
                    Array.Empty<double>(), mask, alphaLock, CancellationToken.None));
                if (!EffectTargetIsCurrent(tab, document, layer, layerIndex, width, height, snapshot))
                    return;
                Px.Set(layer.Bmp, result);
                document.Commit(effect.Name, preserveLayerAlpha: false);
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
        private async Task ShowEffectPreview(EditorTab tab, Effect effect)
        {
            var document = tab.Document;
            var layer = document.Active;
            int layerIndex = document.Cur;
            int width = document.W, height = document.H;
            var snapshot = document.Hist[document.HI];
            var source = Px.Get(layer.Bmp);
            var mask = document.Mask;
            bool alphaLock = layer.Settings.AlphaLock;

            var dialog = Dialogs.CreateEffectParameters(effect);
            var window = dialog.Window;
            var apply = dialog.Apply;
            var status = dialog.Status;

            bool closed = false;
            int version = 0;
            int renderedVersion = -1;
            int[] rendered = null;
            CancellationTokenSource activePreview = null, debounce = null;

            bool StillValid() =>
                EffectTargetIsCurrent(tab, document, layer, layerIndex, width, height, snapshot);

            async Task PreviewLatest()
            {
                if (closed) return;
                activePreview?.Cancel();
                var cancellation = new CancellationTokenSource();
                activePreview = cancellation;
                int requested = version;
                var values = dialog.ReadValues();
                try
                {
                    if (!StillValid()) throw new InvalidOperationException("The document changed while the preview was running.");
                    var result = await Task.Run(() => RenderEffectPixels(effect, source, width, height,
                        values, mask, alphaLock, cancellation.Token), cancellation.Token);
                    if (closed || requested != version) return;
                    if (!StillValid())
                    {
                        apply.IsEnabled = false;
                        status.Text = "Preview unavailable: the document changed.";
                        return;
                    }

                    rendered = result;
                    renderedVersion = requested;
                    ShowEffectPreviewFrame(document, layer, result, width, height);
                    status.Text = "Preview ready";
                    apply.IsEnabled = true;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                }
                catch (Exception error)
                {
                    if (!closed && requested == version)
                    {
                        apply.IsEnabled = false;
                        status.Text = "Preview failed: " + error.Message;
                    }
                }
                finally
                {
                    if (ReferenceEquals(activePreview, cancellation)) activePreview = null;
                    cancellation.Dispose();
                }
            }

            async void SchedulePreview()
            {
                int requested = ++version;
                apply.IsEnabled = false;
                status.Text = "Rendering preview…";
                activePreview?.Cancel();
                debounce?.Cancel();
                using var delay = new CancellationTokenSource();
                debounce = delay;
                try
                {
                    await Task.Delay(EffectPreviewDebounce, delay.Token);
                    if (!closed && requested == version)
                        await PreviewLatest();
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
                await PreviewLatest();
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
                debounce?.Cancel();
                activePreview?.Cancel();
                activePreview = null;
                view.ClearEditFrame();
            }

            if (accepted && rendered != null && renderedVersion == version && StillValid())
            {
                Px.Set(layer.Bmp, rendered);
                // Alpha lock was already honoured against the immutable source while rendering.
                document.Commit(effect.Name, preserveLayerAlpha: false);
                if (activeTab != tab) RefreshDocumentTab(tab);
            }
            else if (accepted && !windowClosed && rendered != null && !StillValid())
            {
                await Dialogs.Info(this, "Effect Cancelled", "The document changed while the effect was running.");
            }

            UpdateStatus();
        }

        private static int[] RenderEffectPixels(Effect effect, int[] source, int width, int height,
            double[] values, byte[] mask, bool alphaLock, CancellationToken cancellation)
        {
            // Hand every render a private copy so the captured source stays immutable even
            // if an effect writes into its input buffer.
            var result = Fx.RenderEffect(effect, (int[])source.Clone(), width, height, values, mask, cancellation);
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
        private void ShowEffectPreviewFrame(Document document, Layer layer, int[] pixels, int width, int height)
        {
            if (!view.TryEditPreviewViewport(out var bounds, out var size))
            {
                view.ClearEditFrame();
                return;
            }

            using var rendered = Px.Make(width, height);
            Px.Set(rendered, pixels);
            var previewLayers = new List<Layer>();
            try
            {
                foreach (var current in document.Layers)
                {
                    var sample = CanvasViewport.Sample(current == layer ? rendered : current.Bmp, bounds, size);
                    previewLayers.Add(current.View(sample));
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
