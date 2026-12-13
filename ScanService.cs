using System;
using System.IO;
using System.Text;
using System.Threading;

namespace FLImageScanner
{
    internal enum CleanupMode
    {
        DeleteImages,
        DeletePlugins
    }

    internal sealed class ScanReport
    {
        private readonly Action<string, string> logger;

        public CleanupMode Mode { get; private set; }
        public int ProjectCount { get; set; }
        public int InstrumentCount { get; set; }
        public int ImageCount { get; private set; }
        public int RemovalCount { get; private set; }
        public int ArchiveImageCount { get; private set; }
        public int BlockerCount { get; private set; }
        public string SavedPath { get; private set; }

        public bool CanExport
        {
            get { return ProjectCount > 0 && RemovalCount > 0 && BlockerCount == 0; }
        }

        public ScanReport(Action<string, string> logger, CleanupMode mode = CleanupMode.DeleteImages)
        {
            this.logger = logger;
            Mode = mode;
        }

        public void Log(string level, string message)
        {
            if (logger == null) return;

            // Member and plugin names come from the document. Keep them on a single log line.
            var printable = new StringBuilder(Math.Min(message.Length, 1600));
            for (int i = 0; i < message.Length && i < 1600; i++)
            {
                char character = message[i];
                var category = char.GetUnicodeCategory(character);
                bool control = char.IsControl(character)
                    || category == System.Globalization.UnicodeCategory.Format
                    || category == System.Globalization.UnicodeCategory.LineSeparator
                    || category == System.Globalization.UnicodeCategory.ParagraphSeparator;
                printable.Append(control ? '\uFFFD' : character);
            }
            if (message.Length > 1600) printable.Append('\u2026');
            logger(level, printable.ToString());
        }

        public void FoundImage(string message)
        {
            ImageCount++;
            Log("IMAGE", message);
        }

        public void Remove(string message)
        {
            RemovalCount++;
            Log("PLAN", message);
        }

        public void ArchiveImage(string message)
        {
            ArchiveImageCount++;
            Log("ASSET", message);
        }

        public void Block(string message)
        {
            BlockerCount++;
            Log("REVIEW", message);
        }

        public void CompleteSave(string path)
        {
            SavedPath = path;
            Log("OK", "Saved and verified " + path);
        }
    }

    internal static class ScanService
    {
        internal const int MaxProjectBytes = 128 * 1024 * 1024;

        public static ScanReport Run(string inputPath, string outputPath,
            Action<string, string> log, CancellationToken cancellation, CleanupMode mode = CleanupMode.DeleteImages)
        {
            cancellation.ThrowIfCancellationRequested();
            string source = Path.GetFullPath(inputPath);
            string extension = Path.GetExtension(source).ToLowerInvariant();
            if (extension != ".flp" && extension != ".zip")
                throw new ArgumentException("Choose an FL Studio project (.flp) or ZIP bundle (.zip).");

            bool isZip = extension == ".zip";
            var report = new ScanReport(log, mode);
            string name = Path.GetFileName(source);
            string action = mode == CleanupMode.DeletePlugins ? "Delete plugins" : "Delete images";
            report.Log("START", (outputPath == null ? "Scanning " : "Checking before saving ") + name + " / " + action);

            try
            {
                if (outputPath == null)
                {
                    using (var input = OpenInput(source))
                        Scan(input, null, isZip, name, report, cancellation);
                    return report;
                }

                string destination = Path.GetFullPath(outputPath);
                if (!string.Equals(Path.GetExtension(destination), extension, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Keep the original file extension when saving the cleaned copy.");
                if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase) || File.Exists(destination))
                    throw new IOException("Choose a new filename for the cleaned copy.");

                Save(source, destination, isZip, name, report, cancellation);
                return report;
            }
            catch (InvalidDataException error)
            {
                report.Block(error.Message);
                return report;
            }
        }

        private static void Save(string source, string destination, bool isZip, string name,
            ScanReport report, CancellationToken cancellation)
        {
            string temporaryPath = Path.Combine(Path.GetDirectoryName(destination),
                ".fl-image-scanner-" + Guid.NewGuid().ToString("N") + ".partial");
            bool ownsTemporaryFile = false;
            try
            {
                using (var input = OpenInput(source))
                using (var temporary = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.ReadWrite,
                    FileShare.None, 65536, FileOptions.SequentialScan))
                {
                    ownsTemporaryFile = true;
                    Scan(input, temporary, isZip, name, report, cancellation);
                    if (!report.CanExport)
                    {
                        report.Log("INFO", "No changes saved.");
                        return;
                    }

                    report.Log("DETAIL", "Verifying the written copy.");
                    temporary.Flush(true);
                    temporary.Position = 0;
                    var verification = new ScanReport(null, report.Mode);
                    Scan(temporary, null, isZip, name, verification, cancellation);
                    int expectedInstruments = report.Mode == CleanupMode.DeletePlugins ? 0 : report.InstrumentCount;
                    if (verification.BlockerCount != 0 || verification.ImageCount != 0
                        || verification.RemovalCount != 0 || verification.ProjectCount != report.ProjectCount
                        || verification.InstrumentCount != expectedInstruments
                        || verification.ArchiveImageCount != report.ArchiveImageCount)
                        throw new InvalidDataException("The rewritten file failed verification. No cleaned copy was saved.");
                }

                cancellation.ThrowIfCancellationRequested();
                File.Move(temporaryPath, destination);
                ownsTemporaryFile = false;
                report.CompleteSave(destination);
            }
            finally
            {
                if (ownsTemporaryFile) File.Delete(temporaryPath);
            }
        }

        private static FileStream OpenInput(string path)
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                65536, FileOptions.SequentialScan);
        }

        private static void Scan(Stream input, Stream output, bool isZip, string name,
            ScanReport report, CancellationToken cancellation)
        {
            if (isZip)
            {
                ProjectZip.Scan(input, output, report, cancellation);
                return;
            }

            if (input.Length > MaxProjectBytes)
                throw new InvalidDataException("The project exceeds the 128 MiB scan limit.");

            var bytes = new byte[(int)input.Length];
            for (int position = 0; position < bytes.Length;)
            {
                cancellation.ThrowIfCancellationRequested();
                int count = input.Read(bytes, position, Math.Min(65536, bytes.Length - position));
                if (count == 0) throw new InvalidDataException("The project ended while it was being read.");
                position += count;
            }

            byte[] cleaned = Flp.Scan(bytes, name, report, null, cancellation);
            if (output != null && cleaned != null && report.CanExport)
                output.Write(cleaned, 0, cleaned.Length);
        }
    }
}
