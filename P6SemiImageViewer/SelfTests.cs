using System;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace P6SemiImageViewer
{
    internal static class SelfTests
    {
        private static void Check(bool pass, string name)
        {
            if (!pass) throw new InvalidOperationException("Failed: " + name);
        }

        public static void Run()
        {
            Check(ScreenRenderer.Hash(ScreenRenderer.EmbeddedAtlas()) ==
                "00cc4dd902705fc0e5bfdd3b79326cd083dce8999a48d90776942f6c8259e27b", "embedded font");
            var options = Options.Parse(new[] { "test path", "--loop", "--fps", "29.97" });
            Check(options.Fps == 29.97m && options.Loop && options.Path == "test path", "command line");
            TestTiming();
            TestPixels();
            string dir = Path.Combine(Path.GetTempPath(), "P6Viewer-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { TestFiles(dir); }
            finally { Directory.Delete(dir, true); }
        }

        private static void TestTiming()
        {
            var p = new Playback(3, 0, 10);
            p.Play(0, true);
            Check(!p.Tick(0.09) && p.Tick(0.102) && p.Index == 1, "first interval");
            Check(p.Tick(0.201) && p.Index == 2 && p.Playing, "last frame");
            Check(p.Tick(0.301) && p.Index == 2 && !p.Playing && p.Finished, "hold last");
            p.Play(1, true);
            Check(p.Index == 0 && !p.Finished, "replay");
            p.Seek(12);
            Check(p.Index == 2 && !p.Tick(2), "seek");
            p.Loop = true;
            p.Play(2, false);
            Check(p.Tick(2.11) && p.Index == 0, "repeat");
            p.SetSpeed(2, 3);
            Check(!p.Tick(3.49) && p.Tick(3.5) && p.Index == 1, "fps");
            Check(p.Tick(6) && p.Index == 2 && !p.Tick(6.001), "no dropped frames on stall");
            Check(Playback.Time(612, 10) == "01:01.2", "time string");
            p = new Playback(1, 0, 10);
            p.Play(0, true);
            Check(!p.Playing, "still");
        }

        private static void TestPixels()
        {
            var glyphs = new byte[8192];
            var frame = new byte[1600];
            var pixels = new int[64000];
            glyphs[300 * 16] = 0x80;
            glyphs[44 * 16 + 9] = 1;
            frame[0] = 0xc9;
            frame[800] = 44;
            frame[799] = 0x2f;
            frame[1599] = 44;
            ScreenRenderer.Render(frame, glyphs, ScreenRenderer.DefaultPalette, pixels);
            Check((pixels[0] & 0xffffff) == 0xff0000 && (pixels[1] & 0xffffff) == 0xff, "bank 1, ink, CSS2");
            Check((pixels[63998] & 0xffffff) == 0xff00 && pixels[63999] == -1, "bank 0, last dot");
        }

        private static void TestFiles(string dir)
        {
            var bytes = new byte[1600];
            bytes[799] = 0xaf;
            bytes[800] = 72;
            bytes[1599] = 255;
            foreach (int i in new[] { 10, 2, 1 })
                File.WriteAllBytes(Path.Combine(dir, "f" + i + ".frame.bin"), bytes);
            string stem = Path.Combine(dir, "f2");
            File.WriteAllText(stem + ".json", "{\"FontSha256\":\"custom\",\"PaletteRgb\":[\"" +
                String.Join("\",\"", Enumerable.Repeat("102030", 16)) + "\"]}");
            File.WriteAllBytes(stem + ".target-4x3.png", new byte[1]);
            File.WriteAllBytes(stem + ".preview.png", new byte[1]);
            var vram = new byte[2048];
            Buffer.BlockCopy(bytes, 0, vram, 0, 800);
            Buffer.BlockCopy(bytes, 800, vram, 1024, 800);
            File.WriteAllBytes(stem + ".vram.bin", vram);
            File.WriteAllBytes(stem + ".atr.bin", bytes.Take(800).ToArray());
            File.WriteAllBytes(stem + ".chr.bin", bytes.Skip(800).ToArray());
            var s = Load(dir);
            Check(s.Frames.Length == 3 && s.Frames[1].Name == "f2.frame.bin", "natural sort, no duplicates");
            Check(s.Frames[1].FontHash == "custom" && (s.Frames[1].Palette[2] & 0xffffff) == 0x102030, "metadata");
            Check(Load(stem + ".frame.bin").Start == 1, "start position");
            foreach (string ext in new[] { ".vram.bin", ".atr.bin", ".chr.bin" })
                Check(Load(stem + ext).Frames[0].Data.SequenceEqual(bytes), ext);
            Check(Load(stem + ".preview.png").Frames[0].Preview, "preview");
            string archive = Path.Combine(dir, "test.zip");
            using (var file = File.Create(archive))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            using (var entry = zip.CreateEntry("sub/f2.frame.bin").Open())
                entry.Write(bytes, 0, bytes.Length);
            Check(Load(archive).Frames[0].Data.SequenceEqual(bytes), "zip");
            File.WriteAllText(stem + ".json", "{bad-json");
            s = Load(dir);
            Check(s.MetadataWarnings == 1 && s.Frames[1].Palette == ScreenRenderer.DefaultPalette, "palette fallback");
            bool cancelled = false;
            try { FrameSequence.Load(dir, new CancellationToken(true), null); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled, "cancel loading");
            File.WriteAllBytes(stem + ".frame.bin", new byte[1599]);
            try { Load(dir); }
            catch (InvalidDataException e) { Check(e.Message.Contains("f2.frame.bin"), "invalid size"); return; }
            throw new InvalidOperationException("Truncated frame was accepted.");
        }

        private static FrameSequence Load(string path)
        {
            return FrameSequence.Load(path, CancellationToken.None, null);
        }

        internal static void RunWindows()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var font = CharacterFont.Load(null);
            Check(ScreenRenderer.Hash(font.Bytes) ==
                "f98145474563a51d9278aa54273d80833844a745daf6c7f674c54a9507841989", "decoded 512 glyphs");
            var frame = new Frame { Name = "example.frame.bin", Data = new byte[1600] };
            frame.Data[0] = 0x7f;
            using (var surface = new FrameSurface())
            {
                surface.Draw(frame, font);
                Check(surface.Image.GetPixel(0, 0).ToArgb() == -1, "bitmap");
                using (var stream = new MemoryStream())
                {
                    surface.Image.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
                    surface.Draw(new Frame { Data = stream.ToArray(), Preview = true }, font);
                    Check(surface.Image.GetPixel(0, 0).ToArgb() == -1, "PNG");
                }
            }
            using (var form = new ViewerForm(new Options()))
            {
                form.Install(new FrameSequence { Frames = new[] { frame, frame, frame }, Source = "self-test" });
                using (var canvas = new Bitmap(form.Width, form.Height)) form.DrawToBitmap(canvas, form.ClientRectangle);
                TestScreenInput(form);
            }
        }

        // Raise WinForms events on the hidden viewer without moving the user's mouse.
        private static void RaiseMouse(Control control, string method, MouseEventArgs args)
        {
            typeof(Control).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(control, new object[] { args });
        }

        private static void TestScreenInput(ViewerForm form)
        {
            var screen = form.Controls.OfType<VideoScreen>().Single();
            var timeline = form.Controls.OfType<Timeline>().Single();
            var play = form.Controls.OfType<PlayerButton>().Single(b => b.Symbol == Symbol.Pause);
            var click = new MouseEventArgs(MouseButtons.Left, 1, 10, 10, 0);
            var twice = new MouseEventArgs(MouseButtons.Left, 2, 10, 10, 0);
            RaiseMouse(screen, "OnMouseClick", click);
            Check(play.Symbol == Symbol.Play && timeline.Position == 0, "click pauses immediately");
            RaiseMouse(screen, "OnMouseDown", twice);
            RaiseMouse(screen, "OnMouseDoubleClick", twice);
            Check(form.FormBorderStyle == FormBorderStyle.None && play.Symbol == Symbol.Pause, "double-click keeps playing");

            int notch = SystemInformation.MouseWheelScrollDelta;
            Action<int> wheel = delta => RaiseMouse(screen, "OnMouseWheel",
                new HandledMouseEventArgs(MouseButtons.None, 0, 10, 10, delta));
            wheel(-notch);
            Check(timeline.Position == 1 && play.Symbol == Symbol.Play, "wheel pauses and advances");
            wheel(notch / 2);
            Check(timeline.Position == 1, "partial wheel movement");
            wheel(notch / 2);
            Check(timeline.Position == 0, "wheel moves back");
            wheel(-3 * notch);
            Check(timeline.Position == 2, "multi-notch wheel stops at last frame");
            RaiseMouse(screen, "OnMouseClick", click);
            RaiseMouse(screen, "OnMouseDown", twice);
            RaiseMouse(screen, "OnMouseDoubleClick", twice);
            Check(form.FormBorderStyle == FormBorderStyle.Sizable && play.Symbol == Symbol.Play &&
                timeline.Position == 2, "double-click stays paused");

            var outside = new HandledMouseEventArgs(MouseButtons.None, 0, 1, 1, notch);
            RaiseMouse(form, "OnMouseWheel", outside);
            Check(!outside.Handled && timeline.Position == 2, "wheel outside screen");
        }
    }
}
