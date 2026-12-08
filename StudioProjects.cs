using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using QRCoder;

namespace PaintClone
{
    internal sealed class TimelineWindow : DarkForm
    {
        private readonly Func<Document> activeDocument;
        private readonly List<(Bitmap Image, int Delay)> frames = new List<(Bitmap, int)>();
        private readonly NumericUpDown delay = Dlg.Num(100, 20, 60000);
        private readonly ListBox list = new ListBox { Dock = DockStyle.Left, Width = 178 };
        private readonly PictureBox preview = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom };
        private readonly Timer timer = new Timer();
        private int current;
        private bool syncing;

        internal TimelineWindow(Func<Document> activeDocument)
        {
            this.activeDocument = activeDocument;
            Text = "Animation Timeline";
            Size = new Size(720, 460);
            var controls = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 68, AutoScroll = true };
            Add("Capture canvas", CaptureFrame);
            Add("Replace frame", ReplaceFrame);
            Add("Remove frame", RemoveFrame);
            Add("Earlier", () => MoveFrame(-1));
            Add("Later", () => MoveFrame(1));
            Add("Play / pause", Toggle);
            Add("Export GIF…", Export);
            controls.Controls.Add(new Label { Text = "Duration (ms)", AutoSize = true, Margin = new Padding(5, 7, 3, 0) });
            delay.Width = 72;
            controls.Controls.Add(delay);
            delay.ValueChanged += (s, e) =>
            {
                int i = list.SelectedIndex;
                if (syncing || i < 0 || i >= frames.Count) return;
                frames[i] = (frames[i].Image, (int)delay.Value);
                list.Items[i] = Caption(i);
            };
            list.SelectedIndexChanged += (s, e) => ShowSelected();
            timer.Tick += (s, e) =>
            {
                if (frames.Count == 0) { timer.Stop(); return; }
                current = (current + 1) % frames.Count;
                preview.Image = frames[current].Image;
                timer.Interval = frames[current].Delay;
            };
            Controls.Add(preview);
            Controls.Add(list);
            Controls.Add(controls);
            EditorTheme.Style(this);
            return;

