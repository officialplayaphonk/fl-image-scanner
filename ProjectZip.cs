using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace FLImageScanner
{
    internal static class ProjectZip
    {
        private const int MaxEntries = 10000;
        private const long MaxExpandedBytes = 4L * 1024 * 1024 * 1024;
        private const int MaxDirectoryBytes = 32 * 1024 * 1024;
        private const int BufferSize = 64 * 1024;
        private const int SignatureBytes = 4096;
        private static readonly Encoding LegacyEncoding = Encoding.GetEncoding(437);
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly uint[] CrcTable = BuildCrcTable();
        private static readonly HashSet<string> DeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM\u00b9", "COM\u00b2", "COM\u00b3",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT\u00b9", "LPT\u00b2", "LPT\u00b3"
        };

        internal static void Scan(Stream input, Stream output, ScanReport report, CancellationToken cancellation)
        {
            List<Member> members = ReadDirectory(input, cancellation);
            using (var archive = new ZipArchive(input, ZipArchiveMode.Read, true, LegacyEncoding))
            {
                Require(archive.Entries.Count == members.Count, "directory entry counts disagree.");
                Dictionary<string, Member> paths = IndexMembers(archive, members, cancellation);
                Dictionary<string, string> imagesByName = Inventory(members, report, cancellation);
                if (!members.Exists(member => member.IsProject))
                {
                    report.Block("The ZIP has no .flp project member.");
                    return;
                }

                byte[] buffer = new byte[BufferSize];
                if (output == null)
                {
                    ProcessMembers(members, paths, imagesByName, null, buffer, report, cancellation);
                }
                else
                {
                    // Framework ZIP writing marks names as UTF-8 only for its shared UTF-8 encoding.
                    using (var rebuilt = new ZipArchive(output, ZipArchiveMode.Create, true, Encoding.UTF8))
                    {
                        ProcessMembers(members, paths, imagesByName, rebuilt, buffer, report, cancellation);
                    }
                }
            }
        }

        private static Dictionary<string, Member> IndexMembers(ZipArchive archive, List<Member> members,
            CancellationToken cancellation)
        {
            var paths = new Dictionary<string, Member>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < members.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                Member member = members[i];
                member.Entry = archive.Entries[i];
                Require(member.Entry.FullName == member.Name && member.Entry.Length == member.Length
                    && member.Entry.CompressedLength == member.CompressedLength, "directory decoding disagrees.");
                Require(!paths.ContainsKey(member.Key), "contains duplicate or aliased member paths.");
                paths.Add(member.Key, member);
            }

            foreach (Member member in members)
            {
                int slash = member.Key.IndexOf('/');
                while (slash >= 0)
                {
                    Member parent;
                    if (paths.TryGetValue(member.Key.Substring(0, slash), out parent))
                    {
                        Require(parent.IsDirectory, "uses the same path as a file and a directory.");
                    }
                    slash = member.Key.IndexOf('/', slash + 1);
                }
            }
            return paths;
        }

        private static Dictionary<string, string> Inventory(List<Member> members, ScanReport report,
            CancellationToken cancellation)
        {
            var imagesByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            byte[] prefix = new byte[SignatureBytes];
            foreach (Member member in members)
            {
                cancellation.ThrowIfCancellationRequested();
                if (member.IsDirectory || member.IsProject || member.IsPreset) continue;
                int count = (int)Math.Min(prefix.Length, member.Length);
                using (Stream data = member.Entry.Open()) ReadExactly(data, prefix, count);
                string signature = ImageTypes.FromBytes(prefix, 0, count);
                string extension = ImageTypes.FromName(member.Key);
                member.ImageType = signature ?? extension;
                if (member.ImageType != null)
                {
                    string details = signature == null ? extension + " by extension (unrecognized header)" : signature + " by header";
                    if (signature != null && extension == null) details += " (no recognized image extension)";
                    if (signature != null && extension != null && !String.Equals(signature, extension, StringComparison.OrdinalIgnoreCase))
                    {
                        details += " (extension indicates " + extension + ")";
                    }
                    report.ArchiveImage(member.Name + " / " + details + ".");
                }
                if (member.Key.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                    || (count >= 4 && (BitConverter.ToUInt32(prefix, 0) == 0x04034b50
                        || BitConverter.ToUInt32(prefix, 0) == 0x06054b50)))
                {
                    report.Log("INFO", member.Name + " / Nested ZIP asset. Contents outside scan.");
                }
            }
            foreach (Member member in members)
            {
                if (member.IsDirectory) continue;
                string leaf = FilePart(member.Key);
                string registered;
                if (!imagesByName.TryGetValue(leaf, out registered)) imagesByName.Add(leaf, member.ImageType);
                else if (registered == null || member.ImageType == null) imagesByName[leaf] = null;
                else if (registered != member.ImageType) imagesByName[leaf] = "mixed image types";
            }
            return imagesByName;
        }

        private static string FindBundledImage(string name, Member project, Dictionary<string, Member> paths,
            Dictionary<string, string> imagesByName)
        {
            string key = name.Replace('\\', '/').Normalize(NormalizationForm.FormC);
            int relativeStart = 0;
            while (relativeStart <= key.Length - 2 && key[relativeStart] == '.' && key[relativeStart + 1] == '/') relativeStart += 2;
            if (relativeStart > 0) key = key.Substring(relativeStart);
            Member asset;
            int slash = project.Key.LastIndexOf('/');
            if (slash >= 0 && paths.TryGetValue(project.Key.Substring(0, slash + 1) + key, out asset))
            {
                return asset.ImageType;
            }
            if (paths.TryGetValue(key, out asset)) return asset.ImageType;
            string imageType;
            return imagesByName.TryGetValue(FilePart(key), out imageType) ? imageType : null;
        }

        private static string FilePart(string name)
        {
            return name.Substring(name.LastIndexOf('/') + 1);
        }

        private static void ProcessMembers(List<Member> members, Dictionary<string, Member> paths,
            Dictionary<string, string> imagesByName, ZipArchive rebuilt, byte[] buffer, ScanReport report,
            CancellationToken cancellation)
        {
            foreach (Member member in members)
            {
                cancellation.ThrowIfCancellationRequested();
                if (member.IsPreset && report.Mode == CleanupMode.DeletePlugins)
                    report.Log("INFO", member.Name + " / Bundled preset outside plugin deletion.");

                if (member.IsProject || (member.IsPreset && report.Mode == CleanupMode.DeleteImages))
                {
                    byte[] original = new byte[(int)member.Length];
                    using (Stream data = member.Entry.Open()) Transfer(data, null, original, member, buffer, cancellation);
                    byte[] cleaned = Flp.Scan(original, member.Name, report,
                        name => FindBundledImage(name, member, paths, imagesByName), cancellation, member.IsPreset);
                    if (rebuilt != null && report.BlockerCount == 0)
                    {
                        byte[] content = cleaned ?? original;
                        using (Stream target = NewEntry(rebuilt, member).Open())
                        {
                            for (int offset = 0; offset < content.Length;)
                            {
                                cancellation.ThrowIfCancellationRequested();
                                int count = Math.Min(BufferSize, content.Length - offset);
                                target.Write(content, offset, count);
                                offset += count;
                            }
                        }
                    }
                }
                else if (rebuilt == null || report.BlockerCount > 0)
                {
                    using (Stream data = member.Entry.Open()) Transfer(data, null, null, member, buffer, cancellation);
                }
                else
                {
                    using (Stream data = member.Entry.Open())
                    using (Stream target = NewEntry(rebuilt, member).Open())
                    {
                        Transfer(data, target, null, member, buffer, cancellation);
                    }
                }
            }
        }

        private static ZipArchiveEntry NewEntry(ZipArchive output, Member member)
        {
            string name = member.Name.Replace('\\', '/');
            CompressionLevel level = CompressionLevel.Fastest;
            if (member.Method == 0) level = CompressionLevel.NoCompression;
            else if (member.IsProject || member.IsPreset) level = CompressionLevel.Optimal;
            ZipArchiveEntry result = output.CreateEntry(name, level);
            DateTimeOffset time = member.Entry.LastWriteTime;
            if (time.Year >= 1980 && time.Year <= 2107) result.LastWriteTime = time;
            return result;
        }

        private static void Transfer(Stream input, Stream output, byte[] project, Member member, byte[] buffer,
            CancellationToken cancellation)
        {
            uint crc = UInt32.MaxValue;
            long remaining = member.Length;
            while (remaining > 0)
            {
                cancellation.ThrowIfCancellationRequested();
                int count = (int)Math.Min(buffer.Length, remaining);
                int offset = project == null ? 0 : (int)(member.Length - remaining);
                byte[] target = project ?? buffer;
                int bytesRead = input.Read(target, offset, count);
                Require(bytesRead != 0, "member ended before its declared length: " + member.Name);
                for (int i = offset; i < offset + bytesRead; i++) crc = (crc >> 8) ^ CrcTable[(crc ^ target[i]) & 255];
                if (output != null) output.Write(target, offset, bytesRead);
                remaining -= bytesRead;
            }
            Require(input.ReadByte() < 0, "member expands beyond its declared length: " + member.Name);
            Require((crc ^ UInt32.MaxValue) == member.Crc, "member failed its CRC check: " + member.Name);
        }

        private static List<Member> ReadDirectory(Stream input, CancellationToken cancellation)
        {
            Require(input.CanRead && input.CanSeek && input.Length >= 22, "end of directory is missing.");
            byte[] tail = new byte[(int)Math.Min(65535 + 22, input.Length)];
            input.Position = input.Length - tail.Length;
            ReadExactly(input, tail, tail.Length);
            int end = tail.Length - 22;
            while (end >= 0 && (BitConverter.ToUInt32(tail, end) != 0x06054b50 || U16(tail, end + 20) != tail.Length - end - 22)) end--;
            Require(end >= 0, "end of directory is missing or followed by extra data.");
            Require(U16(tail, end + 4) == 0 && U16(tail, end + 6) == 0
                && U16(tail, end + 8) == U16(tail, end + 10), "multi-volume archives are unsupported.");

            long directoryEnd = input.Length - tail.Length + end;
            long count = U16(tail, end + 10);
            long size = BitConverter.ToUInt32(tail, end + 12);
            long start = BitConverter.ToUInt32(tail, end + 16);
            if (count == UInt16.MaxValue || size == UInt32.MaxValue || start == UInt32.MaxValue)
            {
                ReadZip64End(input, ref directoryEnd, ref count, ref size, ref start);
            }
            Require(count <= MaxEntries && size <= MaxDirectoryBytes, "directory exceeds the scan limits.");
            Require(start <= directoryEnd && size == directoryEnd - start, "directory bounds are inconsistent.");

            input.Position = start;
            var members = new List<Member>((int)count);
            byte[] header = new byte[46];
            long expanded = 0;
            for (int i = 0; i < count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                Require(input.Position <= directoryEnd - header.Length, "central directory is incomplete.");
                ReadExactly(input, header, header.Length);
                Require(BitConverter.ToUInt32(header, 0) == 0x02014b50, "central directory record is invalid.");
                var member = new Member();
                member.Flags = U16(header, 8);
                member.Method = U16(header, 10);
                member.Crc = BitConverter.ToUInt32(header, 16);
                member.CompressedLength = BitConverter.ToUInt32(header, 20);
                member.Length = BitConverter.ToUInt32(header, 24);
                int nameLength = U16(header, 28);
                int extraLength = U16(header, 30);
                int commentLength = U16(header, 32);
                int disk = U16(header, 34);
                uint attributes = BitConverter.ToUInt32(header, 38);
                member.LocalOffset = BitConverter.ToUInt32(header, 42);

                Require((member.Flags & ~0x080e) == 0 && (member.Method == 0 || member.Method == 8),
                    "contains an encrypted member or unsupported compression.");
                Require(nameLength > 0 && nameLength <= 4096 && input.Position <= directoryEnd - nameLength - extraLength - commentLength,
                    "central directory member metadata is incomplete or too long.");
                member.RawName = new byte[nameLength];
                ReadExactly(input, member.RawName, nameLength);
                try
                {
                    Encoding encoding = (member.Flags & 0x800) != 0 ? StrictUtf8 : LegacyEncoding;
                    member.Name = encoding.GetString(member.RawName);
                }
                catch (DecoderFallbackException)
                {
                    throw new InvalidDataException("ZIP member name is not valid UTF-8.");
                }
                byte[] extra = new byte[extraLength];
                ReadExactly(input, extra, extraLength);
                input.Position += commentLength;
                ReadZip64Extra(extra, ref member.Length, ref member.CompressedLength, ref member.LocalOffset, ref disk);
                Require(disk == 0, "multi-volume archives are unsupported.");
                Require(member.Length <= MaxExpandedBytes - expanded, "expanded data exceeds the 4 GiB scan limit.");
                Require(member.Method != 0 || member.Length == member.CompressedLength, "stored member sizes disagree.");
                expanded += member.Length;
                SetMemberPath(member, attributes);
                Require((!member.IsProject && !member.IsPreset) || member.Length <= ScanService.MaxProjectBytes,
                    "FL Studio member exceeds the 128 MiB scan limit: " + member.Name);
                members.Add(member);
            }
            Require(input.Position == directoryEnd, "central directory size disagrees with its member records.");
            VerifyLocalHeaders(input, start, members, cancellation);
            return members;
        }

        private static void ReadZip64End(Stream input, ref long end, ref long count, ref long size, ref long start)
        {
            Require(end >= 20, "ZIP64 directory locator is missing.");
            input.Position = end - 20;
            byte[] locator = new byte[20];
            ReadExactly(input, locator, locator.Length);
            Require(BitConverter.ToUInt32(locator, 0) == 0x07064b50 && BitConverter.ToUInt32(locator, 4) == 0
                && BitConverter.ToUInt32(locator, 16) == 1, "ZIP64 directory locator is invalid.");
            long offset = ReadInt64(locator, 8);
            Require(offset <= end - 76, "ZIP64 directory record has an invalid offset.");
            input.Position = offset;
            byte[] header = new byte[56];
            ReadExactly(input, header, header.Length);
            Require(BitConverter.ToUInt32(header, 0) == 0x06064b50 && ReadInt64(header, 4) == end - 32 - offset
                && BitConverter.ToUInt32(header, 16) == 0 && BitConverter.ToUInt32(header, 20) == 0,
                "ZIP64 directory record is invalid.");
            long count64 = ReadInt64(header, 32);
            long size64 = ReadInt64(header, 40);
            long start64 = ReadInt64(header, 48);
            Require(ReadInt64(header, 24) == count64 && (count == UInt16.MaxValue || count == count64)
                && (size == UInt32.MaxValue || size == size64) && (start == UInt32.MaxValue || start == start64),
                "ZIP64 directory records disagree.");
            count = count64;
            size = size64;
            start = start64;
            end = offset;
        }

        private static void ReadZip64Extra(byte[] extra, ref long size, ref long compressed, ref long offset, ref int disk)
        {
            if (size != UInt32.MaxValue && compressed != UInt32.MaxValue && offset != UInt32.MaxValue && disk != UInt16.MaxValue) return;
            int position = 0;
            while (position <= extra.Length - 4)
            {
                int kind = U16(extra, position);
                int length = U16(extra, position + 2);
                position += 4;
                Require(position <= extra.Length - length, "ZIP64 member metadata is truncated.");
                int end = position + length;
                if (kind == 1)
                {
                    ReadZip64Field(extra, ref position, end, ref size);
                    ReadZip64Field(extra, ref position, end, ref compressed);
                    ReadZip64Field(extra, ref position, end, ref offset);
                    if (disk == UInt16.MaxValue)
                    {
                        Require(position <= end - 4 && BitConverter.ToUInt32(extra, position) == 0,
                            "multi-volume archives are unsupported.");
                        disk = 0;
                    }
                    return;
                }
                position = end;
            }
            throw new InvalidDataException("ZIP64 member metadata is missing.");
        }

        private static void ReadZip64Field(byte[] data, ref int position, int end, ref long field)
        {
            if (field != UInt32.MaxValue) return;
            Require(position <= end - 8, "ZIP64 member metadata is truncated.");
            field = ReadInt64(data, position);
            position += 8;
        }

        private static void SetMemberPath(Member member, uint attributes)
        {
            string path = member.Name.Replace('\\', '/').Normalize(NormalizationForm.FormC);
            member.IsDirectory = path.EndsWith("/", StringComparison.Ordinal);
            member.Key = member.IsDirectory ? path.Substring(0, path.Length - 1) : path;
            uint unixType = (attributes >> 28) & 15;
            Require((unixType == 0 || unixType == 4 || unixType == 8) && (attributes & 0x400) == 0,
                "contains a symbolic link or special file.");
            Require(((unixType != 4 && (attributes & 0x10) == 0) || member.IsDirectory)
                && (!member.IsDirectory || (member.Length == 0 && unixType != 8)), "directory member is inconsistent.");
            foreach (string segment in member.Key.Split('/'))
            {
                Require(segment.Length > 0 && segment.Length <= 255 && segment != "." && segment != ".."
                    && !segment.EndsWith(" ", StringComparison.Ordinal) && !segment.EndsWith(".", StringComparison.Ordinal),
                    "contains an unsafe member path.");
                string device = segment.Split('.')[0].TrimEnd(' ');
                Require(!DeviceNames.Contains(device), "contains a reserved device name.");
                foreach (char ch in segment)
                {
                    Require(!Char.IsControl(ch) && "<>:\"|?*".IndexOf(ch) < 0, "contains an unsafe member name.");
                }
            }
            member.IsProject = !member.IsDirectory && path.EndsWith(".flp", StringComparison.OrdinalIgnoreCase);
            member.IsPreset = !member.IsDirectory && path.EndsWith(".fst", StringComparison.OrdinalIgnoreCase);
        }

        private static void VerifyLocalHeaders(Stream input, long directoryStart, List<Member> members,
            CancellationToken cancellation)
        {
            var ordered = new List<Member>(members);
            ordered.Sort((left, right) => left.LocalOffset.CompareTo(right.LocalOffset));
            byte[] header = new byte[30];
            for (int i = 0; i < ordered.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                Member member = ordered[i];
                long next = i + 1 == ordered.Count ? directoryStart : ordered[i + 1].LocalOffset;
                Require(next <= directoryStart && member.LocalOffset <= next - header.Length,
                    "member records overlap or extend outside the file area.");
                input.Position = member.LocalOffset;
                ReadExactly(input, header, header.Length);
                int nameLength = U16(header, 26);
                int extraLength = U16(header, 28);
                Require(BitConverter.ToUInt32(header, 0) == 0x04034b50 && U16(header, 6) == member.Flags
                    && U16(header, 8) == member.Method && nameLength == member.RawName.Length
                    && input.Position <= next - nameLength - extraLength, "local and central member headers disagree.");
                byte[] rawName = new byte[nameLength];
                ReadExactly(input, rawName, nameLength);
                for (int j = 0; j < nameLength; j++) Require(rawName[j] == member.RawName[j], "local and central member names disagree.");
                long compressed = BitConverter.ToUInt32(header, 18);
                long size = BitConverter.ToUInt32(header, 22);
                bool wideSizes = compressed == UInt32.MaxValue || size == UInt32.MaxValue;
                if ((member.Flags & 8) == 0)
                {
                    byte[] extra = new byte[extraLength];
                    ReadExactly(input, extra, extraLength);
                    long unusedOffset = 0;
                    int unusedDisk = 0;
                    ReadZip64Extra(extra, ref size, ref compressed, ref unusedOffset, ref unusedDisk);
                    Require(member.Crc == BitConverter.ToUInt32(header, 14) && size == member.Length
                        && compressed == member.CompressedLength, "local and central member sizes or checksums disagree.");
                }
                else
                {
                    input.Position += extraLength;
                }
                Require(member.CompressedLength <= next - input.Position, "a member's data overlaps another ZIP record.");
                if ((member.Flags & 8) != 0)
                {
                    input.Position += member.CompressedLength;
                    int count = (int)Math.Min(24, next - input.Position);
                    var descriptor = new byte[count];
                    ReadExactly(input, descriptor, count);
                    bool isWide = wideSizes || member.Length >= UInt32.MaxValue || member.CompressedLength >= UInt32.MaxValue;
                    bool signed = count >= 4 && BitConverter.ToUInt32(descriptor, 0) == 0x08074b50;
                    bool valid = (signed && ValidDescriptor(descriptor, 4, member, isWide))
                        || ValidDescriptor(descriptor, 0, member, isWide);
                    Require(valid, "member data descriptor is invalid.");
                }
            }
        }

        private static bool ValidDescriptor(byte[] data, int offset, Member member, bool wide)
        {
            if (data.Length - offset < (wide ? 20 : 12) || BitConverter.ToUInt32(data, offset) != member.Crc) return false;
            if (wide)
            {
                return BitConverter.ToInt64(data, offset + 4) == member.CompressedLength
                    && BitConverter.ToInt64(data, offset + 12) == member.Length;
            }
            return BitConverter.ToUInt32(data, offset + 4) == member.CompressedLength
                && BitConverter.ToUInt32(data, offset + 8) == member.Length;
        }

        private static int U16(byte[] data, int offset)
        {
            return BitConverter.ToUInt16(data, offset);
        }

        private static long ReadInt64(byte[] data, int offset)
        {
            long value = BitConverter.ToInt64(data, offset);
            Require(value >= 0, "ZIP64 field exceeds its supported range.");
            return value;
        }

        private static void ReadExactly(Stream input, byte[] data, int length)
        {
            int offset = 0;
            while (offset < length)
            {
                int read = input.Read(data, offset, length - offset);
                Require(read != 0, "ended unexpectedly.");
                offset += read;
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException("ZIP " + message);
        }

        private static uint[] BuildCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint crc = i;
                for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320u);
                table[i] = crc;
            }
            return table;
        }

        private sealed class Member
        {
            internal ZipArchiveEntry Entry;
            internal byte[] RawName;
            internal string Name;
            internal string Key;
            internal string ImageType;
            internal bool IsDirectory;
            internal bool IsProject;
            internal bool IsPreset;
            internal uint Crc;
            internal int Flags;
            internal int Method;
            internal long CompressedLength;
            internal long Length;
            internal long LocalOffset;
        }
    }
}
