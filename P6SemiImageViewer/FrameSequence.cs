using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;

namespace P6SemiImageViewer
{
    internal sealed class Frame
    {
        public string Name;
        public byte[] Data;
        public bool Preview;
        public int[] Palette = ScreenRenderer.DefaultPalette;
        public string FontHash;
    }

    internal sealed class FrameSequence
    {
        // Use one format for the entire sequence so a converter run is never played twice.
        private static readonly string[] Formats = {
            ".frame.bin", ".vram.bin", ".atr.bin", ".chr.bin", ".preview.png", ".preview-4x3.png"
        };
        private const long MaxBytes = 256L * 1024 * 1024;
        public Frame[] Frames;
        public int Start;
        public string Source;
        public int MetadataWarnings;

        [DataContract]
        private sealed class Metadata
        {
            [DataMember] public string[] PaletteRgb { get; set; }
            [DataMember] public string FontSha256 { get; set; }
        }

        // A file or a ZIP member. Members are read directly, never extracted.
        private sealed class Part
        {
            public string Name;
            public string Path;
            public ZipArchiveEntry Entry;

            public byte[] Read(int expected, int limit)
            {
                using (var stream = Entry == null ? File.OpenRead(Path) : Entry.Open())
                {
                    long length = Entry == null ? stream.Length : Entry.Length;
                    if (expected > 0 && length != expected)
                        throw new InvalidDataException(Name + " は " + expected + " バイト必要です（実際は " + length + " バイト）。");
                    if (length < 1 || length > limit)
                        throw new InvalidDataException(Name + " のファイルサイズが範囲外です。");
                    byte[] bytes = new byte[(int)length];
                    int pos = 0;
                    while (pos < bytes.Length)
                    {
                        int n = stream.Read(bytes, pos, bytes.Length - pos);
                        if (n == 0) throw new InvalidDataException(Name + " が途中で切れています。");
                        pos += n;
                    }
                    if (stream.ReadByte() != -1) throw new InvalidDataException(Name + " の長さが一致しません。");
                    return bytes;
                }
            }
        }

