using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FLImageScanner
{
    internal sealed partial class MainWindow : Form
    {
        private static readonly Color Background = Studio.Canvas;
        private static readonly Color TextColor = Studio.Ink;
        private static readonly Color Secondary = Studio.Muted;
        private static readonly Color Amber = Studio.Amber;
        private static readonly Color DetectionRed = Studio.Red;
        private static readonly Color ResultGreen = Studio.Green;

        private readonly System.Windows.Forms.Timer consoleTimer;
        private CancellationTokenSource activity;
        private CleanupMode cleanupMode = CleanupMode.DeleteImages;
        private bool closeWhenFinished;
        private int shownLogLines;

        private enum FileState { Queued, Scanning, Ready, Complete, Review, Saving, Saved, Error, Cancelled }

        private sealed class LogLine
        {
            public readonly string Level;
            public readonly string Message;

            public LogLine(string level, string message)
            {
                Level = level;
                Message = message;
            }
        }

        private sealed class ProjectFile
        {
            public readonly string Path;
            public readonly string Name;
            public readonly List<LogLine> Log = new List<LogLine>();
            public FileState State;
            public ScanReport Report;
            public string SavedPath;

            public ProjectFile(string path)
            {
                Path = path;
                Name = DisplayText(System.IO.Path.GetFileName(path));
            }

            public void WriteLog(string level, string message)
            {
                if (level == "START" || level == "DETAIL") return;
                lock (Log)
                {
                    const int maxLogLines = 8000;
                    if (Log.Count < maxLogLines)
                    {
                        Log.Add(new LogLine(DisplayText(level), DisplayText(message)));
                        return;
                    }
                    if (Log.Count == maxLogLines)
                        Log.Add(new LogLine("INFO", "Log limit reached. More entries are included in the result totals."));
                    if (Log.Count == maxLogLines + 1 && (level == "OK" || level == "ERROR"))
                        Log.Add(new LogLine(level, DisplayText(message)));
                }
            }

            public override string ToString() { return Name + ", " + FileStateText(State); }
        }

        public MainWindow(string[] initialFiles)
        {
            SetupWindow();
            AttachFileDrop(this);
            consoleTimer = new System.Windows.Forms.Timer { Interval = 55 };
            consoleTimer.Tick += delegate { ShowNewLogLines(); };
            consoleTimer.Start();
            FormClosing += WaitForActivity;
            Shown += delegate
            {
                if (initialFiles != null && initialFiles.Length > 0) ImportPaths(initialFiles);
                else importButton.Focus();
            };
            ShowSelectedFile();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (consoleTimer != null) consoleTimer.Dispose();
                hints.Dispose();
                noticeTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (SystemInformation.HighContrast) return;

            int enabled = 1;
            int caption = ColorTranslator.ToWin32(Background);
            int captionText = ColorTranslator.ToWin32(TextColor);
            DwmSetWindowAttribute(Handle, DwmWindowAttribute.UseImmersiveDarkMode, ref enabled, sizeof(int));
            DwmSetWindowAttribute(Handle, DwmWindowAttribute.CaptionColor, ref caption, sizeof(int));
            DwmSetWindowAttribute(Handle, DwmWindowAttribute.TextColor, ref captionText, sizeof(int));
        }

        private enum DwmWindowAttribute { UseImmersiveDarkMode = 20, CaptionColor = 35, TextColor = 36 }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, DwmWindowAttribute attribute, ref int value, int size);

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.O) && importButton.Enabled)
            {
                PickInputs();
                return true;
            }
            if (keyData == (Keys.Control | Keys.Shift | Keys.S) && exportButton.Enabled)
            {
                PickOutput();
                return true;
            }
            if (keyData == Keys.Escape && activity != null)
            {
                CancelActivity();
                return true;
            }
            if ((keyData == (Keys.Control | Keys.Tab) || keyData == (Keys.Control | Keys.Shift | Keys.Tab)) && queue.Items.Count > 1)
            {
                int direction = (keyData & Keys.Shift) == Keys.Shift ? -1 : 1;
                queue.SelectedIndex = (queue.SelectedIndex + queue.Items.Count + direction) % queue.Items.Count;
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void AttachFileDrop(Control control)
        {
            control.AllowDrop = true;
            control.DragEnter += delegate(object sender, DragEventArgs e)
            {
                e.Effect = activity == null && e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop)
                    ? DragDropEffects.Copy : DragDropEffects.None;
            };
            control.DragLeave += delegate { SetDrag(false); };
            control.DragOver += delegate(object sender, DragEventArgs e) { SetDrag(e.Effect == DragDropEffects.Copy); };
            control.DragDrop += delegate(object sender, DragEventArgs e)
            {
                SetDrag(false);
                if (activity == null && e.Data != null)
                    ImportPaths(e.Data.GetData(DataFormats.FileDrop) as string[]);
            };
            foreach (Control child in control.Controls) AttachFileDrop(child);
        }

        private void PickInputs()
        {
            using (var dialog = new OpenFileDialog
            {
                Title = "Import project files",
                Filter = "FL Studio projects and archives (*.flp, *.zip)|*.flp;*.zip",
                Multiselect = true,
                CheckFileExists = true
            })
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) ImportPaths(dialog.FileNames);
            }
        }

        private async void ImportPaths(string[] paths)
        {
            if (activity != null || paths == null) return;
            var batch = new List<ProjectFile>();
            var accepted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string candidate in paths)
            {
                string path;
                try { path = Path.GetFullPath(candidate); }
                catch (ArgumentException) { continue; }
                catch (NotSupportedException) { continue; }
                catch (PathTooLongException) { continue; }
                catch (System.Security.SecurityException) { continue; }
                string extension = Path.GetExtension(path).ToLowerInvariant();
                if ((extension != ".flp" && extension != ".zip") || !accepted.Add(path)) continue;

                var entry = new ProjectFile(path);
                int existing = FindInput(path);
                if (existing >= 0) queue.Items[existing] = entry;
                else queue.Items.Add(entry);
                batch.Add(entry);
            }
            if (batch.Count == 0)
            {
                Notify("Choose an FLP project or a ZIP bundle.");
                return;
            }

            await ScanBatch(batch, batch[0]);
        }

        private async void ChangeMode(CleanupMode mode)
        {
            if (activity != null || cleanupMode == mode) return;
            cleanupMode = mode;
            if (queue.Items.Count == 0)
            {
                UpdateSelection();
                return;
            }

            var selected = queue.SelectedItem as ProjectFile;
            var batch = new List<ProjectFile>(queue.Items.Count);
            foreach (ProjectFile file in queue.Items)
            {
                file.State = FileState.Queued;
                file.Report = null;
                file.SavedPath = null;
                lock (file.Log) file.Log.Clear();
                batch.Add(file);
            }
            await ScanBatch(batch, selected ?? batch[0]);
        }

        private async Task ScanBatch(List<ProjectFile> batch, ProjectFile selected)
        {
            BeginActivity("Scanning");
            CancellationToken cancellation = activity.Token;
            CleanupMode mode = cleanupMode;
            queue.SelectedItem = selected;
            ShowSelectedFile();
            try
            {
                foreach (ProjectFile entry in batch)
                {
                    if (cancellation.IsCancellationRequested)
                    {
                        entry.State = FileState.Cancelled;
                        continue;
                    }
                    await RunProject(entry, null, cancellation, mode);
                }
            }
            finally { EndActivity(); }
        }

        private int FindInput(string path)
        {
            for (int index = 0; index < queue.Items.Count; index++)
                if (string.Equals(((ProjectFile)queue.Items[index]).Path, path, StringComparison.OrdinalIgnoreCase)) return index;
            return -1;
        }

        private void ClearQueue()
        {
            if (activity != null) return;
            queue.Items.Clear();
            showLog = false;
            ShowSelectedFile();
        }

        private async void PickOutput()
        {
            var entry = queue.SelectedItem as ProjectFile;
            if (!CanSave(entry)) return;
            string output;
            string suffix = Path.GetExtension(entry.Path);
            CleanupMode mode = entry.Report.Mode;
            using (var dialog = new SaveFileDialog
            {
                Title = mode == CleanupMode.DeletePlugins ? "Save copy with plugins removed" : "Save cleaned copy",
                InitialDirectory = Path.GetDirectoryName(entry.Path),
                FileName = SuggestFileName(entry.Path, mode),
                Filter = "Cleaned FL Studio file (*" + suffix + ")|*" + suffix,
                DefaultExt = suffix.TrimStart('.'),
                AddExtension = true,
                CheckPathExists = true,
                OverwritePrompt = false
            })
            {
                dialog.FileOk += delegate(object sender, System.ComponentModel.CancelEventArgs args)
                {
                    if (!File.Exists(dialog.FileName)) return;
                    args.Cancel = true;
                    MessageBox.Show(this, "Choose a new filename to create a separate copy.", "File already exists", MessageBoxButtons.OK, MessageBoxIcon.Information);
                };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                output = dialog.FileName;
            }

            BeginActivity("Saving");
            try { await RunProject(entry, output, activity.Token, mode); }
            finally { EndActivity(); }
        }

        private static string SuggestFileName(string path, CleanupMode mode)
        {
            string folder = Path.GetDirectoryName(path);
            string stem = Path.GetFileNameWithoutExtension(path)
                + (mode == CleanupMode.DeletePlugins ? "-plugins-removed" : "-cleaned");
            string suffix = Path.GetExtension(path);
            string suggestion = stem + suffix;
            for (int copy = 2; File.Exists(Path.Combine(folder, suggestion)); copy++)
                suggestion = stem + "-" + copy + suffix;
            return suggestion;
        }

        private async Task RunProject(ProjectFile file, string output, CancellationToken cancellation, CleanupMode mode)
        {
            bool saving = output != null;
            FileState previousState = file.State;
            string previousPath = file.SavedPath;
            List<LogLine> previousLog = null;
            file.State = saving ? FileState.Saving : FileState.Scanning;
            if (saving)
            {
                file.SavedPath = null;
                lock (file.Log)
                {
                    previousLog = new List<LogLine>(file.Log);
                    file.Log.Clear();
                }
            }
            if (saving && ReferenceEquals(queue.SelectedItem, file)) ShowSelectedFile();
            else UpdateSelection();

            bool redrawLog = false;
            try
            {
                ScanReport report = await Task.Run(() => ScanService.Run(file.Path, output, file.WriteLog, cancellation, mode));
                file.Report = report;
                if (saving && report.SavedPath != null)
                {
                    file.SavedPath = report.SavedPath;
                    file.State = FileState.Saved;
                    redrawLog = true;
                }
                else file.State = StateFor(report);
            }
            catch (OperationCanceledException)
            {
                if (saving)
                {
                    lock (file.Log)
                    {
                        file.Log.Clear();
                        file.Log.AddRange(previousLog);
                    }
                    file.State = previousState;
                    file.SavedPath = previousPath;
                    redrawLog = true;
                    Notify("Save cancelled");
                }
                else file.State = FileState.Cancelled;
                file.WriteLog("INFO", saving ? "Save cancelled." : "Scan cancelled.");
            }
            catch (Exception exception)
            {
                file.WriteLog("ERROR", exception.Message);
                file.State = FileState.Error;
            }
            if (redrawLog && ReferenceEquals(queue.SelectedItem, file))
                ShowSelectedFile();
            else
            {
                UpdateSelection();
                ShowNewLogLines();
            }
        }

        private static FileState StateFor(ScanReport report)
        {
            if (report == null) return FileState.Cancelled;
            if (report.BlockerCount > 0) return FileState.Review;
            return report.CanExport ? FileState.Ready : FileState.Complete;
        }

        private bool CanSave(ProjectFile entry)
        {
            return activity == null && entry != null && entry.Report != null
                && entry.Report.Mode == cleanupMode && entry.Report.CanExport;
        }

        private void BeginActivity(string status)
        {
            activity = new CancellationTokenSource();
            activityName = status;
            UpdateSelection();
        }

        private void EndActivity()
        {
            activity.Dispose();
            activity = null;
            activityName = string.Empty;
            UpdateSelection();
            if (closeWhenFinished) Close();
        }

        private void CancelActivity()
        {
            if (activity == null || activity.IsCancellationRequested) return;
            activity.Cancel();
            activityName = "Cancelling";
            Invalidate();
            cancelButton.Enabled = false;
        }

        private void WaitForActivity(object sender, FormClosingEventArgs e)
        {
            if (activity == null) return;
            e.Cancel = true;
            closeWhenFinished = true;
            CancelActivity();
        }

        private void UpdateSelection()
        {
            var file = queue.SelectedItem as ProjectFile;
            ScanReport report = file == null || file.Report == null || file.Report.Mode != cleanupMode ? null : file.Report;
            ScanLogLine result = CompletedResult(file, report);
            UpdateResult(file, result);
            importButton.Enabled = activity == null;
            clearButton.Enabled = activity == null && queue.Items.Count > 0;
            deleteImagesChoice.Enabled = activity == null;
            deletePluginsChoice.Enabled = activity == null;
            exportButton.Enabled = CanSave(file);
            exportButton.Text = exportButton.AccessibleName = file != null && file.State == FileState.Error && CanSave(file)
                ? "Retry save" : "Save cleaned copy";
            copyButton.Enabled = file != null && (console.TextLength > 0 || result != null);
            cancelButton.Visible = activity != null;
            cancelButton.Enabled = activity != null && !activity.IsCancellationRequested;
            queue.Invalidate();
            UpdateFindings(file);
            Arrange();
        }

        private static ScanLogLine CompletedResult(ProjectFile file, ScanReport report)
        {
            if (file == null || report == null) return null;
            switch (file.State)
            {
                case FileState.Ready:
                case FileState.Complete:
                case FileState.Review:
                case FileState.Saved:
                    return ScanLogPresentation.Result(report, file.State == FileState.Saved);
                default:
                    return null;
            }
        }

        private void UpdateResult(ProjectFile file, ScanLogLine result)
        {
            scanResult.ForeColor = result == null ? Secondary : LogColor(result.Tone);
            scanResult.Text = result == null ? string.Empty : result.Text;
            if (file != null && result == null)
            {
                switch (file.State)
                {
                    case FileState.Queued: scanResult.Text = "Waiting to scan"; break;
                    case FileState.Scanning: scanResult.Text = "Scanning…"; break;
                    case FileState.Saving: scanResult.Text = "Checking and saving…"; break;
                    case FileState.Cancelled: scanResult.Text = "Scan cancelled"; break;
                    case FileState.Error:
                        scanResult.Text = "Could not complete the operation";
                        scanResult.ForeColor = DetectionRed;
                        break;
                }
            }
            scanResult.AccessibleDescription = file == null ? "" : DisplayText(file.Path) + Environment.NewLine + scanResult.Text;
            SetHint(scanResult, scanResult.AccessibleDescription);
        }

        private static string FileStateText(FileState state)
        {
            switch (state)
            {
                case FileState.Queued: return "Queued";
                case FileState.Scanning: return "Scanning";
                case FileState.Ready: return "Ready to save";
                case FileState.Review: return "Needs review";
                case FileState.Saving: return "Saving";
                case FileState.Saved: return "Copy saved";
                case FileState.Error: return "Error";
                case FileState.Cancelled: return "Cancelled";
                default: return "No targeted changes";
            }
        }

        private static Color FileStateColor(ProjectFile file)
        {
            switch (file.State)
            {
                case FileState.Ready:
                case FileState.Complete:
                    ScanLogLine result = CompletedResult(file, file.Report);
                    return result == null ? Secondary : LogColor(result.Tone);
                case FileState.Saved: return ResultGreen;
                case FileState.Scanning:
                case FileState.Saving: return TextColor;
                case FileState.Review: return Amber;
                case FileState.Error: return DetectionRed;
                default: return Secondary;
            }
        }

        private void ShowSelectedFile()
        {
            shownLogLines = 0;
            console.Clear();
            FormatLog();
            if (queue.SelectedItem == null)
            {
                console.SelectionColor = Secondary;
                console.AppendText("Import a project or archive to start a scan.");
            }
            else ShowNewLogLines();
            UpdateSelection();
        }

        private void ShowNewLogLines()
        {
            var file = queue.SelectedItem as ProjectFile;
            if (file == null) return;
            List<LogLine> unread;
            lock (file.Log)
            {
                int count = Math.Min(file.Log.Count - shownLogLines, 250);
                if (count <= 0) return;
                unread = file.Log.GetRange(shownLogLines, count);
            }

            int selectedStart = console.SelectionStart;
            int selectedLength = console.SelectionLength;
            bool atEnd = selectedLength == 0 && selectedStart == console.TextLength;
            console.SuspendLayout();
            foreach (LogLine entry in unread)
            {
                ScanLogLine line = PresentLine(file, entry);
                if (line == null) continue;
                console.SelectionStart = console.TextLength;
                console.SelectionLength = 0;
                console.SelectionColor = LogColor(line.Tone);
                console.AppendText((string.IsNullOrEmpty(line.Label) ? "Saved" : line.Label) + "\t" + line.Text + Environment.NewLine);
            }
            console.ResumeLayout();
            shownLogLines += unread.Count;
            copyButton.Enabled = console.TextLength > 0 || CompletedResult(file, file.Report) != null;
            if (atEnd) console.ScrollToCaret();
            else console.Select(selectedStart, selectedLength);
        }

        private ScanLogLine PresentLine(ProjectFile file, LogLine entry)
        {
            return ScanLogPresentation.Line(entry.Level, entry.Message, file.Name, cleanupMode, file.State == FileState.Saved);
        }

        private static string LineText(ScanLogLine line)
        {
            return string.IsNullOrEmpty(line.Label) ? line.Text : line.Label + " · " + line.Text;
        }

        private static Color LogColor(ScanLogTone tone)
        {
            switch (tone)
            {
                case ScanLogTone.Red: return DetectionRed;
                case ScanLogTone.Green: return ResultGreen;
                case ScanLogTone.Amber: return Amber;
                case ScanLogTone.Muted: return Secondary;
                default: return TextColor;
            }
        }

        private void CopyLog()
        {
            var file = queue.SelectedItem as ProjectFile;
            if (file == null) return;
            var text = new StringBuilder();
            ScanLogLine result = CompletedResult(file, file.Report);
            if (result != null) text.AppendLine(result.Text);
            lock (file.Log)
                foreach (LogLine entry in file.Log)
                {
                    ScanLogLine line = PresentLine(file, entry);
                    if (line != null) text.AppendLine(LineText(line));
                }
            if (text.Length == 0) return;
            text.Insert(0, file.Name + Environment.NewLine);
            try
            {
                Clipboard.SetText(text.ToString());
                Notify("Log copied");
            }
            catch (ExternalException) { Notify("Clipboard busy"); }
        }

        private static string DisplayText(string value)
        {
            if (value == null) return string.Empty;
            const int maximum = 1200;
            var text = new StringBuilder(Math.Min(value.Length, maximum));
            for (int index = 0; index < value.Length && index < maximum; index++)
            {
                char character = value[index];
                var category = char.GetUnicodeCategory(character);
                bool formatting = category == System.Globalization.UnicodeCategory.Format
                    || category == System.Globalization.UnicodeCategory.LineSeparator
                    || category == System.Globalization.UnicodeCategory.ParagraphSeparator;
                text.Append(char.IsControl(character) || formatting ? ' ' : character);
            }
            if (value.Length > maximum) text.Append('…');
            return text.ToString();
        }
    }
}


