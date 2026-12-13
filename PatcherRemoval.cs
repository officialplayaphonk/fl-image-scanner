using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace FLImageScanner
{
    internal static partial class ContainerPlugins
    {
        private const int MaxPatcherRecords = 100000;

        private static PatcherEdit DeletePatcherNodes(byte[] state, string location, ScanReport report,
            CancellationToken cancellation, int depth)
        {
            CheckPatcherDepth(depth);
            var edit = new PatcherEdit();
            List<PatcherRecord> records = ReadPatcherRecords(state, cancellation);
            var removedNodes = new HashSet<int>();
            var removedPorts = new HashSet<int>();
            var retainedPorts = new HashSet<int>();
            var allNodes = new HashSet<int>();
            bool changed = false;
            bool duplicateNode = false;
            int nodeNumber = 0;

            foreach (PatcherRecord record in records)
            {
                cancellation.ThrowIfCancellationRequested();
                if (record.Identity == null)
                    continue;

                int nodeId = Word(state, record.Inner, 1);
                duplicateNode |= !allNodes.Add(nodeId);
                string nodeLocation = NodeLocation(location, ++nodeNumber, record.Identity);
                NativeImageSources.Report(record.Identity, nodeLocation, report);

                try
                {
                    string target = WrappedTargetOfNode(state, record, cancellation);
                    if (target != null)
                    {
                        report.InstrumentCount++;
                        string targetLocation = NodeLocation(location, nodeNumber, target);
                        report.Log("PLUGIN", targetLocation);
                        report.Remove(targetLocation + " / Remove node and connections.");
                        record.Discard = true;
                        removedNodes.Add(nodeId);
                        changed = true;
                    }
                    else if (IsPatcher(record.Identity) && record.PluginState.Length != 0)
                    {
                        PatcherEdit inner = DeletePatcherNodes(CopyState(state, record.PluginState),
                            nodeLocation, report, cancellation, depth + 1);
                        if (inner.Replacement != null)
                        {
                            record.StateReplacement = inner.Replacement;
                            RemoveChildParameterPorts(state, record, inner.RemovedParameters);
                            changed = true;
                        }
                    }
                }
                catch (InvalidDataException error)
                {
                    throw new InvalidDataException(nodeLocation + ". " + error.Message, error);
                }

                foreach (Chunk port in record.Ports)
                {
                    int portId = Word(state, port, 2);
                    if (record.Discard || (record.RemovedPortHeaders != null && record.RemovedPortHeaders.Contains(port.Header)))
                        removedPorts.Add(portId);
                    else
                        retainedPorts.Add(portId);
                }
            }

            if (!changed)
                return edit;
            foreach (PatcherRecord record in records)
            {
                if (record.Inner.Id == 1400)
                    retainedPorts.Add(Word(state, record.Inner, 0));
            }
            if (duplicateNode || removedPorts.Overlaps(retainedPorts))
                throw new InvalidDataException("Patcher uses shared graph identities that make instrument deletion ambiguous.");

            var knownParameters = new HashSet<int>();
            foreach (PatcherRecord record in records)
            {
                cancellation.ThrowIfCancellationRequested();
                Chunk entry = record.Inner;
                switch (entry.Id)
                {
                    case 1100:
                        if (!AreZero(state, entry, 1, 1) || !AreZero(state, entry, 3, 5))
                            throw new InvalidDataException("Patcher uses an unsupported exposed parameter record.");
                        int parameter = Word(state, entry, 2);
                        if (parameter < 0 || !knownParameters.Add(parameter))
                            throw new InvalidDataException("Patcher exposed parameter indices are invalid or ambiguous.");
                        record.Discard = IsRemovedPort(Word(state, entry, 0), removedPorts, retainedPorts);
                        if (record.Discard)
                            edit.RemovedParameters.Add(parameter);
                        break;
                    case 1300:
                        if (!AreZero(state, entry, 1, 1) || !AreZero(state, entry, 3, 1)
                            || !AreZero(state, entry, 7, 1) || (uint)Word(state, entry, 6) > 2)
                            throw new InvalidDataException("Patcher uses an unsupported cable record.");
                        bool removeInput = IsRemovedPort(Word(state, entry, 0), removedPorts, retainedPorts);
                        bool removeOutput = IsRemovedPort(Word(state, entry, 2), removedPorts, retainedPorts);
                        record.Discard = removeInput || removeOutput;
                        break;
                    case 1600:
                        int nodeId = Word(state, entry, 0);
                        if (!AreZero(state, entry, 1, 1) || !AreZero(state, entry, 4, 2) || !allNodes.Contains(nodeId))
                            throw new InvalidDataException("Patcher uses an unsupported node position record.");
                        record.Discard = removedNodes.Contains(nodeId);
                        break;
                }
            }

            edit.Replacement = WritePatcherRecords(state, records, cancellation);
            return edit;
        }

        private static List<PatcherRecord> ReadPatcherRecords(byte[] state, CancellationToken cancellation)
        {
            uint version = ReadPatcherVersion(state);
            int offset = 4;
            RequireChunk(ReadChunk(state, ref offset, state.Length), 1000, 64);
            var records = new List<PatcherRecord>();
            while (offset < state.Length)
            {
                cancellation.ThrowIfCancellationRequested();
                if (records.Count >= MaxPatcherRecords)
                    throw new InvalidDataException("Patcher exceeds the graph record limit.");

                Chunk chunk = ReadChunk(state, ref offset, state.Length);
                var record = new PatcherRecord { Outer = chunk, Inner = chunk };
                records.Add(record);
                switch (chunk.Id)
                {
                    case 1001:
                        RequireChunk(chunk, 1001, 0);
                        if (offset != state.Length)
                            throw new InvalidDataException("Patcher has unexpected data after its end marker.");
                        return records;
                    case 1002: RequireChunk(chunk, 1002, 44); break;
                    case 1003: RequireChunk(chunk, 1003, 12); break;
                    case 1004: RequireChunk(chunk, 1004, 324); break;
                    case 1100: RequireChunk(chunk, 1100, 32); break;
                    case 1500: RequireChunk(chunk, 1500, 40); break;
                    case 0:
                        if (chunk.Length == 0)
                            break;
                        int childOffset = chunk.Start;
                        record.Inner = ReadChunk(state, ref childOffset, chunk.End);
                        if (record.Inner.Id == 5000)
                        {
                            record.Ports = new List<Chunk>();
                            record.Identity = ReadNode(state, chunk, record.Inner, childOffset, version,
                                out record.PluginState, record.Ports);
                        }
                        else
                        {
                            VerifyGraphRecord(state, chunk, record.Inner, childOffset);
                        }
                        break;
                    default:
                        throw new InvalidDataException("Patcher contains an unsupported graph record " + chunk.Id + ".");
                }
            }
            throw new InvalidDataException("Patcher is missing its end marker.");
        }

        private static string WrappedTargetOfNode(byte[] state, PatcherRecord record, CancellationToken cancellation)
        {
            if (record.Identity == "harmor" || record.Identity == "beepmap")
                return record.Identity;
            if (record.Identity == "fruity wrapper" && record.PluginState.Length != 0)
                return ReadWrappedTarget(CopyState(state, record.PluginState), cancellation);
            return null;
        }

        private static bool IsPatcher(string identity)
        {
            return identity == "patcher" || identity == "fruity patcher";
        }

        private static byte[] CopyState(byte[] state, Chunk chunk)
        {
            var buffer = new byte[chunk.Length];
            Buffer.BlockCopy(state, chunk.Start, buffer, 0, buffer.Length);
            return buffer;
        }

        private static void RemoveChildParameterPorts(byte[] state, PatcherRecord record, HashSet<int> parameters)
        {
            if (parameters.Count == 0)
                return;

            // A hosted Patcher's parameter ports refer to the child's stable exposed parameter indices.
            // The node header stores the number of input and output ports as two consecutive values.
            int inputs = Word(state, record.Inner, 4);
            int outputs = Word(state, record.Inner, 5);
            if (inputs < 0 || inputs > record.Ports.Count || outputs != record.Ports.Count - inputs)
                throw new InvalidDataException("Nested Patcher port counts do not match the saved records.");
            record.Inputs = inputs;
            record.Outputs = outputs;

            for (int i = 0; i < record.Ports.Count; i++)
            {
                Chunk port = record.Ports[i];
                if (Word(state, port, 0) != 2)
                    continue;
                int parameter = Word(state, port, 1);
                if (!parameters.Contains(parameter))
                {
                    if (i < inputs && parameters.Contains(parameter & 0x0FFFFFFF))
                        throw new InvalidDataException("Nested Patcher has an unsupported encoded parameter port.");
                    continue;
                }
                if (i >= inputs)
                    throw new InvalidDataException("Nested Patcher exposes a removed parameter through an unsupported output port.");
                if (record.RemovedPortHeaders == null)
                    record.RemovedPortHeaders = new HashSet<int>();
                record.RemovedPortHeaders.Add(port.Header);
                record.Inputs--;
            }
        }

        private static bool IsRemovedPort(int port, HashSet<int> removed, HashSet<int> retained)
        {
            if (retained.Contains(port))
                return false;
            if (removed.Contains(port))
                return true;
            throw new InvalidDataException("Patcher contains a connection to an unknown port.");
        }

        private static byte[] WritePatcherRecords(byte[] state, List<PatcherRecord> records, CancellationToken cancellation)
        {
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(state, 0, records[0].Outer.Header);
                foreach (PatcherRecord record in records)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (!record.Discard)
                    {
                        if (record.StateReplacement == null)
                            writer.Write(state, record.Outer.Header, record.Outer.End - record.Outer.Header);
                        else
                            WriteRevisedNode(state, record, writer);
                    }
                }
                return output.ToArray();
            }
        }

        private static void WriteRevisedNode(byte[] state, PatcherRecord record, BinaryWriter writer)
        {
            Chunk outer = record.Outer;
            Chunk plugin = record.PluginState;
            long length = (long)outer.Length - plugin.Length + record.StateReplacement.Length;
            if (record.RemovedPortHeaders != null)
                length -= (ChunkHeaderLength + 28L) * record.RemovedPortHeaders.Count;
            writer.Write(outer.Id);
            writer.Write(length);

            int offset = outer.Start;
            if (record.RemovedPortHeaders != null)
            {
                int portCounts = record.Inner.Start + 16;
                writer.Write(state, offset, portCounts - offset);
                writer.Write(record.Inputs);
                writer.Write(record.Outputs);
                offset = portCounts + 8;
            }
            writer.Write(state, offset, plugin.Header - offset);
            writer.Write(plugin.Id);
            writer.Write((long)record.StateReplacement.Length);
            writer.Write(record.StateReplacement);

            offset = plugin.End;
            if (record.RemovedPortHeaders != null)
            {
                foreach (Chunk port in record.Ports)
                {
                    if (record.RemovedPortHeaders.Contains(port.Header))
                    {
                        writer.Write(state, offset, port.Header - offset);
                        offset = port.End;
                    }
                }
            }
            writer.Write(state, offset, outer.End - offset);
        }

        private static int Word(byte[] state, Chunk chunk, int index)
        {
            return BitConverter.ToInt32(state, chunk.Start + 4 * index);
        }

        private static bool AreZero(byte[] state, Chunk chunk, int first, int count)
        {
            for (int i = first; i < first + count; i++)
            {
                if (Word(state, chunk, i) != 0)
                    return false;
            }
            return true;
        }

        private sealed class PatcherEdit
        {
            internal byte[] Replacement;
            internal readonly HashSet<int> RemovedParameters = new HashSet<int>();
        }

        private sealed class PatcherRecord
        {
            internal Chunk Outer;
            internal Chunk Inner;
            internal Chunk PluginState;
            internal string Identity;
            internal List<Chunk> Ports;
            internal bool Discard;
            internal byte[] StateReplacement;
            internal HashSet<int> RemovedPortHeaders;
            internal int Inputs;
            internal int Outputs;
        }
    }
}
