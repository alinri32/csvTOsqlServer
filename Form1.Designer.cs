#nullable enable

namespace csvTOsqlServer
{
    partial class Form1
    {
        /// <summary>
        ///  Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer? components = null;

        /// <summary>
        ///  Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        ///  Required method for Designer support - do not modify
        ///  the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            lblTitle = new Label();
            lblHelp = new Label();
            lblConnection = new Label();
            txtConnection = new TextBox();
            lblCsv = new Label();
            txtCsv = new TextBox();
            btnBrowse = new Button();
            lblTableName = new Label();
            btnImport = new Button();
            lblStatus = new Label();
            progressBar = new ProgressBar();
            txtLog = new TextBox();
            SuspendLayout();
            // 
            // lblTitle
            // 
            lblTitle.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lblTitle.Font = new Font("Segoe UI", 14F, FontStyle.Bold);
            lblTitle.Location = new Point(20, 14);
            lblTitle.Name = "lblTitle";
            lblTitle.Size = new Size(780, 32);
            lblTitle.TabIndex = 0;
            lblTitle.Text = "انتقال داده از CSV به SQL Server";
            lblTitle.TextAlign = ContentAlignment.MiddleRight;
            // 
            // lblHelp
            // 
            lblHelp.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lblHelp.Font = new Font("Segoe UI", 8.5F);
            lblHelp.ForeColor = Color.FromArgb(95, 99, 104);
            lblHelp.Location = new Point(20, 48);
            lblHelp.Name = "lblHelp";
            lblHelp.Size = new Size(780, 40);
            lblHelp.TabIndex = 1;
            lblHelp.Text = "نام فایل = نام جدول:  state.csv ⟶ dbo.state   |   prm.state.csv ⟶ prm.state   (بخش قبل از نقطه = اسکیما)\r\nردیف اول فایل = نام ستون‌ها  •  جدول جدید: ستون اول کلید اصلی  •  جدول موجود: جایگزینی/درج بر اساس Primary Key";
            lblHelp.TextAlign = ContentAlignment.TopRight;
            // 
            // lblConnection
            // 
            lblConnection.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lblConnection.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            lblConnection.Location = new Point(20, 96);
            lblConnection.Name = "lblConnection";
            lblConnection.Size = new Size(780, 22);
            lblConnection.TabIndex = 2;
            lblConnection.Text = "رشته اتصال (Connection String):";
            lblConnection.TextAlign = ContentAlignment.MiddleRight;
            // 
            // txtConnection
            // 
            txtConnection.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            txtConnection.BorderStyle = BorderStyle.FixedSingle;
            txtConnection.Font = new Font("Consolas", 10F);
            txtConnection.Location = new Point(20, 120);
            txtConnection.Name = "txtConnection";
            txtConnection.PlaceholderText = "Server=.;Database=MyDb;Integrated Security=True;TrustServerCertificate=True";
            txtConnection.RightToLeft = RightToLeft.No;
            txtConnection.Size = new Size(780, 27);
            txtConnection.TabIndex = 3;
            // 
            // lblCsv
            // 
            lblCsv.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lblCsv.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            lblCsv.Location = new Point(20, 164);
            lblCsv.Name = "lblCsv";
            lblCsv.Size = new Size(780, 22);
            lblCsv.TabIndex = 4;
            lblCsv.Text = "فایل CSV:";
            lblCsv.TextAlign = ContentAlignment.MiddleRight;
            // 
            // txtCsv
            // 
            txtCsv.AllowDrop = true;
            txtCsv.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            txtCsv.BorderStyle = BorderStyle.FixedSingle;
            txtCsv.Font = new Font("Segoe UI", 10F);
            txtCsv.Location = new Point(160, 188);
            txtCsv.Name = "txtCsv";
            txtCsv.PlaceholderText = "مسیر فایل csv را وارد کنید یا فایل را اینجا رها کنید (Drag & Drop)";
            txtCsv.RightToLeft = RightToLeft.No;
            txtCsv.Size = new Size(640, 28);
            txtCsv.TabIndex = 5;
            txtCsv.TextChanged += txtCsv_TextChanged;
            txtCsv.DragDrop += Form1_DragDrop;
            txtCsv.DragEnter += Form1_DragEnter;
            // 
            // btnBrowse
            // 
            btnBrowse.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            btnBrowse.Location = new Point(20, 186);
            btnBrowse.Name = "btnBrowse";
            btnBrowse.Size = new Size(130, 32);
            btnBrowse.TabIndex = 6;
            btnBrowse.Text = "انتخاب فایل...";
            btnBrowse.UseVisualStyleBackColor = true;
            btnBrowse.Click += btnBrowse_Click;
            // 
            // lblTableName
            // 
            lblTableName.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lblTableName.Font = new Font("Segoe UI", 9F, FontStyle.Bold);
            lblTableName.ForeColor = Color.FromArgb(0, 90, 158);
            lblTableName.Location = new Point(20, 226);
            lblTableName.Name = "lblTableName";
            lblTableName.Size = new Size(780, 22);
            lblTableName.TabIndex = 7;
            lblTableName.Text = "نام جدول: —";
            lblTableName.TextAlign = ContentAlignment.MiddleRight;
            // 
            // btnImport
            // 
            btnImport.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            btnImport.BackColor = Color.FromArgb(15, 108, 189);
            btnImport.Cursor = Cursors.Hand;
            btnImport.FlatAppearance.BorderSize = 0;
            btnImport.FlatAppearance.MouseDownBackColor = Color.FromArgb(10, 72, 130);
            btnImport.FlatAppearance.MouseOverBackColor = Color.FromArgb(13, 90, 160);
            btnImport.FlatStyle = FlatStyle.Flat;
            btnImport.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            btnImport.ForeColor = Color.White;
            btnImport.Location = new Point(20, 260);
            btnImport.Name = "btnImport";
            btnImport.Size = new Size(160, 40);
            btnImport.TabIndex = 8;
            btnImport.Text = "انتقال داده";
            btnImport.UseVisualStyleBackColor = false;
            btnImport.Click += btnImport_Click;
            // 
            // lblStatus
            // 
            lblStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lblStatus.Font = new Font("Segoe UI", 9.5F);
            lblStatus.ForeColor = Color.FromArgb(70, 70, 70);
            lblStatus.Location = new Point(195, 260);
            lblStatus.Name = "lblStatus";
            lblStatus.Size = new Size(605, 40);
            lblStatus.TabIndex = 9;
            lblStatus.Text = "آماده";
            lblStatus.TextAlign = ContentAlignment.MiddleRight;
            // 
            // progressBar
            // 
            progressBar.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            progressBar.Location = new Point(20, 312);
            progressBar.Name = "progressBar";
            progressBar.Size = new Size(780, 14);
            progressBar.TabIndex = 10;
            // 
            // txtLog
            // 
            txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            txtLog.BackColor = Color.White;
            txtLog.BorderStyle = BorderStyle.FixedSingle;
            txtLog.Font = new Font("Segoe UI", 9F);
            txtLog.Location = new Point(20, 338);
            txtLog.Multiline = true;
            txtLog.Name = "txtLog";
            txtLog.ReadOnly = true;
            txtLog.RightToLeft = RightToLeft.No;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.Size = new Size(780, 242);
            txtLog.TabIndex = 11;
            // 
            // Form1
            // 
            AllowDrop = true;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Color.FromArgb(245, 247, 250);
            ClientSize = new Size(820, 600);
            Controls.Add(txtLog);
            Controls.Add(progressBar);
            Controls.Add(lblStatus);
            Controls.Add(btnImport);
            Controls.Add(lblTableName);
            Controls.Add(btnBrowse);
            Controls.Add(txtCsv);
            Controls.Add(lblCsv);
            Controls.Add(txtConnection);
            Controls.Add(lblConnection);
            Controls.Add(lblHelp);
            Controls.Add(lblTitle);
            Font = new Font("Segoe UI", 9.5F);
            ForeColor = Color.FromArgb(30, 30, 30);
            MinimumSize = new Size(720, 520);
            Name = "Form1";
            RightToLeft = RightToLeft.Yes;
            StartPosition = FormStartPosition.CenterScreen;
            Text = "انتقال داده CSV به SQL Server";
            DragDrop += Form1_DragDrop;
            DragEnter += Form1_DragEnter;
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private Label lblTitle = null!;
        private Label lblHelp = null!;
        private Label lblConnection = null!;
        private TextBox txtConnection = null!;
        private Label lblCsv = null!;
        private TextBox txtCsv = null!;
        private Button btnBrowse = null!;
        private Label lblTableName = null!;
        private Button btnImport = null!;
        private Label lblStatus = null!;
        private ProgressBar progressBar = null!;
        private TextBox txtLog = null!;
    }
}
