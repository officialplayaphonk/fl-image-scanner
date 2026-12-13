using System;
using System.Globalization;

namespace FLImageScanner
{
    internal enum ScanLogTone { Neutral, Muted, Red, Green, Amber }

    internal sealed class ScanLogLine
    {
        public readonly string Label;
        public readonly string Text;
        public readonly ScanLogTone Tone;

        public ScanLogLine(string label, string text, ScanLogTone tone)
        {
            Label = label;
            Text = text;
            Tone = tone;
        }
    }

    internal static class ScanLogPresentation
    {
        private const string Separator = " / ";
        private const string OffsetMarker = " @ 0x";

        public static ScanLogLine Line(string level, string message, string inputName, CleanupMode mode, bool applied)
        {
            string kind = (level ?? string.Empty).ToUpperInvariant();
            if (kind == "START" || kind == "DETAIL" || string.IsNullOrWhiteSpace(message)) return null;

            switch (kind)
            {
                case "IMAGE":
                case "FOUND":
                    return new ScanLogLine("Found", CompactLocation(message, inputName), ScanLogTone.Red);
                case "ASSET":
                    return new ScanLogLine("ZIP image", message, ScanLogTone.Red);
                case "PLUGIN":
                    return new ScanLogLine("Instrument", CompactLocation(message, inputName),
                        mode == CleanupMode.DeletePlugins ? ScanLogTone.Red : ScanLogTone.Muted);
                case "PLAN":
                    return new ScanLogLine(applied ? "Applied" : "Planned", CompactLocation(message, inputName), ScanLogTone.Neutral);
                case "PROJECT":
                    return new ScanLogLine("Project", WithoutInputName(message, inputName), ScanLogTone.Muted);
                case "REVIEW":
                case "WARN":
                case "WARNING":
                    return new ScanLogLine("Review", message, ScanLogTone.Amber);
                case "ERROR":
                    return new ScanLogLine("Error", message, ScanLogTone.Red);
                case "OK":
                case "SAVED":
                case "REMOVED":
                    return new ScanLogLine("", message, ScanLogTone.Green);
                default:
                    return new ScanLogLine("Info", WithoutInputName(message, inputName), ScanLogTone.Muted);
            }
        }

        public static ScanLogLine Result(ScanReport report, bool saved)
        {
            if (report == null) return null;

            bool deletePlugins = report.Mode == CleanupMode.DeletePlugins;
            int count = deletePlugins ? report.InstrumentCount : report.ImageCount;
            bool needsReview = report.BlockerCount > 0 || report.ProjectCount <= 0;
            if (count <= 0 && report.ArchiveImageCount <= 0 && needsReview)
                return new ScanLogLine("Result", "Needs review", ScanLogTone.Amber);

            string target = deletePlugins ? "target plugin" : "plugin image";
            string text = count > 0 ? Count(count, target) + " detected" : "No " + target + "s detected";
            if (report.ArchiveImageCount > 0)
                text += " · " + Count(report.ArchiveImageCount, "loose ZIP image");
            if (needsReview) text += " · Needs review";
            if (saved) text = "Source scan · " + text;

            return new ScanLogLine("Result", text,
                count > 0 || report.ArchiveImageCount > 0 ? ScanLogTone.Red : ScanLogTone.Green);
        }

        private static string Count(int count, string singular)
        {
            return count.ToString("N0", CultureInfo.CurrentCulture) + " " + singular + (count == 1 ? "" : "s");
        }

        private static string WithoutInputName(string message, string inputName)
        {
            if (string.IsNullOrEmpty(inputName) || !inputName.EndsWith(".flp", StringComparison.OrdinalIgnoreCase))
                return message;

            string prefix = inputName + Separator;
            return message.StartsWith(prefix, StringComparison.Ordinal) ? message.Substring(prefix.Length) : message;
        }

        private static string CompactLocation(string message, string inputName)
        {
            string text = WithoutInputName(message, inputName);
            int nameStart = 0;
            if (text.Length == message.Length)
            {
                int separator = text.IndexOf(Separator, StringComparison.Ordinal);
                if (separator < 0) return text;
                string member = text.Substring(0, separator);
                if (!member.EndsWith(".flp", StringComparison.OrdinalIgnoreCase)
                    && !member.EndsWith(".fst", StringComparison.OrdinalIgnoreCase)) return text;
                nameStart = separator + Separator.Length;
            }

            int offset = text.IndexOf(OffsetMarker, nameStart, StringComparison.Ordinal);
            if (offset < 0) return text;
            string name = text.Substring(nameStart, offset - nameStart);
            // Custom labels may themselves contain marker-like text.
            if (name != "Harmor" && name != "BeepMap" && name != "Patcher"
                && name != "Fruity Patcher" && name != "Fruity Wrapper") return text;

            int digits = offset + OffsetMarker.Length;
            int after = digits;
            while (after < text.Length && IsHex(text[after])) after++;
            if (after == digits || after - digits > 8) return text;
            if (after < text.Length && string.CompareOrdinal(text, after, Separator, 0, Separator.Length) != 0)
                return text;

            return text.Remove(offset, after - offset);
        }

        private static bool IsHex(char digit)
        {
            return (digit >= '0' && digit <= '9') || (digit >= 'A' && digit <= 'F');
        }
    }
}
