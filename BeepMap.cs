using System;
using System.IO;

namespace FLImageScanner
{
    internal static class BeepMap
    {
        private const int LegacyPictureLengthOffset = 64;
        private const int PictureLengthOffset = 428;
        private static readonly byte[] SilentBitmap = CreateSilentBitmap();

        internal static byte[] Scan(byte[] state, string location, ScanReport report)
        {
            if (state.Length < sizeof(uint))
                throw new InvalidDataException("The BeepMap state header is truncated.");

            // Version 1 includes an additional settings block before the image.
            uint version = BitConverter.ToUInt32(state, 0);
            int lengthOffset;
            switch (version)
            {
                case 0:
                    lengthOffset = LegacyPictureLengthOffset;
                    break;
                case 1:
                    lengthOffset = PictureLengthOffset;
                    break;
                default:
                    throw new InvalidDataException("BeepMap state version " + version
                        + " has no verified image layout. Delete plugins can remove BeepMap from a supported channel or Patcher graph.");
            }

            int pictureOffset = lengthOffset + sizeof(uint);
            if (state.Length < pictureOffset)
                throw new InvalidDataException("The BeepMap image length field is truncated.");

            int bytesAvailable = state.Length - pictureOffset;
            if (BitConverter.ToUInt32(state, lengthOffset) != (uint)bytesAvailable)
                throw new InvalidDataException("The BeepMap image length disagrees with the state size.");

            if (bytesAvailable == 0)
            {
                report.Log("DETAIL", location + " / No embedded image.");
                return null;
            }

            if (HasSilentBitmap(state, pictureOffset, bytesAvailable))
            {
                report.Log("DETAIL", location + " / Scanner-generated blank BMP already present.");
                return null;
            }

            // The versioned field defines the bytes to discard even if the image header is unreadable.
            string detected = ImageTypes.FromBytes(state, pictureOffset, bytesAvailable);
            string type = detected ?? "image of unknown type";
            report.FoundImage(location + " / Embedded " + type + " (" + bytesAvailable + " bytes).");

            byte[] replacement = new byte[pictureOffset + SilentBitmap.Length];
            Buffer.BlockCopy(state, 0, replacement, 0, lengthOffset);
            byte[] size = BitConverter.GetBytes((uint)SilentBitmap.Length);
            Buffer.BlockCopy(size, 0, replacement, lengthOffset, size.Length);
            Buffer.BlockCopy(SilentBitmap, 0, replacement, pictureOffset, SilentBitmap.Length);
            report.Remove(location + " / Replace image with a generated silent BMP.");
            return replacement;
        }

        private static bool HasSilentBitmap(byte[] state, int offset, int length)
        {
            if (length != SilentBitmap.Length)
                return false;
            for (int i = 0; i < SilentBitmap.Length; i++)
            {
                if (state[offset + i] != SilentBitmap[i])
                    return false;
            }
            return true;
        }

        private static byte[] CreateSilentBitmap()
        {
            // A bottom-up, uncompressed 5-by-5 32-bit DIB. Black pixels contribute no sound.
            const int dimension = 5;
            const int pixelOffset = 14 + 40;
            const int pixelBytes = dimension * dimension * 4;
            using (var stream = new MemoryStream(pixelOffset + pixelBytes))
            using (var bitmap = new BinaryWriter(stream))
            {
                bitmap.Write((ushort)0x4d42); // BM
                bitmap.Write(pixelOffset + pixelBytes);
                bitmap.Write(0); // Reserved
                bitmap.Write(pixelOffset);
                bitmap.Write(40); // BITMAPINFOHEADER size
                bitmap.Write(dimension);
                bitmap.Write(dimension);
                bitmap.Write((ushort)1); // Planes
                bitmap.Write((ushort)32); // Bits per pixel
                bitmap.Write(0); // BI_RGB
                bitmap.Write(pixelBytes);
                bitmap.Write(0); // Horizontal resolution
                bitmap.Write(0); // Vertical resolution
                bitmap.Write(0); // Color table entries
                bitmap.Write(0); // Important colors
                for (int i = 0; i < dimension * dimension; i++)
                    bitmap.Write(0xff000000u);
                return stream.ToArray();
            }
        }
    }
}
