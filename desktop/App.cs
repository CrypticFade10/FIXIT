using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Fixit
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainWindow(args.Length == 1 ? args[0] : null));
        }
    }

    internal sealed class MainWindow : Form
    {
        private readonly TextBox folder = new TextBox();
        private readonly Button browse = new Button(), scan = new Button(), cancel = new Button(), apply = new Button();
        private readonly Label status = new Label();
        private readonly ProgressBar progress = new ProgressBar();
        private readonly DataGridView grid = new DataGridView();
        private readonly HashSet<int> selected = new HashSet<int>();
        private ScanResult result;
        private CancellationTokenSource cancellation;
        private bool busy, applying;
        private string root;

        internal MainWindow(string initialFolder)
        {
            Text = "FIXIT";
            Font = new Font("Segoe UI", 10);
            ForeColor = Color.FromArgb(25, 36, 53);
            BackColor = Color.FromArgb(247, 249, 252);
            MinimumSize = new Size(760, 455);
            ClientSize = new Size(1060, 580);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.Font;

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20),
                ColumnCount = 1, RowCount = 6 };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 53));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            Controls.Add(layout);

            layout.Controls.Add(new Label { Text = "FIXIT  /  File extension repair", AutoSize = true,
                Font = new Font("Segoe UI Semibold", 19), Margin = new Padding(0, 0, 0, 6) }, 0, 0);

            var picker = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Margin = Padding.Empty };
            picker.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            picker.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 106));
            picker.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 102));
            folder.AccessibleName = "Folder to scan";
            folder.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            folder.Margin = new Padding(0, 0, 8, 0);
            folder.TextChanged += delegate { ClearPreview(); SetControls(); };
            picker.Controls.Add(folder, 0, 0);
            SetButton(browse, "Browse…", false);
            SetButton(scan, "Scan folder", true);
            picker.Controls.Add(browse, 1, 0);
            picker.Controls.Add(scan, 2, 0);
            layout.Controls.Add(picker, 0, 1);
            AcceptButton = scan;

            progress.Dock = DockStyle.Fill;
            progress.Margin = new Padding(0, 0, 0, 5);
            progress.Visible = false;
            layout.Controls.Add(progress, 0, 2);

            grid.Dock = DockStyle.Fill;
            grid.Margin = Padding.Empty;
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.FixedSingle;
            grid.RowHeadersVisible = false;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(228, 234, 243);
            grid.ColumnHeadersDefaultCellStyle.ForeColor = ForeColor;
            grid.ColumnHeadersHeight = 34;
            grid.RowTemplate.Height = 27;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(246, 248, 252);
            grid.VirtualMode = true;
            grid.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "Apply", Width = 57,
                SortMode = DataGridViewColumnSortMode.NotSortable });
            AddColumn("Current path", 48);
            AddColumn("Proposed path", 39);
            AddColumn("Status", 25);
            grid.CellValueNeeded += ReadCell;
            grid.CellValuePushed += SetCell;
            grid.CellBeginEdit += delegate(object sender, DataGridViewCellCancelEventArgs e)
            {
                if (busy || result == null || result.Rows[e.RowIndex].Status != "Ready") e.Cancel = true;
            };
            grid.CurrentCellDirtyStateChanged += delegate
            {
                if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellToolTipTextNeeded += delegate(object sender, DataGridViewCellToolTipTextNeededEventArgs e)
            {
                if (result != null && e.RowIndex >= 0 && e.ColumnIndex > 0)
                    e.ToolTipText = DisplayValue(result.Rows[e.RowIndex], e.ColumnIndex);
            };
            layout.Controls.Add(grid, 0, 3);

            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.AutoEllipsis = true;
            status.Margin = Padding.Empty;
            layout.Controls.Add(status, 0, 4);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false, Margin = Padding.Empty };
            SetButton(apply, "Apply selected", true);
            apply.Width = 170;
            SetButton(cancel, "Cancel scan", false);
            cancel.Width = 118;
            actions.Controls.Add(apply);
            actions.Controls.Add(cancel);
            layout.Controls.Add(actions, 0, 5);

            browse.Click += ChooseFolder;
            scan.Click += ScanFolder;
            cancel.Click += delegate { if (cancellation != null) cancellation.Cancel(); };
            apply.Click += ApplyRenames;
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (busy)
                {
                    e.Cancel = true;
                    if (cancellation != null) cancellation.Cancel();
                }
            };
            if (!String.IsNullOrWhiteSpace(initialFolder)) folder.Text = initialFolder;
            ClearPreview();
            SetControls();
        }

        private static void SetButton(Button button, string text, bool primary)
        {
            button.Text = text;
            button.Height = 34;
            button.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            button.Margin = new Padding(4, 3, 0, 3);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = primary ? Color.FromArgb(30, 75, 160) : Color.FromArgb(180, 194, 215);
            button.BackColor = primary ? Color.FromArgb(30, 75, 160) : Color.White;
            button.ForeColor = primary ? Color.White : Color.FromArgb(25, 36, 53);
        }

        private void AddColumn(string title, int weight)
        {
            grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = title, ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = weight,
                SortMode = DataGridViewColumnSortMode.NotSortable });
        }

        private void ClearPreview()
        {
            grid.RowCount = 0;
            result = null;
            selected.Clear();
            root = null;
            status.Text = "Choose a folder to preview extension changes, including in subfolders.";
        }

        private void SetControls()
        {
            browse.Enabled = folder.Enabled = !busy;
            scan.Enabled = !busy && !String.IsNullOrWhiteSpace(folder.Text);
            cancel.Enabled = busy && !applying;
            apply.Enabled = !busy && selected.Count != 0;
            apply.Text = selected.Count == 0 ? "Apply selected" : String.Format("Apply selected ({0:N0})", selected.Count);
            progress.Visible = busy;
            progress.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
        }

        private void ChooseFolder(object sender, EventArgs e)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Choose the folder FIXIT should scan";
                dialog.ShowNewFolderButton = false;
                if (Directory.Exists(folder.Text)) dialog.SelectedPath = folder.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK) folder.Text = dialog.SelectedPath;
            }
        }

        private async void ScanFolder(object sender, EventArgs e)
        {
            ClearPreview();
            busy = true;
            SetControls();
            status.Text = "Scanning folders…";
            try
            {
                root = new DirectoryInfo(Path.GetFullPath(folder.Text.Trim().Trim('"'))).FullName;
                root = root.TrimEndUnlessRoot();
                if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Choose an existing folder.");
                using (var request = new CancellationTokenSource())
                {
                    cancellation = request;
                    var updates = new Progress<int>(count =>
                    {
                        if (cancellation == request && !request.IsCancellationRequested)
                            status.Text = String.Format("Scanning… {0:N0} files checked", count);
                    });
                    result = await Task.Run(() => Scanner.Scan(root, request.Token, updates));
                    cancellation = null;
                }
                for (int i = 0; i < result.Rows.Count; i++)
                    if (result.Rows[i].Status == "Ready") selected.Add(i);
                grid.RowCount = result.Rows.Count;
                grid.ClearSelection();
                status.Text = String.Format("{0:N0} scanned  •  {1:N0} ready  •  {2:N0} collisions  •  {3:N0} unidentified  •  {4:N0} errors  •  {5:N0} links skipped",
                    result.Scanned, selected.Count, result.Rows.FindAll(row => row.Status == "Name collision").Count,
                    result.Unknown, result.Errors, result.Skipped);
            }
            catch (OperationCanceledException) { status.Text = "Scan cancelled."; }
            catch (Exception ex) { status.Text = "Scan failed."; ShowError(ex); }
            finally { cancellation = null; busy = false; SetControls(); }
        }

        private async void ApplyRenames(object sender, EventArgs e)
        {
            var rows = new List<Rename>();
            foreach (int index in selected) rows.Add(result.Rows[index]);
            if (rows.Count == 0) return;
            if (MessageBox.Show(this, String.Format("Rename {0:N0} selected files? A log will be saved in the scanned folder.", rows.Count),
                "Apply extension changes", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = applying = true;
            SetControls();
            status.Text = "Applying selected renames…";
            try
            {
                string log = await Task.Run(() => Scanner.Apply(root, rows));
                int renamed = rows.FindAll(row => row.Status == "Renamed").Count;
                status.Text = String.Format("{0:N0} renamed  •  {1:N0} skipped or failed  •  Log: {2}",
                    renamed, rows.Count - renamed, Path.GetFileName(log));
            }
            catch (Exception ex)
            {
                status.Text = "Apply stopped. Review the results and any rename log.";
                ShowError(ex);
            }
            finally
            {
                selected.RemoveWhere(index => result.Rows[index].Status != "Ready");
                busy = applying = false;
                grid.Invalidate();
                SetControls();
            }
        }

        private void ReadCell(object sender, DataGridViewCellValueEventArgs e)
        {
            if (result == null || e.RowIndex >= result.Rows.Count) return;
            if (e.ColumnIndex == 0) e.Value = selected.Contains(e.RowIndex);
            else e.Value = DisplayValue(result.Rows[e.RowIndex], e.ColumnIndex);
        }

        private void SetCell(object sender, DataGridViewCellValueEventArgs e)
        {
            if (e.ColumnIndex != 0 || result.Rows[e.RowIndex].Status != "Ready") return;
            if (Object.Equals(e.Value, true)) selected.Add(e.RowIndex);
            else selected.Remove(e.RowIndex);
            SetControls();
        }

        private string DisplayValue(Rename row, int column)
        {
            if (column == 1) return row.Source.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
            if (column == 2) return row.Destination.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
            return row.Status;
        }

        private void ShowError(Exception ex)
        {
            MessageBox.Show(this, ex.Message, "FIXIT", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal static class DirectoryPath
    {
        internal static string TrimEndUnlessRoot(this string path)
        {
            return path.Length == Path.GetPathRoot(path).Length ? path : path.TrimEnd(Path.DirectorySeparatorChar);
        }
    }
}

