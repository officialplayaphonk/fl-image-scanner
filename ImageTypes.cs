using System;
using System.Text;

namespace FLImageScanner
{
    internal static class ImageTypes
    {
        private const int MaxTextPrefix = 4096;
        private static readonly char[] PathSeparators = { '/', '\\' };

        internal static string FromBytes(byte[] bytes, int offset, int length)
        {
            if (bytes == null) throw new ArgumentNullException("bytes");
            if (offset < 0 || offset > bytes.Length) throw new ArgumentOutOfRangeException("offset");
            if (length < 0 || length > bytes.Length - offset) throw new ArgumentOutOfRangeException("length");

            int end = offset + length;
            if (Matches(bytes, offset, end, "\u0089PNG\r\n\u001a\n")) return "PNG";
            if (Matches(bytes, offset, end, "\u00ff\u00d8\u00ff")) return "JPEG";
            if (Matches(bytes, offset, end, "GIF87a") || Matches(bytes, offset, end, "GIF89a")) return "GIF";
            if (Matches(bytes, offset, end, "BM")) return "BMP";
            if (length >= 14 && Matches(bytes, offset, end, "RIFF") &&
                Matches(bytes, offset + 8, end, "WEBPVP")) return "WebP";
            if (Matches(bytes, offset, end, "II*\0") || Matches(bytes, offset, end, "MM\0*") ||
                Matches(bytes, offset, end, "II+\0") || Matches(bytes, offset, end, "MM\0+")) return "TIFF";
            if (length >= 6 && (bytes[offset + 4] != 0 || bytes[offset + 5] != 0))
            {
                if (Matches(bytes, offset, end, "\0\0\u0001\0")) return "ICO";
                if (Matches(bytes, offset, end, "\0\0\u0002\0")) return "CUR";
            }
            if (Matches(bytes, offset, end, "\0\0\0\u000cjP  \r\n\u0087\n") ||
                Matches(bytes, offset, end, "\u00ffO\u00ffQ")) return "JPEG 2000";
            if (Matches(bytes, offset, end, "\0\0\0\u000cJXL \r\n\u0087\n") ||
                Matches(bytes, offset, end, "\u00ff\n")) return "JPEG XL";
            if (Matches(bytes, offset, end, "8BPS")) return "Photoshop";
            if (Matches(bytes, offset, end, "DDS ")) return "DDS";
            if (Matches(bytes, offset, end, "v/1\u0001")) return "OpenEXR";
            if (Matches(bytes, offset, end, "#?RADIANCE") || Matches(bytes, offset, end, "#?RGBE")) return "Radiance HDR";
            if (Matches(bytes, offset, end, "qoif")) return "QOI";
            if (LooksLikeDib(bytes, offset, length)) return "DIB";

            string container = ImageContainerType(bytes, offset, length);
            if (container != null) return container;
            return LooksLikeSvg(bytes, offset, length) ? "SVG" : null;
        }

        internal static string FromName(string filename)
        {
            switch (Extension(filename))
            {
                case ".bmp": return "BMP";
                case ".dib": return "DIB";
                case ".png": case ".apng": return "PNG";
                case ".jpg": case ".jpeg": case ".jpe": case ".jfif": return "JPEG";
                case ".gif": return "GIF";
                case ".webp": return "WebP";
                case ".tif": case ".tiff": return "TIFF";
                case ".ico": return "ICO";
                case ".cur": return "CUR";
                case ".svg": case ".svgz": return "SVG";
                case ".avif": return "AVIF";
                case ".heic": case ".heif": case ".heics": case ".heifs": return "HEIF";
                case ".jp2": case ".j2c": case ".j2k": case ".jpc": case ".jpf": case ".jpx": return "JPEG 2000";
                case ".jxl": return "JPEG XL";
                case ".psd": case ".psb": return "Photoshop";
                case ".dds": return "DDS";
                case ".exr": return "OpenEXR";
                case ".hdr": return "Radiance HDR";
                case ".qoi": return "QOI";
                case ".tga": return "TGA";
                case ".pcx": return "PCX";
                default: return null;
            }
        }

        internal static bool IsAudioName(string filename)
        {
            switch (Extension(filename))
            {
                case ".wav": case ".wave": case ".bwf": case ".rf64":
                case ".aif": case ".aiff": case ".aifc": case ".wv":
                case ".mp3": case ".ogg": case ".oga": case ".flac":
                case ".rex": case ".rx2": case ".rcy":
                    return true;
                default:
                    return false;
            }
        }

        private static string Extension(string filename)
        {
            if (String.IsNullOrEmpty(filename)) return null;
            int start = filename.LastIndexOfAny(PathSeparators) + 1;
            int end = filename.Length;
            if (start == 0 && end >= 2 && filename[1] == ':') start = 2;
            if (filename.IndexOf(':', start) >= 0) return null;
            while (end > start && (filename[end - 1] == ' ' || filename[end - 1] == '.')) end--;
            int lastDot = end;
            while (lastDot > start && filename[lastDot - 1] != '.') lastDot--;
            if (lastDot == start || end - lastDot > 7) return null;
            return filename.Substring(lastDot - 1, end - lastDot + 1).ToLowerInvariant();
        }

        private static bool Matches(byte[] bytes, int start, int end, string prefix)
        {
            if (prefix.Length > end - start) return false;
            for (int position = 0; position < prefix.Length; position++)
            {
                if (bytes[start + position] != prefix[position]) return false;
            }
            return true;
        }

        private static int UInt16LE(byte[] bytes, int index)
        {
            return bytes[index] | (bytes[index + 1] << 8);
        }

