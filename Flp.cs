using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace FLImageScanner
{
    internal static class PluginIdentity
    {
        public static string Name(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return string.Empty;
            string name = value.Trim();
            name = name.Substring(Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\')) + 1)
                .ToLowerInvariant();
            int dot = name.LastIndexOf('.');
            string extension = dot < 0 ? string.Empty : name.Substring(dot);
            if (extension == ".dll" || extension == ".vst3" || extension == ".vst" || extension == ".clap")
                name = name.Substring(0, name.Length - extension.Length);
            if (name.EndsWith("_x64", StringComparison.Ordinal) || name.EndsWith("_x86", StringComparison.Ordinal))
                name = name.Substring(0, name.Length - 4);
            name = name.Trim();
            if (name == "fruity beepmap" || name == "il beepmap" || name == "image-line beepmap") return "beepmap";
            if (name == "il harmor" || name == "image-line harmor") return "harmor";
            return name;
        }
    }

    internal static class Flp
    {
        private const int EventDataOffset = 22;
        private const uint VersionId = 199;
        private const uint PluginNameId = 201;
        private const uint PluginLabelId = 203;
        private const uint PluginStateId = 213;
        private const uint PluginWrapperId = 212;
        private static readonly Encoding LegacyText = Encoding.GetEncoding(1252);
        private static readonly byte[] SamplerTypeEvent = { 21, 0 };
        private static readonly byte[] NoEvents = new byte[0];

        private sealed class Replacement
        {
            public int Start;
            public int End;
            public byte[] Payload;
            public bool IsPluginState;
        }

        private struct ProjectEvent
        {
            public uint Id;
            public int Start;
            public int Body;
            public int Length;

            public int End { get { return Body + Length; } }
        }

        private sealed class ChannelPosition
        {
            public int Id = -1;
            public ProjectEvent Type;
            public bool HasType;
            public bool HasPlugin;
            public bool BecameSampler;
            public readonly List<ProjectEvent> SamplePaths = new List<ProjectEvent>();

            public void MoveTo(int id)
            {
                Id = id;
                HasType = false;
                HasPlugin = false;
                BecameSampler = false;
                SamplePaths.Clear();
            }
        }

        private sealed class PluginRecord
        {
            public int End;
            public ProjectEvent State;
            public ProjectEvent Wrapper;
            public ProjectEvent Label;
            public ProjectEvent Next;
            public List<ProjectEvent> Appearance = new List<ProjectEvent>(3);
        }

        public static byte[] Scan(byte[] data, string location, ScanReport report,
            Func<string, string> findBundledImage, CancellationToken cancellation, bool preset = false)
        {
            try
            {
                return ReadProject(data, location, report, findBundledImage, cancellation, preset);
            }
            catch (InvalidDataException error)
            {
                report.Block(location + " / " + error.Message);
                return null;
            }
        }

        internal static byte[] ScanPlugin(string name, byte[] state, string location, ScanReport report,
            Func<string, string> findBundledImage, CancellationToken cancellation, int depth)
        {
            cancellation.ThrowIfCancellationRequested();
            string identity = PluginIdentity.Name(name);
            if (depth > 12)
            {
                report.Block(location + " / The plug-in nesting limit was exceeded.");
                return null;
            }

            try
            {
                switch (identity)
                {
                    case "harmor":
                    case "beepmap":
                        report.InstrumentCount++;
                        report.Log("PLUGIN", location);
                        if (state.Length == 0)
                        {
                            report.Log("DETAIL", location + " / No saved instrument state.");
                            return null;
                        }
                        return identity == "harmor"
                            ? Harmor.Scan(state, location, report, findBundledImage)
                            : BeepMap.Scan(state, location, report);
                    case "patcher":
                    case "fruity patcher":
                    case "fruity wrapper":
                        return state.Length == 0 ? null
                            : ContainerPlugins.Scan(identity, state, location, report, findBundledImage, cancellation, depth);
                    default:
                        return null;
                }
            }
            catch (InvalidDataException error)
            {
                report.Block(location + " / " + error.Message);
                return null;
            }
        }

        private static byte[] ReadProject(byte[] data, string location, ScanReport report,
            Func<string, string> findBundledImage, CancellationToken cancellation, bool preset)
        {
            if (data.Length < EventDataOffset || ReadUInt32(data, 0) != 0x64684C46
                || ReadUInt32(data, 4) != 6 || ReadUInt32(data, 14) != 0x74644C46)
                throw new InvalidDataException("The FL Studio header is missing or invalid.");
            int type = data[8] | data[9] << 8;
            bool expectedType = preset
                ? type == 0x20 || type == 0x30 || type == 0x40
                : type == 0;
            if (!expectedType) throw new InvalidDataException("The FL Studio container type is unsupported here.");
            if (ReadUInt32(data, 18) != data.Length - EventDataOffset || data.Length == EventDataOffset)
                throw new InvalidDataException("The FL Studio event stream length does not match the file.");

            int position = EventDataOffset;
            int eventCount = 0;
            int nameOffset = 0;
            string pluginName = null;
            string pluginLabel = null;
            string version = null;
            bool unicode = false;
            bool deletePlugins = report.Mode == CleanupMode.DeletePlugins;
            var channel = new ChannelPosition();
            var channelIds = deletePlugins ? new HashSet<int>() : null;
            var changes = new List<Replacement>();

            while (position < data.Length)
            {
                if ((eventCount & 255) == 0) cancellation.ThrowIfCancellationRequested();
                if (++eventCount > 3000000) throw new InvalidDataException("The project exceeds the event count limit.");
                ProjectEvent entry = ReadEvent(data, ref position);
                switch (entry.Id)
                {
                    case VersionId:
                        if (version != null) throw new InvalidDataException("The project declares more than one FL Studio version.");
                        version = ReadVersion(data, entry.Body, entry.Length, out unicode);
                        report.Log("PROJECT", location + " / FL Studio " + version);
                        break;
                    case PluginNameId:
                        RecordPluginWithoutState(pluginName, location, nameOffset, report);
                        if (version == null) throw new InvalidDataException("The plug-in list appears before the FL Studio version.");
                        pluginName = ReadName(data, entry.Body, entry.Length, unicode);
                        pluginLabel = null;
                        nameOffset = entry.Start;
                        NativeImageSources.Report(pluginName, PluginLocation(location, pluginName, null, entry.Start), report);
                        if (channel.BecameSampler)
                        {
                            report.Block(location + " / Channel " + channel.Id + " contains another plug-in record after the removal target.");
                        }
                        else if (deletePlugins && PlanPluginDeletion(data, entry, pluginName, location, unicode, channel,
                            report, changes, cancellation, ref position))
                            pluginName = null;
                        if (channel.Id >= 0 && !string.IsNullOrWhiteSpace(pluginName)) channel.HasPlugin = true;
                        break;
                    case PluginLabelId:
                        if (pluginName != null) pluginLabel = ReadName(data, entry.Body, entry.Length, unicode);
                        break;
                    case 64:  // New channel.
                        RecordPluginWithoutState(pluginName, location, nameOffset, report);
                        pluginName = null;
                        int channelId = ReadUInt16(data, entry.Body);
                        if (channelIds != null && !channelIds.Add(channelId))
                            report.Block(location + " / Channel ID " + channelId + " is declared more than once.");
                        channel.MoveTo(channelId);
                        break;
                    case 21:  // Channel type.
                        if (channel.Id >= 0)
                        {
                            if (channel.BecameSampler)
                                report.Block(location + " / Channel " + channel.Id + " repeats its type after the removal target.");
                            if (channel.HasType) channel.HasPlugin = true;
                            channel.Type = entry;
                            channel.HasType = true;
                        }
                        break;
                    case 65:  // New pattern.
                    case 98:  // Mixer slot boundary.
                    case 99:  // Arrangement.
                    case 236: // Mixer insert properties.
                        RecordPluginWithoutState(pluginName, location, nameOffset, report);
                        pluginName = null;
                        channel.MoveTo(-1);
                        break;
                    case 196: // The sampler would interpret this event as a sample path.
                        if (channel.BecameSampler)
                            changes.Add(new Replacement { Start = entry.Start, End = entry.End, Payload = NoEvents });
                        else if (channel.Id >= 0 && deletePlugins)
                            channel.SamplePaths.Add(entry);
                        break;
                    case PluginStateId:
                        if (string.IsNullOrWhiteSpace(pluginName))
                        {
                            report.Block(location + " / Unidentified plug-in state at byte " + entry.Start + ".");
                        }
                        else if (IsScannedPlugin(PluginIdentity.Name(pluginName)))
                        {
                            byte[] state = CopyBody(data, entry);
                            string path = PluginLocation(location, pluginName, pluginLabel, entry.Start);
                            byte[] rewritten = ScanPlugin(pluginName, state, path, report, findBundledImage, cancellation, 0);
                            if (rewritten != null)
                                changes.Add(new Replacement { Start = entry.Start, End = entry.End, Payload = rewritten, IsPluginState = true });
                        }
                        pluginName = null;
                        break;
                }
            }

            RecordPluginWithoutState(pluginName, location, nameOffset, report);
            if (version == null) throw new InvalidDataException("The file does not declare an FL Studio version.");
            if (!preset) report.ProjectCount++;
            return changes.Count == 0 ? null : Rewrite(data, changes, cancellation);
        }

        private static bool PlanPluginDeletion(byte[] data, ProjectEvent name, string pluginName, string location,
            bool unicode, ChannelPosition channel, ScanReport report, List<Replacement> changes,
            CancellationToken cancellation, ref int position)
        {
            string identity = PluginIdentity.Name(pluginName);
            if (!IsTarget(identity) && identity != "fruity wrapper") return false;

            PluginRecord record = ReadPluginRecord(data, name.End);
            if (identity == "fruity wrapper")
            {
                position = record.End;
                identity = record.State.Length == 0 ? null : ContainerPlugins.ReadWrappedTarget(CopyBody(data, record.State), cancellation);
                if (!IsTarget(identity))
                {
                    channel.HasPlugin = true;
                    return true;
                }
                pluginName = identity == "harmor" ? "Harmor (Fruity Wrapper)" : "BeepMap (Fruity Wrapper)";
            }

            string label = record.Label.Length == 0 ? null : ReadName(data, record.Label.Body, record.Label.Length, unicode);
            string path = PluginLocation(location, pluginName, label, name.Start);
            report.InstrumentCount++;
            report.Log("PLUGIN", path);

            bool hasWrapperFlags = record.Wrapper.Length >= 20;
            bool generator = !hasWrapperFlags || (ReadUInt32(data, record.Wrapper.Body + 16) & 0x10) != 0;
            if (record.Next.Id == 98 && hasWrapperFlags && !generator
                && ReadUInt16(data, record.Next.Body) <= 9
                && ReadUInt32(data, record.Wrapper.Body + 4) == ReadUInt16(data, record.Next.Body))
            {
                changes.Add(new Replacement { Start = name.Start, End = record.End, Payload = NoEvents });
                report.Remove(path + " / Clear mixer slot.");
            }
            else if (generator && channel.Id >= 0 && channel.HasType && !channel.HasPlugin
                && data[channel.Type.Body] == 2)
            {
                byte[] sampler = MakeEmptySamplerRecord(data, record, unicode);
                changes.Add(new Replacement { Start = channel.Type.Start, End = channel.Type.End, Payload = SamplerTypeEvent });
                changes.Add(new Replacement { Start = name.Start, End = record.End, Payload = sampler });
                foreach (ProjectEvent entry in channel.SamplePaths)
                    changes.Add(new Replacement { Start = entry.Start, End = entry.End, Payload = NoEvents });
                channel.BecameSampler = true;
                report.Remove(path + " / Replace with an empty Sampler on channel " + channel.Id + ".");
            }
            else
            {
                report.Block(path + " / The plug-in's channel or mixer slot could not be verified for removal.");
            }

            channel.HasPlugin = true;
            position = record.End;
            return true;
        }

        private static bool IsTarget(string identity)
        {
            return identity == "harmor" || identity == "beepmap";
        }

        private static PluginRecord ReadPluginRecord(byte[] data, int position)
        {
            var record = new PluginRecord { End = position };
            var seen = new HashSet<uint>();
            while (position < data.Length)
            {
                ProjectEvent entry = ReadEvent(data, ref position);
                switch (entry.Id)
                {
                    case PluginWrapperId: record.Wrapper = entry; break;
                    case PluginStateId: record.State = entry; break;
                    case PluginLabelId: record.Label = entry; break;
                    case 128: // Color.
                    case 155: // Icon.
                    case 41:  // Zero for an empty Sampler in recent projects.
                        record.Appearance.Add(entry);
                        break;
                    default:
                        record.Next = entry;
                        return record;
                }
                if (!seen.Add(entry.Id)) throw new InvalidDataException("A plug-in record contains repeated fields.");
                record.End = entry.End;
            }
            return record;
        }

        private static byte[] MakeEmptySamplerRecord(byte[] data, PluginRecord record, bool unicode)
        {
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output))
            {
                if (unicode)
                {
                    // FL Studio's modern empty Sampler uses a UTF-16 empty internal name and a generator wrapper.
                    WriteDataEvent(writer, (byte)PluginNameId, new byte[2]);
                    byte[] wrapper = new byte[52];
                    for (int i = 8; i < 12; i++) wrapper[i] = 255;
                    wrapper[16] = 0x50;
                    wrapper[36] = 0xc2;
                    wrapper[40] = 0x16;
                    wrapper[41] = 0x01;
                    WriteDataEvent(writer, (byte)PluginWrapperId, wrapper);
                    if (record.Label.Id == PluginLabelId)
                        writer.Write(data, record.Label.Start, record.Label.End - record.Label.Start);
                }
                // Legacy Samplers have neither an internal name nor a wrapper. Their original
                // channel-name event (192) is separate and stays in the project.
                foreach (ProjectEvent entry in record.Appearance)
                {
                    if (entry.Id != 41) writer.Write(data, entry.Start, entry.End - entry.Start);
                    else if (unicode)
                    {
                        writer.Write((byte)41);
                        writer.Write((byte)0);
                    }
                }
                return output.ToArray();
            }
        }

        private static byte[] CopyBody(byte[] data, ProjectEvent entry)
        {
            var body = new byte[entry.Length];
            Buffer.BlockCopy(data, entry.Body, body, 0, body.Length);
            return body;
        }

        private static ProjectEvent ReadEvent(byte[] data, ref int position)
        {
            int start = position;
            uint id = data[position++];
            uint sizeClass = id >> 6;
            // 0xAC introduces an extended event ID in FL Studio 2025.2.3 and later.
            if (id == 0xAC)
            {
                RequireSize(data, position, 4);
                id = ReadUInt32(data, position);
                position += 4;
                uint classBits = id >> 28;
                if (id <= byte.MaxValue || (classBits & 3) != 0)
                    throw new InvalidDataException("The project uses an unsupported extended FL Studio event.");
                sizeClass = classBits >> 2;
            }
            int length = sizeClass == 3 ? ReadLength(data, ref position) : 1 << (int)sizeClass;
            RequireSize(data, position, length);
            var entry = new ProjectEvent { Id = id, Start = start, Body = position, Length = length };
            position = entry.End;
            return entry;
        }

        private static bool IsScannedPlugin(string identity)
        {
            return identity == "harmor" || identity == "beepmap" || identity == "patcher"
                || identity == "fruity patcher" || identity == "fruity wrapper";
        }

        private static void RecordPluginWithoutState(string pluginName, string location, int offset, ScanReport report)
        {
            if (pluginName == null) return;
            string identity = PluginIdentity.Name(pluginName);
            if (identity != "harmor" && identity != "beepmap") return;
            string path = PluginLocation(location, pluginName, null, offset);
            report.InstrumentCount++;
            report.Log("PLUGIN", path);
            report.Log("DETAIL", path + " / No saved instrument state.");
        }

        private static string PluginLocation(string location, string name, string label, int offset)
        {
            string display = string.IsNullOrWhiteSpace(label) || string.Equals(name, label, StringComparison.OrdinalIgnoreCase)
                ? name : name + " (" + label + ")";
            return location + " / " + display + " @ 0x" + offset.ToString("X", CultureInfo.InvariantCulture);
        }

        private static string ReadVersion(byte[] data, int position, int length, out bool unicode)
        {
            if (length == 0 || length > 64) throw new InvalidDataException("The FL Studio version field is invalid.");
            string version = Encoding.ASCII.GetString(data, position, length).TrimEnd('\0');
            for (int i = 0; i < version.Length; i++)
            {
                if (data[position + i] < 32 || data[position + i] > 126)
                    throw new InvalidDataException("The FL Studio version field is invalid.");
            }
            string[] parts = version.Split(new[] { '.' }, 3);
            int major;
            int minor;
            if (parts.Length < 2
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out major)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minor))
                throw new InvalidDataException("The FL Studio version field is invalid.");
            unicode = major > 11 || (major == 11 && minor >= 5);
            return version;
        }

        private static string ReadName(byte[] data, int position, int length, bool unicode)
        {
            if (length > 4096 || (unicode && (length & 1) != 0))
                throw new InvalidDataException("A plug-in name field is malformed or too long.");
            string value = (unicode ? Encoding.Unicode : LegacyText).GetString(data, position, length);
            int terminator = value.IndexOf('\0');
            return terminator < 0 ? value : value.Substring(0, terminator);
        }

        private static void RequireSize(byte[] data, int position, int length)
        {
            if (length < 0 || length > data.Length - position)
                throw new InvalidDataException("An FL Studio event runs past the end of the file.");
        }

        private static uint ReadUInt32(byte[] data, int position)
        {
            return (uint)data[position] | (uint)data[position + 1] << 8
                | (uint)data[position + 2] << 16 | (uint)data[position + 3] << 24;
        }

        private static int ReadUInt16(byte[] data, int position)
        {
            return data[position] | data[position + 1] << 8;
        }

        private static int ReadLength(byte[] data, ref int position)
        {
            uint length = 0;
            for (int shift = 0; shift <= 28; shift += 7)
            {
                RequireSize(data, position, 1);
                byte next = data[position++];
                if (shift == 28 && next > 7) break;
                length |= (uint)(next & 127) << shift;
                if ((next & 128) == 0) return (int)length;
            }
            throw new InvalidDataException("An FL Studio event has an invalid variable-length size.");
        }

        private static byte[] Rewrite(byte[] data, List<Replacement> changes, CancellationToken cancellation)
        {
            long newLength = data.Length;
            int previousEnd = EventDataOffset;
            changes.Sort((left, right) => left.Start.CompareTo(right.Start));
            foreach (Replacement change in changes)
            {
                if (change.Start < previousEnd || change.End < change.Start || change.End > data.Length)
                    throw new InvalidDataException("Project edits overlap an event boundary.");
                int newEventSize = change.IsPluginState ? 1 + LengthSize(change.Payload.Length) : 0;
                newLength += newEventSize + change.Payload.Length - (change.End - change.Start);
                previousEnd = change.End;
            }
            if (newLength > ScanService.MaxProjectBytes)
                throw new InvalidDataException("The rewritten project exceeds the 128 MiB limit.");

            using (var output = new MemoryStream((int)newLength))
            using (var writer = new BinaryWriter(output))
            {
                writer.Write(data, 0, 18);
                writer.Write((uint)(newLength - EventDataOffset));
                int position = EventDataOffset;
                foreach (Replacement change in changes)
                {
                    cancellation.ThrowIfCancellationRequested();
                    writer.Write(data, position, change.Start - position);
                    if (change.IsPluginState) WriteDataEvent(writer, (byte)PluginStateId, change.Payload);
                    else writer.Write(change.Payload);
                    position = change.End;
                }
                writer.Write(data, position, data.Length - position);
                return output.ToArray();
            }
        }

        private static void WriteDataEvent(BinaryWriter writer, byte kind, byte[] payload)
        {
            writer.Write(kind);
            WriteLength(writer, payload.Length);
            writer.Write(payload);
        }

        private static int LengthSize(int length)
        {
            int bytes = 1;
            while ((length >>= 7) > 0) bytes++;
            return bytes;
        }

        private static void WriteLength(BinaryWriter writer, int length)
        {
            while (length > 127)
            {
                writer.Write((byte)((length & 127) | 128));
                length >>= 7;
            }
            writer.Write((byte)length);
        }
    }
}
