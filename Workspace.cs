using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FLImageScanner
{
    internal sealed partial class MainWindow
    {
        private ListBox queue, findings;
        private RichTextBox console;
        private StudioButton importButton, clearButton, cancelButton, copyButton, exportButton;
        private StudioButton findingsButton, logButton, previousButton, nextButton;
        private ModeCard deleteImagesChoice, deletePluginsChoice;
        private Label scanResult;
        private readonly ToolTip hints = new ToolTip { InitialDelay = 450, ReshowDelay = 160, AutoPopDelay = 15000, ShowAlways = true };
        private readonly Timer noticeTimer = new Timer { Interval = 2400 };
        private float scale;
        private int edge, header, choiceTop, tabHeight;
        private bool showLog, dragging, arranging, empty, compact, initialized;
        private string activityName = "", notice = "", sourceDetail = "";
        private Rectangle summaryArea, findingsArea, actionsArea, intakeArea, artArea;
        private ProjectFile projected;
        private FileState projectedState;
        private int projectedLines = -1;
        private CleanupMode projectedMode;
        private int P(int dip) { return (int)Math.Round(dip * scale); }

        private sealed class ProjectTabs : ListBox
        {
            // Keep native keyboard selection and accessibility. Overflow uses the
            // adjacent arrows, so the system's horizontal scrollbar is unnecessary.
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams p = base.CreateParams;
                    p.Style &= ~(0x00100000 | 0x00200000); // WS_HSCROLL | WS_VSCROLL
                    return p;
                }
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                if (Items.Count == 0 || e.Delta == 0) return;
                SelectedIndex = Math.Max(0, Math.Min(Items.Count-1, SelectedIndex - Math.Sign(e.Delta)));
                var wheel = e as HandledMouseEventArgs;
                if (wheel != null) wheel.Handled = true;
            }
        }

        private void SetupWindow()
        {
            SuspendLayout();
            Text = "FL Image Scanner";
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Studio.Canvas;
            ForeColor = Studio.Ink;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Font = Studio.Body;
            using (var screen = Graphics.FromHwnd(IntPtr.Zero)) scale = screen.DpiX / 96f;
            var work = Screen.FromPoint(Cursor.Position).WorkingArea;
            var frame = SizeFromClientSize(Size.Empty);
            var available = new Size(Math.Max(P(680), work.Width - frame.Width - P(20)),
                                     Math.Max(P(397), work.Height - frame.Height - P(16)));
            MinimumSize = SizeFromClientSize(new Size(Math.Min(P(814), available.Width), Math.Min(P(522), available.Height)));
            ClientSize = new Size(Math.Min(P(1064), available.Width), Math.Min(P(700), available.Height));

            importButton = Command("Add files", "plus", CommandStyle.Secondary, delegate { PickInputs(); });
            hints.SetToolTip(importButton, "Choose FLP projects or ZIP files  ·  Ctrl+O");
            queue = new ProjectTabs
            {
                BackColor = Studio.Canvas,
                BorderStyle = BorderStyle.None,
                ForeColor = Studio.Ink,
                Font = Studio.BodyStrong,
                MultiColumn = true,
                HorizontalScrollbar = false,
                DrawMode = DrawMode.OwnerDrawFixed,
                ColumnWidth = P(166),
                IntegralHeight = false,
                ItemHeight = P(42),
                Cursor = Cursors.Hand,
                AccessibleName = "Imported projects",
                AccessibleDescription = "Switch files with the arrow keys or Ctrl+Tab."
            };
            queue.DrawItem += DrawQueueItem;
            queue.SelectedIndexChanged += delegate { if (initialized) ShowSelectedFile(); };
            queue.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                int index = queue.IndexFromPoint(e.Location);
                var f = index < 0 ? null : queue.Items[index] as ProjectFile;
                SetHint(queue, f == null ? "" : DisplayText(f.Path) + Environment.NewLine + FileStateText(f.State));
            };
            Controls.Add(queue);
            previousButton = Command("", "left", CommandStyle.Link, delegate { StepFile(-1); });
            nextButton = Command("", "right", CommandStyle.Link, delegate { StepFile(1); });
            hints.SetToolTip(previousButton, previousButton.AccessibleName = "Previous file");
            hints.SetToolTip(nextButton, nextButton.AccessibleName = "Next file");
            clearButton = Command("Clear all", "trash", CommandStyle.Link, delegate { ClearQueue(); });
            hints.SetToolTip(clearButton, "Remove all files from this list. Files on disk stay unchanged.");
            cancelButton = Command("Cancel", "close", CommandStyle.Secondary, delegate { CancelActivity(); });
            hints.SetToolTip(cancelButton, "Cancel the current operation  ·  Esc");
            scanResult = new Label
            {
                BackColor = Studio.Panel, ForeColor = Studio.Ink,
                Font = Studio.Large, AutoEllipsis = true, UseMnemonic = false,
                TextAlign = ContentAlignment.MiddleLeft, AccessibleName = "Scan result"
            };
            Controls.Add(scanResult);
            findingsButton = Command("Findings", "list", CommandStyle.Tab, delegate { SetLog(false); });
            logButton = Command("Activity log", "clock", CommandStyle.Tab, delegate { SetLog(true); });
            copyButton = Command("Copy log", "copy", CommandStyle.Link, delegate { CopyLog(); });
            findingsButton.BackColor = logButton.BackColor = copyButton.BackColor = Studio.Panel;
            copyButton.Font = Studio.SmallStrong;
            hints.SetToolTip(copyButton, "Copy the entire activity log");
            console = new RichTextBox
            {
                ReadOnly = true, WordWrap = true, DetectUrls = false, HideSelection = false,
                ScrollBars = RichTextBoxScrollBars.Vertical, BorderStyle = BorderStyle.None,
                BackColor = Studio.Panel, ForeColor = Studio.Ink, Font = Studio.Body, AccessibleName = "Scan activity log"
            };
            console.HandleCreated += ThemeScrollbars;
            Controls.Add(console);

            findings = new ListBox
            {
                DrawMode = DrawMode.OwnerDrawFixed, IntegralHeight = false, BorderStyle = BorderStyle.None,
                BackColor = Studio.Panel, ForeColor = Studio.Ink, AccessibleName = "Findings and cleanup actions",
                Font = Studio.Body, ItemHeight = Math.Min(253, P(109))
            };
            findings.HandleCreated += ThemeScrollbars;
            findings.DrawItem += DrawFinding;
            findings.MouseMove += delegate(object sender, MouseEventArgs e)
            {
                int index = findings.IndexFromPoint(e.Location);
                SetHint(findings, index < 0 ? "" : findings.Items[index].ToString());
            };
            findings.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { SetLog(true); console.Focus(); e.Handled = true; }
            };
            findings.DoubleClick += delegate { SetLog(true); console.Focus(); };
            Controls.Add(findings);
            deleteImagesChoice = new ModeCard("Delete images", "image", "Keep the instruments",
                "Clear supported image data while keeping Harmor and BeepMap in the project.", scale);
            deletePluginsChoice = new ModeCard("Delete plugins", "plugin", "All Harmor and BeepMap instances",
                "Remove every Harmor and BeepMap instance, including those without images. Playback may change.", scale);
            deleteImagesChoice.Checked = true;
            deleteImagesChoice.CheckedChanged += delegate { if (deleteImagesChoice.Checked) ChangeMode(CleanupMode.DeleteImages); };
            deletePluginsChoice.CheckedChanged += delegate { if (deletePluginsChoice.Checked) ChangeMode(CleanupMode.DeletePlugins); };
            hints.SetToolTip(deleteImagesChoice, deleteImagesChoice.AccessibleDescription);
            hints.SetToolTip(deletePluginsChoice, deletePluginsChoice.AccessibleDescription);
            Controls.Add(deleteImagesChoice);
            Controls.Add(deletePluginsChoice);
            exportButton = Command("Save cleaned copy", "save", CommandStyle.Primary, delegate { PickOutput(); });
            exportButton.BackColor = Studio.Panel;
            hints.SetToolTip(exportButton, "Save a separate, verified copy of this file  ·  Ctrl+Shift+S");
            noticeTimer.Tick += delegate { noticeTimer.Stop(); notice = ""; Invalidate(); };
            Resize += delegate { Arrange(); };
            initialized = true;
            ResumeLayout(false);
        }

        private StudioButton Command(string text, string glyph, CommandStyle kind, EventHandler clicked)
        {
            var b = new StudioButton(text, glyph, kind, scale);
            b.Click += clicked;
            Controls.Add(b);
            return b;
        }

        private void SetHint(Control c, string text)
        {
            if (!string.Equals(text, hints.GetToolTip(c), StringComparison.Ordinal)) hints.SetToolTip(c, text);
        }

        private void SetDrag(bool value)
        {
            if (dragging != value) { dragging = value; Invalidate(); }
        }

        private void SetLog(bool value)
        {
            showLog = value;
            Arrange();
        }

        private void StepFile(int delta)
        {
            int to = queue.SelectedIndex + delta;
            if (to >= 0 && to < queue.Items.Count) queue.SelectedIndex = to;
        }

        private void Notify(string message)
        {
            notice = message;
            noticeTimer.Stop();
            noticeTimer.Start();
            Invalidate();
        }

        private void Arrange()
        {
            if (!initialized || arranging || WindowState == FormWindowState.Minimized || ClientSize.Height < P(373)) return;
            arranging = true;
            SuspendLayout();
            try
            {
                int width = ClientSize.Width, height = ClientSize.Height;
                empty = queue.Items.Count == 0;
                compact = height < P(625);
                bool shortScreen = height < P(490);
                header = P(shortScreen ? 46 : compact ? 57 : 76);
                edge = Math.Max(P(width < P(890) ? 19 : 30), (width - P(1400)) / 2);
                int right = width - edge;
                int span = right - edge;
                int gap = P(shortScreen ? 7 : compact ? 11 : 18);
                int bottom = height - P(shortScreen ? 10 : compact ? 15 : 26);
                queue.Visible = clearButton.Visible = findingsButton.Visible = logButton.Visible = !empty;
                exportButton.Visible = copyButton.Visible = scanResult.Visible = !empty;
                findings.Visible = !empty && !showLog && findings.Items.Count != 0;
                console.Visible = !empty && showLog;
                deleteImagesChoice.BackColor = deletePluginsChoice.BackColor = empty ? Studio.Canvas : Studio.Panel;
                findingsButton.Active = !showLog;
                logButton.Active = showLog;
                findingsButton.AccessibleDescription = showLog ? "Show grouped findings" : "Selected";
                logButton.AccessibleDescription = showLog ? "Selected" : "Show all logged actions";
                logButton.Invalidate();
                findingsButton.Invalidate();
                if (empty)
                {
                    previousButton.Visible = nextButton.Visible = false;
                    int optionHeight = P(shortScreen ? 58 : compact ? 70 : 84);
                    choiceTop = bottom - optionHeight;
                    int half = (span - gap) / 2;
                    deleteImagesChoice.SetBounds(edge, choiceTop, half, optionHeight);
                    deletePluginsChoice.SetBounds(right - half, choiceTop, half, optionHeight);
                    intakeArea = Rectangle.FromLTRB(edge, header + gap, right, choiceTop - P(compact ? 42 : 59));
                    int artHeight = Math.Min(P(170), Math.Max(P(78), intakeArea.Height - P(211)));
                    int center = intakeArea.Top + intakeArea.Height / 2;
                    int y = center - (artHeight + P(compact ? 135 : 162)) / 2;
                    artArea = new Rectangle(width / 2 - (int)(artHeight * .705), y, (int)(artHeight * 1.41), artHeight);
                    importButton.Kind = CommandStyle.Primary;
                    importButton.Text = importButton.AccessibleName = "Browse files";
                    importButton.Symbol = "folder";
                    importButton.BackColor = Studio.Panel;
                    importButton.SetBounds(width / 2 - P(86), artArea.Bottom + P(compact ? 81 : 102), P(172), P(compact ? 42 : 48));
                }
                else
                {
                    int commandHeight = P(compact ? 36 : 41);
                    int cmdTop = (header - commandHeight) / 2;
                    importButton.Kind = CommandStyle.Secondary;
                    importButton.Text = importButton.AccessibleName = "Add files";
                    importButton.Symbol = "plus";
                    importButton.BackColor = Studio.Canvas;
                    importButton.SetBounds(right - P(127), cmdTop, P(127), commandHeight);
                    cancelButton.SetBounds(importButton.Left - P(115), cmdTop, P(106), commandHeight);
                    int tabTop = header + gap;
                    int itemHeight = P(shortScreen ? 32 : compact ? 36 : 41);
                    int available = span - P(114);
                    int tabs = queue.Items.Count;
                    bool overflow = tabs > available / P(147);
                    int fit = overflow ? Math.Max(1, (available - P(83)) / P(147)) : tabs;
                    int column = P(131);
                    if (overflow) column = (available - P(83)) / fit;
                    else
                    {
                        foreach (ProjectFile file in queue.Items)
                            column = Math.Max(column, Studio.Measure(file.Name, Studio.BodyStrong) + P(85));
                        column = Math.Min(Math.Min(column, P(286)), available / fit);
                    }
                    queue.SetBounds(edge, tabTop, column * fit, itemHeight);
                    if (queue.ItemHeight != itemHeight) queue.ItemHeight = itemHeight;
                    if (queue.ColumnWidth != column) queue.ColumnWidth = column;
                    if (overflow)
                    {
                        int current = queue.SelectedIndex;
                        if (current >= 0 && current < queue.TopIndex) queue.TopIndex = current;
                        if (current >= queue.TopIndex + fit) queue.TopIndex = current - fit + 1;
                    }
                    previousButton.Visible = nextButton.Visible = overflow;
                    previousButton.SetBounds(queue.Right + P(4), tabTop, P(34), itemHeight);
                    nextButton.SetBounds(previousButton.Right + P(1), tabTop, P(34), itemHeight);
                    previousButton.Enabled = queue.SelectedIndex > 0;
                    nextButton.Enabled = queue.SelectedIndex < tabs-1;
                    clearButton.SetBounds(right - P(105), tabTop, P(105), itemHeight);
                    int bodyTop = tabTop + itemHeight + gap;
                    int bannerHeight = Math.Min(P(shortScreen ? 85 : compact ? 113 : 150), bottom - bodyTop - gap - P(shortScreen ? 213 : compact ? 264 : 316));
                    bannerHeight = Math.Max(P(shortScreen ? 76 : 88), bannerHeight);
                    summaryArea = new Rectangle(edge, bodyTop, span, bannerHeight);
                    int pad = P(compact ? 20 : 26);
                    int center = summaryArea.Top + summaryArea.Height / 2;
                    int headlineH = shortScreen ? P(27) : Math.Min(P(51), summaryArea.Height / 3 + P(5));
                    Font headline = compact || span < P(860) ? Studio.Medium : Studio.Large;
                    if (Studio.Measure(scanResult.Text, headline) > span - pad * 2) headline = Studio.Title;
                    scanResult.Font = headline;
                    int lineWidth = Math.Min(span - pad * 2, Math.Max(P(385), Studio.Measure(scanResult.Text, headline) + P(20)));
                    scanResult.SetBounds(edge + pad - P(5), center - headlineH / 2 - P(1), lineWidth, headlineH);
                    int panelTop = summaryArea.Bottom + gap;
                    int side = Math.Min(P(423), Math.Max(P(span < P(730) ? 301 : 337), (int)(span * .352)));
                    actionsArea = Rectangle.FromLTRB(right - side, panelTop, right, bottom);
                    findingsArea = Rectangle.FromLTRB(edge, panelTop, actionsArea.Left - gap, bottom);
                    int ph = findingsArea.Height;
                    bool tight = ph < P(319);
                    tabHeight = P(shortScreen ? 39 : tight ? 45 : 58);
                    int x = findingsArea.Left + P(tight ? 9 : 13);
                    findingsButton.SetBounds(x, panelTop + P(3), P(111), tabHeight - P(3) + 1);
                    logButton.SetBounds(findingsButton.Right + P(2), panelTop + P(3), P(139), tabHeight - P(3) + 1);
                    int copyWidth = P(findingsArea.Width < P(390) ? 40 : 104);
                    copyButton.Text = findingsArea.Width < P(390) ? "" : "Copy log";
                    copyButton.SetBounds(findingsArea.Right - copyWidth - P(13), panelTop + (tabHeight-P(33))/2, copyWidth, P(33));
                    int contentTop = panelTop + tabHeight + P(3);
                    int innerY = P(tight ? 8 : 14);
                    console.Bounds = Rectangle.FromLTRB(edge + P(20), contentTop + innerY, findingsArea.Right - P(18), bottom - innerY);
                    findings.Bounds = Rectangle.FromLTRB(edge + P(20), contentTop, findingsArea.Right - P(20), bottom - P(9));
                    int row = Math.Min(253, Math.Min(P(144), Math.Max(P(shortScreen ? 78 : 94), findings.Height / 2)));
                    if (findings.ItemHeight != row) findings.ItemHeight = row;

                    int inset = P(tight ? 16 : 21);
                    int controlWidth = side - 2 * inset;
                    int left = actionsArea.Left + inset;
                    int bh = P(shortScreen ? 36 : tight ? 41 : 49);
                    exportButton.SetBounds(left, bottom - bh - P(shortScreen ? 27 : tight ? 35 : 49), controlWidth, bh);
                    choiceTop = panelTop + tabHeight;
                    int space = P(tight ? 8 : 12);
                    int optionHeight = Math.Min(P(94), (exportButton.Top - choiceTop - space - P(shortScreen ? 8 : tight ? 13 : 21))/2);
                    deleteImagesChoice.SetBounds(left, choiceTop, controlWidth, optionHeight);
                    deletePluginsChoice.SetBounds(left, choiceTop + optionHeight + space, controlWidth, optionHeight);
                }
                if (Studio.Measure("All Harmor and BeepMap instances", Studio.Small) < deletePluginsChoice.Width - P(85))
                    deletePluginsChoice.Note = "All Harmor and BeepMap instances";
                else deletePluginsChoice.Note = "All Harmor and BeepMap plugins";
                if (Studio.Measure(deletePluginsChoice.Note, Studio.Small) > deletePluginsChoice.Width - P(84))
                    deletePluginsChoice.Note = "All Harmor and BeepMap";
                deletePluginsChoice.Invalidate();
            }
            finally
            {
                ResumeLayout(false);
                arranging = false;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!initialized) return;
            var g = e.Graphics;
            int w = ClientSize.Width;
            int mid = header / 2;
            // Five bars match the sound mark on the import artwork.
            int[] heights = { 10, 23, 34, 18, 9 };
            using (var stroke = new Pen(Studio.Violet, P(4)))
            {
                stroke.StartCap = stroke.EndCap = LineCap.Round;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                for (int i = 0; i < heights.Length; i++)
                {
                    int x = edge + P(3 + 7 * i);
                    float size = (P(heights[i]) - stroke.Width)/2f;
                    g.DrawLine(stroke, x, mid - size, x, mid + size);
                }
                g.SmoothingMode = SmoothingMode.None;
            }
            int titleX = edge + P(48);
            Studio.Text(g, "FL Image Scanner", Studio.Brand, Studio.Ink, new Rectangle(titleX, 0, P(230), header));
            int stop = empty ? w - edge : importButton.Left - P(24);
            if (activity != null) stop = cancelButton.Left - P(20);
            string status = activity != null ? activityName + "…" : notice.Length > 0 ? notice : "Runs locally";
            if (Studio.Measure(status, Studio.SmallStrong) > stop - titleX - P(222)) status = "Choose FLP or ZIP";
            int statusWidth = Studio.Measure(status, Studio.SmallStrong);
            int statusLeft = stop - statusWidth;
            UiIcons.Draw(g, notice.Length > 0 ? "info" : activity != null ? "clock" : "shield",
                new Rectangle(statusLeft - P(25), mid - P(9), P(18), P(18)), Studio.Muted);
            Studio.Text(g, status, Studio.SmallStrong, Studio.Muted, new Rectangle(statusLeft, 0, statusWidth + P(2), header));
            Studio.Divider(g, 0, w, header - 1);
            if (empty)
                PaintIntro(g);
            else
            {
                PaintSummary(g);
                PaintPanels(g);
            }
            if (dragging && !empty)
                Studio.Box(g, Rectangle.Inflate(ClientRectangle, -P(4), -P(4)), P(15), Color.Empty, Studio.Violet, Color.Empty, P(2));
        }

        private void PaintIntro(Graphics g)
        {
            int w = ClientSize.Width;
            Studio.Box(g, intakeArea, P(19), Studio.Panel, Color.Empty);
            var wave = new Rectangle(intakeArea.Left + P(5), artArea.Top - P(7), intakeArea.Width - P(10), artArea.Height + P(14));
            Spectrum.Paint(g, wave, true);
            ImportArt.Draw(g, artArea);
            int y = artArea.Bottom + P(compact ? 4 : 12);
            Studio.Text(g, dragging ? "Release to scan" : "Drop your FL Studio files here", compact ? Studio.Medium : Studio.Large, Studio.Ink,
                new Rectangle(0, y, w, P(40)), TextFormatFlags.HorizontalCenter);
            Studio.Text(g, "Scan .flp projects and .zip bundles for images in Harmor and BeepMap.",
                Studio.Body, Studio.Muted, new Rectangle(0, y + P(41), w, P(24)), TextFormatFlags.HorizontalCenter);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Studio.Shape(Rectangle.Inflate(intakeArea, -P(1), -P(1)), P(18)))
            using (var pen = new Pen(dragging ? Studio.Violet : Studio.Hex(0x565461), scale * (dragging ? 2 : 1)))
            {
                if (!dragging) pen.DashPattern = new float[] { 5f, 5f };
                g.DrawPath(pen, path);
            }
            g.SmoothingMode = SmoothingMode.None;
            Studio.Text(g, "Cleanup mode", Studio.Title, Studio.Ink,
                Rectangle.FromLTRB(edge, intakeArea.Bottom + P(1), w - edge, choiceTop));
        }

        private void PaintSummary(Graphics g)
        {
            var file = queue.SelectedItem as ProjectFile;
            var report = file == null ? null : file.Report;
            int left = summaryArea.Left + P(compact ? 20 : 26);
            int top = summaryArea.Top;
            int inset = summaryArea.Height < P(96) ? summaryArea.Height / 5 : summaryArea.Height / 4;
            int rowHeight = P(24);
            int upper = top + inset - rowHeight / 2 - P(1);
            int lower = summaryArea.Bottom - inset - rowHeight / 2 + P(2);
            int right = summaryArea.Right - P(10);
            Studio.Box(g, summaryArea, P(18), Studio.Panel, Studio.Line);
            int bandLeft = Math.Max(scanResult.Right, summaryArea.Left + (int)(summaryArea.Width * .465));
            if (right - bandLeft > P(90))
                Spectrum.Paint(g, Rectangle.FromLTRB(bandLeft, top + P(2), right, summaryArea.Bottom - P(2)), false);

            var state = file == null ? FileState.Queued : file.State;
            bool applied = state == FileState.Saved;
            bool review = state == FileState.Review || state == FileState.Error;
            bool done = state == FileState.Complete || state == FileState.Ready;
            string status = applied ? "Copy saved and verified" : done ? "Scan complete" :
                state == FileState.Review ? "Cleanup blocked" : FileStateText(state);
            string glyph = review ? "alert" : done || applied ? "check" : "clock";
            Color ink = review ? Amber : applied ? ResultGreen : Studio.Muted;
            int cy = upper + rowHeight / 2;
            if (done || applied)
            {
                Studio.Dot(g, left + P(9), cy, P(17), applied ? ResultGreen : Studio.Violet);
                UiIcons.Draw(g, glyph, new Rectangle(left + P(3), cy - P(6), P(12), P(12)), Studio.Panel);
            }
            else UiIcons.Draw(g, glyph, new Rectangle(left, cy - P(9), P(18), P(18)), ink);
            int textX = left + P(26);
            Studio.Text(g, status, Studio.SmallStrong, ink, new Rectangle(textX, upper, P(190), rowHeight));
            int metaX = textX + Studio.Measure(status, Studio.SmallStrong);
            string metadata = sourceDetail;
            if (file != null && Studio.Measure(file.Name, Studio.BodyStrong) > queue.ColumnWidth - P(76))
                metadata = file.Name;
            if (metadata.Length > 0)
            {
                Studio.Dot(g, metaX + P(13), cy, P(3), Studio.Hex(0x767782));
                Studio.Text(g, metadata, Studio.Small, Studio.Muted, Rectangle.FromLTRB(metaX + P(26), upper, bandLeft, upper+rowHeight));
            }
            string hint = "";
            if (applied) hint = DisplayText(Path.GetFileName(file.SavedPath));
            else if (review) hint = "Check the activity log for details.";
            else if (state == FileState.Cancelled) hint = "Add the file again to restart the scan.";
            else if (!done) hint = file == null ? "" : file.Name;
            if (hint.Length > 0)
            {
                Studio.Text(g, hint, Studio.Body, applied ? ResultGreen : Studio.Muted, Rectangle.FromLTRB(left, lower, bandLeft, lower+rowHeight));
            }
            else if (report != null)
            {
                int x = left;
                int[] numbers = { report.InstrumentCount, report.RemovalCount, report.BlockerCount };
                string[] captions = { numbers[0] == 1 ? "instrument" : "instruments",
                    numbers[1] == 1 ? "change planned" : "changes planned", numbers[2] == 1 ? "review item" : "review items" };
                for (int i = 0; i < numbers.Length; i++)
                {
                    if (i != 0)
                    {
                        x += P(16);
                        using (var pen = new Pen(Studio.Hex(0x46464f))) g.DrawLine(pen, x, lower+P(5), x, lower+P(19));
                        x += P(16);
                    }
                    string number = numbers[i].ToString("N0");
                    int nw = Studio.Measure(number, Studio.BodyStrong);
                    Studio.Text(g, number, Studio.BodyStrong, Studio.Ink, new Rectangle(x, lower, nw + P(1), rowHeight));
                    x += nw + P(5);
                    int cw = Studio.Measure(captions[i], Studio.Body);
                    Studio.Text(g, captions[i], Studio.Body, Studio.Muted, new Rectangle(x, lower, cw + P(1), rowHeight));
                    x += cw;
                }
            }
        }

        private void PaintPanels(Graphics g)
        {
            Studio.Box(g, findingsArea, P(17), Studio.Panel, Studio.Line);
            int y = findingsArea.Top + tabHeight;
            Studio.Divider(g, findingsArea.Left+1, findingsArea.Right-2, y);
            Studio.Box(g, actionsArea, P(17), Studio.Panel, Studio.Line);
            Studio.Text(g, "Cleanup mode", Studio.Title, Studio.Ink,
                new Rectangle(exportButton.Left, actionsArea.Top + P(1), exportButton.Width, tabHeight));
            string hint = cleanupMode == CleanupMode.DeletePlugins ? "Playback may change" : "Your original file stays unchanged";
            Color color = cleanupMode == CleanupMode.DeletePlugins ? Amber : Studio.Muted;
            int dy = actionsArea.Bottom - exportButton.Bottom;
            int left = actionsArea.Left + (actionsArea.Width - Studio.Measure(hint, Studio.Small) - P(22)) / 2;
            UiIcons.Draw(g, cleanupMode == CleanupMode.DeletePlugins ? "alert" : "shield",
                new Rectangle(left, exportButton.Bottom + (dy - P(16))/2 - P(1), P(16), P(16)), color);
            Studio.Text(g, hint, Studio.Small, color, new Rectangle(left + P(22), exportButton.Bottom - P(1), actionsArea.Width - P(45), dy));

            if (showLog || findings.Items.Count > 0) return;
            var file = queue.SelectedItem as ProjectFile;
            if (file == null) return;
            int cx = findingsArea.Left + findingsArea.Width/2;
            int mid = y + (findingsArea.Bottom - y) / 2;
            bool clear = file.State == FileState.Complete && scanResult.ForeColor == ResultGreen;
            string title = clear ? "No cleanup needed" : FileStateText(file.State);
            string subtitle = clear ? "There are no changes to save for this file." : "Details appear in the activity log.";
            if (file.State == FileState.Scanning || file.State == FileState.Saving)
                subtitle = "Reading project data locally…";
            Color ink = clear ? ResultGreen : Studio.Muted;
            Studio.Dot(g, cx, mid - P(29), P(45), clear ? Studio.Hex(0x223c36) : Studio.Hex(0x303038));
            UiIcons.Draw(g, clear ? "check" : "info", new Rectangle(cx-P(12), mid-P(41), P(24), P(24)), ink);
            Studio.Text(g, title, Studio.Title, Studio.Ink, new Rectangle(findingsArea.Left, mid+P(3), findingsArea.Width, P(28)), TextFormatFlags.HorizontalCenter);
            Studio.Text(g, subtitle, Studio.Body, Studio.Muted, new Rectangle(findingsArea.Left, mid+P(33), findingsArea.Width, P(24)), TextFormatFlags.HorizontalCenter);
        }

        private void DrawQueueItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= queue.Items.Count) return;
            var file = (ProjectFile)queue.Items[e.Index];
            bool active = (e.State & DrawItemState.Selected) != 0;
            var b = e.Bounds;
            Graphics g = e.Graphics;
            using (var brush = new SolidBrush(Studio.Canvas)) g.FillRectangle(brush, b);
            b.Width -= P(8);
            if (active)
                Studio.Box(g, b, P(10), Studio.Hex(0x302d42), Studio.Hex(0x5f557e));
            int mid = b.Top + b.Height / 2;
            bool zip = string.Equals(Path.GetExtension(file.Path), ".zip", StringComparison.OrdinalIgnoreCase);
            UiIcons.Draw(g, zip ? "archive" : "music", new Rectangle(b.X + P(13), mid - P(9), P(18), P(18)), active ? Studio.Violet : Studio.Muted);
            Studio.Text(g, file.Name, Studio.BodyStrong, active ? Studio.Ink : Studio.Muted,
                new Rectangle(b.X + P(40), b.Y, b.Width - P(68), b.Height));
            Studio.Dot(g, b.Right - P(17), mid, P(7), FileStateColor(file));
            if (queue.Focused && active && ShowFocusCues)
                Studio.Box(g, Rectangle.Inflate(b, -P(2), -P(2)), P(9), Color.Empty, Studio.Violet);
        }

        private sealed class ResultRow
        {
            public FindingSummary Item;
            public bool Applied;

            public override string ToString()
            {
                return Item.Title + (Item.Context.Length > 0 ? " · " + Item.Context : "") + Environment.NewLine + Item.Detail +
                    (Item.Action.Length > 0 ? Environment.NewLine + (Applied ? "Applied" : "Planned") + " · " + Item.Action : "");
            }
        }

        private void UpdateFindings(ProjectFile file)
        {
            int count = 0;
            if (file != null) lock (file.Log) count = file.Log.Count;
            if (file == projected && count == projectedLines && (file == null || file.State == projectedState)
                && projectedMode == cleanupMode) return;
            projected = file;
            projectedLines = count;
            projectedMode = cleanupMode;
            projectedState = file == null ? FileState.Queued : file.State;
            sourceDetail = "";
            findings.BeginUpdate();
            try
            {
                findings.Items.Clear();
                if (file == null || file.State == FileState.Saving || file.State == FileState.Scanning || file.State == FileState.Queued) return;
                var lines = new List<ScanLogLine>();
                int projectEntries = 0;
                lock (file.Log)
                {
                    foreach (var raw in file.Log)
                    {
                        ScanLogLine line = PresentLine(file, raw);
                        if (line == null) continue;
                        if (line.Label == "Project")
                        {
                            projectEntries++;
                            int index = line.Text.LastIndexOf("FL Studio ", StringComparison.Ordinal);
                            sourceDetail = index < 0 ? "" : line.Text.Substring(index);
                        }
                        lines.Add(line);
                    }
                }
                if (projectEntries > 1) sourceDetail = projectEntries.ToString("N0") + " project and preset records";
                var cards = FindingSummary.Build(lines, cleanupMode);
                foreach (var card in cards)
                    findings.Items.Add(new ResultRow { Item = card, Applied = file.State == FileState.Saved && file.SavedPath != null });
            }
            finally { findings.EndUpdate(); }
        }

        private void DrawFinding(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= findings.Items.Count) return;
            var row = (ResultRow)findings.Items[e.Index];
            var card = row.Item;
            Graphics g = e.Graphics;
            var b = e.Bounds;
            using (var ink = new SolidBrush(Studio.Panel)) g.FillRectangle(ink, b);
            if (e.Index > 0) Studio.Divider(g, b.Left, b.Right, b.Top);
            int mid = b.Top + b.Height / 2;
            bool action = card.Action.Length > 0;
            int icon = P(b.Height < P(110) ? 41 : 48);
            int x = b.Left + icon + P(17);
            int width = b.Right - x - P(3);
            int spacing = Math.Min(P(26), (b.Height - P(21))/2);
            int titleY = mid - (action ? spacing : P(15));
            var tile = new Rectangle(b.Left + P(1), titleY - P(8), icon, icon);
            if (card.Icon == "beepmap" || card.Icon == "harmor") UiIcons.Instrument(g, card.Icon, tile);
            else
            {
                Studio.Box(g, tile, P(11), Studio.Hex(0x303138), Studio.Hex(0x454650));
                UiIcons.Draw(g, card.Icon, Rectangle.Inflate(tile, -P(10), -P(10)), LogColor(card.Tone));
            }
            int tw = Studio.Measure(card.Title, Studio.Title);
            Studio.Text(g, card.Title, Studio.Title, Studio.Ink, new Rectangle(x, titleY-P(14), width, P(28)));
            if (card.Context.Length > 0)
            {
                int tag = x + tw + P(11);
                if (card.Context == "Part A" || card.Context == "Part B")
                {
                    Studio.Box(g, new Rectangle(tag, titleY-P(10), P(53), P(22)), P(6), Studio.Hex(0x34353d), Color.Empty);
                    Studio.Text(g, card.Context, Studio.Mini, Studio.Hex(0xcbccd6),
                        new Rectangle(tag, titleY-P(10), P(53), P(21)), TextFormatFlags.HorizontalCenter);
                }
                else Studio.Text(g, card.Context, Studio.Small, Studio.Muted, new Rectangle(tag, titleY-P(12), width - tw-P(12), P(24)));
            }
            int detailY = titleY + spacing;
            if (action)
            {
                Studio.Text(g, card.Detail, Studio.Body, LogColor(card.Tone), new Rectangle(x, detailY-P(11), width, P(23)));
                int lineY = titleY + spacing * 2;
                string label = row.Applied ? "Applied" : "Planned";
                Color tint = row.Applied ? Studio.Green : Studio.Violet;
                int labelWidth = Studio.Measure(label, Studio.SmallStrong);
                Studio.Text(g, label, Studio.SmallStrong, tint, new Rectangle(x, lineY - P(11), labelWidth + P(2), P(23)));
                UiIcons.Draw(g, row.Applied ? "check" : "right", new Rectangle(x+labelWidth+P(4), lineY-P(7), P(15), P(15)), tint);
                int dx = labelWidth + P(24);
                Studio.Text(g, card.Action, Studio.Body, Studio.Muted, new Rectangle(x + dx, lineY-P(11), width-dx, P(23)));
            }
            else
            {
                var body = new Rectangle(x, detailY - P(10), width, Math.Min(b.Bottom - detailY + P(6), P(47)));
                TextRenderer.DrawText(g, card.Detail, Studio.Body, body, LogColor(card.Tone), TextFormatFlags.NoPrefix |
                    TextFormatFlags.NoPadding | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping);
            }
            if ((e.State & DrawItemState.Focus) != 0 && findings.Focused && ShowFocusCues)
                Studio.Box(g, Rectangle.Inflate(b, -1, -P(3)), P(7), Color.Empty, Studio.Violet);
        }

        private void FormatLog()
        {
            // RichEdit uses twips for paragraph spacing. Indent wrapped messages under the first word.
            console.SelectionTabs = new int[] { P(93) };
            console.SelectionHangingIndent = P(93);
            IntPtr paragraph = Marshal.AllocHGlobal(188);
            try
            {
                Marshal.Copy(new byte[188], 0, paragraph, 188);
                Marshal.WriteInt32(paragraph, 0, 188);
                Marshal.WriteInt32(paragraph, 4, 0x80); // PFM_SPACEAFTER
                Marshal.WriteInt32(paragraph, 160, 125);
                SendMessage(console.Handle, 0x0447, IntPtr.Zero, paragraph); // EM_SETPARAFORMAT
            }
            finally { Marshal.FreeHGlobal(paragraph); }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr hwnd, string name, string subId);

        private static void ThemeScrollbars(object sender, EventArgs args)
        {
            if (Application.RenderWithVisualStyles && !SystemInformation.HighContrast)
                SetWindowTheme(((Control)sender).Handle, "DarkMode_Explorer", null);
        }
    }
}