        private static int Int32LE(byte[] bytes, int index)
        {
            return UInt16LE(bytes, index) | (UInt16LE(bytes, index + 2) << 16);
        }

        private static bool LooksLikeDib(byte[] bytes, int start, int length)
        {
            if (length < 12) return false;
            int size = Int32LE(bytes, start);
            if (size == 12)
            {
                int depth = UInt16LE(bytes, start + 10);
                return UInt16LE(bytes, start + 4) > 0 && UInt16LE(bytes, start + 6) > 0 &&
                    UInt16LE(bytes, start + 8) == 1 && (depth == 1 || depth == 4 || depth == 8 || depth == 24);
            }
            if (length < size || (size != 40 && size != 52 && size != 56 && size != 108 && size != 124)) return false;
            int bits = UInt16LE(bytes, start + 14);
            return Int32LE(bytes, start + 4) > 0 && Int32LE(bytes, start + 8) != 0 &&
                UInt16LE(bytes, start + 12) == 1 &&
                (bits == 1 || bits == 4 || bits == 8 || bits == 16 || bits == 24 || bits == 32);
        }

        private static string ImageContainerType(byte[] bytes, int start, int length)
        {
            int end = start + length;
            if (length < 16 || !Matches(bytes, start + 4, end, "ftyp")) return null;
            uint size = ((uint)bytes[start] << 24) | ((uint)bytes[start + 1] << 16) |
                ((uint)bytes[start + 2] << 8) | bytes[start + 3];
            if (size < 16 || size % 4 != 0) return null;
            int boxEnd = start + (int)Math.Min(size, (uint)Math.Min(length, MaxTextPrefix));
            bool heif = false;
            for (int brand = start + 8; brand <= boxEnd - 4; brand += 4)
            {
                // The second word is the minor version, between the major and compatible brands.
                if (brand == start + 12) continue;
                if (Matches(bytes, brand, boxEnd, "avif") || Matches(bytes, brand, boxEnd, "avis")) return "AVIF";
                heif |= Matches(bytes, brand, boxEnd, "mif1") || Matches(bytes, brand, boxEnd, "msf1") ||
                    Matches(bytes, brand, boxEnd, "heic") || Matches(bytes, brand, boxEnd, "heix") ||
                    Matches(bytes, brand, boxEnd, "hevc") || Matches(bytes, brand, boxEnd, "hevx") ||
                    Matches(bytes, brand, boxEnd, "heim") || Matches(bytes, brand, boxEnd, "heis") ||
                    Matches(bytes, brand, boxEnd, "hevm") || Matches(bytes, brand, boxEnd, "hevs");
            }
            return heif ? "HEIF" : null;
        }

        private static bool LooksLikeSvg(byte[] bytes, int offset, int length)
        {
            if (length == 0) return false;
            length = Math.Min(length, MaxTextPrefix);
            int end = offset + length;
            Encoding encoding = Encoding.UTF8;
            if (Matches(bytes, offset, end, "\u00ff\u00fe")) encoding = Encoding.Unicode;
            else if (Matches(bytes, offset, end, "\u00fe\u00ff")) encoding = Encoding.BigEndianUnicode;
            else if (bytes[offset] != '<' && !IsXmlSpace((char)bytes[offset]) &&
                !Matches(bytes, offset, end, "\u00ef\u00bb\u00bf")) return false;

            // Look only at the leading text. No XML parser, entities, or resource loading is used.
            string text = encoding.GetString(bytes, offset, length);
            int cursor = text.Length > 0 && text[0] == '\ufeff' ? 1 : 0;
            while (cursor < text.Length)
            {
                while (cursor < text.Length && IsXmlSpace(text[cursor])) cursor++;
                if (At(text, cursor, "<?"))
                {
                    cursor = text.IndexOf("?>", cursor + 2, StringComparison.Ordinal);
                    if (cursor < 0) return false;
                    cursor += 2;
                    continue;
                }
                if (At(text, cursor, "<!--"))
                {
                    cursor = text.IndexOf("-->", cursor + 4, StringComparison.Ordinal);
                    if (cursor < 0) return false;
                    cursor += 3;
                    continue;
                }
                if (At(text, cursor, "<!DOCTYPE") && cursor + 9 < text.Length && IsXmlSpace(text[cursor + 9]))
                {
                    cursor = EndOfDoctype(text, cursor + 10);
                    if (cursor < 0) return false;
                    continue;
                }
                return At(text, cursor, "<svg") && cursor + 4 < text.Length &&
                    (IsXmlSpace(text[cursor + 4]) || text[cursor + 4] == '>' || text[cursor + 4] == '/');
            }
            return false;
        }

        private static int EndOfDoctype(string text, int cursor)
        {
            int bracketDepth = 0;
            char quote = '\0';
            for (; cursor < text.Length; cursor++)
            {
                char value = text[cursor];
                if (quote != '\0')
                {
                    if (value == quote) quote = '\0';
                    continue;
                }
                if (value == '"' || value == '\'') quote = value;
                else if (value == '[') bracketDepth++;
                else if (value == ']' && bracketDepth > 0) bracketDepth--;
                else if (value == '>' && bracketDepth == 0) return cursor + 1;
            }
            return -1;
        }

        private static bool IsXmlSpace(char value)
        {
            return value == ' ' || value == '\t' || value == '\r' || value == '\n';
        }

        private static bool At(string value, int start, string prefix)
        {
            return prefix.Length <= value.Length - start &&
                String.CompareOrdinal(value, start, prefix, 0, prefix.Length) == 0;
        }
    }
}
