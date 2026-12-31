using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace P6SemiImageViewer
{
    internal static class ScreenRenderer
    {
        public const int Width = 320, Height = 200;
        public static readonly int[] DefaultPalette = MakePalette();

        private static int[] MakePalette()
        {
            int[] colors = { 0x000000, 0xff8000, 0x008000, 0x808000, 0x000080, 0x800080, 0x008080, 0x808080,
                             0x000000, 0xff0000, 0x00ff00, 0xffff00, 0x0000ff, 0xff00ff, 0x00ffff, 0xffffff };
            for (int i = 0; i < colors.Length; i++) colors[i] |= unchecked((int)0xff000000);
            return colors;
        }

        // CGROM: 512 characters, 16 bytes per character, 10 visible rows, MSB on the left.
        public static void Render(byte[] packed, byte[] font, int[] palette, int[] pixels)
        {
            if (packed.Length != 1600 || font.Length != 8192 || palette.Length != 16 || pixels.Length != Width * Height)
                throw new ArgumentException("画面またはフォントのサイズが正しくありません。");
            for (int cell = 0; cell < 800; cell++)
            {
                int attr = packed[cell];
                int glyph = packed[cell + 800] | ((attr & 0x80) << 1);
                int ink = palette[attr & 15];
                int paper = palette[8 | ((attr >> 4) & 7)];
                int p = cell / 40 * Width * 10 + cell % 40 * 8;
                for (int y = 0; y < 10; y++, p += Width)
                {
                    int bits = font[glyph * 16 + y];
                    for (int x = 0; x < 8; x++)
                        pixels[p + x] = (bits & (0x80 >> x)) != 0 ? ink : paper;
                }
            }
        }

        public static string Hash(byte[] data)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        public static byte[] EmbeddedAtlas()
        {
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("P6SemiImageViewer.font-atlas.png"))
            using (var output = new MemoryStream())
            {
                if (resource == null) throw new InvalidDataException("標準フォントが見つかりません。");
                resource.CopyTo(output);
                return output.ToArray();
            }
        }
    }

    internal sealed class CharacterFont
    {
        public byte[] Bytes;
        public string Hash;
        public string Name;

        public static CharacterFont Load(string path)
        {
            if (path != null && new FileInfo(path).Length > 4 * 1024 * 1024)
                throw new InvalidDataException("フォントファイルが大きすぎます。");
            byte[] data = path == null ? ScreenRenderer.EmbeddedAtlas() : File.ReadAllBytes(path);
            var font = new CharacterFont {
                Name = path == null ? "標準フォント" : Path.GetFileName(path),
                Hash = ScreenRenderer.Hash(data)
            };
            if (path == null || path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                font.Bytes = new byte[8192];
                using (var stream = new MemoryStream(data))
                using (var atlas = new Bitmap(stream))
                {
                    if (atlas.Width != 256 || atlas.Height != 160)
                        throw new InvalidDataException("フォントPNGは256×160ドットの画像を選択してください。");
                    for (int g = 0; g < 512; g++)
                    for (int y = 0; y < 10; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        Color c = atlas.GetPixel(g % 32 * 8 + x, g / 32 * 10 + y);
                        if (c.A >= 128 && 299 * c.R + 587 * c.G + 114 * c.B >= 128000)
                            font.Bytes[g * 16 + y] |= (byte)(0x80 >> x);
                    }
                }
            }
            else
            {
                if (data.Length != 8192) throw new InvalidDataException("CGROMは8192バイトのファイルを選択してください。");
                font.Bytes = data;
            }
            return font;
        }
    }

    // Keep one 320x200 surface. The only additional bitmap is the current PNG, if any.
    internal sealed class FrameSurface : IDisposable
    {
        private readonly int[] pixels = new int[320 * 200];
        private readonly Bitmap native = new Bitmap(320, 200, PixelFormat.Format32bppPArgb);
        private Bitmap preview;
        public Bitmap Image { get { return preview ?? native; } }

        public void Draw(Frame frame, CharacterFont font)
        {
            Bitmap next = null;
            if (frame.Preview)
            {
                using (var stream = new MemoryStream(frame.Data))
                using (var png = new Bitmap(stream))
                {
                    if (!(png.Width == 320 && png.Height == 200 || png.Width == 640 && png.Height == 480))
                        throw new InvalidDataException("プレビューは320×200または640×480のPNGを選んでください。");
                    next = new Bitmap(png);
                }
            }
            else
            {
                ScreenRenderer.Render(frame.Data, font.Bytes, frame.Palette, pixels);
                BitmapData data = native.LockBits(new Rectangle(0, 0, 320, 200), ImageLockMode.WriteOnly, native.PixelFormat);
                try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
                finally { native.UnlockBits(data); }
            }
            if (preview != null) preview.Dispose();
            preview = next;
        }

        public void Dispose()
        {
            if (preview != null) preview.Dispose();
            native.Dispose();
        }
    }
}
