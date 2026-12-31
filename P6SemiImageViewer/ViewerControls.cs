using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace P6SemiImageViewer
{
    internal static class Theme
    {
        public static readonly Color Base = Color.FromArgb(24, 28, 36);
        public static readonly Color Panel = Color.FromArgb(37, 43, 54);
        public static readonly Color Hover = Color.FromArgb(53, 62, 77);
        public static readonly Color Text = Color.FromArgb(238, 243, 249);
        public static readonly Color Muted = Color.FromArgb(173, 187, 204);
        public static readonly Color Accent = Color.FromArgb(97, 232, 196);
        public static readonly Color Dim = Color.FromArgb(99, 113, 131);
    }

    internal enum Symbol { Folder, File, Font, Ratio, Full, Previous, Play, Pause, Next, Repeat }

    internal sealed class PlayerButton : Button
    {
        public Symbol Symbol;
        public bool Emphasized;
        public bool Selected;

        public PlayerButton(Symbol symbol, string label, string accessible)
        {
            Symbol = symbol;
            AccessibleName = accessible;
            Text = label;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            FlatAppearance.MouseOverBackColor = Theme.Hover;
            FlatAppearance.MouseDownBackColor = Theme.Dim;
            UseVisualStyleBackColor = false;
            BackColor = Theme.Panel;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            bool active = Enabled && Emphasized;
            Color ink = !Enabled ? Theme.Dim : active ? Theme.Base : Selected ? Theme.Accent : Theme.Text;
            bool hover = Enabled && ClientRectangle.Contains(PointToClient(MousePosition));
            var g = e.Graphics;
            g.Clear(active ? (hover ? Color.FromArgb(147, 249, 220) : Theme.Accent) :
                hover ? Theme.Hover : Selected ? Color.FromArgb(27, 64, 63) : BackColor);
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter;
            int textWidth = Text.Length == 0 ? 0 : TextRenderer.MeasureText(g, Text, Font, Size.Empty, flags).Width;
            int size = (int)Math.Round(Height * 0.54);
            int gap = textWidth == 0 ? 0 : Height / 5;
            int left = (Width - textWidth - size - gap) / 2;
            var state = g.Save();
            g.TranslateTransform(left, (Height - size) / 2f);
            g.ScaleTransform(size / 20f, size / 20f);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(ink, 1.65f))
            using (var brush = new SolidBrush(ink))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = pen.EndCap = LineCap.Round;
                DrawSymbol(g, pen, brush);
            }
            g.Restore(state);
            if (textWidth > 0)
                TextRenderer.DrawText(g, Text, Font, new Rectangle(left + size + gap, 0, textWidth, Height), ink, flags);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3), ink, BackColor);
        }

        private void DrawSymbol(Graphics g, Pen pen, Brush brush)
        {
            switch (Symbol)
            {
                case Symbol.Folder:
                    g.DrawPolygon(pen, new[] { new Point(2,4), new Point(8,4), new Point(10,6),
                        new Point(18,6), new Point(18,16), new Point(2,16) });
                    g.DrawLine(pen, 2, 9, 18, 9);
                    break;
                case Symbol.File:
                    g.DrawPolygon(pen, new[] { new Point(4,2), new Point(12,2), new Point(16,6),
                        new Point(16,18), new Point(4,18) });
                    g.DrawLine(pen, 7, 10, 13, 10);
                    g.DrawLine(pen, 7, 14, 12, 14);
                    break;
                case Symbol.Font:
                    for (int y = 0; y < 3; y++)
                    for (int x = 0; x < 3; x++)
                        if (x != 1 || y != 1) g.FillRectangle(brush, 2 + 6*x, 2 + 6*y, 4, 4);
                    break;
                case Symbol.Ratio:
                    g.DrawRectangle(pen, 2, 4, 16, 12);
                    g.DrawLine(pen, 5, 4, 5, 16);
                    g.DrawLine(pen, 15, 4, 15, 16);
                    break;
                case Symbol.Full:
                    for (int i = 0; i < 4; i++)
                    {
                        g.DrawLine(pen, 3, 3, 8, 3);
                        g.DrawLine(pen, 3, 3, 3, 8);
                        g.TranslateTransform(20, 0);
                        g.RotateTransform(90);
                    }
                    break;
                case Symbol.Pause:
                    g.FillRectangle(brush, 4, 3, 4, 14);
                    g.FillRectangle(brush, 12, 3, 4, 14);
                    break;
                case Symbol.Play:
                    g.FillPolygon(brush, new[] { new Point(5,2), new Point(18,10), new Point(5,18) });
                    break;
                case Symbol.Previous:
                case Symbol.Next:
                    if (Symbol == Symbol.Previous) { g.TranslateTransform(20, 0); g.ScaleTransform(-1, 1); }
                    g.FillPolygon(brush, new[] { new Point(3,3), new Point(14,10), new Point(3,17) });
                    g.FillRectangle(brush, 14, 3, 3, 14);
                    break;
                case Symbol.Repeat:
                    for (int i = 0; i < 2; i++)
                    {
                        g.DrawLines(pen, new[] { new Point(2,10), new Point(2,8), new Point(5,5),
                            new Point(17,5), new Point(14,2) });
                        g.DrawLine(pen, 17, 5, 14, 8);
                        g.TranslateTransform(20, 20);
                        g.RotateTransform(180);
                    }
                    break;
            }
        }
    }

    internal sealed class Timeline : Control
    {
        public int Last, Position;
        public event Action<int> Scrub;
        public event Action Released;
        private bool dragging;

        public Timeline()
        {
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            AccessibleName = "再生位置";
            AccessibleRole = AccessibleRole.Slider;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int radius = Math.Max(4, Height / 4);
            float width = Math.Max(1, Width - 2 * radius);
            float x = radius + width * Position / Math.Max(1, Last);
            int y = Height / 2, h = Math.Max(2, Height / 6);
            using (var track = new SolidBrush(Theme.Hover))
                g.FillRectangle(track, radius, y - h/2, width, h);
            if (!Enabled) return;
            using (var mint = new SolidBrush(Theme.Accent))
            {
                g.FillRectangle(mint, radius, y - h/2, x - radius, h);
                g.FillEllipse(mint, x - radius, y - radius, 2 * radius, 2 * radius);
            }
        }

        private void MoveTo(int x)
        {
            int radius = Math.Max(4, Height / 4);
            double part = (double)(x - radius) / Math.Max(1, Width - 2 * radius);
            if (Scrub != null) Scrub((int)Math.Round(Math.Max(0, Math.Min(1, part)) * Last));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            Capture = true;
            MoveTo(e.X);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) MoveTo(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left) Capture = false;
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && dragging)
            {
                dragging = false;
                if (Released != null) Released();
            }
        }
    }

    internal sealed class VideoScreen : Control
    {
        public Bitmap Picture;
        public bool NativeAspect;
        public string Message;

        public VideoScreen()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Color.Black;
            AccessibleName = "再生画面";
            TabStop = false;
            SetStyle(ControlStyles.StandardDoubleClick, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (Picture != null && Width > 0 && Height > 0)
            {
                double ratio = NativeAspect ? 320.0/200 : 4.0/3;
                int w = Math.Min(Width, (int)Math.Round(Height * ratio));
                int h = Math.Min(Height, (int)Math.Round(Width / ratio));
                var target = new Rectangle((Width - w)/2, (Height - h)/2, w, h);
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(Picture, target, 0, 0, Picture.Width, Picture.Height, GraphicsUnit.Pixel);
            }
            if (Message == null && Picture != null) return;
            g.Clear(Color.FromArgb(13, 16, 22));
            int cx = Width / 2, cy = Height / 2;
            int dot = Math.Max(2, Math.Min(Font.Height / 4, Height / 38));
            using (var bright = new SolidBrush(Theme.Accent))
            using (var dark = new SolidBrush(Color.FromArgb(37, 86, 80)))
            {
                // A play mark drawn on a character grid.
                for (int y = -4; y <= 4; y++)
                for (int x = -6; x <= 6; x++)
                {
                    bool lit = x >= -2 && x <= 3 - 2 * Math.Abs(y);
                    g.FillRectangle(lit ? bright : dark, cx + x*(dot+2) - dot/2, cy + y*(dot+2) - dot*9, dot, dot);
                }
            }
            const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            using (var title = new Font(Font.FontFamily, Font.Size * 1.35f, FontStyle.Bold))
                TextRenderer.DrawText(g, Message ?? "連番をここにドロップ", title,
                    new Rectangle(0, cy, Width, Font.Height * 2), Theme.Text, flags);
            TextRenderer.DrawText(g, Message == null ? "変換結果のフォルダー、.frame.bin、ZIP に対応" : "Esc でキャンセル",
                Font, new Rectangle(0, cy + Font.Height * 2, Width, Font.Height * 2), Theme.Muted, flags);
        }
    }
}