            void Add(string text, Action action)
            {
                var b = new Button { Text = text, AutoSize = true };
                b.Click += (s,e) => action();
                controls.Controls.Add(b);
            }
        }

        private Bitmap Snapshot()
        {
            var doc = activeDocument();
            if (doc == null) return null;
            if (doc.W > 4096 || doc.H > 4096) throw new InvalidOperationException("Timeline frames are limited to 4096 pixels per side.");
            if (frames.Count > 0 && frames[0].Image.Size != new Size(doc.W, doc.H))
                throw new InvalidOperationException("All frames must have the same canvas size.");
            return Px.Clone(doc.Composite());
        }

        private void CaptureFrame()
        {
            try
            {
                if (frames.Count >= 240) throw new InvalidOperationException("The timeline can hold 240 frames.");
                var bitmap = Snapshot();
                if (bitmap == null) return;
                long total = (long)bitmap.Width * bitmap.Height * (frames.Count + 1);
                if (total > 120_000_000) { bitmap.Dispose(); throw new InvalidOperationException("The timeline is at its memory limit."); }
                frames.Add((bitmap, (int)delay.Value));
                UpdateList(frames.Count - 1);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Capture frame"); }
        }

        private void ReplaceFrame()
        {
            int i = list.SelectedIndex;
            if (i < 0) return;
            try
            {
                var bitmap = Snapshot();
                if (bitmap == null) return;
                var previous = frames[i];
                frames[i] = (bitmap, previous.Delay);
                UpdateList(i);
                previous.Image.Dispose();
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Replace frame"); }
        }

        private void RemoveFrame()
        {
            int i = list.SelectedIndex;
            if (i < 0) return;
            timer.Stop();
            var old = frames[i];
            frames.RemoveAt(i);
            UpdateList(Math.Min(i, frames.Count - 1));
            old.Image.Dispose();
        }

        private void MoveFrame(int delta)
        {
            int i = list.SelectedIndex, next = i + delta;
            if (i < 0 || next < 0 || next >= frames.Count) return;
            (frames[i], frames[next]) = (frames[next], frames[i]);
            UpdateList(next);
        }

        private string Caption(int i) => $"Frame {i + 1} · {frames[i].Delay} ms";

        private void UpdateList(int selected)
        {
            timer.Stop();
            syncing = true;
            try
            {
                list.Items.Clear();
                for (int i = 0; i < frames.Count; i++) list.Items.Add(Caption(i));
                list.SelectedIndex = selected;
            }
            finally { syncing = false; }
            ShowSelected();
        }

        private void ShowSelected()
        {
            if (syncing) return;
            int i = list.SelectedIndex;
            if (i < 0) { preview.Image = null; return; }
            timer.Stop();
            current = i;
            syncing = true;
            try { delay.Value = frames[i].Delay; preview.Image = frames[i].Image; }
            finally { syncing = false; }
        }

        private void Toggle()
        {
            if (timer.Enabled) { timer.Stop(); return; }
            if (frames.Count == 0) return;
            current = Math.Clamp(current, 0, frames.Count - 1);
            preview.Image = frames[current].Image;
            timer.Interval = frames[current].Delay;
            timer.Start();
        }

        private void Export()
        {
            if (frames.Count == 0) return;
            using var target = new SaveFileDialog { InitialDirectory = PlatformPaths.Pictures, Filter = "Animated GIF|*.gif", FileName = "Animation" };
            if (target.ShowDialog(this) != DialogResult.OK) return;
            string temp = Path.Combine(Path.GetDirectoryName(target.FileName), ".paintclone-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                GifTimeline.Save(temp, frames);
                File.Move(temp, target.FileName, true);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Export GIF"); }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                preview.Image = null;
                foreach (var frame in frames) frame.Image.Dispose();
                frames.Clear();
            }
            base.Dispose(disposing);
        }
    }

    partial class MainForm
    {
        private TimelineWindow timeline;
        private bool manuscriptGuides, paperPreview;
        private static readonly Bitmap Paper = MakePaper();

        private ToolStripMenuItem StudioMenu() => Sub("Studio",
            TimelapseMenu(),
            M("Animation Timeline", Keys.None, OpenTimeline),
            M("Local Artwork Gallery…", Keys.None, BrowseArtwork),
            M("Create Comic Page…", Keys.None, CreateComicPage),
            M("Export Open Tabs as Comic Pages…", Keys.None, ExportComicPages),
            M("Toggle Manuscript Guides", Keys.None, () => { manuscriptGuides = !manuscriptGuides; Canvas.Invalidate(); }),
            M("Toggle Paper Preview", Keys.None, () => { paperPreview = !paperPreview; Canvas.Invalidate(); }),
            M("Place QR Code…", Keys.None, PlaceQrCode),
            M("Export CMYK TIFF…", Keys.None, ExportCmyk));

        private void OpenTimeline()
        {
            if (timeline != null && !timeline.IsDisposed) { timeline.Activate(); return; }
            timeline = new TimelineWindow(() => Doc);
            timeline.Show(this);
        }

        private void PlaceQrCode()
        {
            if (Doc == null) return;
            var text = new TextBox { MaxLength = 1000, Width = 242 };
            var scale = Dlg.Num(6,1,20);
            if (!Dlg.Show(this, "QR code", ("Text or URL", text), ("Module size", scale)) || text.Text.Length == 0) return;
            try
            {
                FinishPendingOperation();
                var bitmap = MakeQrCode(text.Text,(int)scale.Value);
                PlaceBitmap(bitmap,"QR Code",true,PointF.Empty);
            }
            catch (Exception ex) { ShowInfo("Could not generate QR code",ex.Message); }
        }

        private static Bitmap MakeQrCode(string text,int scale)
        {
            using var data = QRCodeGenerator.GenerateQrCode(text,QRCodeGenerator.ECCLevel.M);
            using var code = new PngByteQRCode(data);
            using var compressed = new MemoryStream(code.GetGraphic(scale));
            using var picture = new Bitmap(compressed);
            return Px.Clone(picture);
        }

        private void CreateComicPage()
        {
            var pages = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
            pages.Items.AddRange(new[] { "A5 at 300 ppi", "US Comic at 300 ppi", "Web page, 1080 × 1920" });
            pages.SelectedIndex = 0;
            var rows = Dlg.Num(3,1,12);
            var cols = Dlg.Num(2,1,12);
            var margin = Dlg.Num(55,10,400);
            if (!Dlg.Show(this,"Create comic page",("Template",pages),("Panel rows",rows),("Panel columns",cols),("Border margin",margin))) return;
            FinishPendingOperation();
            var size = pages.SelectedIndex switch { 1 => new Size(1988,3075), 2=>new Size(1080,1920), _=>new Size(1748,2480) };
            var doc=new Document(size.Width,size.Height,true) { Name = "Comic page" };
            int m=(int)margin.Value;
            using(var layer=Px.Make(size.Width,size.Height))
            {
                using(var g=Graphics.FromImage(layer))
                using(var pen=new Pen(Color.Black,5))
                {
                    float w=(size.Width-2*m)/(float)cols.Value,h=(size.Height-2*m)/(float)rows.Value;
                    for(int y=0;y<rows.Value;y++)
                    for(int x=0;x<cols.Value;x++)
                    {
                        var r=new RectangleF(m+x*w+8,m+y*h+8,w-16,h-16);
                        if(r.Width>0&&r.Height>0)g.DrawRectangle(pen,r.X,r.Y,r.Width,r.Height);
                    }
                }
                doc.Layers.Add(new Layer(Px.Clone(layer),"Panel Borders"));
                doc.Cur=1;
            }
            doc.Commit("Create Comic Page");
            manuscriptGuides=true;
            AddDoc(doc);
        }

        private void ExportComicPages()
        {
            if(tabs.ItemsList.Count==0)return;
            FinishPendingOperation();
            using var directory=new FolderBrowserDialog { InitialDirectory = PlatformPaths.Pictures, Description="Export comic pages in tab order" };
            if(directory.ShowDialog(this)!=DialogResult.OK)return;
            try
            {
                int i=0;
                foreach(var tab in tabs.ItemsList)
                {
                    string path=Path.Combine(directory.SelectedPath,$"Page {++i:000}.png");
                    if(File.Exists(path))path=Path.Combine(directory.SelectedPath,$"Page {i:000}-{Guid.NewGuid():N}.png");
                    using var png=File.Open(path,FileMode.CreateNew,FileAccess.Write);
                    tab.Document.Composite().Save(png,ImageFormat.Png);
                }
            }
            catch(Exception ex){ShowInfo("Could not export pages",ex.Message);}
        }

        internal void DrawPaper(Graphics g, Rectangle image)
        {
            if(!paperPreview)return;
            using var texture=new TextureBrush(Paper);
            g.FillRectangle(texture,image);
        }

        private static Bitmap MakePaper()
        {
            var bitmap=Px.Make(88,88);
            var random=new Random(375);
            var pixels=new int[bitmap.Width*bitmap.Height];
            for(int i=0;i<pixels.Length;i++)
                pixels[i]=random.Next(2)==0 ? (random.Next(0,26)<<24) : (random.Next(0,23)<<24)|0xfff7df;
            Px.Set(bitmap,pixels);
            return bitmap;
        }

        internal void DrawManuscriptGuides(Graphics g)
        {
            if(!manuscriptGuides||Doc==null)return;
            using var outer=new Pen(Color.FromArgb(160,255,116,115),1/Canvas.Zoom){DashStyle=DashStyle.Dash};
            using var inner=new Pen(Color.FromArgb(170,70,202,255),1/Canvas.Zoom){DashStyle=DashStyle.Dash};
            float cut=Math.Min(Doc.W,Doc.H)*.025f,safe=cut*2.5f;
            g.DrawRectangle(outer,cut,cut,Doc.W-cut*2,Doc.H-cut*2);
            g.DrawRectangle(inner,safe,safe,Doc.W-safe*2,Doc.H-safe*2);
        }
    }
}
