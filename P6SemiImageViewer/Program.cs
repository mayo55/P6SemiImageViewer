using System;
using System.Globalization;
using System.Windows.Forms;

namespace P6SemiImageViewer
{
    internal sealed class Options
    {
        public string Path;
        public decimal Fps = 10;
        public bool Loop;

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--loop") options.Loop = true;
                else if (args[i] == "--fps")
                {
                    decimal fps;
                    if (++i == args.Length || !Decimal.TryParse(args[i], NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out fps) || fps < 1 || fps > 60)
                        throw new ArgumentException("--fps には1～60を指定してください。");
                    options.Fps = Math.Round(fps, 2);
                }
                else if (args[i].StartsWith("--", StringComparison.Ordinal) || options.Path != null)
                    throw new ArgumentException("P6SemiImageViewer.exe [フォルダーまたはファイル] [--fps 10] [--loop]");
                else options.Path = args[i];
            }
            return options;
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 1 && args[0] == "--self-test")
            {
                try
                {
                    SelfTests.Run();
                    if (Environment.OSVersion.Platform == PlatformID.Win32NT) SelfTests.RunWindows();
                    Console.WriteLine("Self-tests passed.");
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex);
                    return 1;
                }
            }
            return RunViewer(args);
        }

        private static int RunViewer(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                using (var viewer = new ViewerForm(Options.Parse(args))) Application.Run(viewer);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "P6SemiImageViewer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
