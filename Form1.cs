using System.Diagnostics;

namespace csvTOsqlServer
{
    public partial class Form1 : Form
    {
        private static readonly Color SuccessColor = Color.FromArgb(16, 124, 16);
        private static readonly Color ErrorColor = Color.FromArgb(192, 0, 0);
        private static readonly Color BusyColor = Color.FromArgb(0, 90, 158);
        private static readonly Color IdleColor = Color.FromArgb(70, 70, 70);

        private bool _isRunning;
        private string _lastDirectory = string.Empty;

        public Form1()
        {
            InitializeComponent();
            txtLog.MaxLength = 0; // بدون محدودیت طول برای لاگ
            FormClosing += Form1_FormClosing;
            UpdateTableNameLabel();
        }

        // ---------------------------- رویدادهای رابط کاربری ----------------------------

        private void Form1_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (_isRunning)
            {
                e.Cancel = true;
                MessageBox.Show(this, "عملیات انتقال در حال اجراست؛ لطفاً تا پایان آن صبر کنید.", "انتقال داده",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void txtCsv_TextChanged(object? sender, EventArgs e)
        {
            UpdateTableNameLabel();
        }

        private void UpdateTableNameLabel()
        {
            string path = txtCsv.Text.Trim().Trim('"');
            string display = "—";
            if (path.Length > 0)
            {
                try
                {
                    (string schema, string table) = TableNameParser.FromCsvPath(path);
                    display = $"{schema}.{table}";
                }
                catch (CsvImportException)
                {
                    display = "نام فایل نامعتبر";
                }
            }
            lblTableName.Text = "نام جدول: " + display;
        }

        private void btnBrowse_Click(object? sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Title = "انتخاب فایل CSV",
                Filter = "فایل‌های CSV (*.csv)|*.csv|همه فایل‌ها (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false,
            };

            if (_lastDirectory.Length > 0 && Directory.Exists(_lastDirectory))
                dialog.InitialDirectory = _lastDirectory;

            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                _lastDirectory = Path.GetDirectoryName(dialog.FileName) ?? string.Empty;
                txtCsv.Text = dialog.FileName;
            }
        }

        private static string? GetDroppedCsvFile(DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
                return null;

            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
                return null;

            return files.FirstOrDefault(f =>
                File.Exists(f) && string.Equals(Path.GetExtension(f), ".csv", StringComparison.OrdinalIgnoreCase));
        }

