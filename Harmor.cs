using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FLImageScanner
{
    internal static class Harmor
    {
        private static readonly byte[] EmptyImage = CreateEmptyImage();

        internal static byte[] Scan(byte[] state, string location, ScanReport report, Func<string, string> findBundledImage)
        {
            int position = 0;
            uint rawVersion = ReadWord(state, ref position, state.Length);
            if (rawVersion == 0xffff && position == state.Length)
                return null;

            int version = (int)rawVersion;
            if ((rawVersion & 0xffff) == 3 && rawVersion >= 0x100000)
                version = (int)(rawVersion >> 16);
            if (version != 0x0b && version != 0x0c && (version < 0x10 || version > 0x13))
                throw new InvalidDataException("Harmor state version 0x" + rawVersion.ToString("X")
                    + " has no verified image layout. Delete plugins can remove Harmor from a supported channel or Patcher graph.");

            uint sections = ReadWord(state, ref position, state.Length);
            if ((sections & ~7u) != 0)
                throw new InvalidDataException("Harmor has an unknown section flag.");

            var parts = new List<PartImage>(2);
            for (int index = 0; index < 2; index++)
            {
                if ((sections & (1u << index)) != 0)
                    parts.Add(ReadPart(state, ref position, version, index));
            }

            if ((sections & 4) != 0)
            {
                // The global controls and settings precede a length-prefixed preset comment.
                Skip(ref position, 212 + 24 + 61, state.Length);
                uint commentLength = version >= 0x12
                    ? ReadShortLength(state, ref position, state.Length)
                    : ReadWord(state, ref position, state.Length);
                Skip(ref position, (long)commentLength * (version >= 0x12 ? 2 : 1), state.Length);
                if (version >= 0x13)
                    Skip(ref position, 1, state.Length);
            }
            if (position != state.Length)
                throw new InvalidDataException("Harmor has unexpected bytes after its sections.");

            var replacements = new List<PartImage>(2);
            int outputLength = state.Length;
            foreach (PartImage part in parts)
            {
                string partLocation = location + " / Part " + (part.Index == 0 ? "A" : "B");
                bool hasEmbeddedImage = part.Source == 0 && part.Width != 0 && part.Height != 0;
                string linkedImageType = null;
                if (part.SamplePath.Length != 0)
                {
                    linkedImageType = findBundledImage == null ? null : findBundledImage(part.SamplePath);
                    if (linkedImageType == null)
                        linkedImageType = ImageTypes.FromName(part.SamplePath);
                }

                if (hasEmbeddedImage)
                    report.FoundImage(partLocation + " / Image data in internal planes (" + part.Width + " × " + part.Height
                        + "). Original file type unavailable.");
                if (linkedImageType != null)
                    report.FoundImage(partLocation + " / Linked " + linkedImageType + " image.");

                if (hasEmbeddedImage || linkedImageType != null)
                {
                    replacements.Add(part);
                    outputLength += EmptyImage.Length - (part.End - part.ImageStart);
                    report.Remove(partLocation + " / Clear image data and source.");
                }
                else if (part.SamplePath.Length != 0)
                {
                    if (part.Source == 1 && ImageTypes.IsAudioName(part.SamplePath))
                        report.Log("INFO", partLocation + " / External audio reference identified by extension. Contents outside scan.");
                    else
                        report.Block(partLocation + " / Sample reference type or storage mode could not be verified.");
                }
                else if (part.Source == 1)
                {
                    report.Block(partLocation + " / Linked image source has no file path.");
                }
            }

            if (replacements.Count == 0)
                return null;

            var rewritten = new byte[outputLength];
            using (var output = new MemoryStream(rewritten))
            using (var writer = new BinaryWriter(output))
            {
                position = 0;
                foreach (PartImage part in replacements)
                {
                    writer.Write(state, position, part.SizeField - position);
                    int controlsOffset = part.SizeField + 4;
                    int controlsLength = part.ImageStart - controlsOffset;
                    writer.Write(controlsLength + EmptyImage.Length);
                    writer.Write(state, controlsOffset, controlsLength);
                    writer.Write(EmptyImage);
                    position = part.End;
                }
                writer.Write(state, position, state.Length - position);
            }
            return rewritten;
        }

        private static PartImage ReadPart(byte[] state, ref int position, int version, int index)
        {
            var part = new PartImage { Index = index, SizeField = position };
            uint partLength = ReadWord(state, ref position, state.Length);
            if (partLength > state.Length - position)
                throw new InvalidDataException("Harmor part length exceeds the state.");
            part.End = position + (int)partLength;

            // Settings layout changed when Harmor added the 34th articulator.
            int parameterCount = version < 0x10 ? 385 : 386;
            int articulatorCount = version < 0x10 ? 42 : 43;
            Skip(ref position, parameterCount * 4 + 48 + 75, part.End);
            for (int articulator = 0; articulator < articulatorCount; articulator++)
            {
                if (ReadWord(state, ref position, part.End) != 3)
                    throw new InvalidDataException("Harmor has an unsupported articulator record.");
                Skip(ref position, 12, part.End);
                SkipCurve(state, ref position, part.End, 1, 16);
                SkipCurve(state, ref position, part.End, 2, 20);
                for (int map = 0; map < 9; map++)
                    SkipCurve(state, ref position, part.End, 3, 0);
            }
            for (int map = 0; map < 26; map++)
                SkipCurve(state, ref position, part.End, 3, 0);

            part.ImageStart = position;
            if (ReadWord(state, ref position, part.End) != 0)
                throw new InvalidDataException("Harmor has an unsupported image storage flag.");
            part.Source = unchecked((int)ReadWord(state, ref position, part.End));
            if (part.Source < -1 || part.Source > 1)
                throw new InvalidDataException("Harmor has an unsupported image source.");
            Skip(ref position, 32, part.End);
            part.Width = ReadWord(state, ref position, part.End);
            part.Height = ReadWord(state, ref position, part.End);
            if ((part.Width == 0) != (part.Height == 0) || (part.Source == -1 && part.Width != 0))
                throw new InvalidDataException("Harmor has inconsistent image dimensions.");

            if (part.Source == 0)
            {
                ulong pixels = (ulong)part.Width * part.Height;
                for (int plane = 0; plane < 3; plane++)
                {
                    uint count = ReadWord(state, ref position, part.End);
                    if (count != 0 && count != pixels)
                        throw new InvalidDataException("Harmor image plane length does not match its dimensions.");
                    Skip(ref position, 4L * count, part.End);
                }
            }

            uint pathLength = ReadShortLength(state, ref position, part.End);
            if (pathLength > 32767)
                throw new InvalidDataException("Harmor has an oversized sample path.");
            int pathStart = position;
            Skip(ref position, pathLength, part.End);
            if (position != part.End)
                throw new InvalidDataException("Harmor has unexpected bytes after the part image.");
            part.SamplePath = Encoding.GetEncoding(28591).GetString(state, pathStart, (int)pathLength);
            int terminator = part.SamplePath.IndexOf('\0');
            if (terminator >= 0)
            {
                if (terminator != part.SamplePath.Length - 1)
                    throw new InvalidDataException("Harmor has an ambiguous sample path.");
                part.SamplePath = part.SamplePath.Substring(0, terminator);
            }
            return part;
        }

        private static void SkipCurve(byte[] state, ref int position, int end, uint expectedClass, int extraBytes)
        {
            if (ReadWord(state, ref position, end) != expectedClass || ReadWord(state, ref position, end) != 3)
                throw new InvalidDataException("Harmor has an unsupported modulation curve.");
            uint count = ReadWord(state, ref position, end);
            Skip(ref position, 24L * count + 20 + extraBytes, end);
        }

        private static uint ReadShortLength(byte[] state, ref int position, int end)
        {
            int offset = position;
            Skip(ref position, 1, end);
            uint length = state[offset];
            return length == 255 ? ReadWord(state, ref position, end) : length;
        }

        private static uint ReadWord(byte[] state, ref int position, int end)
        {
            int offset = position;
            Skip(ref position, 4, end);
            return (uint)state[offset] | (uint)state[offset + 1] << 8
                | (uint)state[offset + 2] << 16 | (uint)state[offset + 3] << 24;
        }

        private static void Skip(ref int position, long length, int end)
        {
            if (length > end - position)
                throw new InvalidDataException("Harmor state ends inside a record.");
            position += (int)length;
        }

        private static byte[] CreateEmptyImage()
        {
            // As saved by stock presets: zero dimensions and planes, an empty path,
            // and no custom loop positions.
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(0); // Stored image data is allowed.
                writer.Write(0); // Internal image planes.
                writer.Write(1); // Loop mode.
                writer.Write(0.0f);
                writer.Write(-1.0);
                writer.Write(-1.0);
                writer.Write(0.0);
                writer.Write(new byte[21]); // Width, height, three plane counts, and path length.
                return output.ToArray();
            }
        }

        private sealed class PartImage
        {
            internal int Index;
            internal int SizeField;
            internal int ImageStart;
            internal int End;
            internal int Source;
            internal uint Width;
            internal uint Height;
            internal string SamplePath;
        }
    }
}
