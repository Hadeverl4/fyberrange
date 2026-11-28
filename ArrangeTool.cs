using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Fyberrange")]
[assembly: AssemblyProduct("Fyberrange")]
[assembly: AssemblyDescription("Sắp xếp và dọn dẹp tệp trên Windows")]

namespace ArrangeTool
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Workspace());
        }
    }

    internal sealed class Workspace : Form
    {
        private const string AppName = "Fyberrange";
        private static readonly Color Ink = Color.FromArgb(27, 38, 57);
        private static readonly Color Muted = Color.FromArgb(83, 99, 119);
        private static readonly Color Accent = Color.FromArgb(8, 105, 99);
        private static readonly Color Canvas = Color.FromArgb(245, 247, 250);
        private static readonly Color Border = Color.FromArgb(224, 230, 237);
        private static readonly Color Sidebar = Color.FromArgb(19, 33, 48);
        private static readonly Color Pale = Color.FromArgb(193, 208, 225);
        private static readonly Color Danger = Color.FromArgb(166, 49, 46);
        private const string AllFormats = "Tất cả định dạng";
        private const string NoExtension = "Không có đuôi";
        private static readonly string[] Groups = { "Tất cả tệp", "Có thể bỏ", "Cần xem lại", "Giữ lại" };

        private readonly TextBox folder = new TextBox { ReadOnly = true };
        private readonly TextBox search = new TextBox();
        private readonly CheckBox recursive = new CheckBox { Text = "Quét cả thư mục con", Checked = true, AutoSize = true };
        private readonly CheckBox duplicates = new CheckBox { Text = "Tìm tệp trùng nội dung", Checked = true, AutoSize = true };
        private readonly DataGridView grid = new DataGridView();
        private readonly Button[] filters = new Button[4];
        private readonly HashSet<Finding> selected = new HashSet<Finding>();
        private List<Finding> files = new List<Finding>();
        private List<Finding> visibleFiles = new List<Finding>();
        private readonly Label listTitle = LabelFor("Tất cả tệp", 16, Ink, true);
        private readonly Label listCount = LabelFor("0 tệp", 10, Muted);
        private readonly Label status = LabelFor("Chọn một thư mục để bắt đầu.", 10, Muted);
        private readonly ProgressBar progressBar = new ProgressBar { Dock = DockStyle.Fill, Margin = Padding.Empty,
            Visible = false, AccessibleName = "Tiến độ xử lý tệp" };
        private readonly Label selectedCount = LabelFor("0 tệp đã chọn", 11, Ink, true);
        private readonly Label detailsName = LabelFor("Chưa chọn tệp", 14, Ink, true);
        private readonly Label detailsStatus = LabelFor("", 10, Accent, true);
        private readonly Label detailsReason = LabelFor("Bấm vào một hàng để xem lý do phân loại và vị trí tệp.", 10, Muted);
        private readonly TextBox detailsPath = DetailField();
        private readonly TextBox referencePath = DetailField();
        private readonly Label referenceLabel = LabelFor("Bản giữ lại", 9, Muted, true);
        private readonly Panel reference = new Panel { Width = 208, Height = 88, Margin = new Padding(0, 8, 0, 0) };
        private readonly Label empty = LabelFor("Kết quả quét sẽ xuất hiện ở đây", 12, Muted, true);
        private readonly Button choose = ButtonFor("Chọn thư mục…", 132, Color.White, Ink);
        private readonly Button scan = ButtonFor("Quét thư mục", 116, Accent, Color.White);
        private readonly Button undo = ButtonFor("Hoàn tác sắp xếp", 153, Color.White, Accent);
        private readonly ComboBox organizeFormat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 150, Anchor = AnchorStyles.Left, AccessibleName = "Định dạng cần sắp xếp" };
        private readonly Button organize = ButtonFor("Sắp xếp tất cả", 140, Color.White, Accent);
        private readonly Button recycle = ButtonFor("Chuyển vào Thùng rác…", 180, Danger, Color.White);
        private readonly Button reveal = ButtonFor("Hiện trong Explorer", 161, Canvas, Ink);
        private readonly Button clear = ButtonFor("Bỏ chọn", 83, Color.White, Muted);
        private CancellationTokenSource scanCancellation;
        private string scannedRoot;
        private int filter;
        private int sortColumn = 4;
        private bool ascending;
        private bool applying;
        private bool hasUndo;
        private object activeProgress;

        public Workspace()
        {
            Text = AppName + " — Dọn tệp Windows";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(1240, 760);
            MinimumSize = new Size(1030, 650);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor = Canvas;
            Font = new Font("Segoe UI", 10);
            ForeColor = Ink;
            AutoScaleMode = AutoScaleMode.Dpi;

            var root = CreateLayout(2);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 198));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.Controls.Add(BuildSidebar(), 0, 0);
            root.Controls.Add(BuildMain(), 1, 0);
            Controls.Add(root);

            choose.Click += delegate { PickFolder(); };
            scan.Click += async delegate { if (scanCancellation != null) scanCancellation.Cancel(); else await ScanFolder(); };
            undo.Click += async delegate { await UndoArrangement(); };
            undo.AccessibleDescription = "Đưa tệp của lần sắp xếp gần nhất về vị trí gốc.";
            search.TextChanged += delegate { RefreshResults(); };
            clear.Click += delegate { selected.Clear(); grid.Invalidate(); UpdateActions(); };
            organize.AccessibleDescription = "Gom các tệp đúng định dạng nằm trực tiếp trong thư mục đã chọn.";
            RefreshOrganizeFormats(null);
            organizeFormat.SelectedIndexChanged += delegate { UpdateActions(); };
            organize.Click += async delegate { await ApplyFiles(false); };
            recycle.Click += async delegate { await ApplyFiles(true); };
            reveal.Click += delegate { RevealFile(); };
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (applying) { e.Cancel = true; return; }
                if (scanCancellation != null) scanCancellation.Cancel();
            };
            RefreshResults();
        }

        private Control BuildSidebar()
        {
            var side = new Panel { Dock = DockStyle.Fill, BackColor = Sidebar, Padding = new Padding(17, 23, 17, 16), Margin = Padding.Empty };
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true };
            var title = LabelFor(AppName, 17, Color.White, true);
            title.Margin = new Padding(3, 0, 0, 2);
            top.Controls.Add(title);
            var caption = LabelFor("Dọn tệp Windows", 10, Pale);
            caption.Margin = new Padding(4, 0, 0, 31);
            top.Controls.Add(caption);
            for (int index = 0; index < filters.Length; index++)
            {
                int id = index;
                Button button = ButtonFor(Groups[index], 164, Sidebar, Pale);
                button.Height = 42;
                button.TextAlign = ContentAlignment.MiddleLeft;
                button.Padding = new Padding(9, 0, 0, 0);
                button.Margin = new Padding(0, 0, 0, 5);
                button.Click += delegate { filter = id; RefreshResults(); };
                filters[index] = button;
                top.Controls.Add(button);
            }
            var note = LabelFor("Mở Thùng rác trong Windows để khôi phục tệp đã chuyển.", 9, Pale);
            note.Dock = DockStyle.Bottom;
            note.MaximumSize = new Size(164, 0);
            side.Controls.Add(top);
            side.Controls.Add(note);
            return side;
        }

        private Control BuildMain()
        {
            var main = CreateLayout(1);
            main.Padding = new Padding(24, 20, 24, 16);
            main.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            main.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.Absolute, 55));
            main.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
            main.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
            var heading = LabelFor("Dọn dẹp thư mục", 24, Ink, true);
            heading.Margin = Padding.Empty;
            main.Controls.Add(heading, 0, 0);
            main.Controls.Add(BuildFolderBar(), 0, 1);

            var body = CreateLayout(2);
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 248));
            body.Controls.Add(BuildResults(), 0, 0);
            body.Controls.Add(BuildDetails(), 1, 0);
            main.Controls.Add(body, 0, 2);

            var footer = CreateLayout(2);
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            selectedCount.AutoSize = false;
            selectedCount.AutoEllipsis = true;
            selectedCount.Dock = DockStyle.Fill;
            selectedCount.TextAlign = ContentAlignment.MiddleLeft;
            selectedCount.Margin = Padding.Empty;
            footer.Controls.Add(selectedCount, 0, 0);
            var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right, WrapContents = false, Margin = Padding.Empty };
            actions.Controls.AddRange(new Control[] { clear, organizeFormat, organize, recycle });
            footer.Controls.Add(actions, 1, 0);
            main.Controls.Add(footer, 0, 3);
            status.Dock = DockStyle.Fill;
            status.AutoEllipsis = true;
            status.Margin = Padding.Empty;
            main.Controls.Add(status, 0, 4);
            main.Controls.Add(progressBar, 0, 5);
            return main;
        }

        private Control BuildFolderBar()
        {
            var box = CreateLayout(3);
            box.Padding = new Padding(12, 7, 12, 4);
            box.Margin = new Padding(0, 0, 0, 12);
            box.BackColor = Color.White;
            box.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            box.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            box.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            box.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            box.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            folder.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            folder.BackColor = Canvas;
            folder.BorderStyle = BorderStyle.FixedSingle;
            folder.ForeColor = Ink;
            folder.Text = "Chưa chọn thư mục";
            folder.AccessibleName = "Thư mục cần quét";
            box.Controls.Add(folder, 0, 0);
            box.Controls.Add(choose, 1, 0);
            box.Controls.Add(scan, 2, 0);
            var scanOptions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = Padding.Empty };
            recursive.Margin = new Padding(3, 2, 17, 0);
            duplicates.Margin = new Padding(3, 2, 0, 0);
            scanOptions.Controls.AddRange(new Control[] { recursive, duplicates });
            box.Controls.Add(scanOptions, 0, 1);
            undo.Anchor = AnchorStyles.Right;
            undo.Height = 28;
            undo.Margin = new Padding(3, 1, 3, 1);
            box.Controls.Add(undo, 1, 1);
            box.SetColumnSpan(undo, 2);
            return box;
        }

        private Control BuildResults()
        {
            var results = CreateLayout(1);
            results.BackColor = Color.White;
            results.RowStyles.Add(new RowStyle(SizeType.Absolute, 51));
            results.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            results.Margin = new Padding(0, 0, 12, 0);
            var bar = CreateLayout(3);
            bar.Padding = new Padding(12, 0, 12, 0);
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
            listTitle.Anchor = AnchorStyles.Left;
            listCount.Anchor = AnchorStyles.Left;
            search.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            search.AccessibleName = "Tìm theo tên hoặc đường dẫn";
            search.BorderStyle = BorderStyle.FixedSingle;
            SendMessage(search.Handle, 0x1501, new IntPtr(1), "Tìm tên hoặc đường dẫn…");
            bar.Controls.Add(listTitle, 0, 0);
            bar.Controls.Add(listCount, 1, 0);
            bar.Controls.Add(search, 2, 0);
            results.Controls.Add(bar, 0, 0);

            grid.Dock = DockStyle.Fill;
            grid.Margin = Padding.Empty;
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.None;
            grid.GridColor = Border;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Canvas;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Muted;
            grid.ColumnHeadersHeight = 35;
            grid.RowTemplate.Height = 36;
            grid.DefaultCellStyle.ForeColor = Ink;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(226, 242, 241);
            grid.DefaultCellStyle.SelectionForeColor = Ink;
            grid.RowHeadersVisible = false;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.AutoGenerateColumns = false;
            grid.AllowUserToAddRows = grid.AllowUserToDeleteRows = grid.AllowUserToResizeRows = false;
            grid.VirtualMode = true;
            grid.ReadOnly = true;
            grid.AccessibleName = "Kết quả quét tệp";
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "✓", Width = 39, SortMode = DataGridViewColumnSortMode.NotSortable });
            grid.Columns.Add(Column("Tên tệp", 100, true));
            grid.Columns.Add(Column("Phân loại", 103));
            grid.Columns.Add(Column("Dung lượng", 96));
            grid.Columns.Add(Column("Ngày sửa", 94));
            grid.CellValueNeeded += GridValueNeeded;
            grid.CellFormatting += GridFormatting;
            grid.CellClick += delegate(object sender, DataGridViewCellEventArgs e) { if (e.ColumnIndex == 0) Toggle(e.RowIndex); };
            grid.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Space || grid.CurrentCell == null) return;
                Toggle(grid.CurrentCell.RowIndex);
                e.SuppressKeyPress = true;
            };
            grid.CurrentCellChanged += delegate { ShowDetails(); };
            grid.ColumnHeaderMouseClick += delegate(object sender, DataGridViewCellMouseEventArgs e)
            {
                if (e.ColumnIndex == 0) return;
                ascending = sortColumn != e.ColumnIndex || !ascending;
                sortColumn = e.ColumnIndex;
                RefreshResults();
            };
            var list = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            empty.Dock = DockStyle.Fill;
            empty.TextAlign = ContentAlignment.MiddleCenter;
            list.Controls.Add(grid);
            list.Controls.Add(empty);
            results.Controls.Add(list, 0, 1);
            return results;
        }

        private Control BuildDetails()
        {
            var details = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                AutoScroll = true, BackColor = Color.White, Padding = new Padding(15, 13, 12, 12), Margin = Padding.Empty };
            var header = LabelFor("Chi tiết tệp", 10, Muted, true);
            header.Margin = new Padding(0, 0, 0, 12);
            detailsName.MaximumSize = new Size(209, 0);
            detailsName.AutoEllipsis = true;
            detailsStatus.Margin = new Padding(0, 1, 0, 9);
            detailsReason.MaximumSize = new Size(209, 0);
            detailsReason.Margin = new Padding(0, 0, 0, 16);
            var location = LabelFor("Vị trí", 9, Muted, true);
            location.Margin = Padding.Empty;
            referenceLabel.Location = Point.Empty;
            referencePath.Location = new Point(0, 22);
            reference.Controls.AddRange(new Control[] { referenceLabel, referencePath });
            reveal.Margin = new Padding(0, 11, 0, 0);
            details.Controls.AddRange(new Control[] { header, detailsName, detailsStatus, detailsReason, location, detailsPath, reference, reveal });
            return details;
        }

        private void PickFolder()
        {
            using (var picker = new FolderBrowserDialog { Description = "Chọn thư mục bạn muốn dọn", ShowNewFolderButton = false })
            {
                if (Directory.Exists(folder.Text)) picker.SelectedPath = folder.Text;
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                SelectFolder(picker.SelectedPath);
            }
        }

        private void SelectFolder(string path)
        {
            string safeFolder;
            try { safeFolder = FolderProtection.ValidateSelection(path); }
            catch (IOException error) { ShowError(error.Message); return; }
            catch (UnauthorizedAccessException error) { ShowError(error.Message); return; }
            folder.Text = safeFolder;
            hasUndo = ArrangementHistory.HasUndo(safeFolder);
            scannedRoot = null;
            selected.Clear();
            files.Clear();
            RefreshOrganizeFormats(null);
            search.Clear();
            filter = 0;
            status.Text = "Bấm Quét thư mục để xem các tệp trong khu vực này.";
            RefreshResults();
        }

        private async Task ScanFolder(string completionMessage = null)
        {
            string path = folder.Text;
            bool includeChildren = recursive.Checked;
            bool checkDuplicates = duplicates.Checked;
            var cancellation = new CancellationTokenSource();
            scanCancellation = cancellation;
            selected.Clear();
            files.Clear();
            scannedRoot = null;
            filter = 0;
            var report = BeginProgress("Đang quét thư mục", countedActivity: "Đang đối chiếu nội dung");
            RefreshResults();
            Exception failure = null;
            try
            {
                ScanResult result = await Task.Run(() => Cleanup.Scan(path, includeChildren, checkDuplicates, cancellation.Token, report));
                scannedRoot = result.Root;
                files = result.Files;
                RefreshOrganizeFormats(OrganizeExtension());
                status.Text = completionMessage ?? String.Format("Đã quét {0:N0} tệp  •  Sắp xếp chỉ áp dụng cho {1:N0} tệp ở cấp ngoài cùng  •  {2:N0} mục bỏ qua  •  {3:N0} lỗi đọc",
                    files.Count, files.Count(file => file.IsInRoot), result.Skipped, result.Unreadable);
            }
            catch (OperationCanceledException) { status.Text = "Đã dừng quét."; }
            catch (Exception error) { status.Text = "Không quét được thư mục."; failure = error; }
            finally
            {
                EndProgress();
                scanCancellation = null;
                cancellation.Dispose();
                if (!IsDisposed)
                {
                    hasUndo = ArrangementHistory.HasUndo(path);
                    RefreshResults();
                }
            }
            if (failure != null && !IsDisposed) ShowError(failure.Message);
        }

        private Action<int, int?> BeginProgress(string activity, int? total = null, string countedActivity = null)
        {
            var session = new object();
            activeProgress = session;
            progressBar.Visible = true;
            RenderProgress(activity, 0, total);
            var progress = new Progress<Tuple<int, int?>>(update =>
            {
                if (activeProgress != session || IsDisposed) return;
                RenderProgress(update.Item2.HasValue ? countedActivity ?? activity : activity, update.Item1, update.Item2);
            });
            IProgress<Tuple<int, int?>> reporter = progress;
            var interval = Stopwatch.StartNew();
            int? previousTotal = total;
            return (processed, batchTotal) =>
            {
                if (interval.ElapsedMilliseconds < 100 && batchTotal == previousTotal && processed != batchTotal) return;
                previousTotal = batchTotal;
                interval.Restart();
                reporter.Report(Tuple.Create(processed, batchTotal));
            };
        }

        private void RenderProgress(string activity, int processed, int? total)
        {
            if (total.HasValue)
            {
                progressBar.Style = ProgressBarStyle.Continuous;
                progressBar.Maximum = Math.Max(1, total.Value);
                progressBar.Value = processed;
                status.Text = String.Format("{0} · {1:N0}/{2:N0} tệp", activity, processed, total.Value);
            }
            else
            {
                progressBar.Style = ProgressBarStyle.Marquee;
                status.Text = processed == 0 ? activity + "…" : String.Format("{0} · {1:N0} tệp đã thấy", activity, processed);
            }
        }

        private void EndProgress()
        {
            activeProgress = null;
            progressBar.Visible = false;
            progressBar.Style = ProgressBarStyle.Continuous;
            progressBar.Value = 0;
        }

        private void RefreshResults()
        {
            string term = search.Text.Trim();
            Finding current = ActiveFile();
            var matches = files.Where(file => (filter == 0 || (int)file.Verdict == filter - 1) &&
                file.RelativePath.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0);
            Func<Finding, IComparable> key;
            switch (sortColumn)
            {
                case 1: key = file => file.Name; break;
                case 2: key = file => (int)file.Verdict; break;
                case 3: key = file => file.Size; break;
                default: key = file => file.Modified; break;
            }
            visibleFiles = (ascending ? matches.OrderBy(key) : matches.OrderByDescending(key)).ThenBy(file => file.RelativePath).ToList();
            grid.RowCount = visibleFiles.Count;
            grid.ClearSelection();
            int index = visibleFiles.IndexOf(current);
            grid.CurrentCell = index < 0 ? null : grid[1, index];
            if (index >= 0) grid.Rows[index].Selected = true;
            for (int column = 1; column < grid.Columns.Count; column++)
                grid.Columns[column].HeaderCell.SortGlyphDirection = column == sortColumn ? (ascending ? SortOrder.Ascending : SortOrder.Descending) : SortOrder.None;
            grid.Invalidate();
            grid.Visible = visibleFiles.Count > 0;
            empty.Visible = visibleFiles.Count == 0;
            empty.Text = scanCancellation != null ? "Đang quét thư mục…" : scannedRoot == null ? "Kết quả quét sẽ xuất hiện ở đây" : "Không có tệp phù hợp";
            var counts = new int[4];
            counts[0] = files.Count;
            foreach (Finding file in files) counts[(int)file.Verdict + 1]++;
            for (int id = 0; id < filters.Length; id++)
            {
                filters[id].Text = String.Format("{0}  ·  {1:N0}", Groups[id], counts[id]);
                filters[id].BackColor = id == filter ? Color.FromArgb(36, 62, 78) : Sidebar;
                filters[id].ForeColor = id == filter ? Color.White : Pale;
            }
            listTitle.Text = Groups[filter];
            listCount.Text = String.Format("{0:N0} tệp", visibleFiles.Count);
            ShowDetails();
            UpdateActions();
        }

        private void GridValueNeeded(object sender, DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= visibleFiles.Count) return;
            Finding file = visibleFiles[e.RowIndex];
            switch (e.ColumnIndex)
            {
                case 0: e.Value = selected.Contains(file); break;
                case 1: e.Value = file.Name; break;
                case 2: e.Value = Groups[(int)file.Verdict + 1]; break;
                case 3: e.Value = FormatSize(file.Size); break;
                case 4: e.Value = file.Modified.ToLocalTime().ToString("dd/MM/yyyy"); break;
            }
        }

        private void GridFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex != 2 || e.RowIndex < 0 || e.RowIndex >= visibleFiles.Count) return;
            e.CellStyle.ForeColor = VerdictColor(visibleFiles[e.RowIndex].Verdict);
            e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
        }

        private Finding ActiveFile()
        {
            int row = grid.CurrentCell == null ? -1 : grid.CurrentCell.RowIndex;
            return row >= 0 && row < visibleFiles.Count ? visibleFiles[row] : null;
        }

        private void ShowDetails()
        {
            Finding file = ActiveFile();
            detailsName.Text = file == null ? "Chưa chọn tệp" : file.Name;
            detailsStatus.Text = file == null ? "" : Groups[(int)file.Verdict + 1] + "  ·  " + FormatSize(file.Size);
            detailsStatus.Visible = file != null;
            detailsStatus.ForeColor = file == null ? Muted : VerdictColor(file.Verdict);
            detailsReason.Text = file == null ? "Bấm vào một hàng để xem lý do phân loại và vị trí tệp." : file.Reason;
            detailsPath.Text = file == null ? "" : file.RelativePath;
            reference.Visible = file != null && file.ReferencePath != null;
            referencePath.Text = file == null ? "" : file.ReferencePath ?? "";
            reveal.Enabled = file != null && !applying;
        }

        private void Toggle(int index)
        {
            if (applying || index < 0 || index >= visibleFiles.Count) return;
            Finding file = visibleFiles[index];
            if (!selected.Remove(file)) selected.Add(file);
            grid.InvalidateCell(0, index);
            UpdateActions();
        }

        private void UpdateActions()
        {
            bool scanning = scanCancellation != null;
            choose.Enabled = recursive.Enabled = duplicates.Enabled = !scanning && !applying;
            scan.Text = scanning ? "Dừng quét" : "Quét thư mục";
            scan.Enabled = !applying && (scanning || Directory.Exists(folder.Text));
            string extension = OrganizeExtension();
            undo.Enabled = hasUndo && !applying && !scanning;
            organizeFormat.Enabled = scannedRoot != null && files.Any(file => file.IsInRoot) && !applying && !scanning;
            organize.Enabled = organizeFormat.Enabled && FilesToOrganize(extension).Any();
            organize.Text = extension == null ? "Sắp xếp tất cả" : "Sắp xếp";
            clear.Enabled = recycle.Enabled = selected.Count > 0 && !applying && !scanning;
            scan.BackColor = scan.Enabled ? Accent : Color.FromArgb(226, 234, 235);
            recycle.BackColor = recycle.Enabled ? Danger : Color.FromArgb(236, 228, 228);
            int hidden = selected.Count == 0 ? 0 : selected.Count - visibleFiles.Count(selected.Contains);
            selectedCount.Text = String.Format("{0:N0} tệp đã chọn{1}", selected.Count, hidden == 0 ? "" : String.Format("  ·  {0:N0} ngoài bộ lọc", hidden));
        }

        private void RefreshOrganizeFormats(string selectedExtension)
        {
            var extensions = new SortedSet<string>(FilesToOrganize(null).Select(file => file.Extension.ToLowerInvariant()), StringComparer.OrdinalIgnoreCase);
            if (selectedExtension != null) extensions.Add(selectedExtension);
            organizeFormat.BeginUpdate();
            try
            {
                organizeFormat.Items.Clear();
                organizeFormat.Items.Add(AllFormats);
                foreach (string extension in extensions)
                    organizeFormat.Items.Add(extension.Length == 0 ? NoExtension : extension);
                organizeFormat.SelectedItem = selectedExtension == null ? AllFormats : selectedExtension.Length == 0 ? NoExtension : selectedExtension;
            }
            finally { organizeFormat.EndUpdate(); }
        }

        private string OrganizeExtension()
        {
            if (organizeFormat.SelectedIndex <= 0) return null;
            string format = (string)organizeFormat.SelectedItem;
            return format == NoExtension ? String.Empty : format;
        }

        private IEnumerable<Finding> FilesToOrganize(string extension)
        {
            return files.Where(file => file.IsInRoot && (extension == null || String.Equals(file.Extension, extension, StringComparison.OrdinalIgnoreCase)));
        }

        private async Task ApplyFiles(bool toTrash)
        {
            if (applying || scanCancellation != null || scannedRoot == null) return;
            IEnumerable<Finding> candidates = toTrash ? (IEnumerable<Finding>)selected : FilesToOrganize(OrganizeExtension());
            List<Finding> batch = candidates.OrderBy(file => file.RelativePath).ToList();
            if (batch.Count == 0 || (toTrash && !ConfirmRecycle(batch))) return;
            var errors = new List<string>();
            var done = new HashSet<Finding>();
            applying = true;
            UpdateActions();
            ShowDetails();
            var report = BeginProgress(toTrash ? "Đang chuyển vào Thùng rác" : "Đang sắp xếp", batch.Count);
            UseWaitCursor = true;
            try
            {
                IntPtr owner = Handle;
                string root = scannedRoot;
                var completion = new TaskCompletionSource<bool>();
                var worker = new Thread(() =>
                {
                    try
                    {
                        using (var history = toTrash ? null : new ArrangementHistory(root))
                        {
                            int processed = 0;
                            foreach (Finding file in batch)
                            {
                                try
                                {
                                    if (toTrash) RecycleBin.Send(root, file, owner);
                                    else history.Move(file);
                                    done.Add(file);
                                }
                                catch (Exception error) { errors.Add(file.RelativePath + " — " + error.Message); }
                                report(++processed, batch.Count);
                            }
                        }
                        completion.SetResult(true);
                    }
                    catch (Exception error) { completion.SetException(error); }
                });
                worker.IsBackground = true;
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
                await completion.Task;
            }
            catch (Exception error) { errors.Add(error.Message); }
            finally
            {
                EndProgress();
                applying = false;
                UseWaitCursor = false;
            }
            files.RemoveAll(done.Contains);
            selected.ExceptWith(done);
            var removedPaths = new HashSet<string>(done.Select(file => file.RelativePath), StringComparer.OrdinalIgnoreCase);
            foreach (Finding file in files.Where(file => file.ReferencePath != null && removedPaths.Contains(file.ReferencePath)))
            {
                file.ReferencePath = null;
                file.Reason = "Bản đối chiếu đã được di chuyển. Quét lại để kiểm tra nhóm tệp trùng.";
            }
            status.Text = String.Format("{0} {1:N0}/{2:N0} tệp.", toTrash ? "Đã chuyển vào Thùng rác" : "Đã sắp xếp", done.Count, batch.Count);
            if (!toTrash) hasUndo = ArrangementHistory.HasUndo(scannedRoot);
            RefreshResults();
            ShowErrors(errors);
        }

        private async Task UndoArrangement()
        {
            if (applying || scanCancellation != null || !hasUndo) return;
            string path = folder.Text;
            applying = true;
            UpdateActions();
            ShowDetails();
            var report = BeginProgress("Đang hoàn tác lượt gần nhất");
            UseWaitCursor = true;
            UndoResult result = null;
            Exception failure = null;
            try
            {
                result = await Task.Run(() =>
                {
                    using (var history = new ArrangementHistory(path)) return history.UndoLatest(report);
                });
            }
            catch (Exception error) { failure = error; }
            finally
            {
                EndProgress();
                applying = false;
                UseWaitCursor = false;
                hasUndo = ArrangementHistory.HasUndo(path);
                UpdateActions();
                ShowDetails();
            }
            if (failure != null)
            {
                status.Text = "Chưa hoàn tác được lần sắp xếp gần nhất.";
                ShowError(failure.Message);
                return;
            }
            string message = String.Format("Đã trả {0:N0} tệp về vị trí gốc.", result.Restored);
            if (result.Errors.Count > 0) message += " Một số mục cần kiểm tra.";
            if (result.Restored > 0) await ScanFolder(message);
            else status.Text = message;
            ShowErrors(result.Errors);
        }

        private void ShowErrors(List<string> errors)
        {
            if (errors.Count > 0) ShowError(String.Join(Environment.NewLine, errors.Take(8)) + (errors.Count > 8 ? "\r\n…" : ""));
        }

        private bool ConfirmRecycle(List<Finding> batch)
        {
            const string title = "Chuyển vào Thùng rác";
            using (var dialog = new Form { Text = title, StartPosition = FormStartPosition.CenterParent,
                ClientSize = new Size(675, 388), MinimumSize = new Size(570, 320), BackColor = Canvas, Font = Font,
                FormBorderStyle = FormBorderStyle.Sizable, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false })
            {
                var content = CreateLayout(1);
                content.Padding = new Padding(15);
                content.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
                content.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
                content.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                content.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
                content.Controls.Add(LabelFor(title + " · " + batch.Count.ToString("N0") + " tệp", 16, Ink, true), 0, 0);
                string summary = "Thư mục đã quét: " + scannedRoot;
                content.Controls.Add(new TextBox { Text = summary, ReadOnly = true, Dock = DockStyle.Fill, BackColor = Canvas, BorderStyle = BorderStyle.None }, 0, 1);
                var list = new ListBox { Dock = DockStyle.Fill, HorizontalScrollbar = true, AccessibleName = "Tệp đã chọn" };
                foreach (Finding file in batch) list.Items.Add(file.RelativePath);
                content.Controls.Add(list, 0, 2);
                var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(0, 10, 0, 0) };
                Button confirm = ButtonFor(title, 174, Danger, Color.White);
                Button cancel = ButtonFor("Hủy", 82, Color.White, Ink);
                confirm.DialogResult = DialogResult.OK;
                cancel.DialogResult = DialogResult.Cancel;
                buttons.Controls.AddRange(new Control[] { confirm, cancel });
                content.Controls.Add(buttons, 0, 3);
                dialog.CancelButton = cancel;
                dialog.Controls.Add(content);
                dialog.Shown += delegate { cancel.Select(); };
                return dialog.ShowDialog(this) == DialogResult.OK;
            }
        }

        private void RevealFile()
        {
            Finding file = ActiveFile();
            if (file == null) return;
            try
            {
                Cleanup.VerifyFile(scannedRoot, file);
                Process.Start("explorer.exe", "/select,\"" + file.Path + "\"");
            }
            catch (Exception error) { ShowError(error.Message); }
        }

        private void ShowError(string message) { MessageBox.Show(this, message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning); }

        private static Color VerdictColor(Verdict verdict)
        {
            return verdict == Verdict.Candidate ? Danger : verdict == Verdict.Review ? Color.FromArgb(130, 78, 8) : Accent;
        }

        private static string FormatSize(long size)
        {
            if (size < 1024) return size + " B";
            if (size < 1024 * 1024) return (size / 1024.0).ToString("0.#") + " KiB";
            if (size < 1024L * 1024 * 1024) return (size / (1024.0 * 1024)).ToString("0.#") + " MiB";
            return (size / (1024.0 * 1024 * 1024)).ToString("0.#") + " GiB";
        }

        private static TableLayoutPanel CreateLayout(int columns)
        {
            return new TableLayoutPanel { ColumnCount = columns, Dock = DockStyle.Fill, Margin = Padding.Empty };
        }

        private static Label LabelFor(string text, float size, Color color, bool bold = false)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = color, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular) };
        }

        private static TextBox DetailField()
        {
            return new TextBox { ReadOnly = true, Multiline = true, Width = 208, Height = 62, ScrollBars = ScrollBars.Vertical,
                WordWrap = true, BorderStyle = BorderStyle.None, BackColor = Canvas, ForeColor = Ink, Margin = new Padding(0, 3, 0, 0) };
        }

        private static Button ButtonFor(string text, int width, Color back, Color fore)
        {
            var button = new Button { Text = text, Width = width, Height = 34, FlatStyle = FlatStyle.Flat,
                BackColor = back, ForeColor = fore, UseVisualStyleBackColor = false, Cursor = Cursors.Hand, Anchor = AnchorStyles.Left };
            button.FlatAppearance.BorderSize = back == Color.White ? 1 : 0;
            button.FlatAppearance.BorderColor = Border;
            return button;
        }

        private static DataGridViewTextBoxColumn Column(string text, int width, bool fill = false)
        {
            return new DataGridViewTextBoxColumn { HeaderText = text, Width = width, MinimumWidth = width,
                AutoSizeMode = fill ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None,
                SortMode = DataGridViewColumnSortMode.Programmatic };
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr param, string text);
    }
}