        private void Form1_DragEnter(object? sender, DragEventArgs e)
        {
            e.Effect = !_isRunning && GetDroppedCsvFile(e) != null ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void Form1_DragDrop(object? sender, DragEventArgs e)
        {
            string? file = GetDroppedCsvFile(e);
            if (_isRunning || file == null)
                return;

            _lastDirectory = Path.GetDirectoryName(file) ?? string.Empty;
            txtCsv.Text = file;
        }

        private async void btnImport_Click(object? sender, EventArgs e)
        {
            if (_isRunning)
                return;

            string connectionString = txtConnection.Text.Trim();
            string csvPath = txtCsv.Text.Trim().Trim('"');

            if (connectionString.Length == 0)
            {
                ShowValidationError("لطفاً رشته اتصال (Connection String) را وارد کنید.", txtConnection);
                return;
            }
            if (csvPath.Length == 0)
            {
                ShowValidationError("لطفاً فایل CSV را انتخاب کنید.", txtCsv);
                return;
            }

            SetRunning(true);
            AppendLog("──────────── شروع انتقال ────────────");

            // Progress<T> پیام‌ها را روی ترد UI تحویل می‌دهد
            var progress = new Progress<string>(AppendLog);
            IProgress<string> progressReporter = progress;

            try
            {
                var importer = new CsvImporter(message => progressReporter.Report(message));
                ImportResult result = await Task.Run(() => importer.Import(connectionString, csvPath));

                string elapsed = FormatDuration(result.Elapsed);
                AppendLog($"پایان موفق | درج: {result.Inserted:N0} | جایگزینی: {result.Updated:N0} | رکوردهای CSV: {result.RowsRead:N0} | زمان: {elapsed}");

                lblStatus.ForeColor = SuccessColor;
                lblStatus.Text = $"انتقال موفق | درج: {result.Inserted:N0} | جایگزینی: {result.Updated:N0} | زمان: {elapsed}";
                progressBar.Style = ProgressBarStyle.Continuous;
                progressBar.Value = progressBar.Maximum;

                string summary =
                    "انتقال داده با موفقیت انجام شد." + Environment.NewLine + Environment.NewLine +
                    $"جدول مقصد: {result.QualifiedTableName}{(result.TableCreated ? "  (جدید ساخته شد)" : string.Empty)}" + Environment.NewLine +
                    $"رکوردهای خوانده‌شده از CSV: {result.RowsRead:N0}" + Environment.NewLine +
                    (result.DuplicatesRemoved > 0 ? $"کلیدهای تکراری داخل فایل (آخرین مقدار نگه داشته شد): {result.DuplicatesRemoved:N0}" + Environment.NewLine : string.Empty) +
                    $"رکوردهای درج‌شده (جدید): {result.Inserted:N0}" + Environment.NewLine +
                    $"رکوردهای جایگزین‌شده (موجود): {result.Updated:N0}" + Environment.NewLine +
                    $"زمان اجرا: {elapsed}";

                MessageBox.Show(this, summary, "انتقال موفق", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                string message = DescribeError(ex);
                AppendLog("خطا: " + message);
                lblStatus.ForeColor = ErrorColor;
                lblStatus.Text = "خطا در انتقال داده — جزئیات در لاگ";
                progressBar.Style = ProgressBarStyle.Continuous;
                progressBar.Value = 0;
                MessageBox.Show(this, message, "خطا در انتقال داده", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetRunning(false);
            }
        }

        // ---------------------------- متدهای کمکی ----------------------------

        private void SetRunning(bool running)
        {
            _isRunning = running;
            txtConnection.Enabled = !running;
            txtCsv.Enabled = !running;
            btnBrowse.Enabled = !running;
            btnImport.Enabled = !running;
            btnImport.Text = running ? "در حال انتقال..." : "انتقال داده";
            UseWaitCursor = running;

            if (running)
            {
                lblStatus.ForeColor = BusyColor;
                lblStatus.Text = "در حال انتقال داده...";
                progressBar.Style = ProgressBarStyle.Marquee;
            }
            else if (lblStatus.ForeColor == BusyColor)
            {
                // عملیاتی که بدون پیام پایان یافته (محافظت)
                lblStatus.ForeColor = IdleColor;
                lblStatus.Text = "آماده";
                progressBar.Style = ProgressBarStyle.Continuous;
                progressBar.Value = 0;
            }
        }

        private void ShowValidationError(string message, Control focusControl)
        {
            AppendLog("خطا: " + message);
            lblStatus.ForeColor = ErrorColor;
            lblStatus.Text = message;
            MessageBox.Show(this, message, "ورودی نامعتبر", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            focusControl.Focus();
        }

        private void AppendLog(string message)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(AppendLog), message);
                return;
            }

            if (txtLog.TextLength > 400_000)
                txtLog.Clear();

            txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
        }

        private static string DescribeError(Exception ex)
        {
            if (ex is CsvImportException)
                return ex.Message;

            string message = ex.Message;
            if (ex.InnerException != null && !string.IsNullOrWhiteSpace(ex.InnerException.Message))
                message += Environment.NewLine + Environment.NewLine + "جزئیات: " + ex.InnerException.Message;
            return message;
        }

        private static string FormatDuration(TimeSpan elapsed)
        {
            if (elapsed.TotalSeconds < 1)
                return $"{elapsed.TotalMilliseconds:N0} میلی‌ثانیه";
            if (elapsed.TotalMinutes < 1)
                return $"{elapsed.TotalSeconds:N1} ثانیه";
            return $"{(int)elapsed.TotalMinutes} دقیقه و {elapsed.Seconds} ثانیه";
        }
    }
}
