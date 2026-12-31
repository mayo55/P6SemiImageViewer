using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace P6SemiImageViewer
{
    internal sealed class ViewerForm : Form
    {
        private readonly VideoScreen screen = new VideoScreen();
        private readonly Timeline timeline = new Timeline();
        private readonly NumericUpDown speed = new NumericUpDown();
        private readonly ToolTip tips = new ToolTip();
        private readonly ContextMenuStrip fontMenu = new ContextMenuStrip();
        private readonly PlayerButton folder, open, chooseFont, ratio, full, previous, play, next, repeat;
        private readonly Label source, filename, frameCount, time, fpsLabel;
        private readonly FrameSurface surface = new FrameSurface();
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 8 };
        private readonly System.Windows.Forms.Timer resumeClick = new System.Windows.Forms.Timer();
        private CharacterFont font;
        private FrameSequence sequence;
        private Playback player;
        private CancellationTokenSource loading;
        private bool fullscreen, scrubbing, resumeAfterScrub;
        private bool pausedByClick;
        private int wheelDelta;
        private Rectangle savedBounds;
        private FormWindowState savedState;
        private readonly float scale;

        private double Now { get { return clock.Elapsed.TotalSeconds; } }
        private bool Ready { get { return sequence != null && loading == null; } }

        public ViewerForm(Options options)
        {
            Text = "P6SemiImageViewer";
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Yu Gothic UI", 10f);
            BackColor = Theme.Base;
            ForeColor = Theme.Text;
            StartPosition = FormStartPosition.CenterScreen;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            using (var stream = typeof(ViewerForm).Assembly.GetManifestResourceStream("P6SemiImageViewer.Viewer.ico"))
                Icon = new Icon(stream);
            font = CharacterFont.Load(null);
            SuspendLayout();
            folder = MakeButton(Symbol.Folder, "フォルダー", "フォルダーを開く  (Ctrl+O)", ChooseFolder);
            folder.Emphasized = true;
            open = MakeButton(Symbol.File, "ファイル", "ファイルを開く  (Ctrl+Shift+O)", ChooseFile);
            source = MakeLabel("", Theme.Muted);
            chooseFont = MakeButton(Symbol.Font, "フォント", "文字フォントを選択", ShowFontMenu);
            fontMenu.Items.Add("標準フォントに戻す", null, delegate { SetFont(null); });
            fontMenu.Items.Add("PNG または CGROM を開く…", null, delegate { ChooseCharacterFont(); });
            ratio = MakeButton(Symbol.Ratio, "4:3", "4:3 とドット比率を切り替え  (A)", ToggleRatio);
            full = MakeButton(Symbol.Full, "", "全画面表示  (F11)", ToggleFullscreen);

            Controls.Add(screen);
            screen.MouseDown += delegate(object s, MouseEventArgs e) {
                screen.Focus();
                if (e.Button == MouseButtons.Left && e.Clicks == 2) resumeClick.Stop();
            };
            screen.MouseClick += ScreenClick;
            screen.MouseDoubleClick += ScreenDoubleClick;
            resumeClick.Tick += delegate { resumeClick.Stop(); TogglePlay(); };
            // Depending on Windows settings, the wheel can go to the focused control.
            screen.MouseWheel += WheelOverScreen;
            speed.MouseWheel += WheelOverScreen;
            MouseWheel += WheelOverScreen;
            filename = MakeLabel("フォルダーを開くと再生を開始します", Theme.Text);
            time = MakeLabel("00:00.0  /  00:00.0", Theme.Muted);
            time.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(timeline);
            timeline.Scrub += ScrubTo;
            timeline.Released += EndScrub;
            frameCount = MakeLabel("0 / 0 コマ", Theme.Muted);
            previous = MakeButton(Symbol.Previous, "", "前のコマ  (←)", delegate { Step(-1); });
            play = MakeButton(Symbol.Play, "", "再生 / 一時停止  (Space)", TogglePlay);
            play.Emphasized = true;
            next = MakeButton(Symbol.Next, "", "次のコマ  (→)", delegate { Step(1); });
            repeat = MakeButton(Symbol.Repeat, "", "リピート  (L)", ToggleLoop);
            repeat.Selected = options.Loop;
            speed.Minimum = 1;
            speed.Maximum = 60;
            speed.DecimalPlaces = 2;
            speed.Value = options.Fps;
            speed.TextAlign = HorizontalAlignment.Center;
            speed.BackColor = Theme.Panel;
            speed.ForeColor = Theme.Text;
            speed.BorderStyle = BorderStyle.FixedSingle;
            speed.AccessibleName = "再生速度";
            speed.ValueChanged += delegate {
                if (player != null) { player.SetSpeed((double)speed.Value, Now); RefreshPosition(); }
            };
            Controls.Add(speed);
            tips.SetToolTip(speed, "1～60 fps で指定");
            fpsLabel = MakeLabel("fps", Theme.Muted);
            timer.Tick += delegate { if (Ready && player.Tick(Now)) Present(); };
            AllowDrop = true;
            DragEnter += delegate(object s, DragEventArgs e) {
                e.Effect = loading == null && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            };
            DragDrop += delegate(object s, DragEventArgs e) {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length != 0) OpenSource(paths[0]);
            };
            MinimumSize = SizeFromClientSize(new Size(U(660), U(390)));
            var area = Screen.FromControl(this).WorkingArea;
            ClientSize = new Size(Math.Min(U(920), area.Width - U(60)), Math.Min(U(780), area.Height - U(80)));
            ResumeLayout();
            RefreshState();
            if (options.Path != null) Shown += delegate { OpenSource(options.Path); };
        }

        private PlayerButton MakeButton(Symbol symbol, string text, string hint, Action action)
        {
            var button = new PlayerButton(symbol, text, hint);
            tips.SetToolTip(button, hint);
            button.Click += delegate { action(); };
            Controls.Add(button);
            return button;
        }

        private Label MakeLabel(string text, Color color)
        {
            var label = new Label { Text = text, AutoEllipsis = true, UseMnemonic = false,
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = color };
            Controls.Add(label);
            return label;
        }

        private int U(int px) { return (int)Math.Round(px * scale); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (fpsLabel == null) return;
            int w = ClientSize.Width, h = ClientSize.Height;
            if (fullscreen) { screen.Bounds = ClientRectangle; return; }
            folder.SetBounds(U(16), U(12), U(126), U(36));
            open.SetBounds(U(150), U(12), U(112), U(36));
            source.SetBounds(U(278), U(12), w - U(564), U(36));
            chooseFont.SetBounds(w - U(268), U(12), U(116), U(36));
            ratio.SetBounds(w - U(144), U(12), U(80), U(36));
            full.SetBounds(w - U(56), U(12), U(40), U(36));
            screen.SetBounds(0, U(60), w, h - U(188));
            filename.SetBounds(U(20), h - U(121), w - U(245), U(25));
            time.SetBounds(w - U(220), h - U(121), U(200), U(25));
            timeline.SetBounds(U(14), h - U(96), w - U(28), U(25));
            frameCount.SetBounds(U(20), h - U(62), w/2 - U(122), U(46));
            previous.SetBounds(w/2 - U(93), h - U(60), U(48), U(42));
            play.SetBounds(w/2 - U(36), h - U(62), U(72), U(46));
            next.SetBounds(w/2 + U(45), h - U(60), U(48), U(42));
            repeat.SetBounds(w - U(210), h - U(59), U(44), U(40));
            speed.SetBounds(w - U(148), h - U(39) - speed.PreferredHeight/2, U(90), speed.PreferredHeight);
            fpsLabel.SetBounds(w - U(50), h - U(57), U(40), U(36));
        }

        private void ChooseFolder()
        {
            if (loading != null) return;
            using (var dialog = new FolderBrowserDialog { Description = "変換結果のフォルダーを選択", ShowNewFolderButton = false })
            {
                if (sequence != null && Directory.Exists(sequence.Source)) dialog.SelectedPath = sequence.Source;
                if (dialog.ShowDialog(this) == DialogResult.OK) OpenSource(dialog.SelectedPath);
            }
        }

        private void ChooseFile()
        {
            if (loading != null) return;
            using (var dialog = new OpenFileDialog {
                Title = "再生する連番の1コマまたは ZIP を選択",
                Filter = "変換結果|*.frame.bin;*.zip;*.vram.bin;*.atr.bin;*.chr.bin;*.preview.png;*.preview-4x3.png|フレーム|*.frame.bin|ZIP|*.zip|プレビュー|*.preview.png;*.preview-4x3.png"
            })
                if (dialog.ShowDialog(this) == DialogResult.OK) OpenSource(dialog.FileName);
        }

        private async void OpenSource(string path)
        {
            if (loading != null) return;
            if (fullscreen) ToggleFullscreen();
            if (player != null) player.Pause();
            var pending = new CancellationTokenSource();
            loading = pending;
            RefreshState();
            screen.Message = "連番を読み込んでいます";
            screen.Invalidate();
            var progress = new Progress<string>(message => {
                if (loading == pending && !IsDisposed) { screen.Message = message; screen.Invalidate(); }
            });
            string error = null;
            try
            {
                var loaded = await Task.Run(() => FrameSequence.Load(path, pending.Token, progress));
                if (IsDisposed || pending.IsCancellationRequested) return;
                Install(loaded);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex.Message; }
            finally
            {
                loading = null;
                pending.Dispose();
                if (!IsDisposed)
                {
                    screen.Message = null;
                    screen.Invalidate();
                    RefreshState();
                }
            }
            if (error != null && !IsDisposed) ShowError(error);
        }

        internal void Install(FrameSequence loaded)
        {
            // Validate the first picture before replacing the previous sequence.
            surface.Draw(loaded.Frames[loaded.Start], font);
            sequence = loaded;
            wheelDelta = 0;
            player = new Playback(sequence.Frames.Length, sequence.Start, (double)speed.Value);
            player.Loop = repeat.Selected;
            timeline.Last = player.Count - 1;
            Text = "P6SemiImageViewer  —  " + sequence.Source;
            screen.Picture = surface.Image;
            player.Play(Now, false);
            RefreshPosition();
            RefreshState();
            screen.Invalidate();
        }

        private void Present()
        {
            try
            {
                surface.Draw(sequence.Frames[player.Index], font);
                screen.Picture = surface.Image;
                screen.Invalidate();
            }
            catch (Exception ex)
            {
                player.Pause();
                resumeAfterScrub = false;
                screen.Picture = null;
                screen.Invalidate();
                ShowError(sequence.Frames[player.Index].Name + Environment.NewLine + ex.Message);
            }
            RefreshPosition();
            RefreshState();
        }

        private void RefreshState()
        {
            // A seek, a new sequence or another playback command supersedes a pending click.
            resumeClick.Stop();
            pausedByClick = false;
            bool busy = loading != null;
            folder.Enabled = open.Enabled = chooseFont.Enabled = full.Enabled = !busy;
            timeline.Enabled = play.Enabled = Ready && player.Count > 1;
            previous.Enabled = Ready && player.Index > 0;
            next.Enabled = Ready && player.Index + 1 < player.Count;
            bool running = Ready && player.Playing;
            Symbol symbol = running ? Symbol.Pause : Symbol.Play;
            if (play.Symbol != symbol) { play.Symbol = symbol; play.Invalidate(); }
            timer.Enabled = running;
        }

        private void RefreshPosition()
        {
            Frame frame = sequence.Frames[player.Index];
            timeline.Position = player.Index;
            timeline.Invalidate();
            string message = frame.Preview ? "PNG プレビュー" : font.Name;
            bool mismatch = !String.IsNullOrEmpty(frame.FontHash) &&
                !String.Equals(frame.FontHash, font.Hash, StringComparison.OrdinalIgnoreCase);
            if (mismatch) message = "変換時と異なるフォント";
            if (sequence.MetadataWarnings > 0) message += "  /  JSON 読込エラー " + sequence.MetadataWarnings;
            source.Text = message;
            source.ForeColor = mismatch || sequence.MetadataWarnings > 0 ? Color.Khaki : Theme.Muted;
            filename.Text = frame.Name;
            frameCount.Text = String.Format("{0:N0}  /  {1:N0} コマ", player.Index + 1, player.Count);
            int elapsed = player.Finished ? player.Count : player.Index;
            time.Text = Playback.Time(elapsed, player.Fps) + "  /  " + Playback.Time(player.Count, player.Fps);
        }

        private void ScreenClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !Ready || scrubbing || player.Count < 2) return;
            // Pause on the exact frame clicked. Delay only resuming so a double-click
            // on a paused picture can change the window size without advancing it.
            if (player.Playing)
            {
                TogglePlay();
                pausedByClick = true;
            }
            else
            {
                pausedByClick = false;
                resumeClick.Stop();
                resumeClick.Interval = SystemInformation.DoubleClickTime;
                resumeClick.Start();
            }
        }

        private void ScreenDoubleClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || loading != null) return;
            if (!Ready) { ChooseFolder(); return; }
            if (pausedByClick)
            {
                player.Play(Now, false);
                RefreshState();
            }
            ToggleFullscreen();
        }

        private void WheelOverScreen(object sender, MouseEventArgs e)
        {
            Point point = ((Control)sender).PointToScreen(e.Location);
            if (!screen.ClientRectangle.Contains(screen.PointToClient(point))) return;
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
            if (!Ready || scrubbing || player.Count < 2) return;

            // High-resolution wheels can send fractions or multiples of one notch.
            wheelDelta += e.Delta;
            int steps = wheelDelta / SystemInformation.MouseWheelScrollDelta;
            wheelDelta %= SystemInformation.MouseWheelScrollDelta;
            if (steps != 0) Step(-steps);
        }

        private void TogglePlay()
        {
            if (!Ready || scrubbing) return;
            if (player.Playing) player.Pause();
            else player.Play(Now, true);
            Present();
        }

        private void Step(int n)
        {
            if (Ready) Seek(player.Index + n);
        }

        private void Seek(int position)
        {
            if (!Ready) return;
            player.Seek(position);
            Present();
        }

        private void ScrubTo(int position)
        {
            if (!Ready) return;
            if (!scrubbing) resumeAfterScrub = player.Playing;
            scrubbing = true;
            Seek(position);
        }

        private void EndScrub()
        {
            if (scrubbing && Ready && resumeAfterScrub) player.Play(Now, false);
            scrubbing = false;
            RefreshState();
        }

        private void ToggleLoop()
        {
            repeat.Selected = !repeat.Selected;
            repeat.Invalidate();
            if (player != null) player.Loop = repeat.Selected;
        }

        private void ToggleRatio()
        {
            screen.NativeAspect = !screen.NativeAspect;
            ratio.Text = screen.NativeAspect ? "8:5" : "4:3";
            screen.Invalidate();
        }

        private void ShowFontMenu()
        {
            fontMenu.Show(chooseFont, new Point(0, chooseFont.Height));
        }

        private void ChooseCharacterFont()
        {
            using (var dialog = new OpenFileDialog {
                Title = "変換に使ったフォントを指定",
                Filter = "フォント PNG / CGROM|*.png;*.62;*.rom;*.bin|すべてのファイル|*.*"
            })
                if (dialog.ShowDialog(this) == DialogResult.OK) SetFont(dialog.FileName);
        }

        private void SetFont(string path)
        {
            try { font = CharacterFont.Load(path); }
            catch (Exception ex) { ShowError(ex.Message); return; }
            if (Ready) Present();
        }

        private void ToggleFullscreen()
        {
            if (loading != null) return;
            SuspendLayout();
            if (!fullscreen)
            {
                Rectangle area = Screen.FromControl(this).Bounds;
                savedState = WindowState;
                savedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = area;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = savedBounds;
                WindowState = savedState;
            }
            fullscreen = !fullscreen;
            foreach (Control control in Controls) if (control != screen) control.Visible = !fullscreen;
            ResumeLayout(true);
        }

        private void ShowError(string message)
        {
            MessageBox.Show(this, message, "P6SemiImageViewer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (speed.ContainsFocus && (key == Keys.Left || key == Keys.Right || key == Keys.Home || key == Keys.End))
                return base.ProcessCmdKey(ref msg, key);
            switch (key)
            {
                case Keys.Control | Keys.O: ChooseFolder(); break;
                case Keys.Control | Keys.Shift | Keys.O: ChooseFile(); break;
                case Keys.Space: TogglePlay(); break;
                case Keys.Left: Step(-1); break;
                case Keys.Right: Step(1); break;
                case Keys.Home: Seek(0); break;
                case Keys.End: if (Ready) Seek(player.Count - 1); break;
                case Keys.L: ToggleLoop(); break;
                case Keys.A: ToggleRatio(); break;
                case Keys.F11: ToggleFullscreen(); break;
                case Keys.Escape:
                    if (loading != null) loading.Cancel();
                    else if (fullscreen) ToggleFullscreen();
                    else if (Ready) { player.Pause(); RefreshState(); }
                    break;
                default: return base.ProcessCmdKey(ref msg, key);
            }
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (loading != null) loading.Cancel();
                timer.Dispose();
                resumeClick.Dispose();
                tips.Dispose();
                fontMenu.Dispose();
                surface.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
