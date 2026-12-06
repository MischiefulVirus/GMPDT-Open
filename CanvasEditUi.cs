using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace PaintClone
{
    partial class MainForm
    {
        private CanvasEdit pendingEdit;
        private DraftTextInput draftText;
        private ToolStripButton finishEdit, cancelEdit;
        private ToolStripComboBox placementSampling;
        private MouseButtons editButton;
        private int editHandle = -1;
        private PointF lastEditPosition, resizeAnchor;
        private SizeF resizeSize;
        private bool resizeFlipX, resizeFlipY, resizeFromLeft, resizeFromTop;

        private sealed class DraftTextInput : TextBox
        {
            internal Action Accept, CancelDraft;
            internal Action CaretChanged;
            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData == (Keys.Control | Keys.V)) { Paste(); return true; }
                if (keyData == Keys.Enter) { Accept(); return true; }
                if (keyData == Keys.Escape) { CancelDraft(); return true; }
                if (keyData == (Keys.Shift | Keys.Enter)) { SelectedText = Environment.NewLine; CaretChanged(); return true; }
                return base.ProcessCmdKey(ref msg, keyData);
            }
            protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); CaretChanged(); }
        }

        private void InitCanvasEdits(ToolStrip bar)
        {
            finishEdit = new ToolStripButton("Finish", EditorIcons.Get("Finish"), (s, e) => FinishPendingOperation()) { Enabled = false };
            cancelEdit = new ToolStripButton("Cancel", EditorIcons.Get("Cancel"), (s, e) => CancelPendingOperation()) { Enabled = false };
            bar.Items.Add(finishEdit);
            bar.Items.Add(cancelEdit);
            placementSampling = Combo(ImageResampling.Names, 128, index =>
            {
                if (pendingEdit is ImageCanvasEdit placement)
                {
                    placement.Sampling = ImageResampling.At(index);
                    Canvas.Invalidate();
                }
            });
            placementSampling.AccessibleName = "Placement resampling";
            placementSampling.ToolTipText = "Resampling for placed images";
            placementSampling.Visible = false;
            bar.Items.Add(placementSampling);

            // The native edit control handles Unicode, selection, shortcuts and IME input.
            // The canvas paints its contents and caret at the chosen image position.
            draftText = new DraftTextInput
            {
                Name = "CanvasTextInput", AccessibleName = "Canvas text", Multiline = true, AcceptsReturn = true,
                TabStop = false, Bounds = new Rectangle(-10, -10, 1, 1), Visible = false,
                Accept = () => FinishCanvasEdit(), CancelDraft = CancelCanvasEdit, CaretChanged = UpdateTextDraft
            };
            Controls.Add(draftText);
            draftText.TextChanged += (s, e) => UpdateTextDraft();
        }

        internal bool HasCanvasEdit => pendingEdit != null;
        private bool HasPendingOperation => HasCanvasEdit || ActiveTool is GradTool { Dragging: true };

        internal void UpdateEditButtons()
        {
            if (finishEdit != null) finishEdit.Enabled = cancelEdit.Enabled = HasPendingOperation;
            if (placementSampling != null) placementSampling.Visible = pendingEdit is ImageCanvasEdit;
        }

        private bool FinishPendingOperation() =>
            (ActiveTool is GradTool gradient && gradient.Finish()) || FinishCanvasEdit();

        private void CancelPendingOperation()
        {
            (ActiveTool as GradTool)?.Cancel();
            CancelCanvasEdit();
            Canvas.Focus();
        }

        private void BeginCanvasEdit(CanvasEdit edit)
        {
            CancelCanvasEdit();
            (ActiveTool as GradTool)?.Cancel();
            pendingEdit = edit;
            edit.Document.Changed += CancelCanvasEdit;
            UpdateEditButtons();
            if (edit is TextCanvasEdit text)
            {
                draftText.Text = text.Text;
                draftText.Visible = true;
                draftText.Focus();
            }
            Canvas.Invalidate();
        }

        private void UpdateTextDraft()
        {
            if (pendingEdit is TextCanvasEdit edit)
            {
                edit.Text = draftText.Text;
                edit.Caret = draftText.SelectionStart;
                Canvas.Invalidate();
            }
        }

        private CanvasEdit TakeCanvasEdit()
        {
            var edit = pendingEdit;
            if (edit == null) return null;
            pendingEdit = null;
            edit.Document.Changed -= CancelCanvasEdit;
            editButton = MouseButtons.None;
            editHandle = -1;
            Canvas.Capture = false;
            draftText.Visible = false;
            UpdateEditButtons();
            Canvas.Invalidate();
            return edit;
        }

        internal void CancelCanvasEdit()
        {
            using var edit = TakeCanvasEdit();
        }

        internal bool FinishCanvasEdit()
        {
            using var edit = TakeCanvasEdit();
            if (edit == null) return false;
            if (!edit.HasContent || edit.Document != Doc || edit.Layer != Doc.Active) return true;

            var doc = Doc;
            bool clip = doc.HasSel && !edit.ReplacesLayer && !edit.ManagesSelection && !edit.CompositeOnNewLayer && !(edit is ImageCanvasEdit image && image.Expand);
            var backup = clip ? Px.Get(doc.Active.Bmp) : null;
            int width = doc.W, height = doc.H;
            edit.Commit();
            if (backup != null) doc.ClipRestore(backup, new Rectangle(0, 0, doc.W, doc.H));
            doc.Commit(edit is ImageCanvasEdit ? "Place " + edit.Name : edit.Name, !edit.SelectionOnly, edit.SelectionOnly,
                preserveLayerAlpha: edit is not (SelectionCanvasEdit or WarpCanvasEdit or TextCanvasEdit { Editable: true } or ShapeCanvasEdit { Editable: true }),
                keepText: edit is TextCanvasEdit { Editable: true } or ShapeCanvasEdit { Editable: true });
            if (doc.W != width || doc.H != height) Canvas.Fit(true);
            Canvas.Focus();
            return true;
        }

        internal void StartText(PointF p, MouseButtons button) =>
            BeginCanvasEdit(new TextCanvasEdit(this, Doc, p, button == MouseButtons.Right, O.EditableText || Doc.Active.Settings.Adjustment != null));

        internal void StartShape(string name, int kind, PointF p, MouseButtons button)
        {
            BeginCanvasEdit(new ShapeCanvasEdit(this, Doc, name, kind, p, button == MouseButtons.Right, O.EditableShapes));
            editButton = button;
            lastEditPosition = p;
            Canvas.Capture = true;
        }

        internal void StartSelectionTransform(PointF p, MouseButtons button, bool pixels)
        {
            var doc = Doc;
            if ((!pixels && !doc.HasSel) || doc.SelBounds().IsEmpty) return;
            var edit = new SelectionCanvasEdit(this, doc, pixels, pixels && (ModifierKeys & Keys.Control) != 0);
            BeginCanvasEdit(edit);
            StartManipulation(p, button);
        }

        internal void DrawSelectionOutline(Graphics g)
        {
            if (pendingEdit is SelectionCanvasEdit selection)
            {
                using var transformed = selection.TransformedOutline();
                if (transformed != null) Canvas.Ants(g, transformed);
                return;
            }
            var outline = Doc.Outline();
            if (outline != null) Canvas.Ants(g, outline);
        }

        private void StartWarp(bool perspective)
        {
            if (Doc == null || Doc.Active.Settings.Adjustment != null) return;
            FinishPendingOperation();
            BeginCanvasEdit(new WarpCanvasEdit(Doc, perspective));
            Canvas.Focus();
        }

        internal bool BeginCanvasEditDrag(PointF p, MouseButtons button)
        {
            var edit = pendingEdit;
            if (edit == null) return false;
            if (edit.Layer != Doc?.Active) { CancelCanvasEdit(); return false; }
            float radius = 8 / Canvas.Zoom;
            if (edit is WarpCanvasEdit warp)
            {
                editHandle = warp.Hit(p, radius * 1.5f);
                if (editHandle >= 0 || warp.Bounds.Contains(p)) StartManipulation(p, button);
                return true;
            }
            var rect = EditBounds(edit);
            var handles = Handles(edit, rect);
            for (int i = 0; i < handles.Length; i++)
            {
                if (Math.Abs(p.X - handles[i].X) > radius || Math.Abs(p.Y - handles[i].Y) > radius) continue;
                editHandle = i;
                if (edit is not ShapeCanvasEdit { Line: true }) resizeAnchor = handles[(i + 2) % 4];
                resizeSize = rect.Size;
                resizeFlipX = edit.FlipX;
                resizeFlipY = edit.FlipY;
                resizeFromLeft = handles[i].X < resizeAnchor.X;
                resizeFromTop = handles[i].Y < resizeAnchor.Y;
                StartManipulation(p, button);
                return true;
            }

            rect.Inflate(radius, radius);
            if (rect.Contains(p) || edit is ImageCanvasEdit)
            {
                if (rect.Contains(p))
                {
                    editHandle = -1;
                    StartManipulation(p, button);
                }
                return true;
            }

            FinishCanvasEdit();
            return false;
        }

        private void StartManipulation(PointF p, MouseButtons button)
        {
            editButton = button;
            lastEditPosition = p;
            Canvas.Capture = true;
        }

        internal void ReleaseCanvasEditCapture()
        {
            editButton = MouseButtons.None;
            if (pendingEdit is ShapeCanvasEdit shape) shape.Initial = false;
        }

        internal bool MoveCanvasEdit(PointF p, MouseButtons buttons)
        {
            var edit = pendingEdit;
            if (edit == null) return false;
            if (edit.Layer != Doc?.Active) { CancelCanvasEdit(); return false; }
            if (editButton == MouseButtons.None || (editButton & buttons) == 0) return true;

            if (edit is WarpCanvasEdit warp)
                warp.Move(editHandle, p, new PointF(p.X - lastEditPosition.X, p.Y - lastEditPosition.Y));
            else if (edit is ShapeCanvasEdit shape && shape.Initial)
                shape.SetInitialEnd(p, (ModifierKeys & Keys.Shift) != 0);
            else if (editHandle >= 0)
            {
                if (edit is ShapeCanvasEdit line && line.Line)
                {
                    if (editHandle == 0) line.Start = p;
                    else if (editHandle == 1) line.End = p;
                    else if (editHandle == 2) line.Control1 = p;
                    else line.Control2 = p;
                    line.UpdateBounds();
                }
                else
                {
                    float dx = p.X - resizeAnchor.X, dy = p.Y - resizeAnchor.Y;
                    if (edit.CanFlip)
                    {
                        if (dx != 0) edit.FlipX = resizeFlipX ^ ((dx < 0) != resizeFromLeft);
                        if (dy != 0) edit.FlipY = resizeFlipY ^ ((dy < 0) != resizeFromTop);
                    }
                    if ((ModifierKeys & Keys.Shift) != 0 && resizeSize.Width > 0 && resizeSize.Height > 0)
                    {
                        float factor = Math.Max(Math.Abs(dx) / resizeSize.Width, Math.Abs(dy) / resizeSize.Height);
                        dx = MathF.CopySign(resizeSize.Width * factor, dx);
                        dy = MathF.CopySign(resizeSize.Height * factor, dy);
                    }
                    edit.Bounds = new RectangleF(Math.Min(resizeAnchor.X, resizeAnchor.X + dx),
                        Math.Min(resizeAnchor.Y, resizeAnchor.Y + dy), Math.Max(1, Math.Abs(dx)), Math.Max(1, Math.Abs(dy)));
                }
            }
            else
            {
                float dx = p.X - lastEditPosition.X, dy = p.Y - lastEditPosition.Y;
                edit.Bounds.Offset(dx, dy);
                if (edit is ShapeCanvasEdit line && line.Line)
                {
                    line.Start = new PointF(line.Start.X + dx, line.Start.Y + dy);
                    line.End = new PointF(line.End.X + dx, line.End.Y + dy);
                    line.Control1 = new PointF(line.Control1.X + dx, line.Control1.Y + dy);
                    line.Control2 = new PointF(line.Control2.X + dx, line.Control2.Y + dy);
                }
            }
            lastEditPosition = p;
            Canvas.Invalidate();
            return true;
        }

        internal bool EndCanvasEditDrag(PointF p, MouseButtons button)
        {
            if (pendingEdit == null) return false;
            if (editButton != MouseButtons.None && editButton == button)
            {
                MoveCanvasEdit(p, button);
                ReleaseCanvasEditCapture();
                Canvas.Capture = false;
            }
            if (pendingEdit is TextCanvasEdit) draftText.Focus();
            Canvas.Invalidate();
            return true;
        }

        private bool NudgeCanvasEdit(Keys keyData)
        {
            if (pendingEdit == null || draftText.Focused) return false;
            var direction = (keyData & Keys.KeyCode) switch
            {
                Keys.Left => new PointF(-1, 0),
                Keys.Right => new PointF(1, 0),
                Keys.Up => new PointF(0, -1),
                Keys.Down => new PointF(0, 1),
                _ => PointF.Empty
            };
            if (direction.IsEmpty || (keyData & (Keys.Alt | Keys.Shift)) != 0) return false;
            float speed = (keyData & Keys.Control) != 0 ? 10 : 1;
            float dx = direction.X * speed, dy = direction.Y * speed;
            if (pendingEdit is WarpCanvasEdit warp) warp.Move(-1, PointF.Empty, new PointF(dx, dy));
            else pendingEdit.Bounds.Offset(dx, dy);
            if (pendingEdit is ShapeCanvasEdit line && line.Line)
            {
                line.Start = new PointF(line.Start.X + dx, line.Start.Y + dy);
                line.End = new PointF(line.End.X + dx, line.End.Y + dy);
                line.Control1 = new PointF(line.Control1.X + dx, line.Control1.Y + dy);
                line.Control2 = new PointF(line.Control2.X + dx, line.Control2.Y + dy);
            }
            Canvas.Invalidate();
            return true;
        }

        private RectangleF EditBounds(CanvasEdit edit)
        {
            if (edit is not TextCanvasEdit text) return edit.Bounds;
            using var g = Canvas.CreateGraphics();
            return text.Handles(g);
        }

        private static PointF[] Handles(CanvasEdit edit, RectangleF r)
        {
            if (!edit.Resizable) return Array.Empty<PointF>();
            if (edit is ShapeCanvasEdit line && line.Line) return line.Curve
                ? new[] { line.Start, line.End, line.Control1, line.Control2 } : new[] { line.Start, line.End };
            return new[] { r.Location, new PointF(r.Right, r.Top), new PointF(r.Right, r.Bottom), new PointF(r.Left, r.Bottom) };
        }

        internal bool DrawCanvasEditPreview(Graphics g, Rectangle image)
        {
            var edit = pendingEdit;
            var doc = Doc;
            if (edit == null || !edit.HasContent || edit.Layer != doc?.Active) return false;
            bool newLayer = edit.CompositeOnNewLayer;
            bool hasMask = doc.HasSel && !newLayer && !edit.ReplacesLayer && edit is not ImageCanvasEdit { Expand: true };
            bool visibleAbove = doc.Layers.Skip(doc.Cur + 1).Any(layer => layer.Visible && layer.Opacity > 0);
            if (!edit.RequiresDestinationPreview && !edit.ReplacesLayer && !visibleAbove && !hasMask &&
                (newLayer || (edit.Layer.Blend == BlendMode.Normal && edit.Layer.Opacity >= .999f)) &&
                !doc.Layers.Any(layer => layer.Settings.Clipped || layer.Settings.Adjustment != null || layer.Settings.LayerEffect != null))
                return false;
            if (!CanvasViewport.TryCreate(Canvas.ClientRectangle, image, doc.W, doc.H, 650_000,
                out var bounds, out var size)) return false;

            var layers = new List<Layer>();
            try
            {
                foreach (var layer in doc.Layers)
                {
                    if (layer.Visible && layer.Opacity > 0 || doc.Layers.Any(item => item.Settings.Clipped))
                    {
                        var copy = edit.ReplacesLayer && layer == edit.Layer
                            ? Px.Make(size.Width, size.Height) : CanvasViewport.Sample(layer.Bmp, bounds, size);
                        layers.Add(layer.View(copy));
                        if (layer == edit.Layer && !newLayer)
                            Render(copy, hasMask && !edit.ManagesSelection);
                    }
                    if (layer == edit.Layer && newLayer)
                    {
                        var bitmap = Px.Make(size.Width, size.Height);
                        layers.Add(new Layer(bitmap, edit.Name));
                        Render(bitmap, false);
                    }
                }

                using var frame = Document.Compose(layers, size.Width, size.Height);
                g.DrawImage(frame, CanvasViewport.Destination(image, bounds, doc.W, doc.H));
                return true;
            }
            finally
            {
                foreach (var layer in layers) layer.Bmp.Dispose();
            }

            void Render(Bitmap target, bool clip)
            {
                var original = clip ? Px.Get(target) : null;
                using (var surface = Graphics.FromImage(target))
                using (var mapping = new Matrix((float)size.Width / bounds.Width, 0, 0, (float)size.Height / bounds.Height,
                    -(float)bounds.X * size.Width / bounds.Width, -(float)bounds.Y * size.Height / bounds.Height))
                {
                    surface.Transform = mapping;
                    edit.Draw(surface);
                }
                if (original == null) return;
                var mask = GradientPreview.SampleMask(doc, bounds, size);
                var output = Px.Get(target);
                for (int i = 0; i < mask.Length; i++)
                    if (mask[i] != 255) output[i] = Px.Lerp(original[i], output[i], mask[i]);
                Px.Set(target, output);
            }
        }

        internal void DrawCanvasEdit(Graphics g, bool previewDrawn)
        {
            var edit = pendingEdit;
            if (edit == null || edit.Layer != Doc?.Active) return;
            var state = g.Save();
            try
            {
                var imageBounds = new Rectangle(0, 0, Doc.W, Doc.H);
                if (previewDrawn && edit is ImageCanvasEdit { Expand: true }) g.ExcludeClip(imageBounds);
                else g.SetClip(imageBounds, CombineMode.Intersect);
                if ((!previewDrawn || edit is ImageCanvasEdit { Expand: true }) &&
                    (edit.Layer.Visible || edit.CompositeOnNewLayer)) edit.Draw(g);
            }
            finally { g.Restore(state); }

            float u = 1f / Canvas.Zoom;
            using var outer = new Pen(Color.Black, 3 * u);
            using var inner = new Pen(Color.White, u);
            var r = edit is TextCanvasEdit te ? te.Handles(g) : edit.Bounds;
            if (edit is WarpCanvasEdit warp)
            {
                for (int y = 0; y < warp.Grid; y++)
                    for (int x = 0; x < warp.Grid; x++)
                    {
                        int i = y * warp.Grid + x;
                        if (x + 1 < warp.Grid) Guide(warp.Knots[i], warp.Knots[i + 1]);
                        if (y + 1 < warp.Grid) Guide(warp.Knots[i], warp.Knots[i + warp.Grid]);
                    }
                foreach (var knot in warp.Knots) Handle(knot);
                return;
            }
            if (edit is ShapeCanvasEdit line && line.Line)
            {
                if (line.Curve)
                {
                    inner.DashStyle = DashStyle.Dash;
                    g.DrawLine(inner, line.Start, line.Control1);
                    g.DrawLine(inner, line.End, line.Control2);
                    inner.DashStyle = DashStyle.Solid;
                }
                foreach (var p in Handles(edit, r)) Handle(p);
                return;
            }
            if (r.Width > 0 && r.Height > 0)
            {
                g.DrawRectangle(outer, r.X, r.Y, r.Width, r.Height);
                inner.DashStyle = DashStyle.Dash;
                g.DrawRectangle(inner, r.X, r.Y, r.Width, r.Height);
                inner.DashStyle = DashStyle.Solid;
                foreach (var p in Handles(edit, r)) Handle(p);
            }
            if (edit is TextCanvasEdit text && draftText.Focused && !O.VerticalText && O.LetterSpacing == 0)
            {
                string prefix = text.Text.Substring(0, Math.Clamp(text.Caret, 0, text.Text.Length)).Replace("\r", "");
                string[] lines = prefix.Split('\n');
                using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
                format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
                string[] allLines = text.Text.Replace("\r", "").Split('\n');
                float lineWidth = g.MeasureString(allLines[Math.Min(lines.Length - 1, allLines.Length - 1)],
                    O.TextFont, PointF.Empty, format).Width;
                float startX = O.TextAlignment == StringAlignment.Center ? text.Bounds.X - lineWidth / 2 :
                    O.TextAlignment == StringAlignment.Far ? text.Bounds.X - lineWidth : text.Bounds.X;
                float caretX = startX + (lines[^1].Length == 0 ? 0 :
                    g.MeasureString(lines[^1], O.TextFont, PointF.Empty, format).Width);
                float height = Math.Max(1, O.TextFont.GetHeight(g) + O.LineSpacing);
                float caretY = r.Top + (lines.Length - 1) * height;
                g.DrawLine(outer, caretX, caretY, caretX, caretY + height);
                g.DrawLine(inner, caretX, caretY, caretX, caretY + height);
            }

            void Guide(PointF a, PointF b)
            {
                g.DrawLine(outer, a, b);
                g.DrawLine(inner, a, b);
            }

            void Handle(PointF p)
            {
                var box = new RectangleF(p.X - 4 * u, p.Y - 4 * u, 8 * u, 8 * u);
                g.FillRectangle(Brushes.Black, box);
                g.DrawRectangle(inner, box.X, box.Y, box.Width, box.Height);
            }
        }

        private void PlaceBitmap(Bitmap bitmap, string name, bool newLayer, PointF position, bool? forceExpand = null)
        {
            var d = Doc;
            if (d == null)
            {
                AddDoc(new Document(bitmap, name));
                return;
            }

            bool expand = forceExpand ?? false;
            if (forceExpand == null && (bitmap.Width > d.W || bitmap.Height > d.H))
            {
                var decision = Ask("Image is larger than the canvas",
                    $"The image is {bitmap.Width} × {bitmap.Height}. The canvas is {d.W} × {d.H}.",
                    "Resize canvas", "Keep size");
                if (decision == DialogResult.Cancel) { bitmap.Dispose(); return; }
                expand = decision == DialogResult.Yes;
                if (expand) position = PointF.Empty;
            }
            BeginCanvasEdit(new ImageCanvasEdit(d, bitmap, name, newLayer, expand, position)
                { Sampling = ImageResampling.At(placementSampling.SelectedIndex) });
            Canvas.Focus();
        }

        private void FocusImageDrop()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            Canvas.Focus();
        }

        private void DropImages(string[] paths, Point location)
        {
            if (paths == null || paths.Length == 0) return;
            FocusImageDrop();
            if (Doc == null) { foreach (var path in paths) OpenFile(path); return; }
            var at = Canvas.ToImg(Canvas.PointToClient(location));
            if (at.X < 0 || at.Y < 0 || at.X >= Doc.W || at.Y >= Doc.H) at = PointF.Empty;
            foreach (var path in paths)
            {
                var target = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
                target.Items.AddRange(new[] { "New layer", "Active layer", "New image tab" });
                target.SelectedIndex = path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase) ? 2 : 0;
                if (!Dlg.Show(this, "Place " + Path.GetFileName(path), ("Destination", target))) break;
                if (target.SelectedIndex == 2) { OpenFile(path); continue; }
                try
                {
                    Bitmap bitmap;
                    if (path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
                    {
                        using var layered = Ora.Load(path);
                        bitmap = Px.Clone(layered.Composite());
                    }
                    else bitmap = LoadBitmap(path);
                    if (HasCanvasEdit) FinishCanvasEdit();
                    PlaceBitmap(bitmap, Path.GetFileNameWithoutExtension(path), target.SelectedIndex == 0, at);
                }
                catch (Exception ex) { ShowInfo("Could not place image", ex.Message); }
            }
        }
    }
}
