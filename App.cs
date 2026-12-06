using System.Threading;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;

namespace PaintClone
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool automation = false, noPlugins = false;
            string pluginPath = null;
            var sessionPlugins = new HashSet<string>(StringComparer.Ordinal);
            var images = new List<string>();
            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    switch (args[i].ToLowerInvariant())
                    {
                        case "--enable-mcp": automation = true; break;
                        case "--no-plugins": noPlugins = true; break;
                        case "--plugins-dir":
                            if (++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                                throw new ArgumentException("--plugins-dir needs a folder path.");
                            pluginPath = args[i];
                            break;
                        case "--enable-plugin":
                            if (++i == args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                                throw new ArgumentException("--enable-plugin needs the plugin ID from plugin.json.");
                            sessionPlugins.Add(args[i]);
                            break;
                        default: images.Add(args[i]); break;
                    }
                }
                PluginHost.Load(pluginPath, noPlugins, sessionPlugins);
            }
            catch (ArgumentException error)
            {
                MessageBox.Show(error.Message, "GMPDT startup options", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            Application.Run(new MainForm(images.ToArray(), automation));
        }
    }

    class Opts
    {
        public float Width = 4; public bool AA = true; public int Fill; public int Tol = 50; public bool Contig = true;
        public int Hardness = 75, Spacing = 1, BrushPattern = -1, BrushBlend;
        public BrushPreset Brush = BrushPreset.Builtins[0];
        public bool BrushSmoothing = true, PixelClipping, CurveLine;
        public InterpolationMode SelectionResample = InterpolationMode.HighQualityBicubic;
        public DashStyle LineStyle = DashStyle.Solid;
        public StringAlignment TextAlignment = StringAlignment.Near;
        public bool EditableText = true, VerticalText, EditableShapes;
        public float TextOutline, LetterSpacing, LineSpacing;
        public int Retouch = 60;
        public RulerKind Ruler;
        public PointF? RulerAnchor;
        public float RulerAngle, RulerAspect = .65f, RulerSpacing = 50;
        public int RulerCopies = 6;
        public int Grad; public SelMode Sel; public bool SampleImg; public Font TextFont = new Font("Arial", 24);
    }

    // ================================================================ dialogs
    static class Dlg
    {
        public static bool Show(Form owner, string title, params (string, Control)[] rows)
        {
            using var f = Create(title, rows);
            return f.ShowDialog(owner) == DialogResult.OK;
        }

        public static Form Create(string title, params (string, Control)[] rows)
        {
            var f = new DarkForm { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false };
            int y = 16, contentRight = 0;
            foreach (var (lbl, c) in rows)
            {
                if (lbl != "") f.Controls.Add(new Label { Text = lbl, Left = 12, Top = y + 4, Width = 136, AutoSize = false });
                c.Left = 152; c.Top = y;
                if (c is CheckBox check) check.AutoSize = true;
                else if (c.Width < 150 && !(c is NumericUpDown)) c.Width = 220;
                contentRight = Math.Max(contentRight, c.Right);
                f.Controls.Add(c); y += c.Height + 8;
            }
            var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 80, Left = Math.Max(225, contentRight - 168), Top = y + 6 };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 80, Left = ok.Right + 8, Top = y + 6 };
            f.Controls.Add(ok); f.Controls.Add(cancel); f.AcceptButton = ok; f.CancelButton = cancel;
            int dialogHeight = y + 44;
            int availableHeight = Math.Max(160, Screen.FromPoint(Cursor.Position).WorkingArea.Height - 60);
            f.AutoScroll = dialogHeight > availableHeight;
            f.ClientSize = new Size(Math.Max(380, cancel.Right + 16) + (f.AutoScroll ? SystemInformation.VerticalScrollBarWidth : 0),
                Math.Min(dialogHeight, availableHeight));
            EditorTheme.Style(f);
            return f;
        }
        public static NumericUpDown Num(decimal v, decimal min, decimal max) { return new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, v)), Width = 100 }; }
    }

    class SliderRow : Panel
    {
        public DarkSlider T = new DarkSlider(); Label L = new Label(); private int color; private ComboBox choice; public Param P; public event Action Changed;
        public SliderRow(Param p)
        {
            P = p; Width = 220; Height = 32;
            if (p.Choices != null)
            {
                choice = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = p.Name };
                choice.Items.AddRange(p.Choices);
                choice.SelectedIndex = Math.Clamp((int)p.Def, 0, p.Choices.Length - 1);
                choice.SelectedIndexChanged += (s, e) => Changed?.Invoke();
                Controls.Add(choice);
                return;
            }
            if (p.Color)
            {
                color = (int)p.Def;
                var button = new Button { Dock = DockStyle.Fill, Tag = EditorTheme.ColorSwatch };
                void UpdateColor()
                {
                    button.Text = "#" + (color & 0xFFFFFF).ToString("X6");
                    button.BackColor = Color.FromArgb(color | unchecked((int)0xFF000000));
                    button.ForeColor = button.BackColor.GetBrightness() > .52 ? Color.Black : Color.White;
                    button.FlatStyle = FlatStyle.Flat;
                }
                button.Click += (s, e) =>
                {
                    using var dialog = new ColorDialog { FullOpen = true, Color = Color.FromArgb(color) };
                    if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
                    color = dialog.Color.ToArgb();
                    UpdateColor();
                    Changed?.Invoke();
                };
                Controls.Add(button);
                UpdateColor();
                return;
            }
            T.AccessibleName = p.Name;
            T.Value = (p.Def - p.Min) / (p.Max - p.Min);
            T.Dock = DockStyle.Fill;
            L.Dock = DockStyle.Right; L.Width = 45; L.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(T); Controls.Add(L);
            if (string.Equals(p.Name, "Seed", StringComparison.Ordinal))
            {
                var dice = new Button
                {
                    Dock = DockStyle.Right, Width = 30, Image = EditorIcons.Get("Random Effect"),
                    AccessibleName = "Randomize seed", Text = ""
                };
                dice.Click += (_, _) =>
                {
                    int next = Random.Shared.Next((int)p.Min, (int)p.Max + 1);
                    if (next == (int)Value) next = next == (int)p.Max ? (int)p.Min : next + 1;
                    T.Value = (next - p.Min) / (p.Max - p.Min);
                };
                Controls.Add(dice);
            }
            Upd();
            T.ValueChanged += () => { Upd(); Changed?.Invoke(); };
        }
        void Upd() { L.Text = Value.ToString(P.Int ? "0" : "0.00"); }
        public double Value => choice != null ? choice.SelectedIndex : P.Color ? color : Math.Round(P.Min + T.Value * (P.Max - P.Min), P.Int ? 0 : 2);
    }

    // ================================================================ canvas
    class Canvas : Control
    {
        internal const int HorizontalWheelMessage = 0x020E;
        public MainForm F; public float Zoom = 1f; public PointF Off; public bool Space; bool panning; Point panStart; PointF panOff;
        static readonly Bitmap checker = EditorTheme.MakeChecker();
        Bitmap largeView;
        Document viewedDocument;
        long viewedRevision;
        Rectangle viewedImageBounds, viewedArea;
        readonly System.Windows.Forms.Timer viewportRetry = new() { Interval = 40 };
        public Canvas(MainForm f)
        {
            F = f;
            viewportRetry.Tick += (_, _) => { viewportRetry.Stop(); Invalidate(); };
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            TabStop = true;
            BackColor = EditorTheme.Canvas;
        }

        public PointF ToImg(Point s) { return new PointF((s.X - Off.X) / Zoom, (s.Y - Off.Y) / Zoom); }

        public void ClampOff()
        {
            var d = F.Doc; if (d == null) return;
            float iw = d.W * Zoom, ih = d.H * Zoom, x = Off.X, y = Off.Y;
            x = iw <= Width - 80 ? (Width - iw) / 2 : Math.Max(Width - iw - 40, Math.Min(40, x));
            y = ih <= Height - 80 ? (Height - ih) / 2 : Math.Max(Height - ih - 40, Math.Min(40, y));
            Off = new PointF(x, y);
        }

        public void ZoomAt(float z, PointF s)
        {
            (F.ActiveTool as GradTool)?.Cancel();
            z = Math.Max(0.02f, Math.Min(64f, z));
            var ip = new PointF((s.X - Off.X) / Zoom, (s.Y - Off.Y) / Zoom);
            Zoom = z; Off = new PointF(s.X - ip.X * Zoom, s.Y - ip.Y * Zoom); ClampOff(); F.UpdateStatus(); Invalidate();
        }

        public void Fit(bool shrinkOnly)
        {
            var d = F.Doc; if (d == null || Width < 62 || Height < 62) return;
            float z = Math.Min((Width - 60f) / d.W, (Height - 60f) / d.H);
            Zoom = Math.Clamp(shrinkOnly ? Math.Min(1f, z) : z, 0.02f, 64f);
            Off = new PointF((Width - d.W * Zoom) / 2, (Height - d.H * Zoom) / 2);
            ClampOff(); F.UpdateStatus(); Invalidate();
        }

        public void Ants(Graphics g, GraphicsPath p)
        {
            using (var w = new Pen(Color.White, 1f / Zoom)) g.DrawPath(w, p);
            using (var b = new Pen(Color.Black, 1f / Zoom) { DashPattern = new float[] { 4, 4 }, DashOffset = F.AntPhase }) g.DrawPath(b, p);
        }

        internal Rectangle ImageRectangle(Document document) =>
            Rectangle.Round(new RectangleF(Off.X, Off.Y, document.W * Zoom, document.H * Zoom));

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); var d = F.Doc; if (d == null) return;
            var ri = ImageRectangle(d);
            for (int s = 5; s >= 1; s--)
                using (var sb = new SolidBrush(Color.FromArgb(14, 0, 0, 0)))
                    g.FillRectangle(sb, ri.X + s, ri.Y + s, ri.Width, ri.Height);
            using (var tb = new TextureBrush(checker)) { tb.TranslateTransform(ri.X, ri.Y); g.FillRectangle(tb, ri); }
            g.InterpolationMode = Zoom >= 1 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            bool editPreview = F.DrawCanvasEditPreview(g, ri);
            if (!editPreview && !(F.ActiveTool is GradTool gradient && gradient.DrawPreview(g, ri)))
                DrawDocument(g, d, ri);
            F.DrawPaper(g, ri);
            g.PixelOffsetMode = PixelOffsetMode.Default;
            if (F.ShowGrid && Zoom >= 8)
                using (var pen = new Pen(Color.FromArgb(70, 0, 0, 0)))
                {
                    for (int x = 0; x <= d.W; x++) { float sx = Off.X + x * Zoom; if (sx >= 0 && sx <= Width) g.DrawLine(pen, sx, Math.Max(0, ri.Y), sx, Math.Min(Height, ri.Bottom)); }
                    for (int y = 0; y <= d.H; y++) { float sy = Off.Y + y * Zoom; if (sy >= 0 && sy <= Height) g.DrawLine(pen, Math.Max(0, ri.X), sy, Math.Min(Width, ri.Right), sy); }
                }
            g.DrawRectangle(Pens.Black, ri.X - 1, ri.Y - 1, ri.Width + 1, ri.Height + 1);
            g.TranslateTransform(Off.X, Off.Y); g.ScaleTransform(Zoom, Zoom);
            F.DrawSelectionOutline(g);
            F.DrawRuler(g);
            F.DrawManuscriptGuides(g);
            F.ActiveTool.Overlay(g);
            F.DrawCanvasEdit(g, editPreview);
            g.ResetTransform();
        }

        void DrawDocument(Graphics graphics, Document document, Rectangle bounds)
        {
            if ((long)document.W * document.H < 16_000_000)
            {
                largeView?.Dispose();
                largeView = null;
                viewedDocument = null;
                graphics.DrawImage(document.Composite(), bounds);
                return;
            }
            Rectangle area = Rectangle.Intersect(ClientRectangle, bounds);
            if (area.Width <= 0 || area.Height <= 0) return;
            if (largeView == null || largeView.Size != area.Size)
            {
                largeView?.Dispose();
                largeView = Px.Make(area.Width, area.Height);
                viewedDocument = null;
            }
            if (!ReferenceEquals(viewedDocument, document) || viewedRevision != document.DisplayRevision ||
                viewedImageBounds != bounds || viewedArea != area)
            {
                if (!LargeRasterPreview.TrySample(document.Composite(), largeView, bounds, area.Location))
                {
                    viewportRetry.Start();
                    if (ReferenceEquals(viewedDocument, document) && viewedImageBounds == bounds && viewedArea == area)
                        graphics.DrawImageUnscaled(largeView, area.Location);
                    return;
                }
                viewportRetry.Stop();
                viewedDocument = document;
                viewedRevision = document.DisplayRevision;
                viewedImageBounds = bounds;
                viewedArea = area;
            }
            graphics.DrawImageUnscaled(largeView, area.Location);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                viewportRetry.Dispose();
                largeView?.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnResize(EventArgs e)
        {
            (F?.ActiveTool as GradTool)?.Cancel();
            base.OnResize(e);
            ClampOff();
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && F != null)
            {
                F.ReleaseCanvasEditCapture();
                F.ActiveTool?.CaptureLost();
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter && F.ActiveTool is GradTool finished && finished.Finish()) return true;
            if (keyData == Keys.Escape && F.ActiveTool is GradTool gradient && gradient.Dragging)
            {
                gradient.Cancel();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Space = false; if (!panning) Cursor = F.ActiveTool?.Cur ?? Cursors.Default; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); if (F.Doc == null || e.Button == MouseButtons.None) return;
            if (e.Button == MouseButtons.Middle || Space || F.ActiveTool is PanTool)
            {
                Capture = true;
                panning = true;
                panStart = e.Location;
                panOff = Off;
                Cursor = Cursors.SizeAll;
                return;
            }
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Right)
            {
                var point = ToImg(e.Location);
                if (F.BeginCanvasEditDrag(point, e.Button)) return;
                if (F.Doc.Active.Settings.Adjustment != null && F.ActiveTool is PaintBrush or Pencil or CloneStamp or ShapeTool or GradTool or Bucket or MoveSel or RetouchTool or LassoPaint or EraserBucket)
                {
                    F.ShowInfo("Adjustment layer", "Choose a raster layer before painting, or edit the adjustment in the Layers menu.");
                    return;
                }
                if (point.X >= 0 && point.Y >= 0 && point.X < F.Doc.W && point.Y < F.Doc.H)
                    F.ActiveTool.Down(e, point);
            }
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (F.Doc == null) return; var p = ToImg(e.Location); F.SetPos(p);
            if (panning) { Off = new PointF(panOff.X + e.X - panStart.X, panOff.Y + e.Y - panStart.Y); ClampOff(); Invalidate(); return; }
            if (e.Button != MouseButtons.None && !F.MoveCanvasEdit(p, e.Button)) F.ActiveTool.Move(e, p);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (F.Doc == null) return;
            if (panning) { panning = false; Capture = false; Cursor = Space ? Cursors.Hand : F.ActiveTool.Cur; return; }
            var point = ToImg(e.Location);
            if (!F.EndCanvasEditDrag(point, e.Button)) F.ActiveTool.Up(e, point);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (F.Doc == null || (F.ActiveTool is GradTool gradient && gradient.Dragging)) return;
            if ((ModifierKeys & Keys.Control) != 0) ZoomAt(Zoom * (e.Delta > 0 ? 1.25f : 0.8f), e.Location);
            else if ((ModifierKeys & Keys.Shift) != 0) PanHorizontal(e.Delta / 2f);
            else { Off = new PointF(Off.X, Off.Y + e.Delta / 2f); ClampOff(); Invalidate(); }
        }
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == HorizontalWheelMessage && OnHorizontalWheel(message.WParam))
                return;
            base.WndProc(ref message);
        }
        internal bool OnHorizontalWheel(IntPtr state) => PanHorizontal(-unchecked((short)((long)state >> 16)) / 2f);

        bool PanHorizontal(float pixels)
        {
            if (F?.Doc == null || F.ActiveTool is GradTool { Dragging: true }) return false;
            Off = new PointF(Off.X + pixels, Off.Y);
            ClampOff();
            Invalidate();
            return true;
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) { Space = true; Cursor = Cursors.Hand; e.Handled = true; } else F.ToolKey(e);
        }
        protected override void OnKeyUp(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { Space = false; Cursor = F.ActiveTool.Cur; } }
    }

    // ================================================================ tools
    abstract class Tool
    {
        public string Name; public string Flags = ""; public Cursor Cur = Cursors.Cross; protected MainForm F;
        protected Tool(MainForm f, string n) { F = f; Name = n; }
        protected Document D { get { return F.Doc; } }
        protected Canvas C { get { return F.Canvas; } }
        protected Opts O { get { return F.O; } }
        public virtual void Down(MouseEventArgs e, PointF p) { }
        public virtual void Move(MouseEventArgs e, PointF p) { }
        public virtual void Up(MouseEventArgs e, PointF p) { }
        public virtual void Overlay(Graphics g) { }
        public virtual void CaptureLost() { }
        protected Color Main(MouseEventArgs e) { return e.Button == MouseButtons.Right ? F.Secondary : F.Primary; }
        protected Color Alt(MouseEventArgs e) { return e.Button == MouseButtons.Right ? F.Primary : F.Secondary; }
        protected static Point Pt(PointF p) { return new Point((int)Math.Floor(p.X), (int)Math.Floor(p.Y)); }
        protected Rectangle Full { get { return new Rectangle(0, 0, D.W, D.H); } }
    }

    class SelTool : Tool
    {
        int kind; PointF a, b; bool drag; List<PointF> pts = new List<PointF>(); SelMode mode;
        public SelTool(MainForm f, string n, int k) : base(f, n) { kind = k; Flags = "S"; }
        static PointF Rnd(PointF p) { return new PointF((float)Math.Round(p.X), (float)Math.Round(p.Y)); }
        RectangleF Rect()
        {
            float x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y), w = Math.Abs(a.X - b.X), h = Math.Abs(a.Y - b.Y);
            if ((Control.ModifierKeys & Keys.Shift) != 0) { w = h = Math.Max(w, h); x = a.X < b.X ? a.X : a.X - w; y = a.Y < b.Y ? a.Y : a.Y - h; }
            return new RectangleF(x, y, w, h);
        }
        GraphicsPath Path()
        {
            var gp = new GraphicsPath();
            if (kind == 2) { if (pts.Count > 2) gp.AddPolygon(pts.ToArray()); }
            else { var r = Rect(); if (r.Width > 0 && r.Height > 0) { if (kind == 0) gp.AddRectangle(r); else gp.AddEllipse(r); } }
            return gp;
        }
        public override void Down(MouseEventArgs e, PointF p)
        {
            drag = true; mode = O.Sel;
            if ((Control.ModifierKeys & Keys.Control) != 0) mode = SelMode.Add; if ((Control.ModifierKeys & Keys.Alt) != 0) mode = SelMode.Subtract;
            if (e.Button == MouseButtons.Right) mode = SelMode.Subtract;
            a = b = kind == 2 ? p : Rnd(p); pts.Clear(); pts.Add(p);
        }
        public override void Move(MouseEventArgs e, PointF p) { if (!drag) return; b = kind == 2 ? p : Rnd(p); if (kind == 2) pts.Add(p); C.Invalidate(); }
        public override void Up(MouseEventArgs e, PointF p)
        {
            if (!drag) return; drag = false; b = kind == 2 ? p : Rnd(p);
            using (var gp = Path())
            {
                if (gp.PointCount == 0) { D.Mask = null; D.Commit("Deselect", false, selectionOnly: true); return; }
                D.SetSelection(D.MaskFromPath(gp, kind == 1 && O.AA), mode);
            }
            D.Commit(Name, false, selectionOnly: true);
        }
        public override void Overlay(Graphics g) { if (!drag) return; using (var gp = Path()) if (gp.PointCount > 0) C.Ants(g, gp); }
    }

    class Wand : Tool
    {
        public Wand(MainForm f) : base(f, "Magic Wand") { Flags = "SIT"; }
        public override void Down(MouseEventArgs e, PointF p)
        {
            var px = Px.Get(O.SampleImg ? D.Composite() : D.Active.Bmp); var q = Pt(p);
            var m = Px.Flood(px, D.W, D.H, q.X, q.Y, O.Tol, O.Contig);
            var mode = O.Sel; if ((Control.ModifierKeys & Keys.Control) != 0) mode = SelMode.Add; if ((Control.ModifierKeys & Keys.Alt) != 0) mode = SelMode.Subtract;
            D.SetSelection(m, mode); D.Commit("Magic Wand", false, selectionOnly: true);
        }
    }

    class MoveSel : Tool
    {
        public MoveSel(MainForm f) : base(f, "Move Selected Pixels") { Cur = Cursors.SizeAll; Flags = "M"; }
        public override void Down(MouseEventArgs e, PointF p) => F.StartSelectionTransform(p, e.Button, true);
    }

    class MoveSelOnly : Tool
    {
        public MoveSelOnly(MainForm f) : base(f, "Move Selection") { Cur = Cursors.SizeAll; }
        public override void Down(MouseEventArgs e, PointF p) => F.StartSelectionTransform(p, e.Button, false);
    }

    class ZoomTool : Tool
    {
        public ZoomTool(MainForm f) : base(f, "Zoom") { Cur = Cursors.Cross; }
        public override void Down(MouseEventArgs e, PointF p) { C.ZoomAt(C.Zoom * (e.Button == MouseButtons.Right ? 0.8f : 1.25f), C.PointToClient(Cursor.Position)); }
    }

    class PanTool : Tool
    {
        public PanTool(MainForm f) : base(f, "Pan") { Cur = Cursors.Hand; }
    }

    class Bucket : Tool
    {
        public Bucket(MainForm f) : base(f, "Paint Bucket") { Flags = "T"; }
        public override void Down(MouseEventArgs e, PointF p)
        {
            var bk = Px.Get(D.Active.Bmp); var px = (int[])bk.Clone(); var q = Pt(p);
            var m = Px.Flood(bk, D.W, D.H, q.X, q.Y, O.Tol, O.Contig); int col = Main(e).ToArgb();
            for (int i = 0; i < px.Length; i++) if (m[i] != 0) px[i] = Px.Over(bk[i], col);
            Px.Set(D.Active.Bmp, px); D.ClipRestore(bk, Full); D.Touch(); D.Commit("Paint Bucket");
        }
    }

    class GradTool : Tool
    {
        private sealed class Drag
        {
            public Document Document;
            public Layer Layer;
            public MouseButtons Button;
            public PointF Start, End;
            public bool Reverse;
            public bool MoveStart;
            public PointF GrabOffset;
            public int FrameVersion;
            public GradientPreview Preview;
            public Bitmap Frame;
            public bool Rendering;
        }

        private Drag drag;
        internal bool Dragging => drag != null;

        public GradTool(MainForm f) : base(f, "Gradient") { Flags = "G"; }

        public override void Down(MouseEventArgs e, PointF p)
        {
            if (drag != null)
            {
                if (drag.Button != MouseButtons.None) return;
                float radius = 9f / C.Zoom;
                if (Near(drag.Start) || Near(drag.End))
                {
                    drag.MoveStart = Near(drag.Start) && !Near(drag.End);
                    var grabbed = drag.MoveStart ? drag.Start : drag.End;
                    drag.GrabOffset = new PointF(grabbed.X - p.X, grabbed.Y - p.Y);
                    drag.Button = e.Button;
                    C.Capture = true;
                    return;
                }
                Finish();

                bool Near(PointF q) => Math.Abs(q.X - p.X) <= radius && Math.Abs(q.Y - p.Y) <= radius;
            }

            var doc = D;
            drag = new Drag
            {
                Document = doc, Layer = doc.Active, Button = e.Button,
                Start = p, End = p, Reverse = e.Button == MouseButtons.Right
            };
            doc.Changed += Cancel;
            C.Capture = true;
            F.UpdateEditButtons();
            C.Invalidate();
        }

        public override void Move(MouseEventArgs e, PointF p)
        {
            var current = drag;
            if (current == null || (e.Button & current.Button) == 0) return;
            if (!IsCurrent(current)) { Cancel(); return; }

            float x = p.X + current.GrabOffset.X, y = p.Y + current.GrabOffset.Y;
            if ((Control.ModifierKeys & Keys.Shift) != 0)
            {
                var anchor = current.MoveStart ? current.End : current.Start;
                double dx = x - anchor.X, dy = y - anchor.Y;
                double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
                double len = Math.Sqrt(dx * dx + dy * dy);
                x = anchor.X + (float)(Math.Cos(angle) * len);
                y = anchor.Y + (float)(Math.Sin(angle) * len);
            }

            var position = new PointF(x, y);
            if (current.MoveStart)
            {
                if (position == current.Start) return;
                current.Start = position;
            }
            else
            {
                if (position == current.End) return;
                current.End = position;
            }
            RefreshPreview();
        }

        internal void RefreshPreview()
        {
            var current = drag;
            if (current == null || !IsCurrent(current)) return;
            current.FrameVersion++;
            C.Invalidate();
            if (!current.Layer.Visible || current.Layer.Opacity <= 0) return;
            current.Preview ??= CreatePreview(current.Document);
            if (current.Preview != null && !current.Rendering) RenderPreview(current);
        }

        private (int First, int Second) Colors(Drag current) => current.Reverse
            ? (F.Secondary.ToArgb(), F.Primary.ToArgb()) : (F.Primary.ToArgb(), F.Secondary.ToArgb());

        private GradientPreview CreatePreview(Document doc) =>
            CanvasViewport.TryCreate(C.ClientRectangle, C.ImageRectangle(doc), doc.W, doc.H, 1_000_000,
                out var bounds, out var size) ? new GradientPreview(doc, bounds, size) : null;

        private bool IsCurrent(Drag current) => D == current.Document && D.Active == current.Layer;

        private async void RenderPreview(Drag current)
        {
            current.Rendering = true;
            var start = current.Start;
            var end = current.End;
            int mode = O.Grad, version = current.FrameVersion;
            var (first, second) = Colors(current);
            try
            {
                var frame = await Task.Run(() => current.Preview.Render(start, end, mode, first, second));
                if (drag != current || !IsCurrent(current))
                {
                    frame.Dispose();
                    return;
                }

                current.Frame?.Dispose();
                current.Frame = frame;
                C.Invalidate();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine(ex);
                current.Preview.Dispose();
                current.Preview = null;
            }
            finally
            {
                current.Rendering = false;
                if (drag != current) current.Preview?.Dispose();
                else if (current.Preview != null && current.FrameVersion != version && IsCurrent(current))
                    RenderPreview(current);
            }
        }

        internal bool DrawPreview(Graphics g, Rectangle image)
        {
            var current = drag;
            if (current?.Frame == null || current.Preview == null || !IsCurrent(current)) return false;
            g.DrawImage(current.Frame, CanvasViewport.Destination(image, current.Preview.Bounds,
                current.Document.W, current.Document.H));
            return true;
        }

        public override void Up(MouseEventArgs e, PointF p)
        {
            if (drag == null || e.Button != drag.Button) return;
            Move(e, p);
            CaptureLost();
            if (C.Capture) C.Capture = false;
        }

        public override void CaptureLost()
        {
            if (drag == null) return;
            drag.Button = MouseButtons.None;
        }

        internal bool Finish()
        {
            var current = drag;
            if (current == null) return false;
            bool valid = IsCurrent(current);
            var (first, second) = Colors(current);
            Cancel();
            if (valid) GradientRaster.Commit(current.Document, current.Start, current.End, O.Grad, first, second);
            return true;
        }

        internal void Cancel()
        {
            var current = drag;
            if (current == null) return;
            drag = null;
            current.Document.Changed -= Cancel;
            if (!current.Rendering) current.Preview?.Dispose();
            current.Frame?.Dispose();
            F.UpdateEditButtons();
            C.Capture = false;
            C.Invalidate();
        }

        public override void Overlay(Graphics g)
        {
            var current = drag;
            if (current == null || !IsCurrent(current)) return;
            var smoothing = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float unit = 1f / C.Zoom;
            using var outline = new Pen(Color.Black, 3 * unit);
            using var guide = new Pen(Color.White, unit);
            g.DrawLine(outline, current.Start, current.End);
            g.DrawLine(guide, current.Start, current.End);
            DrawHandle(current.Start);
            if (current.Start != current.End) DrawHandle(current.End);
            g.SmoothingMode = smoothing;

            void DrawHandle(PointF p)
            {
                float radius = 4f * unit;
                var handle = new RectangleF(p.X - radius, p.Y - radius, 2 * radius, 2 * radius);
                g.FillEllipse(Brushes.Black, handle);
                g.DrawEllipse(guide, handle);
            }
        }
    }

    abstract class Stroke : Tool
    {
        protected int[] bk; protected PointF last; protected Color col; bool on;
        protected Stroke(MainForm f, string n) : base(f, n) { Flags = "WA"; }
        public override void Down(MouseEventArgs e, PointF p) { on = true; bk = D.HasSel ? Px.Get(D.Active.Bmp) : null; last = p; col = Main(e); Dab(p, p); }
        public override void Move(MouseEventArgs e, PointF p) { if (!on) return; Dab(last, p); last = p; }
        public override void Up(MouseEventArgs e, PointF p) { if (!on) return; on = false; bk = null; D.Commit(Name); }
        protected abstract void Dab(PointF a, PointF b);
        protected void Done(PointF a, PointF b)
        {
            float r = O.Width + 4;
            if (bk != null)
                D.ClipRestore(bk, Rectangle.FromLTRB((int)(Math.Min(a.X, b.X) - r), (int)(Math.Min(a.Y, b.Y) - r), (int)(Math.Max(a.X, b.X) + r) + 1, (int)(Math.Max(a.Y, b.Y) + r) + 1));
            D.Touch(); C.Invalidate();
        }
        protected Graphics G()
        {
            var g = Graphics.FromImage(D.Active.Bmp); g.SmoothingMode = O.AA ? SmoothingMode.AntiAlias : SmoothingMode.None; g.PixelOffsetMode = PixelOffsetMode.Half; return g;
        }
    }

    class Pencil : Stroke
    {
        public Pencil(MainForm f) : base(f, "Pencil") { Flags = ""; }
        protected override void Dab(PointF a, PointF b)
        {
            using (var g = Graphics.FromImage(D.Active.Bmp))
            {
                g.SmoothingMode = SmoothingMode.None; var pa = Pt(a); var pb = Pt(b);
                if (pa == pb) using (var br = new SolidBrush(col)) g.FillRectangle(br, pa.X, pa.Y, 1, 1);
                else using (var pen = new Pen(col, 1)) g.DrawLine(pen, pa.X + 0.5f, pa.Y + 0.5f, pb.X + 0.5f, pb.Y + 0.5f);
            }
            Done(a, b);
        }
    }

    class CloneStamp : Stroke
    {
        PointF src, off; bool has; Bitmap snap;
        public CloneStamp(MainForm f) : base(f, "Clone Stamp") { }
        public override void Down(MouseEventArgs e, PointF p)
        {
            if ((Control.ModifierKeys & Keys.Control) != 0) { src = p; has = true; return; }
            if (!has) return; off = new PointF(src.X - p.X, src.Y - p.Y); snap = Px.Clone(D.Active.Bmp); base.Down(e, p);
        }
        public override void Up(MouseEventArgs e, PointF p) { base.Up(e, p); if (snap != null) { snap.Dispose(); snap = null; } }
        protected override void Dab(PointF a, PointF b)
        {
            if (snap == null) return;
            using (var g = G())
            {
                float r = Math.Max(0.5f, O.Width / 2), dist = (float)Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                int steps = Math.Max(1, (int)(dist / Math.Max(1f, r / 2)));
                for (int i = 1; i <= steps; i++)
                {
                    float t = i / (float)steps, qx = a.X + (b.X - a.X) * t, qy = a.Y + (b.Y - a.Y) * t; int s = (int)(2 * r) + 1;
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddEllipse(qx - r, qy - r, 2 * r, 2 * r); g.SetClip(gp);
                        g.DrawImage(snap, new Rectangle((int)(qx - r), (int)(qy - r), s, s), (int)(qx - r + off.X), (int)(qy - r + off.Y), s, s, GraphicsUnit.Pixel);
                        g.ResetClip();
                    }
                }
            }
            Done(a, b);
        }
        public override void Overlay(Graphics g)
        {
            if (!has) return; float r = 6 / C.Zoom;
            using (var pen = new Pen(Color.Red, 1f / C.Zoom)) { g.DrawLine(pen, src.X - r, src.Y, src.X + r, src.Y); g.DrawLine(pen, src.X, src.Y - r, src.X, src.Y + r); }
        }
    }

    class Picker : Tool
    {
        public Picker(MainForm f) : base(f, "Color Picker") { Flags = "I"; }
        void Pick(MouseEventArgs e, PointF p)
        {
            var q = Pt(p); if (q.X < 0 || q.Y < 0 || q.X >= D.W || q.Y >= D.H) return;
            var bmp = O.SampleImg ? D.Composite() : D.Active.Bmp; var c = bmp.GetPixel(q.X, q.Y);
            if (e.Button == MouseButtons.Right) F.Secondary = c; else F.Primary = c;
        }
        public override void Down(MouseEventArgs e, PointF p) { Pick(e, p); }
        public override void Move(MouseEventArgs e, PointF p) { Pick(e, p); }
    }

    class TextTool : Tool
    {
        public TextTool(MainForm f) : base(f, "Text") { Flags = "AX"; Cur = Cursors.IBeam; }
        public override void Down(MouseEventArgs e, PointF p) => F.StartText(p, e.Button);
    }

    class ShapeTool : Tool
    {
        private readonly int kind;
        public ShapeTool(MainForm f, string name, int kind) : base(f, name)
        {
            this.kind = kind;
            Flags = kind == 0 ? "WALC" : "WAFL";
        }
        public override void Down(MouseEventArgs e, PointF p) => F.StartShape(Name, kind, p, e.Button);
    }

    // ================================================================ OpenRaster (layered) format
    static class Ora
    {
        static readonly XNamespace EditorNamespace = "urn:paintclone:openraster";
        static readonly string[] Ops = { "svg:src-over", "svg:multiply", "svg:plus", "svg:color-burn", "svg:color-dodge", "svg:overlay", "svg:difference", "svg:src-over", "svg:lighten", "svg:darken", "svg:screen", "svg:src-over", "svg:src-over", "svg:src-over" };
        static void Put(ZipArchive z, string name, Bitmap b)
        {
            using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); ms.Position = 0; var e = z.CreateEntry(name); using (var s = e.Open()) ms.CopyTo(s); }
        }
        public static void Save(Document d, string path)
        {
            if (File.Exists(path)) File.Delete(path);
            using (var z = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("mimetype", CompressionLevel.NoCompression).Open(), new UTF8Encoding(false))) w.Write("image/openraster");
                var sb = new StringBuilder();
                sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><image xmlns:pc=\"" + EditorNamespace + "\" version=\"0.0.3\" w=\"" + d.W + "\" h=\"" + d.H + "\"><stack>");
                for (int i = d.Layers.Count - 1; i >= 0; i--)
                {
                    var l = d.Layers[i]; string src = "data/layer" + i + ".png"; Put(z, src, l.Bmp);
                    sb.Append("<layer name=\"" + SecurityElement.Escape(l.Name) + "\" src=\"" + src + "\" x=\"0\" y=\"0\" visibility=\"" + (l.Visible ? "visible" : "hidden") +
                        "\" opacity=\"" + l.Opacity.ToString(CultureInfo.InvariantCulture) + "\" composite-op=\"" + ((int)l.Blend < Ops.Length ? Ops[(int)l.Blend] : "svg:src-over") + "\"");
                    if (l.Blend is BlendMode.Negation or BlendMode.Xor || l.Blend >= BlendMode.Reflect) sb.Append(" pc:blend=\"" + l.Blend + "\"");
                    if (l.Settings != new LayerSettings())
                        sb.Append(" pc:settings=\"" + Convert.ToBase64String(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(l.Settings)) + "\"");
                    sb.Append("/>");
                }
                sb.Append("</stack></image>");
                using (var w = new StreamWriter(z.CreateEntry("stack.xml").Open(), new UTF8Encoding(false))) w.Write(sb.ToString());
                Put(z, "mergedimage.png", d.Composite());
                d.Timelapse.Write(z);
            }
        }
        private static bool ValidAdjustment(LiveAdjustment layer)
        {
            if (PluginHost.IsEffectKey(layer.Effect))
                return layer.Values != null && layer.Values.Length <= 12 && layer.Values.All(double.IsFinite);
            var effect = layer.Resolve();
            if (effect == null || effect.Ps.Length != layer.Values?.Length) return false;
            for (int i = 0; i < effect.Ps.Length; i++)
                if (!double.IsFinite(layer.Values[i]) || layer.Values[i] < effect.Ps[i].Min || layer.Values[i] > effect.Ps[i].Max)
                    return false;
            return true;
        }

        public static Document Load(string path)
        {
            using (var z = ZipFile.OpenRead(path))
            {
                XDocument xd; using (var s = z.GetEntry("stack.xml").Open()) xd = XDocument.Load(s);
                int w = (int)xd.Root.Attribute("w"), h = (int)xd.Root.Attribute("h"); var d = new Document(w, h);
                foreach (var el in xd.Root.Descendants("layer").Reverse())
                {
                    var bmp = Px.Make(w, h);
                    using (var s = z.GetEntry((string)el.Attribute("src")).Open()) using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms); ms.Position = 0;
                        using (var img = Image.FromStream(ms)) using (var g = Graphics.FromImage(bmp))
                            g.DrawImage(img, new Rectangle((int?)el.Attribute("x") ?? 0, (int?)el.Attribute("y") ?? 0, img.Width, img.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel);
                    }
                    var l = new Layer(bmp, (string)el.Attribute("name") ?? "Layer");
                    l.Visible = ((string)el.Attribute("visibility") ?? "visible") != "hidden";
                    float op; if (float.TryParse((string)el.Attribute("opacity"), NumberStyles.Float, CultureInfo.InvariantCulture, out op)) l.Opacity = op;
                    int bi = Array.IndexOf(Ops, (string)el.Attribute("composite-op")); if (bi > 0) l.Blend = (BlendMode)bi;
                    if (Enum.TryParse((string)el.Attribute(EditorNamespace + "blend"), out BlendMode custom) && Enum.IsDefined(custom))
                        l.Blend = custom;
                    var settings = (string)el.Attribute(EditorNamespace + "settings");
                    if (!string.IsNullOrEmpty(settings) && settings.Length <= 1_000_000)
                    {
                        try
                        {
                            l.Settings = System.Text.Json.JsonSerializer.Deserialize<LayerSettings>(Convert.FromBase64String(settings))
                                ?? new LayerSettings();
                            if (l.Settings.Adjustment is { } adjustment &&
                                !ValidAdjustment(adjustment)) l.Settings = l.Settings with { Adjustment = null };
                            if (l.Settings.LayerEffect is { } layerEffect &&
                                !ValidAdjustment(layerEffect)) l.Settings = l.Settings with { LayerEffect = null };
                        }
                        catch (FormatException) { }
                        catch (System.Text.Json.JsonException) { }
                    }
                    d.Layers.Add(l);
                }
                if (d.Layers.Count == 0) d.Layers.Add(new Layer(w, h, "Background"));
                d.Cur = d.Layers.Count - 1; d.Timelapse.Read(z);
                d.Commit("Open Image"); d.MarkSaved(); return d;
            }
        }
    }

    // ================================================================ main window
    partial class MainForm : DarkForm
    {
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == Canvas.HorizontalWheelMessage && Canvas is { IsHandleCreated: true } canvas &&
                canvas.ClientRectangle.Contains(canvas.PointToClient(Cursor.Position)) && canvas.OnHorizontalWheel(message.WParam))
                return;
            base.WndProc(ref message);
        }
        public Opts O = new Opts(); public Canvas Canvas; public Tool ActiveTool; public bool ShowGrid; public float AntPhase;
        Color primary = Color.Black, secondary = Color.White;
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color Primary { get { return primary; } set { primary = value; if (colors != null) colors.Sync(); if (HasCanvasEdit) Canvas.Invalidate(); (ActiveTool as GradTool)?.RefreshPreview(); } }
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public Color Secondary { get { return secondary; } set { secondary = value; if (colors != null) colors.Sync(); if (HasCanvasEdit) Canvas.Invalidate(); (ActiveTool as GradTool)?.RefreshPreview(); } }
        public Document Doc => tabs?.Selected?.Document;

        DocumentTabs tabs; ListBox layerList, histList; ColorPanel colors; ToolStripStatusLabel lblPos, lblSize, lblSel, lblZoom, lblTool;
        List<Tool> tools = new List<Tool>(); Dictionary<string, RadioButton> toolBtns = new Dictionary<string, RadioButton>();
        List<KeyValuePair<ToolStripItem, string>> optItems = new List<KeyValuePair<ToolStripItem, string>>(); ToolStripLabel optName;
        bool updating; System.Windows.Forms.Timer antTimer = new System.Windows.Forms.Timer { Interval = 120 };

        static readonly Dictionary<Keys, string[]> KeyMap = new Dictionary<Keys, string[]> {
            { Keys.S, new[] { "Rectangle Select", "Ellipse Select", "Lasso Select", "Magic Wand" } },
            { Keys.M, new[] { "Move Selected Pixels", "Move Selection" } }, { Keys.Z, new[] { "Zoom" } }, { Keys.H, new[] { "Pan" } },
            { Keys.F, new[] { "Paint Bucket" } }, { Keys.G, new[] { "Gradient" } }, { Keys.B, new[] { "Paintbrush" } }, { Keys.E, new[] { "Eraser" } },
            { Keys.P, new[] { "Pencil" } }, { Keys.K, new[] { "Clone Stamp" } }, { Keys.I, new[] { "Color Picker" } }, { Keys.T, new[] { "Text" } },
            { Keys.O, ShapeCanvasEdit.Names }, { Keys.C, new[] { "Recolor" } } };

        public MainForm(string[] args) : this(args, false) { }

        public MainForm(string[] args, bool enableAutomation)
        {
            Text = "GMPDT"; Width = 1390; Height = 880; MinimumSize = new Size(840, 620); StartPosition = FormStartPosition.CenterScreen; AllowDrop = true;
            using (var icon = typeof(MainForm).Assembly.GetManifestResourceStream("GMPDT.ico"))
                if (icon != null) Icon = new Icon(icon);
            Canvas = new Canvas(this) { Dock = DockStyle.Fill, AllowDrop = true };
            BuildTools(); BuildUI(); SetTool("Paintbrush");
            var quickMenuInput = new QuickEffectMenuInput(this);
            Application.AddMessageFilter(quickMenuInput);
            Disposed += (_, _) => Application.RemoveMessageFilter(quickMenuInput);
            DragEventHandler enterImage = (s, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
                e.Effect = DragDropEffects.Copy;
                if (paths.Any(path => IsKnownImageExt(path) || Path.GetExtension(path).Equals(".ora", StringComparison.OrdinalIgnoreCase)))
                    FocusImageDrop();
            };
            DragEventHandler dropImage = (s, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
                foreach (string folder in paths.Where(Directory.Exists)) DropPluginFolder(folder);
                var images = paths.Where(File.Exists).ToArray();
                if (images.Length > 0) DropImages(images, new Point(e.X, e.Y));
            };
            DragEnter += enterImage;
            Canvas.DragEnter += enterImage;
            DragDrop += dropImage;
            Canvas.DragDrop += dropImage;
            antTimer.Tick += (s, e) => { AntPhase = (AntPhase + 1) % 8; var d = Doc; if (d != null && d.HasSel) Canvas.Invalidate(); };
            antTimer.Start();
            Load += (_, _) => { if (enableAutomation) ToggleAutomation(true); };
            Shown += (s, e) =>
            {
                foreach (var path in args) OpenFile(path);
                if (Doc == null) AddDoc(new Document(800, 600, true));
                Canvas.Focus();
            };
            FormClosed += (s, e) =>
            {
                ToggleAutomation(false);
                CancelCanvasEdit();
                antTimer.Dispose();
                tips.Dispose();
                referenceWindow?.Close();
                O.TextFont.Dispose();
                foreach (var tab in tabs.ItemsList) tab.Document.Dispose();
            };
        }

        // ---------------------------------------------------------- UI construction
        void BuildTools()
        {
            tools.Add(new SelTool(this, "Rectangle Select", 0)); tools.Add(new SelTool(this, "Ellipse Select", 1)); tools.Add(new SelTool(this, "Lasso Select", 2));
            tools.Add(new Wand(this)); tools.Add(new MoveSel(this)); tools.Add(new MoveSelOnly(this)); tools.Add(new ZoomTool(this)); tools.Add(new PanTool(this));
            tools.Add(new Bucket(this)); tools.Add(new GradTool(this)); tools.Add(new PaintBrush(this, "Paintbrush", false)); tools.Add(new PaintBrush(this, "Eraser", true));
            tools.Add(new PaintBrush(this, "Recolor", false, true));
            tools.Add(new Pencil(this)); tools.Add(new Picker(this)); tools.Add(new PickLayerTool(this));
            tools.Add(new RetouchTool(this, "Smudge Brush", 0));
            tools.Add(new RetouchTool(this, "Blur Brush", 1));
            tools.Add(new RetouchTool(this, "Liquify Push", 2));
            tools.Add(new LassoPaint(this, false)); tools.Add(new LassoPaint(this, true));
            tools.Add(new EraserBucket(this)); tools.Add(new SelectionBrush(this)); tools.Add(new RulerAnchorTool(this)); tools.Add(new CloneStamp(this)); tools.Add(new TextTool(this));
            var shapeNames = ShapeCanvasEdit.Names;
            for (int i = 0; i < shapeNames.Length; i++) tools.Add(new ShapeTool(this, shapeNames[i], i));
        }

        ToolStripMenuItem M(string text, Keys k, Action a) { var m = new ToolStripMenuItem(text) { Image = EditorIcons.ForCommand(text) }; if (k != Keys.None) m.ShortcutKeys = k; m.Click += (s, e) => a(); return m; }
        ToolStripMenuItem Sub(string text, params ToolStripItem[] items) { var m = new ToolStripMenuItem(text);
            // Keep the top-level menu compact. Nested categories have their own icon.
            m.DropDown.Renderer = EditorTheme.Renderer; foreach (var item in items.OfType<ToolStripMenuItem>())
                item.Image ??= EditorIcons.ForCommand(item.Text);
            m.DropDownItems.AddRange(items); return m; }
        static ToolStripSeparator Sep() { return new ToolStripSeparator(); }
        const Keys C_ = Keys.Control, S_ = Keys.Shift;

        void BuildUI()
        {
            tabs = new DocumentTabs { Dock = DockStyle.Top, Height = 54 };
            tabs.SelectionChanged += () =>
            {
                CancelCanvasEdit();
                (ActiveTool as GradTool)?.Cancel();
                var tab = tabs.Selected;
                if (tab != null && tab.Zoom.HasValue)
                {
                    Canvas.Zoom = tab.Zoom.Value;
                    Canvas.Off = tab.Offset;
                }
                else Canvas.Fit(true);
                lblPos.Text = "";
                RefreshUI();
            };
            tabs.BeforeSelectionChanged += tab =>
            {
                tab.Zoom = Canvas.Zoom;
                tab.Offset = Canvas.Off;
            };
            tabs.CloseRequested += CloseTab;
            var host = new Panel { Dock = DockStyle.Fill };
            host.Controls.Add(Canvas);
            var brushes = CreateBrushBrowser();
            host.Controls.Add(new SidebarGrip(brushes, 160, 360, () => host.ClientSize.Width - 220));
            host.Controls.Add(brushes);
            host.Controls.Add(tabs);

            var left = new Panel { Dock = DockStyle.Left, Width = 100, AccessibleName = "tools sidebar", Padding = new Padding(6, 0, 6, 0) };
            var toolGrid = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(3, 5, 0, 0), AutoScroll = true };
            foreach (var tool in tools.Where(item => item is not ShapeTool || Array.IndexOf(ShapeCanvasEdit.Names, item.Name) < 5))
            {
                var button = new RadioButton
                {
                    Appearance = Appearance.Button, AccessibleName = tool.Name, Size = new Size(36, 33),
                    FlatStyle = FlatStyle.Flat, Margin = new Padding(2), Image = EditorIcons.Get(tool.Name),
                    ImageAlign = ContentAlignment.MiddleCenter
                };
                button.FlatAppearance.BorderSize = 0;
                button.Click += (s, e) => { SetTool(tool.Name); Canvas.Focus(); };
                tips.SetToolTip(button, tool.Name + HintFor(tool.Name));
                toolBtns[tool.Name] = button;
                toolGrid.Controls.Add(button);
            }
            left.Controls.Add(toolGrid);
            left.Controls.Add(Header("Tools"));

            var right = new Panel { Dock = DockStyle.Right, Width = 276, AccessibleName = "layers and colors sidebar", Padding = new Padding(1, 0, 0, 0), Tag = "workspace border" };
            var layerGroup = new Panel { Dock = DockStyle.Fill, AccessibleName = "Layers panel" };
            layerList = new ListBox { Dock = DockStyle.Fill, AccessibleName = "Layers", DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 49, IntegralHeight = false, BorderStyle = BorderStyle.None };
            layerList.DrawItem += DrawLayerItem;
            layerList.SelectedIndexChanged += (s, e) => { var d = Doc; if (!updating && d != null && layerList.SelectedIndex >= 0) { d.Cur = d.Layers.Count - 1 - layerList.SelectedIndex; layerList.Invalidate(); } };
            layerList.MouseDown += (s, e) =>
            {
                var d = Doc; int i = layerList.IndexFromPoint(e.Location); if (d == null || i < 0 || e.X > 26) return;
                var l = d.Layers[d.Layers.Count - 1 - i]; l.Visible = !l.Visible; d.Commit(l.Visible ? "Show Layer" : "Hide Layer", false);
            };
            layerList.DoubleClick += (s, e) => LayerProps();
            var layerBar = WorkspaceBar(DockStyle.Bottom);
            AddAction(layerBar, "Add New Layer", () => Doc?.AddLayer());
            AddAction(layerBar, "Delete Layer", () => Doc?.DeleteLayer());
            AddAction(layerBar, "Duplicate Layer", () => Doc?.DuplicateLayer());
            AddAction(layerBar, "Move Layer Up", () => Doc?.MoveLayer(1));
            AddAction(layerBar, "Move Layer Down", () => Doc?.MoveLayer(-1));
            AddAction(layerBar, "Merge Layer Down", () => Doc?.MergeDown());
            AddAction(layerBar, "Layer Properties", LayerProps);
            layerGroup.Controls.Add(layerList);
            layerGroup.Controls.Add(layerBar);
            layerGroup.Controls.Add(Header("Layers"));

            var histGroup = new Panel { Dock = DockStyle.Top, Height = 152, AccessibleName = "History panel" };
            histList = new ListBox { Dock = DockStyle.Fill, AccessibleName = "History", IntegralHeight = false, BorderStyle = BorderStyle.None, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 24 };
            histList.DrawItem += DrawHistoryItem;
            histList.SelectedIndexChanged += (s, e) => { var d = Doc; if (!updating && d != null && histList.SelectedIndex >= 0) d.Goto(histList.SelectedIndex); };
            histGroup.Controls.Add(histList);
            histGroup.Controls.Add(Header("History"));

            colors = new ColorPanel(this) { Dock = DockStyle.Fill };
            var colorGroup = new Panel { Dock = DockStyle.Bottom, Height = 273 };
            colorGroup.Controls.Add(colors);
            colorGroup.Controls.Add(Header("Colors"));
            right.Controls.Add(layerGroup);
            right.Controls.Add(histGroup);
            right.Controls.Add(colorGroup);

            var status = new StatusStrip { SizingGrip = true, Renderer = EditorTheme.Renderer };
            lblTool = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            lblSize = new ToolStripStatusLabel { Width = 86, AutoSize = false };
            lblPos = new ToolStripStatusLabel { Width = 88, AutoSize = false };
            lblSel = new ToolStripStatusLabel();
            lblZoom = new ToolStripStatusLabel { Width = 54, AutoSize = false };
            status.Items.AddRange(new ToolStripItem[] { lblTool, lblSel, lblSize, lblPos, lblZoom });
            AddAction(status, "Best Fit", () => Canvas.Fit(false));
            AddAction(status, "Zoom Out", () => ZoomCenter(0.8f));
            var zoomControl = new DarkSlider { Width = 94, AccessibleName = "Zoom" };
            zoomControl.ValueChanged += () =>
            {
                if (settingZoom || Doc == null) return;
                Canvas.ZoomAt((float)(0.02 * Math.Pow(3200, zoomControl.Value)), new PointF(Canvas.Width / 2f, Canvas.Height / 2f));
            };
            zoomSlider = zoomControl;
            status.Items.Add(new ToolStripControlHost(zoomControl) { AutoSize = false, Size = new Size(94, 22) });
            AddAction(status, "Zoom In", () => ZoomCenter(1.25f));

            // --- tool options bar
            var opt = WorkspaceBar(DockStyle.Top);
            optName = new ToolStripLabel { Font = new Font(Font, FontStyle.Bold) }; opt.Items.Add(optName); opt.Items.Add(new ToolStripSeparator());
            var wN = widthControl = Dlg.Num(4, 0.25m, 500);
            wN.DecimalPlaces = 2;
            wN.ValueChanged += (s, e) => { O.Width = (float)wN.Value; Canvas.Invalidate(); };
            wN.AccessibleName = "Brush width";
            AddOpt(opt, "W", new ToolStripLabel("Brush size")); AddOpt(opt, "W", new ToolStripControlHost(wN) { AutoSize = false, Width = 60 });
            var aa = antialiasOption = new ToolStripButton("Antialiasing", EditorIcons.Get("Antialiasing")) { CheckOnClick = true, Checked = true, DisplayStyle = ToolStripItemDisplayStyle.Image, AccessibleName = "Antialiasing" }; aa.Click += (s, e) => { O.AA = aa.Checked; Canvas.Invalidate(); }; AddOpt(opt, "A", aa);
            var fill = shapeFill = Combo(new[] { "Draw Shape Outline", "Draw Filled Shape", "Filled With Outline" }, 150, i => { O.Fill = i; Canvas.Invalidate(); }); AddOpt(opt, "F", fill);
            var tolN = Dlg.Num(50, 0, 100); tolN.ValueChanged += (s, e) => O.Tol = (int)tolN.Value;
            tolN.AccessibleName = "Tolerance";
            AddOpt(opt, "T", new ToolStripLabel("Tolerance:")); AddOpt(opt, "T", new ToolStripControlHost(tolN) { AutoSize = false, Width = 60 });
            AddOpt(opt, "T", Combo(new[] { "Contiguous", "Global" }, 90, i => O.Contig = i == 0));
            AddOpt(opt, "S", new ToolStripLabel("Mode:")); AddOpt(opt, "S", Combo(new[] { "Replace", "Union (+)", "Exclude (-)", "Intersect", "Invert (xor)" }, 100, i => O.Sel = (SelMode)i));
            AddOpt(opt, "G", Combo(new[] { "Linear", "Reflected", "Diamond", "Radial" }, 90, i => { O.Grad = i; (ActiveTool as GradTool)?.RefreshPreview(); }));
            AddOpt(opt, "I", Combo(new[] { "Layer sampling", "Image sampling" }, 110, i => O.SampleImg = i == 1));
            InitCanvasEdits(opt);
            AddBrushOptions(opt);
            var retouch = Dlg.Num(60, 0, 100);
            retouch.ValueChanged += (s, e) => O.Retouch = (int)retouch.Value;
            AddOpt(opt, "R", new ToolStripLabel("Strength %"));
            AddOpt(opt, "R", new ToolStripControlHost(retouch) { AutoSize = false, Width = 60 });
            AddTextAndShapeOptions(opt);

            var bar = WorkspaceBar(DockStyle.Top);
            AddAction(bar, "New", NewImage);
            AddAction(bar, "Open", OpenDlg);
            AddAction(bar, "Save", () => Save(false));
            bar.Items.Add(Sep());
            AddAction(bar, "Cut", Cut);
            AddAction(bar, "Copy", () => Copy(false));
            AddAction(bar, "Paste", () => Paste(0));
            bar.Items.Add(Sep());
            AddAction(bar, "Crop to Selection", () => Doc?.CropToSelection());
            AddAction(bar, "Deselect", Deselect);
            bar.Items.Add(Sep());
            undoButton = AddAction(bar, "Undo", () => Doc?.Undo());
            redoButton = AddAction(bar, "Redo", () => Doc?.Redo());

            var menu = new MenuStrip { Renderer = EditorTheme.Renderer, Padding = new Padding(6, 2, 6, 2) };
            var adj = Sub("Adjustments");
            foreach (var fx in Fx.Adjust) adj.DropDownItems.Add(EffectItem(fx, FxKey(fx.Name)));
            var efx = effectsMenu = Sub("Effects");
            repeatEffect = M("Repeat Last Effect", Keys.Control | Keys.F, RepeatEffect);
            efx.DropDownItems.Add(repeatEffect);
            efx.DropDownItems.Add(Sep());
            foreach (var section in Fx.Effects.GroupBy(fx => fx.Cat.Split('/')[0]).OrderBy(g => g.Key))
            {
                var category = Sub(section.Key);
                category.Image = EditorIcons.ForCategory(section.Key);
                foreach (var group in section.GroupBy(fx => fx.Cat))
                {
                    int slash = group.Key.IndexOf('/');
                    if (slash < 0)
                    {
                        foreach (var fx in group) category.DropDownItems.Add(EffectItem(fx, Keys.None));
                        continue;
                    }
                    string title = group.Key.Substring(slash + 1);
                    var subgroup = Sub(title);
                    subgroup.Image = EditorIcons.ForCategory(title);
                    foreach (var fx in group) subgroup.DropDownItems.Add(EffectItem(fx, Keys.None));
                    category.DropDownItems.Add(subgroup);
                }
                efx.DropDownItems.Add(category);
            }
            RebuildPluginMenus();
            var grid = M("Pixel Grid", Keys.Control | Keys.Oemtilde, () => { }); grid.CheckOnClick = true; grid.Click += (s, e) => { ShowGrid = grid.Checked; Canvas.Invalidate(); };
            var studio = M("Show Workspace Panels", Keys.F6, () => { });
            studio.Checked = true;
            studio.CheckOnClick = true;
            studio.Click += (s, e) => { left.Visible = right.Visible = studio.Checked; Canvas.Focus(); };
            menu.Items.AddRange(new ToolStripItem[] {
                Sub("File", M("New...", C_ | Keys.N, NewImage), M("Open...", C_ | Keys.O, OpenDlg), Sep(), M("Save", C_ | Keys.S, () => Save(false)), M("Save As...", C_ | S_ | Keys.S, () => Save(true)), Sep(), M("Close", C_ | Keys.W, () => { if (tabs.Selected != null) CloseTab(tabs.Selected); }), M("Exit", Keys.Alt | Keys.F4, Close)),
                Sub("Edit", M("Undo", C_ | Keys.Z, () => { if (Doc != null) Doc.Undo(); }), M("Redo", C_ | Keys.Y, () => { if (Doc != null) Doc.Redo(); }), Sep(),
                    M("Cut", C_ | Keys.X, Cut), M("Copy", C_ | Keys.C, () => Copy(false)), M("Copy Merged", C_ | S_ | Keys.C, () => Copy(true)),
                    PasteMenuItem(), M("Paste Into New Layer", C_ | S_ | Keys.V, () => Paste(1)), M("Paste Into New Image", C_ | Keys.Alt | Keys.V, () => Paste(2)), Sep(),
                    M("Erase Selection", Keys.Delete, () => PixelOp("Erase Selection", c => 0)), M("Fill Selection (Backspace)", Keys.None, () => PixelOp("Fill Selection", c => Primary.ToArgb())), Sep(),
                    M("Select All", C_ | Keys.A, () => { if (Doc != null) { Doc.SelectAll(); Doc.Commit("Select All", false, selectionOnly: true); } }), M("Deselect All", C_ | Keys.D, Deselect),
                    M("Invert Selection", C_ | Keys.I, () => { if (Doc != null) { Doc.InvertSelection(); Doc.Commit("Invert Selection", false, selectionOnly: true); } }), IllustrationSelection()),
                Sub("View", M("Zoom In", C_ | Keys.Oemplus, () => ZoomCenter(1.25f)), M("Zoom Out", C_ | Keys.OemMinus, () => ZoomCenter(0.8f)), M("Best Fit", C_ | Keys.B, () => Canvas.Fit(false)), M("Actual Size", C_ | Keys.D0, () => ZoomCenter(0)), Sep(), grid, studio, M("Theme…", Keys.None, () => ThemeSettings.Show(this)), M("Open Reference Image�", Keys.None, OpenReferenceImage), RulerMenu()),
                Sub("Image", M("Crop to Selection", C_ | S_ | Keys.X, () => { if (Doc != null) Doc.CropToSelection(); }), M("Resize...", C_ | Keys.R, ResizeDlg), M("Canvas Size...", C_ | S_ | Keys.R, CanvasDlg), Sep(),
                    M("Flip Horizontal", Keys.None, () => { if (Doc != null) Doc.FlipImage(true); }), M("Flip Vertical", Keys.None, () => { if (Doc != null) Doc.FlipImage(false); }),
                    M("Rotate 90° Left", C_ | Keys.H, () => { if (Doc != null) Doc.Rotate(270); }), M("Rotate 90° Right", C_ | Keys.J, () => { if (Doc != null) Doc.Rotate(90); }), M("Rotate 180°", C_ | Keys.K, () => { if (Doc != null) Doc.Rotate(180); }), Sep(),
                    M("Flatten", C_ | S_ | Keys.F, () => { if (Doc != null) Doc.Flatten(); })),
                Sub("Layers", M("Add New Layer", C_ | S_ | Keys.N, () => { if (Doc != null) Doc.AddLayer(); }), M("Delete Layer", C_ | S_ | Keys.Delete, () => { if (Doc != null) Doc.DeleteLayer(); }), M("Duplicate Layer", C_ | S_ | Keys.D, () => { if (Doc != null) Doc.DuplicateLayer(); }),
                    M("Merge Layer Down", C_ | Keys.M, () => { if (Doc != null) Doc.MergeDown(); }), M("Import From File...", Keys.None, ImportLayer), Sep(),
                    M("Flip Layer Horizontal", Keys.None, () => { if (Doc != null) Doc.FlipLayer(true); }), M("Flip Layer Vertical", Keys.None, () => { if (Doc != null) Doc.FlipLayer(false); }), Sep(),
                    M("Move Layer Up", Keys.None, () => { if (Doc != null) Doc.MoveLayer(1); }), M("Move Layer Down", Keys.None, () => { if (Doc != null) Doc.MoveLayer(-1); }), M("Layer Properties...", Keys.F4, LayerProps), AdvancedLayers(),
                    M("Mesh Warp", Keys.None, () => StartWarp(false)), M("Perspective Warp", Keys.None, () => StartWarp(true))),
                adj, efx, StudioMenu(),
                Sub("Automation", automationToggle = new ToolStripMenuItem("Enable local MCP control")
                {
                    CheckOnClick = true
                }),
                Sub("Help", M("About", Keys.F1, () => ShowInfo("About GMPDT", "GMPDT (Graphical Manipulation, Paint and Drawing tool) is a layered raster editor. Use OpenRaster (.ora) to save editable layers and Effects to preview changes on the active layer.")))
            });

            Controls.Add(host);
            int BrushWidth() => brushes.Visible ? brushes.Width + 7 : 0;
            Controls.Add(new SidebarGrip(left, 55, 225, () => ClientSize.Width - right.Width - BrushWidth() - 205));
            Controls.Add(left);
            Controls.Add(new SidebarGrip(right, 220, 520, () => ClientSize.Width - left.Width - BrushWidth() - 205));
            Controls.Add(right);
            Controls.Add(status);
            Controls.Add(opt);
            Controls.Add(bar);
            Controls.Add(menu);
            automationToggle.Click += (s, e) => ToggleAutomation(automationToggle.Checked);
            MainMenuStrip = menu;
            EditorTheme.Style(this);
            colors.Sync();
        }

        static string HintFor(string name)
        {
            foreach (var kv in KeyMap) foreach (var n in kv.Value) if (n == name) return "  (" + kv.Key + ")";
            return "";
        }

        Label Header(string text) => new Label
        {
            Text = text, Dock = DockStyle.Top, Height = 29, Padding = new Padding(9, 0, 0, 0),
            TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold), Tag = "header"
        };
        void AddOpt(ToolStrip ts, string flag, ToolStripItem it) { ts.Items.Add(it); optItems.Add(new KeyValuePair<ToolStripItem, string>(it, flag)); }
        ToolStripComboBox Combo(string[] items, int w, Action<int> onSel)
        {
            var c = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = w }; c.Items.AddRange(items); c.SelectedIndex = 0;
            c.SelectedIndexChanged += (s, e) => onSel(c.SelectedIndex); return c;
        }
        static Keys FxKey(string n) { return n == "Invert Colors" ? (C_ | S_ | Keys.I) : n == "Black and White" ? (C_ | S_ | Keys.G) : n == "Sepia" ? (C_ | S_ | Keys.E) : Keys.None; }
        public void PickFont()
        {
            using var fd = new FontDialog { Font = O.TextFont };
            if (fd.ShowDialog(this) != DialogResult.OK) return;
            SetTextFont((Font)fd.Font.Clone());
        }

        // ---------------------------------------------------------- tool handling
        public void SetTool(string name)
        {
            var t = tools.First(x => x.Name == name);
            if (ActiveTool != t)
            {
                FinishPendingOperation();
                ActiveTool?.CaptureLost();
            }
            ActiveTool = t;
            SyncBrushBrowser();
            if (toolBtns.TryGetValue(name, out var button)) button.Checked = true;
            else if (t is ShapeTool) toolBtns["Rectangle"].Checked = true;
            SyncShapeSelector(name); Canvas.Cursor = t.Cur;
            optName.Text = t.Name; optName.Image = EditorIcons.Get(t.Name); lblTool.Text = t.Name;
            foreach (var kv in optItems) kv.Key.Visible = t.Flags.Contains(kv.Value);
            Canvas.Invalidate();
        }

        public void ToolKey(KeyEventArgs e)
        {
            if ((e.KeyCode == Keys.OemOpenBrackets || e.KeyCode == Keys.OemCloseBrackets) &&
                ActiveTool.Flags.Contains("W"))
            {
                decimal delta = e.Control ? 5 : 1;
                if (e.KeyCode == Keys.OemOpenBrackets) delta = -delta;
                widthControl.Value = Math.Clamp(widthControl.Value + delta, widthControl.Minimum, widthControl.Maximum);
                e.Handled = true;
                return;
            }

            if (e.KeyCode == Keys.Back && e.Modifiers == Keys.None) { PixelOp("Fill Selection", c => Primary.ToArgb()); e.Handled = true; return; }
            string[] g; if (e.Modifiers != Keys.None || !KeyMap.TryGetValue(e.KeyCode, out g)) return;
            int i = Array.IndexOf(g, ActiveTool.Name); SetTool(g[(i + 1) % g.Length]); e.Handled = true;
        }

        // ---------------------------------------------------------- documents
        public void AddDoc(Document d)
        {
            d.Changed += () => { if (d == Doc) RefreshUI(); };
            tabs.Add(d);
        }

        void CloseTab(DocumentTab tab)
        {
            if (tab == null) return;
            if (tab == tabs.Selected) FinishPendingOperation();
            var d = tab.Document;
            if (d.Dirty)
            {
                var r = ConfirmSave(d.Name);
                if (r == DialogResult.Cancel) return; if (r == DialogResult.Yes) { tabs.Select(tab); if (!Save(false)) return; }
            }
            tabs.Remove(tab); d.Dispose(); RefreshUI();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            FinishPendingOperation();
            foreach (var tab in tabs.ItemsList.ToArray())
            {
                var d = tab.Document; if (!d.Dirty) continue;
                tabs.Select(tab); var r = ConfirmSave(d.Name);
                if (r == DialogResult.Cancel || (r == DialogResult.Yes && !Save(false))) { e.Cancel = true; return; }
            }
            base.OnFormClosing(e);
        }

        public void RefreshUI()
        {
            updating = true;
            var d = Doc; layerList.Items.Clear(); histList.Items.Clear();
            if (d != null)
            {
                for (int i = d.Layers.Count - 1; i >= 0; i--) layerList.Items.Add(LayerCaption(d.Layers[i]));
                layerList.SelectedIndex = d.Layers.Count - 1 - d.Cur;
                foreach (var h in d.Hist) histList.Items.Add(h.Name);
                histList.SelectedIndex = d.HI; Text = d.Name + (d.Dirty ? "*" : "") + " - GMPDT";
                tabs.UpdateThumbnail();
                histList.TopIndex = Math.Max(0, d.HI - Math.Max(1, histList.ClientSize.Height / histList.ItemHeight) + 1);
            }
            else Text = "GMPDT";
            undoButton.Enabled = d != null && d.HI > 0;
            redoButton.Enabled = d != null && d.HI + 1 < d.Hist.Count;
            repeatEffect.Enabled = d != null && lastEffect != null;
            updating = false; UpdateStatus(); Canvas.ClampOff(); Canvas.Invalidate(); layerList.Invalidate();
        }

        public void UpdateStatus()
        {
            var d = Doc; lblSize.Text = d == null ? "" : d.W + " x " + d.H; lblZoom.Text = d == null ? "" : Math.Round(Canvas.Zoom * 100) + "%";
            settingZoom = true;
            zoomSlider.Enabled = d != null;
            zoomSlider.Value = Math.Log(Canvas.Zoom / 0.02) / Math.Log(3200);
            settingZoom = false;
            if (d != null && d.HasSel) { var r = d.SelBounds(); lblSel.Text = "Selection: " + r.Width + " x " + r.Height; } else lblSel.Text = "";
        }
        public void SetPos(PointF p) { lblPos.Text = (int)Math.Floor(p.X) + ", " + (int)Math.Floor(p.Y); }
        void ZoomCenter(float f) { Canvas.ZoomAt(f == 0 ? 1f : Canvas.Zoom * f, new PointF(Canvas.Width / 2f, Canvas.Height / 2f)); }

        void DrawLayerItem(object s, DrawItemEventArgs e)
        {
            var d = Doc;
            if (d == null || e.Index < 0 || e.Index >= d.Layers.Count) return;
            var layer = d.Layers[d.Layers.Count - 1 - e.Index];
            var g = e.Graphics;
            var b = e.Bounds;
            DrawRow(g, b, e.State);
            var eye = EditorIcons.Get(layer.Visible ? "Visible" : "Hidden");
            g.DrawImage(eye, new Rectangle(b.X + 5, b.Y + 15, 18, 18));
            var thumbnail = new Rectangle(b.X + 30, b.Y + 5, 49, 39);
            EditorTheme.DrawThumbnail(g, layer.Bmp, thumbnail);
            var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, layer.Name, e.Font, new Rectangle(b.X + 87, b.Y + 3, Math.Max(1, b.Width - 93), 24), EditorTheme.Text, flags);
            g.DrawImage(EditorIcons.ForBlend(layer.Blend), new Rectangle(b.X + 87, b.Y + 27, 14, 14));
            TextRenderer.DrawText(g, $"{layer.Blend} · {layer.Opacity:P0}", e.Font, new Rectangle(b.X + 104, b.Y + 24, Math.Max(1, b.Width - 110), 20), EditorTheme.Muted, flags);
            e.DrawFocusRectangle();
        }

        // ---------------------------------------------------------- file IO
        void OpenDlg()
        {
            using (var od = new OpenFileDialog { Multiselect = true, Filter = ImageCodecs.OpenFilter })
                if (od.ShowDialog(this) == DialogResult.OK) foreach (var f in od.FileNames) OpenFile(f);
        }

        Bitmap LoadBitmap(string path) => ImageCodecs.Load(path);

        private Document OpenDocument(string path)
        {
            var doc = path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase)
                ? Ora.Load(path) : new Document(LoadBitmap(path), Path.GetFileName(path));
            doc.FilePath = path;
            doc.Name = Path.GetFileName(path);
            return doc;
        }

        public void OpenFile(string path)
        {
            try { AddDoc(OpenDocument(path)); }
            catch (Exception ex) { ShowInfo("Could not open file", ex.Message); }
        }

        bool Save(bool saveAs)
        {
            var doc = Doc;
            if (doc == null) return false;
            string path = doc.FilePath;
            bool Layered(string filename) => string.Equals(Path.GetExtension(filename), ".ora", StringComparison.OrdinalIgnoreCase);
            if (saveAs || path == null || (!Layered(path) && !ImageCodecs.CanSave(Path.GetExtension(path))) || (doc.Layers.Count > 1 && !Layered(path)))
            {
                using var picker = new SaveFileDialog
                {
                    InitialDirectory = PlatformPaths.Pictures, Filter = ImageCodecs.SaveFilter,
                    FileName = Path.GetFileNameWithoutExtension(doc.Name),
                    FilterIndex = doc.Layers.Count > 1 || Layered(path) ? 1 : 2
                };
                if (picker.ShowDialog(this) != DialogResult.OK) return false;
                path = picker.FileName;
            }
            bool export = !Layered(path) && doc.Layers.Count > 1;
            if (!Layered(path) && !ImageCodecs.CanSave(Path.GetExtension(path)))
            {
                ShowInfo("Unsupported file format", "Choose an OpenRaster file or an image format listed in Save As.");
                return false;
            }
            if (export)
            {
                var decision = Ask("Export flattened copy",
                    "This file format combines the visible layers. Export a flattened copy and keep editing the layered document?",
                    "Export", "Use .ora");
                if (decision == DialogResult.Cancel) return false;
                if (decision == DialogResult.No)
                {
                    using var layered = new SaveFileDialog
                    {
                        InitialDirectory = PlatformPaths.Pictures, Filter = "Layered image (OpenRaster)|*.ora",
                        FileName = Path.GetFileNameWithoutExtension(doc.Name)
                    };
                    if (layered.ShowDialog(this) != DialogResult.OK) return false;
                    path = Path.ChangeExtension(layered.FileName, ".ora");
                    export = false;
                }
            }

            string staging = null;
            try
            {
                path = Path.GetFullPath(path);
                staging = Path.Combine(Path.GetDirectoryName(path), $".paintclone-{Guid.NewGuid():N}.tmp");
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if (extension == ".ora") Ora.Save(doc, staging);
                else ImageCodecs.Save(doc.Composite(), staging, extension);
                File.Move(staging, path, overwrite: true);
                if (export) return false;
                doc.FilePath = path;
                doc.Name = Path.GetFileName(path);
                doc.MarkSaved();
                RefreshUI();
                return true;
            }
            catch (Exception ex) { ShowInfo("Could not save", ex.Message); return false; }
            finally
            {
                if (staging != null && File.Exists(staging))
                    try { File.Delete(staging); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        static bool IsKnownImageExt(string path) => ImageCodecs.CanOpen(path);

        void ImportLayer()
        {
            var d = Doc; if (d == null) return;
            using (var od = new OpenFileDialog { Filter = ImageCodecs.ImportFilter })
            {
                if (od.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    if (HasCanvasEdit) FinishCanvasEdit();
                    PlaceBitmap(LoadBitmap(od.FileName), Path.GetFileNameWithoutExtension(od.FileName), true, PointF.Empty);
                }
                catch (Exception ex) { ShowInfo("Could not import layer", ex.Message); }
            }
        }

        void NewImage()
        {
            var w = Dlg.Num(800, 1, 20000); var h = Dlg.Num(600, 1, 20000);
            var bg = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; bg.Items.AddRange(new object[] { "White", "Transparent" }); bg.SelectedIndex = 0;
            using var dialog = Dlg.Create("New Image", ("Width", w), ("Height", h), ("Background", bg));
            Document created = null;
            dialog.FormClosing += (_, args) =>
            {
                if (dialog.DialogResult != DialogResult.OK) return;
                try { created = new Document((int)w.Value, (int)h.Value, bg.SelectedIndex == 0); }
                catch (InvalidOperationException error)
                {
                    args.Cancel = true;
                    dialog.DialogResult = DialogResult.None;
                    MessageBox.Show(dialog, error.Message, "Could not create image", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            };
            if (dialog.ShowDialog(this) == DialogResult.OK && created != null) AddDoc(created);
        }

        void ResizeDlg()
        {
            var d = Doc; if (d == null) return; var w = Dlg.Num(d.W, 1, 20000); var h = Dlg.Num(d.H, 1, 20000); var keep = new CheckBox { Text = "Maintain aspect ratio", Checked = true }; bool busy = false;
            w.ValueChanged += (s, e) => { if (keep.Checked && !busy) { busy = true; h.Value = Math.Max(1, Math.Min(20000, Math.Round(w.Value * d.H / d.W))); busy = false; } };
            h.ValueChanged += (s, e) => { if (keep.Checked && !busy) { busy = true; w.Value = Math.Max(1, Math.Min(20000, Math.Round(h.Value * d.W / d.H))); busy = false; } };
            var sampling = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Image resampling" };
            sampling.Items.AddRange(ImageResampling.Names);
            sampling.SelectedIndex = 0;
            if (Dlg.Show(this, "Resize", ("Width", w), ("Height", h), ("Resampling", sampling), ("", keep)))
            { d.Resize((int)w.Value, (int)h.Value, ImageResampling.At(sampling.SelectedIndex)); Canvas.Fit(true); }
        }

        void CanvasDlg()
        {
            var d = Doc; if (d == null) return; var w = Dlg.Num(d.W, 1, 20000); var h = Dlg.Num(d.H, 1, 20000);
            var an = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; an.Items.AddRange(new object[] { "Top Left", "Top", "Top Right", "Left", "Center", "Right", "Bottom Left", "Bottom", "Bottom Right" }); an.SelectedIndex = 4;
            if (Dlg.Show(this, "Canvas Size", ("Width", w), ("Height", h), ("Anchor", an))) { d.CanvasSize((int)w.Value, (int)h.Value, an.SelectedIndex % 3, an.SelectedIndex / 3); Canvas.Fit(true); }
        }

        void LayerProps()
        {
            var d = Doc; if (d == null) return; var l = d.Active;
            var name = new TextBox { Text = l.Name }; var vis = new CheckBox { Text = "Visible", Checked = l.Visible };
            var op = Dlg.Num((decimal)Math.Round(l.Opacity * 100), 0, 100);
            var bl = new BlendModePicker(l.Blend);
            var originalBlend = l.Blend;
            bl.SelectedIndexChanged += (_, _) =>
            {
                if (bl.SelectedIndex < 0) return;
                l.Blend = (BlendMode)bl.SelectedIndex;
                d.InvalidateComposite();
                Canvas.Invalidate();
                layerList.Invalidate();
            };
            if (Dlg.Show(this, "Layer Properties", ("Name", name), ("", vis), ("Opacity", op), ("Blend mode", bl)))
            { l.Name = name.Text; l.Visible = vis.Checked; l.Opacity = (float)op.Value / 100f; l.Blend = (BlendMode)bl.SelectedIndex; d.Commit("Layer Properties", false); }
            else
            {
                l.Blend = originalBlend;
                d.InvalidateComposite();
                Canvas.Invalidate();
                layerList.Invalidate();
            }
        }

        void RunEffect(Effect effect, double[] repeatValues = null, bool quick = false)
        {
            var doc = Doc;
            if (doc == null) return;
            if (effect.Special == "Random") { RunRandomEffect(); return; }
            if (effect.Special == "Meme") { RunMemeMaker(); return; }
            if (effect.Special == "PasteAlpha") { RunPasteAlpha(); return; }
            if (effect.Special == "ApplyMask") { RunApplyMask(); return; }
            FinishPendingOperation();
            var layer = doc.Active;
            if (layer.Settings.Adjustment != null)
            {
                ShowInfo("Adjustment layer", "Edit this layer using Edit Adjustment Layer, or choose a raster layer.");
                return;
            }
            int width = doc.W, height = doc.H;
            var source = Px.Get(layer.Bmp);
            var mask = doc.Mask;
            double[] defaults = repeatValues ?? effect.Ps.Select(p => EffectParameter(p).Def).ToArray();

            void Apply(int[] result)
            {
                Px.Set(layer.Bmp, result);
                doc.Touch();
                Canvas.Invalidate();
            }

            void Commit(double[] values)
            {
                lastEffect = effect;
                lastEffectValues = values;
                repeatEffect.Text = "Repeat " + effect.Name;
                doc.Commit(effect.Name);
                if (!quick) Canvas.Focus();
            }

            int[] Render(double[] values, CancellationToken cancellation = default)
            {
                var result = Fx.RenderEffect(effect, source, width, height, values, mask, cancellation);
                if (layer.Settings.AlphaLock)
                    for (int i = 0; i < result.Length; i++) result[i] = Px.WithOriginalAlpha(source[i], result[i]);
                return result;
            }

            if (quick || (effect.Ps.Length == 0 && effect.PluginEffectId == null) || repeatValues != null)
            {
                try { Apply(Render(defaults)); Commit(defaults); }
                catch (Exception ex) { ShowInfo("Effect failed", ex.Message); }
                return;
            }

            var sliders = effect.Ps.Select(p => new SliderRow(EffectParameter(p))).ToArray();
            var rows = sliders.Select(slider => (slider.P.Name, (Control)slider)).ToList();
            if (effect.Description != null)
                rows.Insert(0, ("", new Label { Text = effect.Description, Width = 285, MaximumSize = new Size(285, 0), AutoSize = true }));
            var progress = new Label { Text = "Rendering preview…", Height = 20 };
            rows.Add(("", progress));
            using var dialog = Dlg.Create(effect.Name, rows.ToArray());
            dialog.StartPosition = FormStartPosition.Manual;
            var screen = Screen.FromControl(this).WorkingArea;
            dialog.Location = new Point(
                Math.Max(screen.Left, Math.Min(Right - dialog.Width - 24, screen.Right - dialog.Width)),
                Math.Max(screen.Top, Math.Min(Top + 135, screen.Bottom - dialog.Height)));
            var accept = (Button)dialog.AcceptButton;
            accept.Enabled = false;
            using var timer = new System.Windows.Forms.Timer { Interval = 33 };
            CancellationTokenSource activePreview = null;
            bool closed = false, previewApplied = false;
            int version = 0;
            double[] rendered = null;

            async Task Preview()
            {
                if (closed) return;
                if (activePreview != null)
                {
                    activePreview.Cancel();
                    return;
                }
                using var cancellation = new CancellationTokenSource();
                activePreview = cancellation;
                int requested = version;
                var values = sliders.Select(slider => slider.Value).ToArray();
                try
                {
                    var result = await Task.Run(() => Render(values, cancellation.Token), cancellation.Token);
                    if (closed || requested != version) return;
                    Apply(result);
                    previewApplied = true;
                    rendered = values;
                    progress.Text = "Preview applied to canvas";
                    accept.Enabled = true;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                }
                catch (Exception ex)
                {
                    if (!closed && requested == version)
                    {
                        progress.Text = "Preview failed";
                        progress.AccessibleDescription = ex.Message;
                    }
                }
                finally
                {
                    activePreview = null;
                    if (!closed && requested != version && !timer.Enabled)
                        timer.Start();
                }
            }

            foreach (var slider in sliders) slider.Changed += () =>
            {
                version++;
                accept.Enabled = false;
                progress.Text = "Rendering preview…";
                timer.Stop();
                timer.Start();
            };
            timer.Tick += async (s, e) => { timer.Stop(); await Preview(); };
            dialog.Shown += async (s, e) => await Preview();
            var decision = dialog.ShowDialog(this);
            closed = true;
            timer.Stop();
            activePreview?.Cancel();
            if (decision == DialogResult.OK && rendered != null) Commit(rendered);
            else if (previewApplied) Apply(source);
        }

        void RunRandomEffect()
        {
            var choices = Fx.Effects.Where(f => f.Special == null && f.Name != "Random Effect").ToArray();
            RunEffect(choices[Random.Shared.Next(choices.Length)]);
        }

        void RunMemeMaker()
        {
            var d = Doc; if (d == null) return;
            var top = new TextBox { Text = "TOP TEXT", Width = 300 };
            var bottom = new TextBox { Text = "BOTTOM TEXT", Width = 300 };
            var size = Dlg.Num(48, 8, 200); var stroke = Dlg.Num(4, 0, 20);
            if (!Dlg.Show(this, "Meme Maker", ("Top caption", top), ("Bottom caption", bottom), ("Font size", size), ("Outline width", stroke))) return;
            if (string.IsNullOrWhiteSpace(top.Text) && string.IsNullOrWhiteSpace(bottom.Text)) { ShowInfo("Meme Maker", "Enter at least one caption."); return; }
            try
            {
                var source = Px.Get(d.Active.Bmp);
                var result = Fx.AddMemeText(source, d.W, d.H, top.Text, bottom.Text, (double)size.Value, (double)stroke.Value);
                CommitSpecialEffect(d, "Meme Maker", source, result);
            }
            catch (Exception ex) { ShowInfo("Effect failed", ex.Message); }
        }

        void RunPasteAlpha()
        {
            var d = Doc; if (d == null) return;
            using var clipboard = ClipImage();
            if (clipboard == null) { ShowInfo("Paste Alpha", "Copy an image to the clipboard first."); return; }
            int x = (d.W - clipboard.Width) / 2, y = (d.H - clipboard.Height) / 2;
            var ox = Dlg.Num(x, -20000, 20000); var oy = Dlg.Num(y, -20000, 20000);
            var fit = new CheckBox { Text = "Stretch to canvas", Checked = false }; var invert = new CheckBox { Text = "Invert alpha", Checked = false };
            if (!Dlg.Show(this, "Paste Alpha", ("Offset X", ox), ("Offset Y", oy), ("", fit), ("", invert))) return;
            try
            {
                var source = Px.Get(d.Active.Bmp);
                int[] pasted;
                int pw, ph, px, py;
                if (fit.Checked)
                {
                    pasted = Fx.ResizePixels(Px.Get(clipboard), clipboard.Width, clipboard.Height, d.W, d.H);
                    pw = d.W; ph = d.H; px = 0; py = 0;
                }
                else { pasted = Px.Get(clipboard); pw = clipboard.Width; ph = clipboard.Height; px = (int)ox.Value; py = (int)oy.Value; }
                CommitSpecialEffect(d, "Paste Alpha", source, Fx.PasteAlpha(source, pasted, d.W, d.H, pw, ph, px, py, invert.Checked));
            }
            catch (Exception ex) { ShowInfo("Effect failed", ex.Message); }
        }

        void RunApplyMask()
        {
            var d = Doc; if (d == null) return;
            var sourceMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
            sourceMode.Items.AddRange(new object[] { "Active selection", "Layer luminance", "Layer alpha" });
            sourceMode.SelectedIndex = d.Mask == null ? 1 : 0;
            var threshold = Dlg.Num(128, 0, 255); var softness = Dlg.Num(0, 0, 40); var invert = new CheckBox { Text = "Invert mask", Checked = false };
            if (!Dlg.Show(this, "Apply Mask", ("Mask source", sourceMode), ("Threshold", threshold), ("Softness", softness), ("", invert))) return;
            if (sourceMode.SelectedIndex == 0 && d.Mask == null) { ShowInfo("Apply Mask", "Create a selection or choose another mask source."); return; }
            try
            {
                var source = Px.Get(d.Active.Bmp); var mask = new byte[source.Length];
                for (int i = 0; i < mask.Length; i++)
                {
                    int c = source[i];
                    mask[i] = sourceMode.SelectedIndex switch
                    {
                        0 => d.Mask[i],
                        1 => (byte)Math.Clamp((int)Math.Round(.299 * ((c >> 16) & 255) + .587 * ((c >> 8) & 255) + .114 * (c & 255)), 0, 255),
                        _ => (byte)((c >> 24) & 255)
                    };
                }
                var result = Fx.ApplySelectionMask(source, d.W, d.H, mask, (double)threshold.Value, (double)softness.Value, invert.Checked);
                Px.Set(d.Active.Bmp, result); d.Touch(); d.Commit("Apply Mask"); Canvas.Invalidate(); Canvas.Focus();
            }
            catch (Exception ex) { ShowInfo("Effect failed", ex.Message); }
        }

        void CommitSpecialEffect(Document d, string name, int[] source, int[] result)
        {
            if (d.Mask != null)
                for (int i = 0; i < result.Length; i++)
                    if (d.Mask[i] != 255) result[i] = Px.Lerp(source[i], result[i], d.Mask[i]);
            Px.Set(d.Active.Bmp, result); d.Touch(); d.Commit(name); Canvas.Invalidate(); Canvas.Focus();
        }

        // ---------------------------------------------------------- edit operations
        void Deselect() { var d = Doc; if (d != null && d.HasSel) { d.Mask = null; d.Commit("Deselect All", false, selectionOnly: true); } }

        void PixelOp(string name, Func<int, int> f)
        {
            var d = Doc; if (d == null) return; var bk = Px.Get(d.Active.Bmp); var res = new int[bk.Length];
            for (int i = 0; i < bk.Length; i++) { int m = d.Mask == null ? 255 : d.Mask[i]; res[i] = m == 0 ? bk[i] : Px.Lerp(bk[i], f(bk[i]), m); }
            Px.Set(d.Active.Bmp, res); d.Touch(); d.Commit(name);
        }

        Bitmap GrabSel(bool merged)
        {
            var d = Doc; if (d == null) return null; var src = Px.Get(merged ? d.Composite() : d.Active.Bmp);
            var r = d.SelBounds(); if (r.IsEmpty) return null; var o = new int[r.Width * r.Height];
            for (int y = 0; y < r.Height; y++) for (int x = 0; x < r.Width; x++)
                {
                    int i = (r.Y + y) * d.W + r.X + x, m = d.Mask == null ? 255 : d.Mask[i], c = src[i];
                    o[y * r.Width + x] = m == 255 ? c : (c & 0xFFFFFF) | ((((c >> 24) & 255) * m / 255) << 24);
                }
            var b = Px.Make(r.Width, r.Height); Px.Set(b, o); return b;
        }

        bool Copy(bool merged)
        {
            using (var b = GrabSel(merged))
            {
                if (b == null) return false;
                var data = new DataObject();
                data.SetData(DataFormats.Bitmap, b);
                using var png = new MemoryStream();
                b.Save(png, ImageFormat.Png);
                png.Position = 0;
                data.SetData("PNG", false, png);
                try { Clipboard.SetDataObject(data, true, 5, 50); return true; }
                catch (System.Runtime.InteropServices.ExternalException) { ShowInfo("Clipboard busy", "The clipboard is unavailable. Try again in a moment."); return false; }
            }
        }

        Bitmap ClipImage()
        {
            try { return WindowsImageClipboard.Read(); }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                ShowInfo("Clipboard busy", "Try pasting again in a moment.");
                return null;
            }
        }

        void Paste(int mode)
        {
            var bmp = ClipImage(); if (bmp == null) return;
            if (mode == 2 || Doc == null) { AddDoc(new Document(bmp, "Pasted Image")); return; }
            var d = Doc;
            var tl = Canvas.ToImg(Point.Empty);
            var position = new PointF(Math.Clamp(tl.X, 0, d.W - 1), Math.Clamp(tl.Y, 0, d.H - 1));
            FinishPendingOperation();
            PlaceBitmap(bmp, "Pasted image", mode == 1, position);
        }
    }
}


