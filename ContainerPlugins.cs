using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace FLImageScanner
{
    internal static partial class ContainerPlugins
    {
        private const int ChunkHeaderLength = 12;
        private const int MaxPatcherDepth = 8;
        private const int MaxPluginIdentityLength = 4096;
        private static readonly Encoding Ansi = Encoding.GetEncoding(1252);
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly Encoding Utf16 = new UnicodeEncoding(false, false, true);

        internal static byte[] Scan(string name, byte[] state, string location, ScanReport report,
            Func<string, string> findBundledImage, CancellationToken cancellation, int depth)
        {
            if (PluginIdentity.Name(name) == "fruity wrapper")
            {
                string target = ReadWrappedTarget(state, cancellation);
                if (target != null)
                {
                    report.InstrumentCount++;
                    report.Block(location + " / Wrapped " + DisplayName(target) + " requires review.");
                }
                return null;
            }

            if (report.Mode == CleanupMode.DeletePlugins)
                return DeletePatcherNodes(state, location, report, cancellation, depth).Replacement;
            CheckPatcherDepth(depth);
            return ScanPatcher(state, location, report, findBundledImage, cancellation, depth);
        }

        private static void CheckPatcherDepth(int depth)
        {
            if (depth >= MaxPatcherDepth)
                throw new InvalidDataException("Patcher nesting exceeds the supported depth of eight.");
        }

        private static uint ReadPatcherVersion(byte[] state)
        {
            uint version = ReadVersion(state);
            if (version != 3 && version != 4)
                throw new InvalidDataException("Unsupported Patcher state version " + version + ".");
            return version;
        }

        private static byte[] ScanPatcher(byte[] state, string location, ScanReport report,
            Func<string, string> findBundledImage, CancellationToken cancellation, int depth)
        {
            uint version = ReadPatcherVersion(state);
            var offset = 4;
            var first = ReadChunk(state, ref offset, state.Length);
            RequireChunk(first, 1000, 64);
            var nodeNumber = 0;
            var copyFrom = 0;
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output))
            {
                while (offset < state.Length)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var chunk = ReadChunk(state, ref offset, state.Length);
                    switch (chunk.Id)
                    {
                        case 1001:
                            if (chunk.Length != 0 || offset != state.Length)
                                throw new InvalidDataException("Patcher has unexpected data after its end marker.");
                            if (copyFrom == 0)
                                return null;
                            writer.Write(state, copyFrom, state.Length - copyFrom);
                            return output.ToArray();
                        case 1002: RequireChunk(chunk, 1002, 44); break;
                        case 1003: RequireChunk(chunk, 1003, 12); break;
                        case 1004: RequireChunk(chunk, 1004, 324); break;
                        case 1100: RequireChunk(chunk, 1100, 32); break;
                        case 1500: RequireChunk(chunk, 1500, 40); break;
                        case 0:
                            if (chunk.Length == 0)
                                break;
                            int childOffset = chunk.Start;
                            var childHeader = ReadChunk(state, ref childOffset, chunk.End);
                            if (childHeader.Id != 5000)
                            {
                                VerifyGraphRecord(state, chunk, childHeader, childOffset);
                                break;
                            }
                            nodeNumber++;
                            Chunk pluginState;
                            string identity = ReadNode(state, chunk, childHeader, childOffset, version, out pluginState);
                            string nodeLocation = NodeLocation(location, nodeNumber, identity);
                            NativeImageSources.Report(identity, nodeLocation, report);
                            if (identity != "harmor" && identity != "beepmap" && identity != "patcher" &&
                                identity != "fruity patcher" && identity != "fruity wrapper")
                                break;
                            var body = new byte[pluginState.Length];
                            Buffer.BlockCopy(state, pluginState.Start, body, 0, body.Length);
                            var replacement = Flp.ScanPlugin(identity, body, nodeLocation, report, findBundledImage,
                                cancellation, depth + 1);
                            if (replacement == null)
                                break;
                            // The plugin state and its enclosing graph node each store a length.
                            writer.Write(state, copyFrom, chunk.Header - copyFrom);
                            writer.Write(chunk.Id);
                            writer.Write((long)chunk.Length - pluginState.Length + replacement.Length);
                            writer.Write(state, chunk.Start, pluginState.Header - chunk.Start);
                            writer.Write(pluginState.Id);
                            writer.Write((long)replacement.Length);
                            writer.Write(replacement);
                            writer.Write(state, pluginState.End, chunk.End - pluginState.End);
                            copyFrom = chunk.End;
                            break;
                        default:
                            throw new InvalidDataException("Patcher contains an unsupported graph record " + chunk.Id + ".");
                    }
                }
                throw new InvalidDataException("Patcher is missing its end marker.");
            }
        }

        private static void VerifyGraphRecord(byte[] state, Chunk container, Chunk first, int offset)
        {
            switch (first.Id)
            {
                case 1300:
                    RequireChunk(first, 1300, 32);
                    RequireChunk(ReadChunk(state, ref offset, container.End), 1301, 0);
                    break;
                case 1400:
                    RequireChunk(first, 1400, 28);
                    if (ReadChunk(state, ref offset, container.End).Id != 1402)
                        throw new InvalidDataException("Patcher has an unsupported port record.");
                    RequireChunk(ReadChunk(state, ref offset, container.End), 1401, 0);
                    break;
                case 1600:
                    RequireChunk(first, 1600, 24);
                    break;
                default:
                    throw new InvalidDataException("Patcher contains an unsupported graph object " + first.Id + ".");
            }
            if (offset != container.End)
                throw new InvalidDataException("Patcher graph object contains unexpected data.");
        }

        private static string ReadNode(byte[] state, Chunk node, Chunk header, int offset, uint version,
            out Chunk pluginState, List<Chunk> ports = null)
        {
            RequireChunk(header, 5000, 40);
            var name = ReadChunk(state, ref offset, node.End);
            if (name.Id != 5004 || name.Length == 0)
                throw new InvalidDataException("A Patcher node is missing its internal plugin name.");
            var identity = ReadIdentity(state, name, version == 4 ? Utf16 : Ansi);
            if (identity.Length == 0)
                throw new InvalidDataException("A Patcher node has an empty internal plugin name.");
            if (ReadChunk(state, ref offset, node.End).Id != 5008 ||
                ReadChunk(state, ref offset, node.End).Id != 5010)
                throw new InvalidDataException("A Patcher node has unsupported name records.");
            pluginState = ReadChunk(state, ref offset, node.End);
            if (pluginState.Id != 5005)
                throw new InvalidDataException("A Patcher node is missing its plugin state.");
            RequireChunk(ReadChunk(state, ref offset, node.End), 5007, 40);

            while (offset < node.End)
            {
                var field = ReadChunk(state, ref offset, node.End);
                if (field.Id == 5009 && field.Length == 28)
                {
                    if (ports != null)
                    {
                        if (ports.Count >= 65536)
                            throw new InvalidDataException("Patcher node exceeds the port record limit.");
                        ports.Add(field);
                    }
                    continue;
                }
                if (field.Id == 5006)
                {
                    ReadIdentity(state, field, version == 4 ? Utf16 : Ansi);
                    continue;
                }
                if (field.Id == 5001 && field.Length == 0 && offset == node.End)
                    return PluginIdentity.Name(identity);
                throw new InvalidDataException("A Patcher node contains an unsupported record " + field.Id + ".");
            }
            throw new InvalidDataException("A Patcher node is missing its end marker.");
        }

        internal static string ReadWrappedTarget(byte[] state, CancellationToken cancellation)
        {
            uint version = ReadVersion(state);
            if (version >= 1 && version <= 4)
                return WrappedTargetOf(PluginIdentity.Name(LegacyWrapper.ReadIdentity(state, version)));
            // The documented wrapper format uses chunk records above version 4.
            if (version < 5 || version > 12)
                throw new InvalidDataException("Unsupported Fruity Wrapper state version " + version + ".");

            bool hasIdentity = false;
            string target = null;
            int offset = 4;
            while (offset < state.Length)
            {
                cancellation.ThrowIfCancellationRequested();
                var chunk = ReadChunk(state, ref offset, state.Length);
                if (chunk.Id != 54 && chunk.Id != 55 && chunk.Id != 58)
                    continue;
                string value = ReadIdentity(state, chunk, version >= 9 ? Utf8 : Ansi);
                if (value.Length == 0)
                    continue;
                hasIdentity = true;
                string candidate = WrappedTargetOf(PluginIdentity.Name(value));
                if (target != null && candidate != null && target != candidate)
                    throw new InvalidDataException("Fruity Wrapper contains conflicting instrument identities.");
                if (candidate != null)
                    target = candidate;
            }
            if (!hasIdentity)
                throw new InvalidDataException("Fruity Wrapper is missing hosted plugin identity metadata.");
            return target;
        }

        private static string WrappedTargetOf(string identity)
        {
            if (identity == "patcher" || identity == "fruity patcher")
                throw new InvalidDataException("A wrapped Patcher graph requires review.");
            return identity == "harmor" || identity == "beepmap" ? identity : null;
        }

        private static string NodeLocation(string location, int nodeNumber, string identity)
        {
            return location + " / Node " + nodeNumber + " / " + DisplayName(identity);
        }

        private static string DisplayName(string identity)
        {
            switch (identity)
            {
                case "harmor": return "Harmor";
                case "beepmap": return "BeepMap";
                case "fruity wrapper": return "Fruity Wrapper";
                case "patcher":
                case "fruity patcher": return "Patcher";
                default: return identity;
            }
        }

        private static uint ReadVersion(byte[] state)
        {
            if (state.Length < 4)
                throw new InvalidDataException("Plugin container is missing its state version.");
            return BitConverter.ToUInt32(state, 0);
        }

        private static string ReadIdentity(byte[] state, Chunk chunk, Encoding encoding)
        {
            if (chunk.Length > MaxPluginIdentityLength)
                throw new InvalidDataException("Plugin identity metadata is too long.");

            try
            {
                string value = encoding.GetString(state, chunk.Start, chunk.Length).TrimEnd('\0').Trim();
                if (value.IndexOf('\0') >= 0)
                    throw new InvalidDataException("Plugin identity metadata contains an embedded null.");
                return value;
            }
            catch (DecoderFallbackException)
            {
                throw new InvalidDataException("Plugin identity metadata has an invalid text encoding.");
            }
        }

        private static Chunk ReadChunk(byte[] state, ref int offset, int end)
        {
            if (end - offset < ChunkHeaderLength)
                throw new InvalidDataException("Plugin container has a truncated chunk header.");
            int start = offset + ChunkHeaderLength;
            ulong length = BitConverter.ToUInt64(state, offset + 4);
            if (length > (ulong)(end - start))
                throw new InvalidDataException("Plugin container declares a chunk outside its parent.");
            var chunk = new Chunk(BitConverter.ToUInt32(state, offset), offset, start, start + (int)length);
            offset = chunk.End;
            return chunk;
        }

        private static void RequireChunk(Chunk chunk, uint id, int length)
        {
            if (chunk.Id != id || chunk.Length != length)
                throw new InvalidDataException("Patcher is missing a valid graph record " + id + ".");
        }

        private struct Chunk
        {
            internal readonly uint Id;
            internal readonly int Header;
            internal readonly int Start;
            internal readonly int End;
            internal int Length { get { return End - Start; } }

            internal Chunk(uint id, int header, int start, int end)
            {
                Id = id;
                Header = header;
                Start = start;
                End = end;
            }
        }
    }
}