        public static FrameSequence Load(string input, CancellationToken token, IProgress<string> progress)
        {
            string path = Path.GetFullPath(input);
            if (Directory.Exists(path))
                return FromFolder(path, null, token, progress);
            if (!File.Exists(path)) throw new FileNotFoundException("指定されたファイルが見つかりません。", path);
            if (!Ends(path, ".zip"))
                return FromFolder(Path.GetDirectoryName(path), Path.GetFileName(path), token, progress);

            using (var stream = File.OpenRead(path))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                var parts = new List<Part>();
                var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (ZipArchiveEntry entry in zip.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    string full = entry.FullName.Replace('\\', '/');
                    if (full.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase)) continue;
                    int split = full.LastIndexOf('/') + 1;
                    string name = full.Substring(split);
                    if (name.StartsWith("._", StringComparison.Ordinal)) continue;
                    if (Format(name) != null) folders.Add(full.Substring(0, split));
                    if (IsPart(name)) parts.Add(new Part { Name = name, Path = full.Substring(0, split), Entry = entry });
                }
                if (folders.Count > 1)
                    throw new InvalidDataException("ZIP に複数の連番フォルダーがあります。展開して1つ選んでください。");
                return ReadSequence(path, parts.Where(p => folders.Contains(p.Path)), null, token, progress);
            }
        }

        private static FrameSequence FromFolder(string folder, string selection,
            CancellationToken token, IProgress<string> progress)
        {
            var parts = new List<Part>();
            foreach (string file in Directory.EnumerateFiles(folder))
            {
                token.ThrowIfCancellationRequested();
                string name = Path.GetFileName(file);
                if (IsPart(name)) parts.Add(new Part { Name = name, Path = file });
            }
            return ReadSequence(folder, parts, selection, token, progress);
        }

        private static bool Ends(string name, string suffix)
        {
            return name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
        }

        private static string Format(string name)
        {
            foreach (string format in Formats) if (Ends(name, format)) return format;
            return null;
        }

        private static bool IsPart(string name)
        {
            return Format(name) != null || (Ends(name, ".json") && !Ends(name, ".p6review.json"));
        }

        private static FrameSequence ReadSequence(string source, IEnumerable<Part> parts, string selected,
            CancellationToken token, IProgress<string> progress)
        {
            var files = new Dictionary<string, Part>(StringComparer.OrdinalIgnoreCase);
            foreach (Part part in parts)
            {
                if (files.ContainsKey(part.Name)) throw new InvalidDataException("ファイル名が重複しています。 " + part.Name);
                files.Add(part.Name, part);
            }
            string format = selected == null
                ? Formats.FirstOrDefault(s => files.Keys.Any(name => Ends(name, s))) : Format(selected);
            if (format == null)
                throw new InvalidDataException("変換結果が見つかりません。*.frame.bin などがあるフォルダーを選んでください。");

            var names = files.Keys.Where(name => Ends(name, format)).ToArray();
            Array.Sort(names, NaturalCompare);
            var result = new FrameSequence { Source = source, Frames = new Frame[names.Length] };
            var serializer = new DataContractJsonSerializer(typeof(Metadata));
            long total = 0;
            for (int index = 0; index < names.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                string name = names[index];
                if (selected != null && name.Equals(selected, StringComparison.OrdinalIgnoreCase)) result.Start = index;
                string stem = name.Substring(0, name.Length - format.Length);
                var frame = new Frame { Name = name };
                if (format == ".frame.bin")
                    frame.Data = files[name].Read(1600, 1600);
                else if (format == ".vram.bin")
                {
                    byte[] vram = files[name].Read(2048, 2048);
                    frame.Data = new byte[1600];
                    Buffer.BlockCopy(vram, 0, frame.Data, 0, 800);
                    Buffer.BlockCopy(vram, 1024, frame.Data, 800, 800);
                }
                else if (format == ".atr.bin" || format == ".chr.bin")
                {
                    frame.Data = new byte[1600];
                    for (int i = 0; i < 2; i++)
                    {
                        string file = stem + (i == 0 ? ".atr.bin" : ".chr.bin");
                        Part part;
                        if (!files.TryGetValue(file, out part)) throw new InvalidDataException(file + " がありません。");
                        Buffer.BlockCopy(part.Read(800, 800), 0, frame.Data, i * 800, 800);
                    }
                }
                else
                {
                    frame.Preview = true;
                    frame.Data = files[name].Read(0, 4 * 1024 * 1024);
                }

                total += frame.Data.Length;
                if (total > MaxBytes) throw new InvalidDataException("連番データが256 MBを超えました。フォルダーを分割するか、.frame.bin を選んでください。");
                Part meta;
                if (!frame.Preview && files.TryGetValue(stem + ".json", out meta))
                {
                    try { ReadMetadata(frame, meta, serializer); }
                    catch (SerializationException) { result.MetadataWarnings++; }
                    catch (InvalidDataException) { result.MetadataWarnings++; }
                    catch (IOException) { result.MetadataWarnings++; }
                }
                result.Frames[index] = frame;
                if (progress != null && index % 100 == 0)
                    progress.Report(String.Format("読み込み中   {0:N0} / {1:N0}", index + 1, names.Length));
            }
            return result;
        }

        private static void ReadMetadata(Frame frame, Part part, DataContractJsonSerializer serializer)
        {
            // External paths recorded by Converter are informational only.
            Metadata meta;
            using (var data = new MemoryStream(part.Read(0, 1024 * 1024)))
                meta = (Metadata)serializer.ReadObject(data);
            if (meta == null) return;
            frame.FontHash = meta.FontSha256;
            if (meta.PaletteRgb == null) return;
            if (meta.PaletteRgb.Length != 16) throw new InvalidDataException();
            int[] colors = new int[16];
            for (int i = 0; i < colors.Length; i++)
            {
                string hex = meta.PaletteRgb[i];
                if (hex == null || hex.Length != 6 ||
                    !Int32.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out colors[i]))
                    throw new InvalidDataException();
                colors[i] |= unchecked((int)0xff000000);
            }
            frame.Palette = colors;
        }

        // Compare digit runs by magnitude without converting them to fixed-width integers.
        internal static int NaturalCompare(string a, string b)
        {
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (Char.IsDigit(a[i]) && Char.IsDigit(b[j]))
                {
                    int left = i, right = j;
                    while (i < a.Length && Char.IsDigit(a[i])) i++;
                    while (j < b.Length && Char.IsDigit(b[j])) j++;
                    while (left < i - 1 && a[left] == '0') left++;
                    while (right < j - 1 && b[right] == '0') right++;
                    int cmp = (i - left).CompareTo(j - right);
                    if (cmp != 0) return cmp;
                    cmp = String.CompareOrdinal(a, left, b, right, i - left);
                    if (cmp != 0) return cmp;
                }
                else
                {
                    int cmp = Char.ToUpperInvariant(a[i++]).CompareTo(Char.ToUpperInvariant(b[j++]));
                    if (cmp != 0) return cmp;
                }
            }
            int rest = (a.Length - i).CompareTo(b.Length - j);
            return rest != 0 ? rest : String.CompareOrdinal(a, b);
        }
    }
}
