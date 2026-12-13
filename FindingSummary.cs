using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace FLImageScanner
{
    // A display projection only. Export decisions and totals always come from ScanReport.
    internal sealed class FindingSummary
    {
        public string Title = "", Detail = "", Action = "", Context = "", Icon = "";
        public ScanLogTone Tone;
        private const string PathBreak = " / ";
        private const string Gap = "  \u00b7  ";

        public static List<FindingSummary> Build(IList<ScanLogLine> lines, CleanupMode mode)
        {
            var cards = new List<FindingSummary>();
            string instrument = null;
            for (int i = 0; i < lines.Count; i++)
            {
                ScanLogLine line = lines[i];
                if (line == null) continue;
                string text = line.Text;
                if (line.Label == "Instrument")
                {
                    instrument = text;
                    if (mode == CleanupMode.DeletePlugins)
                    {
                        FindingSummary target = Target(instrument, "", "Target instrument", true);
                        AttachAction(target, instrument, lines, ref i);
                        cards.Add(target);
                    }
                    continue;
                }
                if (line.Label == "Project") instrument = null;
                if (string.IsNullOrEmpty(line.Label) || line.Label == "Project" || line.Label == "Result") continue;

                int split = text.LastIndexOf(PathBreak, StringComparison.Ordinal);
                string path = split < 0 ? "" : text.Substring(0, split);
                string detail = split < 0 ? text : text.Substring(split + PathBreak.Length);
                if (line.Label == "Found")
                {
                    string part = path == instrument + " / Part A" ? "Part A"
                        : path == instrument + " / Part B" ? "Part B" : "";
                    FindingSummary image = instrument != null && (part.Length > 0 || path == instrument)
                        ? Target(instrument, part, ImageDetail(detail), false)
                        : new FindingSummary { Title = "Plugin image", Icon = "image", Detail = detail,
                            Context = path, Tone = line.Tone };
                    AttachAction(image, path, lines, ref i);
                    cards.Add(image);
                }
                else if (line.Label == "ZIP image")
                    cards.Add(new FindingSummary { Title = "ZIP image", Icon = "image", Context = path,
                        Detail = detail.TrimEnd('.') + Gap + "Kept in the archive", Tone = line.Tone });
                else if (IsAction(line))
                    cards.Add(new FindingSummary { Title = "Cleanup", Icon = "plugin", Detail = path,
                        Action = detail, Tone = line.Tone });
                else
                    cards.Add(new FindingSummary { Title = line.Label, Detail = text, Tone = line.Tone,
                        Icon = line.Tone == ScanLogTone.Amber || line.Tone == ScanLogTone.Red ? "alert" : "info" });
            }
            return cards;
        }

        // Consume only the action immediately following this exact instance and part.
        // Distinct channels can share identical display names, even in the same project.
        private static void AttachAction(FindingSummary card, string path, IList<ScanLogLine> lines, ref int index)
        {
            if (path.Length == 0 || index + 1 >= lines.Count) return;
            ScanLogLine next = lines[index + 1];
            if (!IsAction(next) || !next.Text.StartsWith(path + PathBreak, StringComparison.Ordinal)) return;
            string action = next.Text.Substring(path.Length + PathBreak.Length);
            if (action.Contains(PathBreak)) return;
            card.Action = action == "Replace image with a generated silent BMP." ? "Replace with a silent BMP." : action;
            index++;
        }

        private static bool IsAction(ScanLogLine line)
        {
            return line != null && (line.Label == "Planned" || line.Label == "Applied");
        }

        private static FindingSummary Target(string location, string part, string detail, bool deleting)
        {
            int last = location.LastIndexOf(PathBreak, StringComparison.Ordinal);
            string name = last < 0 ? location : location.Substring(last + PathBreak.Length);
            Match match = Regex.Match(name, @"^(Harmor|BeepMap)(?: \((.+)\))?(?: @ 0x[0-9A-F]{1,8})?$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var card = new FindingSummary { Tone = ScanLogTone.Red, Detail = detail,
                Title = deleting ? "Plugin" : "Plugin image", Icon = deleting ? "plugin" : "image", Context = location };
            if (match.Success)
            {
                card.Icon = match.Groups[1].Value.ToLowerInvariant();
                card.Title = card.Icon == "harmor" ? "Harmor" : "BeepMap";
                card.Context = last < 0 ? "" : location.Substring(0, last);
                string label = match.Groups[2].Value;
                if (label.Length > 0) card.Context = Join(label, card.Context);
            }
            card.Context = Join(part, card.Context);
            return card;
        }

        private static string Join(string first, string second)
        {
            return first.Length == 0 ? second : second.Length == 0 ? first : first + Gap + second;
        }

        private static string ImageDetail(string detail)
        {
            Match planes = Regex.Match(detail,
                @"^Image data in internal planes \(([0-9]+ \u00d7 [0-9]+)\)\. Original file type unavailable\.$");
            if (planes.Success) return planes.Groups[1].Value + Gap + "Original format unavailable";
            Match embedded = Regex.Match(detail, @"^(Embedded .+) \(([0-9]+) bytes\)\.$");
            int count;
            if (embedded.Success && int.TryParse(embedded.Groups[2].Value, out count))
                return embedded.Groups[1].Value + Gap + count.ToString("N0", CultureInfo.InvariantCulture) + " bytes";
            return detail;
        }
    }
}
