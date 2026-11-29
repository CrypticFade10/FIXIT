using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace Fixit
{
    internal sealed class Rename
    {
        public string Source { get; set; }
        public string Destination { get; set; }
        public string Status { get; set; }
        internal string Extension;
        internal long Length;
        internal DateTime Modified;
    }

    internal sealed class ScanResult
    {
        internal readonly List<Rename> Rows = new List<Rename>();
        internal int Scanned, Unknown, Errors, Skipped;
    }

    internal static class Scanner
    {
        private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
        private static readonly Dictionary<string, string> Brands = new Dictionary<string, string>
        {
            {"isom","mp4"}, {"iso2","mp4"}, {"iso3","mp4"}, {"avc1","mp4"},
            {"mp41","mp4"}, {"mp42","mp4"}, {"MSNV","mp4"}, {"mmp4","mp4"}, {"dash","mp4"},
            {"qt  ","mov"}, {"M4V ","m4v"}, {"M4A ","m4a"}, {"f4v ","f4v"}, {"f4a ","f4a"},
            {"heic","heic"}, {"heix","heic"}, {"hevc","heic"}, {"hevx","heic"},
            {"mif1","heif"}, {"msf1","heif"}, {"avif","avif"}, {"avis","avif"}
        };

        internal static ScanResult Scan(string root, CancellationToken token, IProgress<int> progress)
        {
            var result = new ScanResult();
            var pending = new Stack<string>();
            var targets = new Dictionary<string, Rename>(Paths);
            EnsureRegularPath(root, root);
            pending.Push(root);
            while (pending.Count != 0)
            {
                token.ThrowIfCancellationRequested();
                string directory = pending.Pop();
                try
                {
                    foreach (string path in Directory.EnumerateFileSystemEntries(directory))
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            var attributes = File.GetAttributes(path);
                            if ((attributes & FileAttributes.ReparsePoint) != 0)
                            {
                                result.Skipped++;
                                continue;
                            }
                            if ((attributes & FileAttributes.Directory) != 0)
                            {
                                pending.Push(path);
                                continue;
                            }

                            result.Scanned++;
                            if ((result.Scanned % 128) == 0 && progress != null)
                                progress.Report(result.Scanned);
                            var source = new FileInfo(path);
                            string extension = Detect(path);
                            if (extension == null)
                            {
                                result.Unknown++;
                                continue;
                            }
                            if (HasExtension(source.Extension, extension))
                                continue;

                            var row = new Rename
                            {
                                Source = path, Destination = Path.ChangeExtension(path, extension),
                                Status = "Ready", Extension = extension, Length = source.Length,
                                Modified = source.LastWriteTimeUtc
                            };
                            Rename previous;
                            if (targets.TryGetValue(row.Destination, out previous))
                                previous.Status = row.Status = "Name collision";
                            else
                                targets.Add(row.Destination, row);
                            if (Occupied(row.Destination))
                                row.Status = "Name collision";
                            result.Rows.Add(row);
                        }
                        catch (IOException) { result.Errors++; }
                        catch (UnauthorizedAccessException) { result.Errors++; }
                    }
                }
                catch (IOException) { if (Paths.Equals(directory, root)) throw; result.Errors++; }
                catch (UnauthorizedAccessException) { if (Paths.Equals(directory, root)) throw; result.Errors++; }
            }
            return result;
        }

        private static bool HasExtension(string existing, string detected)
        {
            string ext = existing.TrimStart('.').ToLowerInvariant();
            return ext == detected || (detected == "jpg" && ext == "jpeg")
                || (detected == "tif" && ext == "tiff") || (detected == "mid" && ext == "midi")
                || (detected == "mpg" && ext == "mpeg")
                || (detected == "ogg" && (ext == "oga" || ext == "ogv" || ext == "ogx" || ext == "opus" || ext == "spx"))
                || (detected == "mkv" && (ext == "mka" || ext == "mks" || ext == "mk3d"));
        }

        private static bool Occupied(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        private static void EnsureRegularPath(string root, string path)
        {
            while (path != null)
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("The path passes through a symbolic link or junction.");
                if (Paths.Equals(path, root))
                    break;
                path = Path.GetDirectoryName(path);
            }
        }

        internal static string Apply(string root, List<Rename> rows)
        {
            EnsureRegularPath(root, root);
            string log = Path.Combine(root, "FIXIT-Renames-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")
                + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".log");
            using (var stream = new FileStream(log, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.AutoFlush = true;
                writer.WriteLine("FIXIT rename log | " + DateTime.UtcNow.ToString("o"));
                foreach (Rename row in rows)
                {
                    writer.WriteLine("ATTEMPT\t{0}\t{1}", row.Source, row.Destination);
                    try
                    {
                        EnsureRegularPath(root, row.Source);
                        var current = new FileInfo(row.Source);
                        if (Occupied(row.Destination))
                            row.Status = "Name collision";
                        else if (current.Length != row.Length || current.LastWriteTimeUtc != row.Modified
                            || Detect(row.Source) != row.Extension)
                            row.Status = "Changed since scan";
                        else
                        {
                            File.Move(row.Source, row.Destination);
                            row.Status = "Renamed";
                        }
                    }
                    catch (IOException ex) { row.Status = "Failed: " + ex.Message; }
                    catch (UnauthorizedAccessException ex) { row.Status = "Failed: " + ex.Message; }
                    writer.WriteLine("{0}\t{1}\t{2}", row.Status, row.Source, row.Destination);
                }
            }
            return log;
        }

        internal static string Detect(string path)
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var header = new BinaryReader(stream).ReadBytes(4096);
                if (Is(header, 0, 0xff, 0xd8, 0xff)) return "jpg";
                if (Is(header, 0, 0x89, 0x50, 0x4e, 0x47, 13, 10, 26, 10)) return "png";
                if (At(header, 0, "GIF87a") || At(header, 0, "GIF89a")) return "gif";
                if (At(header, 0, "BM") && header.Length >= 26 && Is(header, 6, 0, 0, 0, 0)) return "bmp";
                if (Is(header, 0, 0, 0, 1, 0) && header.Length >= 22 && (header[4] != 0 || header[5] != 0)) return "ico";
                if (At(header, 0, "II") && Is(header, 2, 0x2a, 0) && At(header, 8, "CR") && Is(header, 10, 2, 0)) return "cr2";
                if (Is(header, 0, 0x49, 0x49, 0xbc, 0)) return "rw2";
                if (At(header, 0, "FUJIFILMCCD-RAW")) return "raf";
                if (Is(header, 0, 0x49, 0x49, 0x2a, 0) || Is(header, 0, 0x4d, 0x4d, 0, 0x2a)) return "tif";
                if (Is(header, 0, 0, 0, 0, 12) && At(header, 4, "jP  ") && Is(header, 8, 13, 10, 0x87, 10)) return "jp2";
                if (At(header, 0, "RIFF") || At(header, 0, "RF64"))
                {
                    if (At(header, 8, "WAVE")) return "wav";
                    if (At(header, 8, "AVI ")) return "avi";
                    if (At(header, 8, "WEBP")) return "webp";
                    return null;
                }
                if (At(header, 4, "ftyp")) return Bmff(header, stream.Length);
                if (Is(header, 0, 0x1a, 0x45, 0xdf, 0xa3)) return Ebml(header);
                if (Is(header, 0, 0, 0, 1, 0xba) || Is(header, 0, 0, 0, 1, 0xb3)) return "mpg";
                if (At(header, 0, "ID3") && header.Length >= 10 && header[3] >= 2 && header[3] <= 4) return "mp3";
                if (header.Length >= 7 && header[0] == 0xff && (header[1] & 0xf6) == 0xf0
                    && (header[2] & 0x3c) < 0x34 && (((header[3] & 3) << 11) | (header[4] << 3) | (header[5] >> 5)) >= 7) return "aac";
                if (At(header, 0, "fLaC")) return "flac";
                if (At(header, 0, "OggS") && Is(header, 4, 0)) return "ogg";
                if (At(header, 0, "MThd") && Is(header, 4, 0, 0, 0, 6)) return "mid";
                if (At(header, 0, "%PDF-")) return "pdf";
                if (At(header, 0, "{\\rtf")) return "rtf";
                if (Is(header, 0, 0x50, 0x4b, 3, 4) || Is(header, 0, 0x50, 0x4b, 5, 6))
                    return ZipType(stream);
                if (Is(header, 0, 0x1f, 0x8b, 8)) return "gz";
                if (At(header, 0, "BZh") && header.Length >= 4 && header[3] >= '1' && header[3] <= '9') return "bz2";
                if (Is(header, 0, 0x37, 0x7a, 0xbc, 0xaf, 0x27, 0x1c)) return "7z";
                if (Is(header, 0, 0x52, 0x61, 0x72, 0x21, 0x1a, 7, 0)
                    || Is(header, 0, 0x52, 0x61, 0x72, 0x21, 0x1a, 7, 1, 0)) return "rar";
                if (At(header, 0, "ITSF") && header.Length >= 12) return "chm";
                if (At(header, 0, "OTTO")) return "otf";
                if (Is(header, 0, 0, 1, 0, 0) && header.Length >= 12 && (header[4] != 0 || header[5] != 0)) return "ttf";
                if (At(header, 0, "wOFF")) return "woff";
                if (At(header, 0, "wOF2")) return "woff2";
                if (stream.Length >= 32775)
                {
                    stream.Position = 32768;
                    byte[] descriptor = new BinaryReader(stream).ReadBytes(7);
                    if (At(descriptor, 1, "CD001") && descriptor[6] == 1
                        && (descriptor[0] <= 3 || descriptor[0] == 255)) return "iso";
                }
                return null;
            }
        }

        private static string ZipType(Stream stream)
        {
            stream.Position = 0;
            try
            {
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, true))
                {
                    if (archive.GetEntry("[Content_Types].xml") != null)
                    {
                        var content = archive.GetEntry("[Content_Types].xml");
                        if (content.Length > 1024 * 1024) return null;
                        using (var reader = System.Xml.XmlReader.Create(content.Open(),
                            new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, MaxCharactersInDocument = 1024 * 1024, CloseInput = true }))
                        {
                            string detected = null;
                            while (reader.Read())
                            {
                                if (reader.NodeType != System.Xml.XmlNodeType.Element || reader.LocalName != "Override") continue;
                                string part = reader.GetAttribute("PartName");
                                string type = reader.GetAttribute("ContentType");
                                string extension = OfficeType(part, type);
                                if (extension == null || archive.GetEntry(part.Substring(1)) == null) continue;
                                if (detected != null && detected != extension) return null;
                                detected = extension;
                            }
                            return detected;
                        }
                    }
                    var mime = archive.GetEntry("mimetype");
                    if (mime != null && mime.Length == 20 && archive.GetEntry("META-INF/container.xml") != null)
                    {
                        using (var reader = new BinaryReader(mime.Open()))
                            if (At(reader.ReadBytes(20), 0, "application/epub+zip")) return "epub";
                    }
                    if (mime != null || archive.GetEntry("AndroidManifest.xml") != null
                        || archive.GetEntry("META-INF/MANIFEST.MF") != null
                        || archive.GetEntry("META-INF/mozilla.rsa") != null
                        || archive.GetEntry("manifest.json") != null) return null;
                    return "zip";
                }
            }
            catch (InvalidDataException) { return null; }
            catch (System.Xml.XmlException) { return null; }
        }

        private static string OfficeType(string part, string type)
        {
            switch (part)
            {
                case "/word/document.xml":
                    if (type == "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml") return "docx";
                    if (type == "application/vnd.ms-word.document.macroEnabled.main+xml") return "docm";
                    if (type == "application/vnd.openxmlformats-officedocument.wordprocessingml.template.main+xml") return "dotx";
                    if (type == "application/vnd.ms-word.template.macroEnabledTemplate.main+xml") return "dotm";
                    break;
                case "/xl/workbook.xml":
                    if (type == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml") return "xlsx";
                    if (type == "application/vnd.ms-excel.sheet.macroEnabled.main+xml") return "xlsm";
                    if (type == "application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml") return "xltx";
                    if (type == "application/vnd.ms-excel.template.macroEnabled.main+xml") return "xltm";
                    break;
                case "/xl/workbook.bin":
                    if (type == "application/vnd.ms-excel.sheet.binary.macroEnabled.main") return "xlsb";
                    break;
                case "/ppt/presentation.xml":
                    if (type == "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml") return "pptx";
                    if (type == "application/vnd.ms-powerpoint.presentation.macroEnabled.main+xml") return "pptm";
                    if (type == "application/vnd.openxmlformats-officedocument.presentationml.slideshow.main+xml") return "ppsx";
                    if (type == "application/vnd.ms-powerpoint.slideshow.macroEnabled.main+xml") return "ppsm";
                    if (type == "application/vnd.openxmlformats-officedocument.presentationml.template.main+xml") return "potx";
                    if (type == "application/vnd.ms-powerpoint.template.macroEnabled.main+xml") return "potm";
                    break;
            }
            return null;
        }

        private static string Bmff(byte[] data, long length)
        {
            if (data.Length < 16) return null;
            uint size = ((uint)data[0] << 24) | ((uint)data[1] << 16) | ((uint)data[2] << 8) | data[3];
            if (size < 16 || size > length || (size % 4) != 0) return null;
            string major;
            Brands.TryGetValue(Encoding.ASCII.GetString(data, 8, 4), out major);
            if (major != "mp4" && major != "heif" && major != null) return major;

            string specific = null;
            for (int offset = 16; offset + 4 <= Math.Min(size, data.Length); offset += 4)
            {
                string compatible;
                if (!Brands.TryGetValue(Encoding.ASCII.GetString(data, offset, 4), out compatible)) continue;
                if (compatible == "mp4" || compatible == "heif") continue;
                if (specific != null && specific != compatible) return null;
                specific = compatible;
            }
            return specific ?? major;
        }

        private static string Ebml(byte[] bytes)
        {
            int position = 4;
            int size = Vint(bytes, ref position, false);
            if (size < 0 || size > bytes.Length - position) return null;
            int end = position + size;
            while (position < end)
            {
                int id = Vint(bytes, ref position, true);
                int length = Vint(bytes, ref position, false);
                if (id < 0 || length < 0 || length > end - position) return null;
                if (id == 0x4282)
                {
                    if (length == 4 && At(bytes, position, "webm")) return "webm";
                    if (length == 8 && At(bytes, position, "matroska")) return "mkv";
                    return null;
                }
                position += length;
            }
            return null;
        }

        private static int Vint(byte[] bytes, ref int position, bool keepMarker)
        {
            if (position >= bytes.Length || bytes[position] == 0) return -1;
            int mask = 128;
            int count = 1;
            int value = bytes[position++];
            while ((value & mask) == 0) { mask >>= 1; count++; }
            if (count > 4 || count - 1 > bytes.Length - position) return -1;
            if (!keepMarker) value &= mask - 1;
            for (int i = 1; i < count; i++) value = (value << 8) | bytes[position++];
            if (!keepMarker && value == (1 << (7 * count)) - 1) return -1;
            return value;
        }

        private static bool At(byte[] data, int offset, string value)
        {
            if (data.Length - offset < value.Length) return false;
            for (int i = 0; i < value.Length; i++)
                if (data[offset + i] != value[i]) return false;
            return true;
        }

        private static bool Is(byte[] data, int offset, params byte[] value)
        {
            if (data.Length - offset < value.Length) return false;
            for (int i = 0; i < value.Length; i++)
                if (data[offset + i] != value[i]) return false;
            return true;
        }
    }
}


