using System;
using System.IO;
using System.Text;

namespace FLImageScanner
{
    internal static class LegacyWrapper
    {
        private static readonly Encoding WindowsText = Encoding.GetEncoding(1252);

        internal static string ReadIdentity(byte[] state, uint version)
        {
            int position = 0;
            if (version < 1 || version > 4 || ReadUInt32(state, ref position) != version)
                throw new InvalidDataException("Unsupported legacy Fruity Wrapper state version.");

            uint extraLength = version == 3 ? ReadUInt32(state, ref position) : 0;
            Skip(state, ref position, 4); // MIDI input port.
            uint loaded = ReadUInt32(state, ref position);
            if (loaded > 1) throw new InvalidDataException("The legacy Fruity Wrapper loaded flag is invalid.");

            string identity = null;
            if (loaded == 1)
                identity = ReadLoadedIdentity(state, version, ref position);

            if (version == 4) extraLength = ReadUInt32(state, ref position);
            if (version >= 2)
            {
                uint auxiliaryLength = ReadUInt32(state, ref position);
                Skip(state, ref position, auxiliaryLength);
            }
            Skip(state, ref position, extraLength);
            if (position != state.Length)
                throw new InvalidDataException("The legacy Fruity Wrapper has unexpected trailing bytes.");

            return identity;
        }

        private static string ReadLoadedIdentity(byte[] state, uint version, ref int position)
        {
            uint type = ReadUInt32(state, ref position);
            bool directX = type == 1 || type == 5;
            if ((version == 1 && type != 0) || (!directX && type != 0 && type != 4))
                throw new InvalidDataException("The legacy Fruity Wrapper plug-in type is unsupported.");

            uint blockLength = ReadUInt32(state, ref position);
            int lengthOffset = position;
            Skip(state, ref position, 1);
            uint nameLength = state[lengthOffset];
            uint nameBlockLength = nameLength + 1;
            // Some legacy VST wrappers include five unwritten bytes in the name block count.
            bool sizeMatches = directX ? blockLength == nameBlockLength + 16
                : blockLength == nameBlockLength || (version > 1 && blockLength == nameBlockLength + 5);
            if (nameLength == 0 || !sizeMatches)
                throw new InvalidDataException("The legacy Fruity Wrapper plug-in name length is invalid.");

            int nameOffset = position;
            Skip(state, ref position, nameLength);
            string identity = WindowsText.GetString(state, nameOffset, (int)nameLength);
            foreach (char character in identity)
                if (char.IsControl(character))
                    throw new InvalidDataException("The legacy Fruity Wrapper plug-in name is invalid.");
            if (string.IsNullOrWhiteSpace(identity))
                throw new InvalidDataException("The legacy Fruity Wrapper plug-in name is missing.");

            if (directX) Skip(state, ref position, 16); // Plug-in GUID.
            uint pluginStateLength = ReadUInt32(state, ref position);
            Skip(state, ref position, pluginStateLength);
            return identity;
        }

        private static uint ReadUInt32(byte[] state, ref int position)
        {
            int start = position;
            Skip(state, ref position, 4);
            return (uint)state[start] | (uint)state[start + 1] << 8
                | (uint)state[start + 2] << 16 | (uint)state[start + 3] << 24;
        }

        private static void Skip(byte[] state, ref int position, uint length)
        {
            if (length > (uint)(state.Length - position))
                throw new InvalidDataException("The legacy Fruity Wrapper state is truncated.");
            position += (int)length;
        }
    }
}
