using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Text.RegularExpressions;
using TiaOpennessExporterWinForms.Models;
using Siemens.Engineering; // Per TiaPortal.GetProcesses()

namespace TiaOpennessExporterWinForms
{
    public sealed class MainForm : Form
    {
        // ===== DARK THEME COLORS =====
        private static readonly Color DarkBackground = Color.FromArgb(30, 30, 30);
        private static readonly Color DarkPanel = Color.FromArgb(45, 45, 48);
        private static readonly Color DarkControl = Color.FromArgb(60, 60, 60);
        private static readonly Color TextColor = Color.FromArgb(240, 240, 240);
        private static readonly Color AccentBlue = Color.FromArgb(0, 122, 204);
        private static readonly Color AccentGreen = Color.FromArgb(16, 185, 129);
        private static readonly Color AccentOrange = Color.FromArgb(251, 146, 60);
        private static readonly Color AccentRed = Color.FromArgb(239, 68, 68);

        // Controlli UI
        private TextBox _txtProject;
        private Button _btnBrowseProject;
        private TextBox _txtExportDir;
        private Button _btnBrowseExportDir;
        private Button _btnScan;
        private ComboBox _cmbPlcs;
        private TextBox _txtSearch;
        private TreeView _treePlc;
        private CheckBox _chkSelectAll;
        private Button _btnExport;
        private ProgressBar _progress;
        private RichTextBox _txtLog;
        private Button _btnToggleLog;
        private ListBox _lstRemoteChanges;
        private Button _btnDownloadProject;
        private Label _lblSyncStatus;
        private Label _gitStatusLabel;
        private ToolTip _toolTip;

        private bool _suppressTreeAfterCheck;
        private CancellationTokenSource _cts;
        private List<PlcInfo> _scanResults = new List<PlcInfo>();
        private bool _logExpanded = true;

        public MainForm()
        {
            Text = "TIA Openness Exporter - Professional Edition";
            Width = 1600;
            Height = 900;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = DarkBackground;
            ForeColor = TextColor;

            KeyPreview = true;
            KeyDown += MainForm_KeyDown;
            _toolTip = new ToolTip
            {
                AutomaticDelay = 200,
                ReshowDelay = 100,
                AutoPopDelay = 10000,
                ShowAlways = true
            };
            BuildModernUi();
        }

        private void BuildModernUi()
        {
            // ROOT: 3 righe (Toolbar | Main | Status)
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = DarkBackground
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));

            root.Controls.Add(CreateToolbar(), 0, 0);
            root.Controls.Add(CreateMainContent(), 0, 1);
            root.Controls.Add(CreateStatusBar(), 0, 2);
            Controls.Add(root);
        }
        private FlowLayoutPanel CreateToolbar()
        {
            // Top toolbar: F5..F12 style buttons with SVG icons (no emoji)
            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                AutoScroll = true,
                WrapContents = false,
                Padding = new Padding(10, 8, 10, 8),
                BackColor = Color.FromArgb(28, 28, 32)
            };

            toolbar.Controls.Add(MakeIconBtn("F5", "Quick", SvgIcons.Bolt, AccentGreen, QuickExport));
            toolbar.Controls.Add(MakeIconBtn("F6", "Full", SvgIcons.Export, Color.FromArgb(5, 150, 105), ExportBlocks));
            toolbar.Controls.Add(MakeIconBtn("F7", "Init", SvgIcons.Git, AccentOrange, InitGitRepo));
            toolbar.Controls.Add(MakeIconBtn("F8", "Remote", SvgIcons.Cloud, Color.FromArgb(60, 60, 70), SetRemote));
            toolbar.Controls.Add(MakeIconBtn("F9", "Push", SvgIcons.Upload, AccentBlue, PushToRemote));
            toolbar.Controls.Add(MakeIconBtn("F10", "Archive", SvgIcons.Archive, Color.FromArgb(60, 60, 70), ArchiveTiaProject));
            toolbar.Controls.Add(MakeIconBtn("F11", "History", SvgIcons.History, Color.FromArgb(60, 60, 70), (s, e) => ShowCommitHistory()));
            toolbar.Controls.Add(MakeIconBtn("F12", "Sync", SvgIcons.Sync, Color.FromArgb(139, 92, 246), (s, e) => SyncFromCloud()));
            toolbar.Controls.Add(MakeIconBtn("", "Compare", SvgIcons.Compare, Color.FromArgb(60, 60, 70), (s, e) => CompareVersions()));
            toolbar.Controls.Add(MakeIconBtn("", "Download", SvgIcons.Download, AccentBlue, (s, e) => DownloadLatestProject()));

            return toolbar;
        }

        private Button MakeIconBtn(string hotkey, string caption, string svg, Color bg, EventHandler click)
        {
            var iconBmp = SvgIcons.Render(svg, 20, Color.White);

            var b = new Button
            {
                Text = string.IsNullOrWhiteSpace(hotkey) ? caption : $"{hotkey}\n{caption}",
                Size = new Size(110, 48),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                BackColor = bg,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(3, 0, 3, 0),
                Image = iconBmp,
                ImageAlign = ContentAlignment.MiddleLeft,
                TextAlign = ContentAlignment.MiddleCenter
            };
            b.FlatAppearance.BorderSize = 0;
            b.Click += click;
            return b;
        }
        private TableLayoutPanel CreateMainContent()
        {
            // Requested layout:
            // Config strip (50px) + Main split 70% / 30%
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = DarkBackground,
                Padding = new Padding(10)
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            root.Controls.Add(CreateConfigStrip(), 0, 0);
            root.Controls.Add(CreateMainSplit70_30(), 0, 1);

            return root;
        }

        private Control CreateConfigStrip()
        {
            var strip = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = DarkPanel,
                Padding = new Padding(10, 8, 10, 8)
            };
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40)); // TIA project
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40)); // Export dir
            strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20)); // Scan / Run

            // --- Group 1: TIA project path
            var g1 = new Panel { Dock = DockStyle.Fill, BackColor = DarkPanel };
            // Browse button: icon-only so the folder is always visible
            _btnBrowseProject = MakeSmallIconBtn("", SvgIcons.Folder, AccentBlue, (s, e) => BrowseProject(s, e), iconOnly: true);
            _btnBrowseProject.Dock = DockStyle.Left;
            _btnBrowseProject.Margin = new Padding(0, 0, 8, 0);
            _toolTip.SetToolTip(_btnBrowseProject, "Browse TIA project");

            _txtProject = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = DarkControl,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.FixedSingle
            };
            g1.Controls.Add(_txtProject);
            g1.Controls.Add(_btnBrowseProject);

            // --- Group 2: Export directory
            var g2 = new Panel { Dock = DockStyle.Fill, BackColor = DarkPanel };
            _btnBrowseExportDir = MakeSmallIconBtn("", SvgIcons.Folder, AccentBlue, (s, e) => BrowseExportDir(s, e), iconOnly: true);
            _btnBrowseExportDir.Dock = DockStyle.Left;
            _btnBrowseExportDir.Margin = new Padding(0, 0, 8, 0);
            _toolTip.SetToolTip(_btnBrowseExportDir, "Browse export folder");

            _txtExportDir = new TextBox
            {
                Dock = DockStyle.Fill,
                BackColor = DarkControl,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.FixedSingle
            };
            g2.Controls.Add(_txtExportDir);
            g2.Controls.Add(_btnBrowseExportDir);

            // --- Group 3: Scan / Run
            var g3 = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = DarkPanel
            };

            _btnScan = MakeSmallIconBtn("SCAN", SvgIcons.Search, Color.FromArgb(60, 60, 70), ScanProject);
            var btnRun = MakeSmallIconBtn("▶", SvgIcons.Play, AccentGreen, ExportBlocks);

            g3.Controls.Add(_btnScan);
            g3.Controls.Add(btnRun);

            strip.Controls.Add(g1, 0, 0);
            strip.Controls.Add(g2, 1, 0);
            strip.Controls.Add(g3, 2, 0);

            return strip;
        }

        private Control CreateMainSplit70_30()
        {
            var split = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = DarkBackground
            };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));

            split.Controls.Add(CreatePlcExplorerPanel(), 0, 0);
            split.Controls.Add(CreateActivityLogPanel(), 1, 0);

            return split;
        }

        private Control CreatePlcExplorerPanel()
        {
            var panel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = DarkPanel,
                Padding = new Padding(10)
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = DarkPanel
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));   // Select PLC
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // Tree
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));   // Actions

            _cmbPlcs = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = DarkControl,
                ForeColor = TextColor,
                FlatStyle = FlatStyle.Flat
            };
            _cmbPlcs.SelectedIndexChanged += PlcChanged;

            _treePlc = new TreeView
            {
                Dock = DockStyle.Fill,
                CheckBoxes = true,
                BackColor = DarkControl,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.FixedSingle
            };
            _treePlc.AfterCheck += TreeAfterCheck;

            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = DarkPanel
            };

            _chkSelectAll = new CheckBox
            {
                Text = "Select all",
                AutoSize = true,
                ForeColor = TextColor,
                Padding = new Padding(0, 10, 10, 0)
            };
            _chkSelectAll.CheckedChanged += SelectAllBlocks;

            _btnExport = MakeSmallIconBtn("EXPORT", SvgIcons.Export, AccentBlue, ExportBlocks);

            actions.Controls.Add(_chkSelectAll);
            actions.Controls.Add(_btnExport);

            layout.Controls.Add(_cmbPlcs, 0, 0);
            layout.Controls.Add(_treePlc, 0, 1);
            layout.Controls.Add(actions, 0, 2);

            panel.Controls.Add(layout);
            return panel;
        }

        private Control CreateActivityLogPanel()
        {
            var panel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = DarkPanel,
                Padding = new Padding(10)
            };

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = DarkPanel
            };
            // Slightly taller header so it never looks "cut" on different DPI/scaling
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

            var header = new Panel { Dock = DockStyle.Fill, BackColor = DarkPanel, Padding = new Padding(0) };
            _btnToggleLog = MakeSmallIconBtn("Activity Log", SvgIcons.Chevron, Color.FromArgb(60, 60, 70), ToggleLog);
            // Ensure the toggle button stretches correctly (AutoSize + Dock can look truncated on some setups)
            _btnToggleLog.AutoSize = false;
            _btnToggleLog.Dock = DockStyle.Fill;
            _btnToggleLog.TextAlign = ContentAlignment.MiddleLeft;
            header.Controls.Add(_btnToggleLog);

            _txtLog = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = DarkControl,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.FixedSingle
            };

            layout.Controls.Add(header, 0, 0);
            layout.Controls.Add(_txtLog, 0, 1);

            panel.Controls.Add(layout);
            return panel;
        }

        private Button MakeSmallIconBtn(string caption, string svg, Color bg, EventHandler click, bool iconOnly = false)
        {
            var b = new Button
            {
                Text = iconOnly ? string.Empty : caption,
                Height = 34,
                Width = iconOnly ? 38 : 0,
                AutoSize = !iconOnly,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                BackColor = bg,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Padding = iconOnly ? new Padding(0) : new Padding(10, 6, 10, 6),
                Margin = new Padding(0, 0, 8, 0),
                Image = SvgIcons.Render(svg, 16, Color.White),
                ImageAlign = iconOnly ? ContentAlignment.MiddleCenter : ContentAlignment.MiddleLeft,
                TextImageRelation = TextImageRelation.ImageBeforeText
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(bg, 0.15f);
            b.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(bg, 0.15f);
            b.Click += click;
            return b;
        }


        private Panel CreateStatusBar()
        {
            var s = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(30, 30, 35) };
            // Progress bar (right side)
            _progress = new ProgressBar
            {
                Dock = DockStyle.Right,
                Width = 280,
                Style = ProgressBarStyle.Continuous,
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };

            _gitStatusLabel = new Label
            {
                Text = "○ Git: Not initialized",
                AutoSize = true,
                ForeColor = Color.FromArgb(150, 150, 150),
                Location = new Point(10, 10)
            };
            s.Controls.Add(_gitStatusLabel);
            s.Controls.Add(_progress);
            return s;
        }

        private Panel CreateHeader()
        {
            var header = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = DarkPanel,
                Padding = new Padding(20, 10, 20, 10)
            };

            var lblTitle = new Label
            {
                Text = "🚀 TIA Openness Exporter",
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                ForeColor = AccentBlue,
                AutoSize = true,
                Location = new Point(20, 15)
            };

            var lblSubtitle = new Label
            {
                Text = "Professional Git-based versioning for Siemens TIA Portal",
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                ForeColor = Color.FromArgb(180, 180, 180),
                AutoSize = true,
                Location = new Point(25, 42)
            };

            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSubtitle);

            return header;
        }

        // ===== LAYOUT A 2 COLONNE: Sinistra = Controlli, Destra = Tree =====
        private Panel BuildMyWorkTab()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(15),
                BackColor = DarkBackground
            };

            // Colonna sinistra: 400px fissi per controlli
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 450));
            // Colonna destra: tutto lo spazio rimanente per il tree
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            // SINISTRA: Pannello controlli
            var leftPanel = CreateLeftControlsPanel();
            root.Controls.Add(leftPanel, 0, 0);

            // DESTRA: Tree PLC (molto più grande!)
            var rightPanel = CreateRightTreePanel();
            root.Controls.Add(rightPanel, 1, 0);

            return root;
        }

        private Panel CreateLeftControlsPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,  // Solo Project + Scan
                Padding = new Padding(0),
                BackColor = DarkBackground
            };

            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 110));  // Project config (1 riga orizzontale)
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // Scan (prende resto spazio)

            panel.Controls.Add(CreateCard("📁 Project Configuration", CreateProjectPanel()), 0, 0);
            panel.Controls.Add(CreateCard("🔍 Scan & Select PLC", CreateScanPanel()), 0, 1);

            return panel;
        }

        private Panel CreateRightTreePanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(0, 0, 0, 0),
                BackColor = DarkBackground
            };

            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));   // Title
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));   // Search + Select All
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // Tree (MOLTO SPAZIO!)

            // Title
            var lblTitle = new Label
            {
                Text = "  🗂️ PLC Explorer",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                ForeColor = AccentBlue,
                BackColor = DarkPanel
            };
            panel.Controls.Add(lblTitle, 0, 0);

            // Search + Select All
            var searchPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(10)
            };
            searchPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            searchPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));

            _txtSearch = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = DarkControl,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 5, 10, 5)
            };
            _txtSearch.TextChanged += SearchBlocks;
            searchPanel.Controls.Add(_txtSearch, 0, 0);

            _chkSelectAll = new CheckBox
            {
                Text = "Select all",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Margin = new Padding(0, 5, 0, 5)
            };
            _chkSelectAll.CheckedChanged += SelectAllBlocks;
            searchPanel.Controls.Add(_chkSelectAll, 1, 0);

            panel.Controls.Add(searchPanel, 0, 1);

            // Tree (FINALMENTE CON SPAZIO!)
            _treePlc = new TreeView
            {
                Dock = DockStyle.Fill,
                CheckBoxes = true,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = DarkControl,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.None,
                Margin = new Padding(10, 0, 10, 10),
                Indent = 20,
                ItemHeight = 22,
                ShowNodeToolTips = true  // ✅ Abilita tooltip
            };
            _treePlc.AfterCheck += TreeAfterCheck;
            panel.Controls.Add(_treePlc, 0, 2);

            return panel;
        }

        private Panel CreateProjectPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(15)
            };

            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

            // TIA Project
            _txtProject = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = DarkControl,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 0, 10, 5)
            };
            panel.Controls.Add(_txtProject, 0, 0);

            _btnBrowseProject = new Button
            {
                Text = "Browse...",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 5)
            };
            _btnBrowseProject.FlatAppearance.BorderSize = 0;
            _btnBrowseProject.Click += BrowseProject;
            panel.Controls.Add(_btnBrowseProject, 1, 0);

            // Export Dir
            _txtExportDir = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = DarkControl,
                ForeColor = TextColor,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 5, 10, 0)
            };
            _txtExportDir.TextChanged += (s, e) => UpdateGitStatus();
            panel.Controls.Add(_txtExportDir, 0, 1);

            _btnBrowseExportDir = new Button
            {
                Text = "Browse...",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 5, 0, 0)
            };
            _btnBrowseExportDir.FlatAppearance.BorderSize = 0;
            _btnBrowseExportDir.Click += BrowseExportDir;
            panel.Controls.Add(_btnBrowseExportDir, 1, 1);

            return panel;
        }

        private Panel CreateScanPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(15)
            };

            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 10));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 45));

            _btnScan = new Button
            {
                Text = "🔍 SCAN PROJECT",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = AccentGreen,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0)
            };
            _btnScan.FlatAppearance.BorderSize = 0;
            _btnScan.Click += ScanProject;
            panel.Controls.Add(_btnScan, 0, 0);

            var spacer = new Panel { Dock = DockStyle.Fill };
            panel.Controls.Add(spacer, 0, 1);

            _cmbPlcs = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = DarkControl,
                ForeColor = TextColor,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0),
                ItemHeight = 20  // Altezza items per evitare troncamento
            };
            _cmbPlcs.SelectedIndexChanged += PlcChanged;
            panel.Controls.Add(_cmbPlcs, 0, 2);

            return panel;
        }

        private Panel CreateActionsPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 7,  // Aumentato da 4 a 6
                Padding = new Padding(0)
            };

            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            // === QUICK ACTIONS (nuove) ===
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));  // Quick Export
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));  // Quick Sync

            // === GIT ACTIONS ===
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));  // Init | Remote (più alto)
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));  // Backup | Archive (più alto)
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));  // History (più alto)

            // === FULL EXPORT ===
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));  // EXPORT

            // === QUICK EXPORT (F5) ===
            var btnQuickExport = new Button
            {
                Text = "📋 F5 - Quick Export",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = Color.FromArgb(16, 185, 129), // Verde chiaro
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 3)
            };
            btnQuickExport.FlatAppearance.BorderSize = 0;
            btnQuickExport.Click += QuickExport;
            panel.Controls.Add(btnQuickExport, 0, 0);  // Row 0
            panel.SetColumnSpan(btnQuickExport, 2);

            // === EXPORT & PUSH (F6) - era Quick Sync ===
            var btnQuickSync = new Button
            {
                Text = "🚀 Export & Push (F6)",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = Color.FromArgb(139, 92, 246), // Viola
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 5)
            };
            btnQuickSync.FlatAppearance.BorderSize = 0;
            btnQuickSync.Click += QuickSync;

            // Tooltip esplicativa
            var tooltip = new ToolTip
            {
                InitialDelay = 500,
                ReshowDelay = 100,
                ToolTipTitle = "Export & Push Workflow"
            };
            tooltip.SetToolTip(btnQuickSync,
                "Export selection → Commit with message → Push to cloud\n\n" +
                "Perfect for sharing updates with your team!");

            panel.Controls.Add(btnQuickSync, 0, 1);
            panel.SetColumnSpan(btnQuickSync, 2);

            // Separator visuale
            var separator = new Label
            {
                Height = 1,
                Dock = DockStyle.Bottom,
                BackColor = Color.FromArgb(100, 100, 100),
                Margin = new Padding(0, 0, 0, 3)
            };

            // === GIT INIT & REMOTE ===
            var btnInit = new Button
            {
                Text = "🔧 F7 - Init Repo",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = AccentOrange,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 2)
            };
            btnInit.FlatAppearance.BorderSize = 0;
            btnInit.Click += InitGitRepo;
            panel.Controls.Add(btnInit, 0, 2);  // Row 2

            var btnRemote = new Button
            {
                Text = "🌐 F8 - Set Remote",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = DarkControl,
                ForeColor = TextColor,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 2)
            };
            btnRemote.FlatAppearance.BorderSize = 1;
            btnRemote.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 100);
            btnRemote.Click += SetRemote;
            panel.Controls.Add(btnRemote, 0, 3);  // Row 3

            // === PUSH & ARCHIVE ===
            var btnBackup = new Button
            {
                Text = "☁️ F9 - Push",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 2)
            };
            btnBackup.FlatAppearance.BorderSize = 0;
            btnBackup.Click += PushToRemote;

            var tooltipBackup = new ToolTip();
            tooltipBackup.SetToolTip(btnBackup, "Push XML exports to remote (fast)");

            panel.Controls.Add(btnBackup, 0, 4);  // Row 4

            var btnArchive = new Button
            {
                Text = "📦 F10 - Archive",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = DarkControl,
                ForeColor = TextColor,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 2)
            };
            btnArchive.FlatAppearance.BorderSize = 1;
            btnArchive.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 100);
            btnArchive.Click += ArchiveTiaProject;

            var tooltipArchive = new ToolTip();
            tooltipArchive.SetToolTip(btnArchive, "Create complete TIA backup (slow, close TIA first!)");

            panel.Controls.Add(btnArchive, 0, 5);  // Row 5

            // === HISTORY ===
            var btnHistory = new Button
            {
                Text = "📜 F11 - History",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = DarkControl,
                ForeColor = TextColor,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 5)
            };
            btnHistory.FlatAppearance.BorderSize = 1;
            btnHistory.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 100);
            btnHistory.Click += (s, e) => ShowCommitHistory();
            panel.Controls.Add(btnHistory, 0, 6);  // Row 6
            // Full width (1 colonna)

            // === FULL EXPORT ===
            _btnExport = new Button
            {
                Text = "⚡ F6 - Full Export",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = AccentGreen,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 0, 0)
            };
            _btnExport.FlatAppearance.BorderSize = 0;
            _btnExport.Click += ExportBlocks;
            panel.Controls.Add(_btnExport, 0, 1);  // Row 1
            // Full width (1 colonna)

            return panel;
        }

        // ===== LOG COLLASSABILE STILE TIA PORTAL =====
        private Panel CreateCollapsibleLog()
        {
            var panel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = DarkBackground
            };

            // Header con pulsante toggle
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 35,
                BackColor = DarkPanel
            };

            _btnToggleLog = new Button
            {
                Text = "▶ Activity Log",  // Freccia laterale
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                ForeColor = AccentBlue,
                BackColor = DarkPanel,
                FlatStyle = FlatStyle.Flat,
                Padding = new Padding(15, 0, 0, 0)
            };
            _btnToggleLog.FlatAppearance.BorderSize = 0;
            _btnToggleLog.Click += ToggleLog;
            header.Controls.Add(_btnToggleLog);

            panel.Controls.Add(header);

            // Log - RichTextBox per migliore rendering e no prima riga troncata
            _txtLog = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                WordWrap = false,
                Font = new Font("Consolas", 9),
                BackColor = Color.FromArgb(20, 20, 20),
                ForeColor = Color.FromArgb(220, 220, 220),
                BorderStyle = BorderStyle.None,
                ScrollBars = RichTextBoxScrollBars.Both,
                DetectUrls = false  // Evita rilevamento URL che rallenta
            };

            // Wrapper panel con padding
            var logContainer = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(10, 5, 10, 10),
                BackColor = DarkBackground
            };
            logContainer.Controls.Add(_txtLog);
            panel.Controls.Add(logContainer);

            return panel;
        }

        private void ToggleLog(object sender, EventArgs e)
        {
            _logExpanded = !_logExpanded;

            if (_logExpanded)
            {
                _btnToggleLog.Text = "▶ Activity Log";  // Aperto
                _txtLog.Visible = true;
            }
            else
            {
                _btnToggleLog.Text = "◀ Activity Log";  // Chiuso
                _txtLog.Visible = false;
            }
        }

        private Panel BuildTeamSyncTab()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(15),
                BackColor = DarkBackground
            };

            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));

            // Status header
            var statusPanel = CreateTeamStatusPanel();
            root.Controls.Add(CreateCard("📊 Repository Status", statusPanel), 0, 0);

            // Changes list
            var changesPanel = CreateTeamChangesPanel();
            root.Controls.Add(CreateCard("📥 Recent Changes", changesPanel), 0, 1);

            // Actions
            var actionsPanel = CreateTeamActionsPanel();
            root.Controls.Add(actionsPanel, 0, 2);

            return root;
        }

        private Panel CreateTeamStatusPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(15)
            };

            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 50));

            _lblSyncStatus = new Label
            {
                Text = "🔴 Repository: Not connected",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                ForeColor = AccentRed,
                AutoSize = false
            };
            panel.Controls.Add(_lblSyncStatus, 0, 0);

            var lblInfo = new Label
            {
                Text = "💡 Use 'Sync from Cloud' to get latest changes from team",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                ForeColor = Color.FromArgb(180, 180, 180),
                AutoSize = false
            };
            panel.Controls.Add(lblInfo, 0, 1);

            return panel;
        }

        private Panel CreateTeamChangesPanel()
        {
            var panel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(15)
            };

            _lstRemoteChanges = new ListBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9),
                BackColor = Color.FromArgb(20, 20, 20),
                ForeColor = Color.FromArgb(220, 220, 220),
                BorderStyle = BorderStyle.None
            };
            _lstRemoteChanges.Items.Add("Click 'Sync from Cloud' to see changes...");

            panel.Controls.Add(_lstRemoteChanges);
            return panel;
        }

        private Panel CreateTeamActionsPanel()
        {
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Padding = new Padding(15, 0, 15, 15)
            };

            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));

            var btnSync = new Button
            {
                Text = "🔄 Sync from Cloud",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 10, 0)
            };
            btnSync.FlatAppearance.BorderSize = 0;
            btnSync.Click += (s, e) => SyncFromCloud();
            panel.Controls.Add(btnSync, 0, 0);

            var btnCompare = new Button
            {
                Text = "🔍 Compare Versions",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = DarkControl,
                ForeColor = TextColor,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 10, 0)
            };
            btnCompare.FlatAppearance.BorderSize = 1;
            btnCompare.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 100);
            btnCompare.Click += (s, e) => CompareVersions();
            panel.Controls.Add(btnCompare, 1, 0);

            _btnDownloadProject = new Button
            {
                Text = "📥 Download Project",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                BackColor = AccentGreen,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnDownloadProject.FlatAppearance.BorderSize = 0;
            _btnDownloadProject.Click += (s, e) => DownloadLatestProject();
            panel.Controls.Add(_btnDownloadProject, 2, 0);

            return panel;
        }

        private GroupBox CreateCard(string title, Control content)
        {
            var card = new GroupBox
            {
                Text = $"  {title}",
                Dock = DockStyle.Fill,
                ForeColor = AccentBlue,
                Font = new Font("Segoe UI", 13, FontStyle.Bold),
                Padding = new Padding(0)
            };
            card.Controls.Add(content);
            return card;
        }

        // ===== EVENT HANDLERS =====

        private void BrowseProject(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Filter = "TIA Project|*.ap*|All files|*.*";
                ofd.Title = "Select TIA Portal Project";
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    string selectedPath = ofd.FileName;

                    // FIX: Se ha selezionato un file .ap18/.ap19/.ap20 che in realtà è una CARTELLA
                    // (TIA V18+ usa cartelle con estensione .ap)
                    if (Directory.Exists(selectedPath))
                    {
                        // È una cartella travestita da file
                        _txtProject.Text = selectedPath;
                        Log($"Selected TIA project folder: {selectedPath}");
                    }
                    else if (File.Exists(selectedPath))
                    {
                        // Controlla se il "file" è in realtà una cartella che Windows mostra come file
                        var attr = File.GetAttributes(selectedPath);
                        if ((attr & FileAttributes.Directory) == FileAttributes.Directory)
                        {
                            _txtProject.Text = selectedPath;
                            Log($"Selected TIA project folder (shown as file): {selectedPath}");
                        }
                        else
                        {
                            // È davvero un file (TIA V15-V17)
                            _txtProject.Text = selectedPath;
                            Log($"Selected TIA project file: {selectedPath}");
                        }
                    }
                    else
                    {
                        // Path esiste ma non è né file né cartella?
                        // Prova comunque (potrebbe essere un link simbolico)
                        _txtProject.Text = selectedPath;
                        Log($"Selected: {selectedPath}");
                    }
                }
            }
        }

        private void BrowseExportDir(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog())
            {
                fbd.Description = "Select export folder (Git repository will be initialized here)";
                if (fbd.ShowDialog(this) == DialogResult.OK)
                {
                    _txtExportDir.Text = fbd.SelectedPath;
                }
            }
        }

        private async void ScanProject(object sender, EventArgs e)
        {
            var projectPath = _txtProject.Text;
            if (string.IsNullOrWhiteSpace(projectPath))
            {
                MessageBox.Show(this, "Please select a TIA Portal project file first.");
                return;
            }

            if (!File.Exists(projectPath))
            {
                MessageBox.Show(this, "Project file not found: " + projectPath);
                return;
            }

            Log($"Scanning project: {projectPath}");
            Log("⚠️ IMPORTANT: Close TIA Portal before scanning!");
            SetUiBusy(true);
            _cmbPlcs.Items.Clear();
            _cmbPlcs.Text = "Scanning...";
            _scanResults.Clear();

            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            try
            {
                var results = await Task.Run(() =>
                    Openness.TiaProjectScanner.ScanPlcs(projectPath, Log), token);

                if (token.IsCancellationRequested) return;

                _scanResults = results;
                _cmbPlcs.Items.Clear();

                if (_scanResults.Count == 0)
                {
                    _cmbPlcs.Text = "No PLCs found";
                    Log("ERROR: No PLCs found in project");
                }
                else
                {
                    foreach (var plc in _scanResults)
                        _cmbPlcs.Items.Add(plc);

                    _cmbPlcs.SelectedIndex = 0;
                    Log($"✓ Scan done. PLCs found: {_scanResults.Count}");
                }
            }
            catch (Exception ex)
            {
                Log($"ERROR: Scan failed - {ex.Message}");

                // Messaggio specifico se progetto aperto
                if (ex.Message.Contains("già aperto") || ex.Message.Contains("already"))
                {
                    MessageBox.Show(this,
                        "⚠️ TIA PROJECT IS OPEN\n\n" +
                        "The TIA project is currently open in TIA Portal.\n\n" +
                        "SOLUTION:\n" +
                        "1. Save your work in TIA Portal (Ctrl+S)\n" +
                        "2. CLOSE TIA Portal completely\n" +
                        "3. Try scanning again\n\n" +
                        "NOTE: The scan only needs to be done ONCE.\n" +
                        "After that, use Quick Export (F5) or Quick Sync (F6)\n" +
                        "which don't require TIA Portal to be closed.",
                        "Project Locked",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                else
                {
                    MessageBox.Show(this, ex.ToString(), "Scan Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                SetUiBusy(false);
            }
        }

        private void PlcChanged(object sender, EventArgs e)
        {
            if (_cmbPlcs.SelectedItem is PlcInfo plc)
            {
                Log($"PLC selected: {plc}");
                Log($"  - Blocks: {plc.Blocks.Count}");
                Log($"  - Tags: {plc.TagTables.Count}");
                Log($"  - TO: {plc.TechnologyObjects.Count}");
                Log($"  - UDT: {plc.PlcTypes.Count}");

                RebuildTree(plc, "");
            }
        }

        private void SearchBlocks(object sender, EventArgs e)
        {
            if (_cmbPlcs.SelectedItem is PlcInfo plc)
            {
                RebuildTree(plc, _txtSearch.Text ?? "");
            }
        }

        private void RebuildTree(PlcInfo plc, string search)
        {
            _treePlc.BeginUpdate();
            _treePlc.Nodes.Clear();

            var lowerSearch = (search ?? "").Trim().ToLowerInvariant();
            bool hasFilter = !string.IsNullOrWhiteSpace(lowerSearch);

            // ===== BLOCKS con sottocartelle =====
            var blocksNode = new TreeNode($"📦 Program Blocks ({plc.Blocks.Count})") { Tag = "ROOT" };
            blocksNode.Checked = true;

            var filteredBlocks = plc.Blocks
                .Where(b => !hasFilter || b.Name.ToLowerInvariant().Contains(lowerSearch) || (b.Type ?? "").ToLowerInvariant().Contains(lowerSearch))
                .ToList();

            BuildHierarchicalTree(blocksNode, filteredBlocks,
                b => b.Path ?? "",
                b => $"[{b.Type}] {b.Name}",
                b => b);

            _treePlc.Nodes.Add(blocksNode);

            // ===== TAG TABLES con sottocartelle =====
            var tagsNode = new TreeNode($"🏷️ Tag Tables ({plc.TagTables.Count})") { Tag = "ROOT" };
            tagsNode.Checked = true;

            var filteredTags = plc.TagTables
                .Where(t => !hasFilter || t.Name.ToLowerInvariant().Contains(lowerSearch))
                .ToList();

            BuildHierarchicalTree(tagsNode, filteredTags,
                t => t.Path ?? "",
                t => t.Name,
                t => t);

            _treePlc.Nodes.Add(tagsNode);

            // ===== TECHNOLOGY OBJECTS con sottocartelle =====
            var toNode = new TreeNode($"⚙️ Technology Objects ({plc.TechnologyObjects.Count})") { Tag = "ROOT" };
            toNode.Checked = true;

            var filteredTO = plc.TechnologyObjects
                .Where(to => !hasFilter || to.Name.ToLowerInvariant().Contains(lowerSearch))
                .ToList();

            BuildHierarchicalTree(toNode, filteredTO,
                to => to.Path ?? "",
                to => to.Name,
                to => to);

            _treePlc.Nodes.Add(toNode);

            // ===== PLC TYPES (UDT) con sottocartelle =====
            var udtNode = new TreeNode($"📐 PLC Types (UDT) ({plc.PlcTypes.Count})") { Tag = "ROOT" };
            udtNode.Checked = true;

            var filteredUDT = plc.PlcTypes
                .Where(u => !hasFilter || u.Name.ToLowerInvariant().Contains(lowerSearch))
                .ToList();

            BuildHierarchicalTree(udtNode, filteredUDT,
                u => u.Path ?? "",
                u => u.Name,
                u => u);

            _treePlc.Nodes.Add(udtNode);

            // FIX: Collassa tutto di default, espandi solo se c'è filtro
            if (hasFilter)
                _treePlc.ExpandAll();
            else
                _treePlc.CollapseAll();

            _treePlc.EndUpdate();
        }

        /// <summary>
        /// Costruisce un tree gerarchico con sottocartelle
        /// </summary>
        private void BuildHierarchicalTree<T>(
            TreeNode parentNode,
            List<T> items,
            Func<T, string> getPath,
            Func<T, string> getDisplayName,
            Func<T, object> getTag)
        {
            // Raggruppa per path
            var grouped = items.GroupBy(item => getPath(item) ?? "");

            foreach (var group in grouped.OrderBy(g => g.Key))
            {
                string path = group.Key;
                var groupItems = group.ToList();

                if (string.IsNullOrWhiteSpace(path))
                {
                    // Nessuna sottocartella - aggiungi direttamente
                    foreach (var item in groupItems.OrderBy(i => getDisplayName(i)))
                    {
                        var node = new TreeNode(getDisplayName(item))
                        {
                            Tag = getTag(item),
                            Checked = true
                        };
                        parentNode.Nodes.Add(node);
                    }
                }
                else
                {
                    // Crea gerarchia cartelle
                    var folders = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                    TreeNode currentNode = parentNode;

                    foreach (var folder in folders)
                    {
                        // Cerca se la cartella esiste già
                        var existingFolder = currentNode.Nodes.Cast<TreeNode>()
                            .FirstOrDefault(n => n.Text == $"📁 {folder}" && n.Tag?.ToString() == "FOLDER");

                        if (existingFolder == null)
                        {
                            // Crea nuova cartella
                            existingFolder = new TreeNode($"📁 {folder}")
                            {
                                Tag = "FOLDER",
                                Checked = true
                            };
                            currentNode.Nodes.Add(existingFolder);
                        }

                        currentNode = existingFolder;
                    }

                    // Aggiungi items alla cartella finale
                    foreach (var item in groupItems.OrderBy(i => getDisplayName(i)))
                    {
                        var node = new TreeNode(getDisplayName(item))
                        {
                            Tag = getTag(item),
                            Checked = true
                        };
                        currentNode.Nodes.Add(node);
                    }
                }
            }
        }

        private void TreeAfterCheck(object sender, TreeViewEventArgs e)
        {
            if (_suppressTreeAfterCheck) return;

            _suppressTreeAfterCheck = true;
            try
            {
                string tag = e.Node.Tag?.ToString();

                // Se è una cartella root o una sottocartella, propaga ai figli
                if (tag == "ROOT" || tag == "FOLDER")
                {
                    CheckAllChildren(e.Node, e.Node.Checked);
                }

                // Se è un item, propaga ai parent (se tutti i siblings sono checked)
                if (tag != "ROOT" && tag != "FOLDER")
                {
                    UpdateParentCheckState(e.Node);
                }
            }
            finally
            {
                _suppressTreeAfterCheck = false;
            }
        }

        private void CheckAllChildren(TreeNode node, bool isChecked)
        {
            foreach (TreeNode child in node.Nodes)
            {
                child.Checked = isChecked;
                if (child.Nodes.Count > 0)
                    CheckAllChildren(child, isChecked);
            }
        }

        private void UpdateParentCheckState(TreeNode node)
        {
            if (node.Parent == null) return;

            // Conta quanti siblings sono checked
            int checkedCount = node.Parent.Nodes.Cast<TreeNode>().Count(n => n.Checked);

            // Se almeno uno checked → parent checked
            node.Parent.Checked = checkedCount > 0;

            // Propaga al parent del parent
            UpdateParentCheckState(node.Parent);
        }

        /// <summary>
        /// Raccoglie ricorsivamente tutti i blocchi checked dal tree, anche quelli dentro sottocartelle
        /// </summary>
        private void CollectCheckedBlocks(TreeNode node, List<PlcBlockInfo> blocks)
        {
            foreach (TreeNode child in node.Nodes)
            {
                // Se è un blocco checked, aggiungilo
                if (child.Checked && child.Tag is PlcBlockInfo block)
                {
                    blocks.Add(block);
                    Log($"DEBUG: Collected block: {block.Name} (Type: {block.Type})");
                }

                // Se ha figli, cerca ricorsivamente (per le sottocartelle)
                if (child.Nodes.Count > 0)
                {
                    CollectCheckedBlocks(child, blocks);
                }
            }
        }

        private void CollectCheckedTags(TreeNode node, List<TagTableInfo> tags)
        {
            foreach (TreeNode child in node.Nodes)
            {
                if (child.Checked && child.Tag is TagTableInfo tag)
                {
                    tags.Add(tag);
                    Log($"DEBUG: Collected tag table: {tag.Name}");
                }

                if (child.Nodes.Count > 0)
                {
                    CollectCheckedTags(child, tags);
                }
            }
        }

        private void CollectCheckedTO(TreeNode node, List<TechnologyObjectInfo> tos)
        {
            foreach (TreeNode child in node.Nodes)
            {
                if (child.Checked && child.Tag is TechnologyObjectInfo to)
                {
                    tos.Add(to);
                    Log($"DEBUG: Collected Technology Object: {to.Name}");
                }

                if (child.Nodes.Count > 0)
                {
                    CollectCheckedTO(child, tos);
                }
            }
        }

        private void CollectCheckedUDT(TreeNode node, List<PlcTypeInfo> udts)
        {
            foreach (TreeNode child in node.Nodes)
            {
                if (child.Checked && child.Tag is PlcTypeInfo udt)
                {
                    udts.Add(udt);
                    Log($"DEBUG: Collected UDT: {udt.Name}");
                }

                if (child.Nodes.Count > 0)
                {
                    CollectCheckedUDT(child, udts);
                }
            }
        }

        private void SelectAllBlocks(object sender, EventArgs e)
        {
            _suppressTreeAfterCheck = true;
            try
            {
                foreach (TreeNode root in _treePlc.Nodes)
                {
                    root.Checked = _chkSelectAll.Checked;
                    // Usa CheckAllChildren per propagare ricorsivamente
                    CheckAllChildren(root, _chkSelectAll.Checked);
                }
            }
            finally
            {
                _suppressTreeAfterCheck = false;
            }
        }

        private async void ExportBlocks(object sender, EventArgs e)
        {
            var projectPath = _txtProject.Text;
            var exportDir = _txtExportDir.Text;

            if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            {
                MessageBox.Show(this, "Select a valid TIA project first.");
                return;
            }

            if (string.IsNullOrWhiteSpace(exportDir))
            {
                MessageBox.Show(this, "Select an export folder first.");
                return;
            }

            if (!(_cmbPlcs.SelectedItem is PlcInfo plc))
            {
                MessageBox.Show(this, "No PLC selected. Scan the project first.");
                return;
            }

            var selectedBlocks = new List<PlcBlockInfo>();
            foreach (TreeNode root in _treePlc.Nodes)
            {
                if (root.Tag?.ToString() == "ROOT" && root.Text.Contains("Program Blocks"))
                {
                    // Raccogli blocchi ricorsivamente (possono essere dentro sottocartelle)
                    CollectCheckedBlocks(root, selectedBlocks);
                }
            }

            if (selectedBlocks.Count == 0)
            {
                MessageBox.Show(this, "No blocks selected.");
                return;
            }

            Log($"Export started. Target: {exportDir}");
            Log($"Blocks to export: {selectedBlocks.Count}");
            SetUiBusy(true);
            _progress.Value = 0;

            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            try
            {
                await Task.Run(() =>
                {
                    Openness.TiaExporter.ExportSelectedBlocks(
                        projectPath,
                        exportDir,
                        plc,
                        selectedBlocks,
                        new Openness.TiaExporter.ExportOptionsModel
                        {
                            ExportBlocksXml = true,
                            ExportPlcTagsXml = true,
                            ExportTechnologyObjectsXml = true,
                            ExportPlcTypesXml = true,
                            PruneOrphanFiles = true,
                            PruneEmptyDirectories = true
                        },
                        progress =>
                        {
                            if (token.IsCancellationRequested) return;

                            BeginInvoke(new Action(() =>
                            {
                                if (progress.Total > 0)
                                    _progress.Value = Math.Min(100, (int)(100.0 * progress.Done / progress.Total));
                                Log(progress.Message);
                            }));
                        },
                        () => token.IsCancellationRequested
                    );
                }, token);

                if (!token.IsCancellationRequested)
                {
                    Log("✓ Export completed successfully!");

                    // Chiedi commit message
                    if (Openness.GitService.IsGitRepo(exportDir))
                    {
                        string defaultMsg = $"Full Export - {selectedBlocks.Count} blocks";
                        string commitMsg = AskCommitMessage(defaultMsg);

                        if (!string.IsNullOrWhiteSpace(commitMsg))
                        {
                            Log($"GIT: Committing with message: \"{commitMsg}\"");
                            string userName = Environment.UserName;
                            var commitResult = Openness.GitService.AutoCommit(exportDir, userName, commitMsg);

                            if (commitResult.Ok)
                            {
                                Log("GIT: ✓ Changes saved to history");
                                UpdateGitStatus();

                                // ✅ NUOVO: Chiedi se fare push (solo se remote configurato)
                                if (HasRemoteConfigured(exportDir))
                                {
                                    var pushNow = MessageBox.Show(this,
                                        "✓ Changes committed successfully!\n\n" +
                                        "Push to remote server now?\n" +
                                        "(Team members will see your updates)",
                                        "Push to Cloud?",
                                        MessageBoxButtons.YesNo,
                                        MessageBoxIcon.Question);

                                    if (pushNow == DialogResult.Yes)
                                    {
                                        Log("☁️ Pushing to remote...");
                                        var branch = Openness.GitService.GetCurrentBranch(exportDir);
                                        var pushResult = Openness.GitService.Push(exportDir, "origin", branch);

                                        if (pushResult.Ok)
                                        {
                                            Log("✓ Pushed to remote successfully");
                                            UpdateGitStatus();
                                        }
                                        else
                                        {
                                            Log($"⚠️ Push failed - {pushResult.StdErr}");
                                        }
                                    }
                                }
                            }
                            else
                            {
                                Log($"GIT: ⚠️ Commit failed - {commitResult.StdErr}");
                            }
                        }
                        else
                        {
                            Log("GIT: Commit skipped by user");
                        }
                    }
                    else
                    {
                        Log("⚠️ Git not initialized. Use 'Init Repo' to enable versioning.");
                    }

                    MessageBox.Show(this, "Export completed successfully!", "Export OK", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                Log($"ERROR: Export failed - {ex.Message}");
                MessageBox.Show(this, ex.ToString(), "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetUiBusy(false);
                _progress.Value = 0;
            }
        }

        // ===== COMMIT MESSAGE DIALOG =====

        /// <summary>
        /// Verifica se il remote è configurato
        /// </summary>
        private bool HasRemoteConfigured(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            if (!Openness.GitService.IsGitRepo(dir)) return false;

            var remoteCheck = Openness.GitService.Run(dir, "remote get-url origin");
            return remoteCheck.Ok && !string.IsNullOrWhiteSpace(remoteCheck.StdOut);
        }

        /// <summary>
        /// Mostra dialog per chiedere messaggio di commit (opzionale)
        /// </summary>
        private string AskCommitMessage(string defaultMessage)
        {
            using (var form = new Form())
            {
                form.Text = "💬 Commit Message";
                form.Size = new Size(550, 220);
                form.StartPosition = FormStartPosition.CenterParent;
                form.BackColor = DarkPanel;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.MaximizeBox = false;
                form.MinimizeBox = false;

                var lblPrompt = new Label
                {
                    Text = "Enter a commit message (or leave default):",
                    Location = new Point(15, 15),
                    Size = new Size(510, 20),
                    ForeColor = TextColor,
                    Font = new Font("Segoe UI", 13, FontStyle.Bold)
                };

                var txtMessage = new TextBox
                {
                    Location = new Point(15, 45),
                    Size = new Size(510, 70),
                    Multiline = true,
                    Font = new Font("Segoe UI", 13, FontStyle.Bold),
                    BackColor = DarkControl,
                    ForeColor = TextColor,
                    BorderStyle = BorderStyle.FixedSingle,
                    Text = defaultMessage
                };

                var btnCommit = new Button
                {
                    Text = "✓ Commit",
                    Location = new Point(330, 130),
                    Size = new Size(90, 35),
                    BackColor = AccentGreen,
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 13, FontStyle.Bold)
                };
                btnCommit.FlatAppearance.BorderSize = 0;
                btnCommit.Click += (s, ev) => { form.DialogResult = DialogResult.OK; form.Close(); };

                var btnSkip = new Button
                {
                    Text = "Skip",
                    Location = new Point(430, 130),
                    Size = new Size(90, 35),
                    BackColor = DarkControl,
                    ForeColor = TextColor,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 13, FontStyle.Bold)
                };
                btnSkip.FlatAppearance.BorderSize = 1;
                btnSkip.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 100);
                btnSkip.Click += (s, ev) => { form.DialogResult = DialogResult.Cancel; form.Close(); };

                form.Controls.AddRange(new Control[] { lblPrompt, txtMessage, btnCommit, btnSkip });
                form.AcceptButton = btnCommit;
                form.CancelButton = btnSkip;

                return form.ShowDialog(this) == DialogResult.OK ? txtMessage.Text : null;
            }
        }

        // ===== GIT OPERATIONS =====

        private void InitGitRepo(object sender, EventArgs e)
        {
            var dir = ExportDirOrWarn();
            if (dir == null) return;

            if (Openness.GitService.IsGitRepo(dir))
            {
                MessageBox.Show(this, "Git repository already initialized.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Log("Initializing Git repository...");
            var result = Openness.GitService.InitRepo(dir);
            LogGitResult("git init", result);

            if (result.Ok)
            {
                Log("✓ Git repository created");

                // Crea .gitignore
                try
                {
                    string gitignorePath = Path.Combine(dir, ".gitignore");
                    File.WriteAllText(gitignorePath, @"# Ignore TIA binary files (too heavy for Git)
*.ap*
*.zap*
*.bak
*.tmp
*.log

# Keep XML/SCL exports
!*.xml
!*.scl
");
                    Log("✓ Created .gitignore");
                }
                catch (Exception ex)
                {
                    Log($"WARNING: Could not create .gitignore - {ex.Message}");
                }

                // Primo commit
                var userName = Environment.UserName;
                var commitResult = Openness.GitService.Commit(dir, $"[{userName}] Initial commit - Git repo created");
                LogGitResult("initial commit", commitResult);

                UpdateGitStatus();
                MessageBox.Show(this, "Git repository initialized successfully!\n\nYou can now use version control for your exports.", "Git Init OK", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void SetRemote(object sender, EventArgs e)
        {
            var dir = ExportDirOrWarn();
            if (dir == null) return;

            if (!Openness.GitService.IsGitRepo(dir))
            {
                MessageBox.Show(this, "Initialize Git repository first (click 'Init Repo').");
                return;
            }

            string url = Prompt.ShowDialog(this,
                "Set Remote URL",
                "Enter the URL of your remote repository (GitHub/GitLab):\n\nExample: https://github.com/yourname/yourrepo.git",
                "");

            if (string.IsNullOrWhiteSpace(url)) return;

            Log($"Setting remote URL: {url}");
            var result = Openness.GitService.SetRemote(dir, "origin", url);
            LogGitResult("git remote", result);

            if (result.Ok)
            {
                Log("✓ Remote URL configured");
                UpdateGitStatus();  // Aggiorna status per mostrare [🌐 Remote]
                MessageBox.Show(this, "Remote URL configured successfully!\n\nYou can now use 'Backup Cloud' to push your changes.", "Remote OK", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void PushToRemote(object sender, EventArgs e)
        {
            var dir = ExportDirOrWarn();
            if (dir == null) return;

            if (!Openness.GitService.IsGitRepo(dir))
            {
                MessageBox.Show(this, "Initialize Git repository first.");
                return;
            }

            Log("☁️ Pushing to remote...");
            SetUiBusy(true);

            try
            {
                // Push branch corrente (master/main con gli exports)
                var branch = Openness.GitService.GetCurrentBranch(dir);
                Log($"Pushing branch: {branch}");

                var pushResult = Openness.GitService.Push(dir, "origin", branch);

                // Se push fallisce perché remote ha commits nuovi, fai pull prima
                if (!pushResult.Ok && pushResult.StdErr.Contains("rejected"))
                {
                    Log("⚠️ Push rejected - remote has new commits");
                    Log("Pulling changes from remote first...");

                    var pullResult = Openness.GitService.Run(dir, $"pull origin {branch} --allow-unrelated-histories");
                    LogGitResult("git pull (before push)", pullResult);

                    if (pullResult.Ok)
                    {
                        Log("Retrying push...");
                        pushResult = Openness.GitService.Push(dir, "origin", branch);
                        LogGitResult($"git push {branch} (retry)", pushResult);
                    }
                    else
                    {
                        MessageBox.Show(this,
                            "Cannot sync with remote.\n\n" +
                            "The remote repository has changes that conflict with yours.\n\n" +
                            "Options:\n" +
                            "1. Click 'Sync from Cloud' first, then try push again\n" +
                            "2. Use Git GUI tools to resolve conflicts\n" +
                            "3. Contact your team to coordinate",
                            "Sync Conflict",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        return;
                    }
                }
                else
                {
                    LogGitResult($"git push {branch}", pushResult);
                }

                if (pushResult.Ok)
                {
                    Log($"✓ Push completed - branch '{branch}'");

                    // Chiedi se pushare anche tia-binaries (se esiste)
                    var checkBinaries = Openness.GitService.Run(dir, "rev-parse --verify tia-binaries");
                    if (checkBinaries.Ok)
                    {
                        var pushBinaries = MessageBox.Show(this,
                            $"Branch '{branch}' pushed successfully!\n\n" +
                            "Do you also want to push TIA project archives (branch 'tia-binaries')?\n\n" +
                            "⚠️ Warning: This may take several minutes due to large file sizes.",
                            "Push Archives?",
                            MessageBoxButtons.YesNo,
                            MessageBoxIcon.Question);

                        if (pushBinaries == DialogResult.Yes)
                        {
                            Log("Pushing branch: tia-binaries");
                            var binResult = Openness.TiaArchiveManager.PushArchives(dir, Log);

                            if (binResult.Ok)
                                Log("✓ Archives pushed successfully");
                            else
                                Log($"⚠️ Archives push failed - {binResult.StdErr}");
                        }
                    }

                    MessageBox.Show(this,
                        $"Backup completed!\n\nBranch '{branch}' pushed to cloud successfully.",
                        "Backup OK",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show(this,
                        $"Push failed:\n\n{pushResult.StdErr}\n\n" +
                        "Make sure:\n" +
                        "1. Remote URL is configured correctly\n" +
                        "2. You have push permissions\n" +
                        "3. Network connection is working",
                        "Push Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                Log($"❌ Push error: {ex.Message}");
                MessageBox.Show(this, ex.ToString(), "Push Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetUiBusy(false);
            }
        }

        private void ShowCommitHistory()
        {
            var dir = _txtExportDir.Text;
            if (string.IsNullOrWhiteSpace(dir) || !Openness.GitService.IsGitRepo(dir))
            {
                MessageBox.Show(this, "Git repository not initialized.\n\nExport your project first to create version history.", "No History", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Log("Loading commit history...");

            // DEBUG: Verifica che Git sia funzionante
            var status = Openness.GitService.Status(dir);
            if (!status.Ok)
            {
                Log($"❌ Git status check failed: {status.StdErr}");
                MessageBox.Show(this,
                    $"Git repository seems broken:\n\n{status.StdErr}\n\nTry running 'git status' manually in the folder.",
                    "Git Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            Log($"✓ Git status OK");

            // DEBUG: Prova git log manualmente per vedere se ci sono commit
            var logResult = Openness.GitService.GetCommitLog(dir, 100);
            Log($"DEBUG: git log result - Ok: {logResult.Ok}, Output length: {logResult.StdOut?.Length ?? 0}");

            if (!logResult.Ok)
            {
                Log($"❌ git log failed: {logResult.StdErr}");
            }
            else
            {
                Log($"✓ git log output:\n{logResult.StdOut}");
            }

            var commits = Openness.GitService.GetCommitHistory(dir, 100);
            Log($"DEBUG: Parsed {commits.Count} commits");

            if (commits.Count == 0)
            {
                MessageBox.Show(this,
                    "No commits found in history.\n\n" +
                    "Possible causes:\n" +
                    "• No commits have been made yet\n" +
                    "• Git repository was just initialized\n" +
                    "• Export with commit message to create history",
                    "No History",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var form = new Form
            {
                Text = "📜 Commit History",
                Width = 900,
                Height = 600,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = DarkBackground,
                ForeColor = TextColor
            };

            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = DarkControl,
                ForeColor = TextColor,
                GridColor = Color.FromArgb(90, 90, 90),
                BorderStyle = BorderStyle.None
            };

            grid.Columns.Add("Hash", "ID");
            grid.Columns.Add("Author", "User");
            grid.Columns.Add("Date", "Date");
            grid.Columns.Add("Message", "Description");

            grid.Columns["Hash"].Width = 80;
            grid.Columns["Author"].Width = 120;
            grid.Columns["Date"].Width = 150;

            foreach (var c in commits)
            {
                grid.Rows.Add(c.Hash, c.Author, c.Date, c.Message);
            }

            var btnClose = new Button
            {
                Text = "Close",
                Dock = DockStyle.Bottom,
                Height = 45,
                BackColor = AccentBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 13, FontStyle.Bold)
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.Click += (s, e) => form.Close();

            form.Controls.Add(grid);
            form.Controls.Add(btnClose);

            form.ShowDialog(this);
        }

        // ===== TEAM SYNC OPERATIONS =====

        private void SyncFromCloud()
        {
            var dir = ExportDirOrWarn();
            if (dir == null) return;

            Log("🔄 Syncing from cloud...");
            SetUiBusy(true);

            try
            {
                var branch = Openness.GitService.GetCurrentBranch(dir);
                Log($"Current branch: {branch}");

                // FIX: Prova pull normale, se fallisce usa --allow-unrelated-histories
                var pullResult = Openness.GitService.Pull(dir, "origin", branch);

                if (!pullResult.Ok && pullResult.StdErr.Contains("unrelated histories"))
                {
                    Log("⚠️ Unrelated histories detected - merging...");
                    var fixPull = Openness.GitService.Run(dir, $"pull origin {branch} --allow-unrelated-histories");
                    LogGitResult("git pull (with merge)", fixPull);

                    if (fixPull.Ok)
                    {
                        Log("✅ Sync completed with merge!");
                        RefreshTeamSync();
                    }
                    else
                    {
                        Log("❌ Sync failed even with merge");
                    }
                }
                else if (pullResult.Ok)
                {
                    Log("✅ Sync completed!");
                    RefreshTeamSync();
                }
                else
                {
                    LogGitResult("git pull", pullResult);
                }
            }
            catch (Exception ex)
            {
                Log($"❌ Sync error: {ex.Message}");
            }
            finally
            {
                SetUiBusy(false);
            }
        }

        private void CompareVersions()
        {
            MessageBox.Show(this, "Visual diff feature coming soon!\n\nFor now, use external tools like:\n- GitKraken\n- SourceTree\n- VS Code Git extension", "Compare Versions", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void DownloadLatestProject()
        {
            var dir = ExportDirOrWarn();
            if (dir == null) return;

            Log("📥 Downloading latest project archive...");
            SetUiBusy(true);

            try
            {
                var pullResult = Openness.TiaArchiveManager.PullArchives(dir, Log);

                if (pullResult.Ok)
                {
                    var downloadPath = Openness.TiaArchiveManager.DownloadLatestArchive(
                        dir,
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TIA_Downloads"),
                        Log
                    );

                    if (!string.IsNullOrWhiteSpace(downloadPath))
                    {
                        MessageBox.Show(this, $"Project downloaded successfully!\n\nLocation: {downloadPath}\n\nYou can now open it in TIA Portal.", "Download OK", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        Process.Start("explorer.exe", $"/select,\"{downloadPath}\"");
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"❌ Download error: {ex.Message}");
                MessageBox.Show(this, ex.ToString(), "Download Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetUiBusy(false);
            }
        }

        private void RefreshTeamSync()
        {
            var dir = _txtExportDir.Text;
            if (string.IsNullOrWhiteSpace(dir) || !Openness.GitService.IsGitRepo(dir))
            {
                _lblSyncStatus.Text = "🔴 Repository: Not connected";
                _lblSyncStatus.ForeColor = AccentRed;
                return;
            }

            _lblSyncStatus.Text = "🟢 Repository: Connected";
            _lblSyncStatus.ForeColor = AccentGreen;

            _lstRemoteChanges.Items.Clear();
            _lstRemoteChanges.Items.Add("Fetching changes...");
        }

        // ===== UTILITY =====

        private void SetUiBusy(bool busy)
        {
            if (_btnScan != null) _btnScan.Enabled = !busy;
            if (_btnExport != null) _btnExport.Enabled = !busy;
            if (_cmbPlcs != null) _cmbPlcs.Enabled = !busy;
            if (_treePlc != null) _treePlc.Enabled = !busy;
            UseWaitCursor = busy;
        }

        /// <summary>
        /// Tenta di chiudere temporaneamente il progetto se TIA Portal è aperto
        /// </summary>
        private bool TryCloseProject(string projectPath)
        {
            try
            {
                var processes = TiaPortal.GetProcesses();
                if (processes == null || processes.Count == 0) return false;

                foreach (var process in processes)
                {
                    try
                    {
                        using (var tia = process.Attach())
                        {
                            // Cerca il progetto aperto
                            string targetPath = new System.IO.FileInfo(projectPath).FullName;

                            foreach (var project in tia.Projects)
                            {
                                try
                                {
                                    string openPath = project.Path?.FullName;
                                    if (!string.IsNullOrEmpty(openPath) &&
                                        string.Equals(openPath, targetPath, StringComparison.OrdinalIgnoreCase))
                                    {
                                        // Trovato! Prima salva
                                        project.Save();

                                        // Poi chiudi
                                        project.Close();

                                        return true;
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }
            catch
            {
                // TiaPortal.GetProcesses() potrebbe non essere disponibile
            }

            return false;
        }

        /// <summary>
        /// Aspetta che i file critici del progetto siano completamente scritti e rilasciati
        /// Verifica anche che le dimensioni dei file siano stabili
        /// </summary>
        private bool WaitForFilesRelease(string projectPath, int timeoutMs)
        {
            var projectDir = Path.GetDirectoryName(projectPath);
            var criticalFiles = new[]
            {
                Path.Combine(projectDir, "System", "PEData.plf"),
                Path.Combine(projectDir, "System", "PEData.idx"),
                Path.Combine(projectDir, "System", "Vci.db"),
                Path.Combine(projectDir, "System", "XRef.db"),
                projectPath
            };

            var startTime = DateTime.Now;
            Dictionary<string, long> previousSizes = new Dictionary<string, long>();
            int stableCount = 0;

            Log("🔍 Monitoring file sizes for stability...");

            while ((DateTime.Now - startTime).TotalMilliseconds < timeoutMs)
            {
                bool allStable = true;

                foreach (var file in criticalFiles)
                {
                    if (!File.Exists(file)) continue;

                    try
                    {
                        var fileInfo = new FileInfo(file);
                        long currentSize = fileInfo.Length;

                        if (previousSizes.ContainsKey(file))
                        {
                            // Verifica se la dimensione è cambiata
                            if (previousSizes[file] != currentSize)
                            {
                                allStable = false;
                                Log($"📝 {Path.GetFileName(file)}: {previousSizes[file]:N0} → {currentSize:N0} bytes (still writing)");
                            }
                        }

                        previousSizes[file] = currentSize;
                    }
                    catch (Exception ex)
                    {
                        allStable = false;
                        Log($"⚠️ Cannot access {Path.GetFileName(file)}: {ex.Message}");
                    }
                }

                if (allStable && previousSizes.Count > 0)
                {
                    stableCount++;

                    if (stableCount >= 3)
                    {
                        // Dimensioni stabili per 3 controlli consecutivi (3 secondi)
                        Log($"✓ All file sizes stable for {stableCount} seconds");

                        // Aspetta ancora 3 secondi di sicurezza per il flush
                        Log("⏳ Final wait for filesystem flush...");
                        System.Threading.Thread.Sleep(3000);

                        return true;
                    }
                }
                else
                {
                    stableCount = 0;
                }

                // Aspetta 1 secondo prima del prossimo controllo
                System.Threading.Thread.Sleep(1000);

                // Log ogni 5 secondi
                var elapsed = (int)(DateTime.Now - startTime).TotalSeconds;
                if (elapsed % 5 == 0 && elapsed > 0)
                {
                    Log($"⏳ Still waiting for files to stabilize... ({elapsed}s)");
                }
            }

            Log("⚠️ Timeout - proceeding anyway");
            return false;
        }

        /// <summary>
        /// Riapre il progetto in TIA Portal dopo l'archiving
        /// </summary>
        private bool TryReopenProject(string projectPath)
        {
            try
            {
                var processes = TiaPortal.GetProcesses();
                if (processes == null || processes.Count == 0) return false;

                foreach (var process in processes)
                {
                    try
                    {
                        using (var tia = process.Attach())
                        {
                            // Apri il progetto
                            var project = tia.Projects.Open(new FileInfo(projectPath));
                            return project != null;
                        }
                    }
                    catch { }
                }
            }
            catch { }

            return false;
        }

        private void Log(string msg)
        {
            var line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => Log(msg)));
                return;
            }
            _txtLog.AppendText(line + Environment.NewLine);
            _txtLog.SelectionStart = _txtLog.Text.Length;
            _txtLog.ScrollToCaret();
        }

        private string ExportDirOrWarn()
        {
            var dir = _txtExportDir.Text;
            if (string.IsNullOrWhiteSpace(dir))
            {
                MessageBox.Show(this, "Select an export folder first.");
                return null;
            }
            Directory.CreateDirectory(dir);
            return dir;
        }

        private void LogGitResult(string title, Openness.GitService.GitResult r)
        {
            if (r == null) return;
            Log($"GIT: {title} (exit={r.ExitCode})");
            if (!string.IsNullOrWhiteSpace(r.StdOut)) Log(r.StdOut.TrimEnd());
            if (!string.IsNullOrWhiteSpace(r.StdErr)) Log("ERR: " + r.StdErr.TrimEnd());
        }

        private void UpdateGitStatus()
        {
            if (_gitStatusLabel == null) return;  // Safety check
            var dir = _txtExportDir.Text;
            if (string.IsNullOrWhiteSpace(dir) || !Openness.GitService.IsGitRepo(dir))
            {
                _gitStatusLabel.Text = "⚪ Git: Not initialized";
                _gitStatusLabel.ForeColor = Color.Gray;
                return;
            }

            var branch = Openness.GitService.GetCurrentBranch(dir);
            var hasChanges = Openness.GitService.HasChanges(dir);

            // Verifica se remote è configurato
            var remoteCheck = Openness.GitService.Run(dir, "remote get-url origin");
            bool hasRemote = remoteCheck.Ok && !string.IsNullOrWhiteSpace(remoteCheck.StdOut);

            string remoteIndicator = hasRemote ? " [🌐 Remote]" : " [No Remote]";
            Color remoteColor = hasRemote ? Color.FromArgb(100, 200, 255) : Color.Gray;

            if (hasChanges)
            {
                _gitStatusLabel.Text = $"🟡 Git: {branch}{remoteIndicator} (uncommitted changes)";
                _gitStatusLabel.ForeColor = AccentOrange;
            }
            else
            {
                _gitStatusLabel.Text = $"🟢 Git: {branch}{remoteIndicator} (clean)";
                _gitStatusLabel.ForeColor = hasRemote ? remoteColor : AccentGreen;
            }
        }

        private void ArchiveTiaProject(object sender, EventArgs e)
        {
            var projectPath = _txtProject.Text;
            var exportDir = _txtExportDir.Text;

            if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            {
                MessageBox.Show(this, "Select a valid TIA project first.");
                return;
            }

            if (string.IsNullOrWhiteSpace(exportDir) || !Openness.GitService.IsGitRepo(exportDir))
            {
                MessageBox.Show(this, "Initialize Git repository first (click 'Init Repo').");
                return;
            }

            // ✅ NUOVO: Verifica se TIA Portal è aperto
            var tiaProcesses = System.Diagnostics.Process.GetProcessesByName("Siemens.Automation.Portal");
            bool tiaIsRunning = tiaProcesses.Length > 0;

            if (tiaIsRunning)
            {
                Log("ℹ️ TIA Portal is running - attempting to close project temporarily for complete archive...");

                // Tenta di chiudere temporaneamente il progetto
                bool projectClosed = false;
                try
                {
                    projectClosed = TryCloseProject(projectPath);
                    if (projectClosed)
                    {
                        Log("✓ Project closed temporarily");
                        Log("⏳ Waiting for files to be fully released...");

                        // Aspetta attivamente che i file critici siano rilasciati
                        bool filesReleased = WaitForFilesRelease(projectPath, 30000); // Max 30 secondi

                        if (filesReleased)
                        {
                            Log("✓ All files released - ready for complete archive");
                        }
                        else
                        {
                            Log("⚠️ Timeout waiting for file release - archive may be incomplete");
                        }
                    }
                    else
                    {
                        Log("⚠️ Could not close project - archive may be incomplete");
                    }
                }
                catch (Exception ex)
                {
                    Log($"⚠️ Close attempt failed: {ex.Message}");
                }

                Log("📦 Creating complete archive...");
            }

            var confirmResult = MessageBox.Show(this,
                "This will create a backup copy of your TIA project file (.ap/.zap) in a separate Git branch 'tia-binaries'.\n\n" +
                "⚠️ Warning: TIA project files are large (100-500MB). This is useful for team members to download the complete project, " +
                "but will make Git operations slower.\n\n" +
                "Do you want to continue?",
                "Archive TIA Project",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (confirmResult != DialogResult.Yes) return;

            Log("📦 Creating TIA project archive...");
            SetUiBusy(true);

            try
            {
                // 1. Crea solo l'archivio (senza commit)
                var archiveResult = Openness.TiaArchiveManager.CreateArchiveOnly(
                    projectPath,
                    exportDir,
                    Log
                );

                if (archiveResult.Ok)
                {
                    Log($"✓ Archive created: {System.IO.Path.GetFileName(archiveResult.ArchivePath)}");

                    // ✅ Riapri il progetto se era stato chiuso
                    bool tiaWasRunning = System.Diagnostics.Process.GetProcessesByName("Siemens.Automation.Portal").Length > 0;
                    if (tiaWasRunning)
                    {
                        Log("🔄 Reopening project in TIA Portal...");
                        try
                        {
                            bool reopened = TryReopenProject(projectPath);
                            if (reopened)
                            {
                                Log("✓ Project reopened successfully");
                            }
                            else
                            {
                                Log("⚠️ Could not reopen project automatically - please reopen manually");
                            }
                        }
                        catch (Exception ex)
                        {
                            Log($"⚠️ Reopen failed: {ex.Message}");
                        }
                    }

                    string infoMsg = tiaWasRunning
                        ? "\n\nℹ️ Project was closed temporarily for complete archive.\nIt has been reopened automatically."
                        : "";

                    // Chiedi se fare commit + push (solo se remote configurato)
                    if (HasRemoteConfigured(exportDir))
                    {
                        var pushNow = MessageBox.Show(this,
                            $"✓ Archive created successfully!{infoMsg}\n\n" +
                            "Commit archive to Git branch 'tia-binaries' and push to remote server?\n\n" +
                            "(This will upload the project file - may take several minutes)",
                            "Commit & Push Archive?",
                            MessageBoxButtons.YesNo,
                            tiaWasRunning ? MessageBoxIcon.Warning : MessageBoxIcon.Question);

                        if (pushNow == DialogResult.Yes)
                        {
                            Log("📝 Committing archive to branch 'tia-binaries'...");

                            // Commit nel branch tia-binaries
                            string userName = Environment.UserName;
                            var commitResult = Openness.TiaArchiveManager.CommitArchive(
                                archiveResult.ArchivePath,
                                exportDir,
                                userName,
                                Log
                            );

                            if (!commitResult.Ok)
                            {
                                Log($"⚠️ Commit failed: {commitResult.StdErr}");
                                MessageBox.Show(this,
                                    $"Could not commit archive:\n\n{commitResult.StdErr}",
                                    "Commit Failed",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Warning);
                                return;
                            }

                            Log("✓ Archive committed to branch 'tia-binaries'");
                            Log("☁️ Pushing archive to remote...");
                            var pushResult = Openness.TiaArchiveManager.PushArchives(exportDir, Log);

                            if (pushResult.Ok)
                            {
                                Log("✓ Archive pushed to remote successfully");
                                MessageBox.Show(this,
                                    "TIA project archive uploaded successfully!\n\n" +
                                    "Team members can now download the complete project.",
                                    "Upload Complete",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Information);
                            }
                            else
                            {
                                Log($"⚠️ Push failed - {pushResult.StdErr}");
                                MessageBox.Show(this,
                                    $"Archive created locally but upload failed:\n\n{pushResult.StdErr}\n\n" +
                                    "You can try uploading later using 'Push Changes'.",
                                    "Upload Failed",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Warning);
                            }
                        }
                    }
                    else
                    {
                        MessageBox.Show(this,
                            $"✓ Archive created successfully!{infoMsg}\n\n" +
                            "Archive saved in export folder:\n" +
                            $"{System.IO.Path.GetFileName(archiveResult.ArchivePath)}\n\n" +
                            "To share with team:\n" +
                            "1. Click 'Set Remote' to configure repository\n" +
                            "2. Click 'Archive & Push' again to upload",
                            "Archive Created",
                            MessageBoxButtons.OK,
                            tiaWasRunning ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                    }
                }
                else
                {
                    Log($"❌ Archive failed - {archiveResult.Error}");
                    MessageBox.Show(this, $"Archive creation failed:\n\n{archiveResult.Error}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                Log($"❌ Archive error: {ex.Message}");
                MessageBox.Show(this, ex.ToString(), "Archive Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetUiBusy(false);
            }
        }

        // ===== QUICK EXPORT (F5) =====
        private async void QuickExport(object sender, EventArgs e)
        {
            var projectPath = _txtProject.Text;
            var exportDir = _txtExportDir.Text;

            if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath) && !Directory.Exists(projectPath))
            {
                MessageBox.Show(this, "Select a valid TIA project first.");
                return;
            }

            if (string.IsNullOrWhiteSpace(exportDir))
            {
                MessageBox.Show(this, "Select an export folder first.");
                return;
            }

            if (!(_cmbPlcs.SelectedItem is PlcInfo plc))
            {
                MessageBox.Show(this, "No PLC selected. Use 'Full Export' to scan the project first.");
                return;
            }

            // ✅ Raccogli TUTTO ciò che è selezionato: blocchi, tag, TO, UDT
            var selectedBlocks = new List<PlcBlockInfo>();
            var selectedTags = new List<TagTableInfo>();
            var selectedTO = new List<TechnologyObjectInfo>();
            var selectedUDT = new List<PlcTypeInfo>();

            foreach (TreeNode root in _treePlc.Nodes)
            {
                if (root.Tag?.ToString() == "ROOT")
                {
                    if (root.Text.Contains("Program Blocks"))
                    {
                        CollectCheckedBlocks(root, selectedBlocks);
                    }
                    else if (root.Text.Contains("Tag Tables"))
                    {
                        CollectCheckedTags(root, selectedTags);
                    }
                    else if (root.Text.Contains("Technology Objects"))
                    {
                        CollectCheckedTO(root, selectedTO);
                    }
                    else if (root.Text.Contains("PLC Types"))
                    {
                        CollectCheckedUDT(root, selectedUDT);
                    }
                }
            }

            Log($"DEBUG: Found {selectedBlocks.Count} blocks, {selectedTags.Count} tags, {selectedTO.Count} TOs, {selectedUDT.Count} UDTs");

            // Verifica che almeno qualcosa sia selezionato
            if (selectedBlocks.Count == 0 && selectedTags.Count == 0 && selectedTO.Count == 0 && selectedUDT.Count == 0)
            {
                MessageBox.Show(this,
                    "Nothing selected for export.\n\n" +
                    "Select at least one item:\n" +
                    "• Program blocks\n" +
                    "• PLC Tags\n" +
                    "• Technology Objects\n" +
                    "• PLC Types (UDT)",
                    "Nothing Selected",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            Log($"🔄 Quick Export started");
            SetUiBusy(true);
            _progress.Value = 0;

            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;

            try
            {
                await Task.Run(() =>
                {
                    // ✅ QUICK EXPORT: Esporta solo ciò che è selezionato
                    var options = new Openness.TiaExporter.ExportOptionsModel
                    {
                        ExportBlocksXml = selectedBlocks.Count > 0,
                        ExportPlcTagsXml = selectedTags.Count > 0,
                        ExportTechnologyObjectsXml = selectedTO.Count > 0,
                        ExportPlcTypesXml = selectedUDT.Count > 0,
                        PruneOrphanFiles = false,           // ❌ NO prune in Quick Export
                        PruneEmptyDirectories = false
                    };

                    Openness.TiaExporter.ExportSelectedBlocks(
                        projectPath,
                        exportDir,
                        plc,
                        selectedBlocks,
                        options,
                        progress =>
                        {
                            if (InvokeRequired)
                                Invoke(new Action(() =>
                                {
                                    int percentage = (int)(100.0 * progress.Done / progress.Total);
                                    _progress.Value = Math.Min(100, Math.Max(0, percentage)); // Clamp 0-100
                                    if (!string.IsNullOrWhiteSpace(progress.Message))
                                        Log(progress.Message);
                                }));
                        },
                        () => token.IsCancellationRequested,
                        selectedTags,    // ✅ Passa lista tag
                        selectedTO,      // ✅ Passa lista TO
                        selectedUDT);    // ✅ Passa lista UDT
                }, token);

                if (!token.IsCancellationRequested)
                {
                    Log("✓ Quick Export completed successfully!");

                    // Chiedi commit message
                    if (Openness.GitService.IsGitRepo(exportDir))
                    {
                        string defaultMsg = $"Quick Export";
                        if (selectedBlocks.Count > 0)
                            defaultMsg += $" - {selectedBlocks.Count} blocks";

                        string commitMsg = AskCommitMessage(defaultMsg);

                        if (!string.IsNullOrWhiteSpace(commitMsg))
                        {
                            Log($"GIT: Committing with message: \"{commitMsg}\"");
                            var userName = Environment.UserName;
                            var commitResult = Openness.GitService.AutoCommit(exportDir, userName, commitMsg);

                            if (commitResult.Ok)
                            {
                                Log("GIT: ✓ Changes saved to history");
                                UpdateGitStatus();

                                // ✅ NUOVO: Chiedi se fare push (solo se remote configurato)
                                if (HasRemoteConfigured(exportDir))
                                {
                                    var pushNow = MessageBox.Show(this,
                                        "✓ Changes committed successfully!\n\n" +
                                        "Push to remote server now?\n" +
                                        "(Team members will see your updates)",
                                        "Push to Cloud?",
                                        MessageBoxButtons.YesNo,
                                        MessageBoxIcon.Question);

                                    if (pushNow == DialogResult.Yes)
                                    {
                                        Log("☁️ Pushing to remote...");
                                        var branch = Openness.GitService.GetCurrentBranch(exportDir);
                                        var pushResult = Openness.GitService.Push(exportDir, "origin", branch);

                                        if (pushResult.Ok)
                                        {
                                            Log("✓ Pushed to remote successfully");
                                            UpdateGitStatus();
                                        }
                                        else
                                        {
                                            Log($"⚠️ Push failed - {pushResult.StdErr}");
                                        }
                                    }
                                }
                            }
                            else
                                Log($"GIT: ⚠️ Commit warning - {commitResult.StdErr}");
                        }
                        else
                        {
                            Log("GIT: Commit skipped by user");
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                Log("Export cancelled");
            }
            catch (Exception ex)
            {
                Log($"ERROR: {ex.Message}");

                // Messaggio specifico se progetto aperto
                if (ex.Message.Contains("già aperto") || ex.Message.Contains("already"))
                {
                    MessageBox.Show(this,
                        "⚠️ TIA PROJECT IS OPEN\n\n" +
                        "The TIA project is currently open in TIA Portal.\n\n" +
                        "SOLUTION:\n" +
                        "1. Save your work in TIA Portal (Ctrl+S)\n" +
                        "2. CLOSE TIA Portal completely\n" +
                        "3. Try Quick Export again\n\n" +
                        "Alternative: Wait 2 minutes for TIA to release the lock.",
                        "Project Locked",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                else
                {
                    MessageBox.Show(this, ex.ToString(), "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                _progress.Value = 0;
                SetUiBusy(false);
            }
        }

        // ===== QUICK SYNC (F6) - Export + Custom Commit + Push =====
        private async void QuickSync(object sender, EventArgs e)
        {
            var projectPath = _txtProject.Text;
            var exportDir = _txtExportDir.Text;

            if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath) && !Directory.Exists(projectPath))
            {
                MessageBox.Show(this, "Select a valid TIA project first.");
                return;
            }

            if (string.IsNullOrWhiteSpace(exportDir))
            {
                MessageBox.Show(this, "Select an export folder first.");
                return;
            }

            if (!(_cmbPlcs.SelectedItem is PlcInfo plc))
            {
                MessageBox.Show(this, "No PLC selected. Use 'Full Export' to scan the project first.");
                return;
            }

            if (!Openness.GitService.IsGitRepo(exportDir))
            {
                MessageBox.Show(this, "Initialize Git repository first (click 'Init Repo').");
                return;
            }

            // Chiedi messaggio commit PRIMA di esportare
            using (var form = new Form())
            {
                form.Text = "Quick Sync - Commit Message";
                form.Size = new Size(500, 200);
                form.StartPosition = FormStartPosition.CenterParent;
                form.BackColor = DarkPanel;
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.MaximizeBox = false;
                form.MinimizeBox = false;

                var lblPrompt = new Label
                {
                    Text = "Enter a commit message describing your changes:",
                    Location = new Point(15, 15),
                    Size = new Size(460, 20),
                    ForeColor = TextColor,
                    Font = new Font("Segoe UI", 13, FontStyle.Bold)
                };

                var txtMessage = new TextBox
                {
                    Location = new Point(15, 45),
                    Size = new Size(460, 60),
                    Multiline = true,
                    Font = new Font("Segoe UI", 13, FontStyle.Bold),
                    BackColor = DarkControl,
                    ForeColor = TextColor,
                    BorderStyle = BorderStyle.FixedSingle
                };

                var chkPush = new CheckBox
                {
                    Text = "Push to remote after commit",
                    Location = new Point(15, 115),
                    Size = new Size(250, 20),
                    ForeColor = TextColor,
                    Checked = true,
                    Font = new Font("Segoe UI", 13, FontStyle.Bold)
                };

                var btnOk = new Button
                {
                    Text = "✓ Sync",
                    Location = new Point(300, 110),
                    Size = new Size(80, 30),
                    BackColor = AccentGreen,
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 13, FontStyle.Bold)
                };
                btnOk.FlatAppearance.BorderSize = 0;
                btnOk.Click += (s, ev) => { form.DialogResult = DialogResult.OK; form.Close(); };

                var btnCancel = new Button
                {
                    Text = "✗ Cancel",
                    Location = new Point(390, 110),
                    Size = new Size(80, 30),
                    BackColor = DarkControl,
                    ForeColor = TextColor,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 13, FontStyle.Bold)
                };
                btnCancel.FlatAppearance.BorderSize = 1;
                btnCancel.FlatAppearance.BorderColor = Color.FromArgb(100, 100, 100);
                btnCancel.Click += (s, ev) => { form.DialogResult = DialogResult.Cancel; form.Close(); };

                form.Controls.AddRange(new Control[] { lblPrompt, txtMessage, chkPush, btnOk, btnCancel });
                form.AcceptButton = btnOk;
                form.CancelButton = btnCancel;

                txtMessage.Focus();

                if (form.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(txtMessage.Text))
                {
                    Log("Quick Sync cancelled");
                    return;
                }

                string commitMessage = txtMessage.Text.Trim();
                bool shouldPush = chkPush.Checked;

                // Ora esporta con messaggio personalizzato
                var selectedBlocks = new List<PlcBlockInfo>();
                foreach (TreeNode root in _treePlc.Nodes)
                {
                    if (root.Tag?.ToString() == "ROOT" && root.Text.Contains("Program Blocks"))
                    {
                        CollectCheckedBlocks(root, selectedBlocks);
                    }
                }

                Log($"DEBUG: Found {selectedBlocks.Count} checked blocks in tree");

                if (selectedBlocks.Count == 0)
                {
                    MessageBox.Show(this, "No blocks selected.\n\nTIP: Expand 'Program Blocks' folder and check individual blocks, or use 'Select All' button.");
                    return;
                }

                Log($"⚡ Quick Sync started: \"{commitMessage}\"");
                Log("⚠️ IMPORTANT: Close TIA Portal before exporting, or export may fail!");
                SetUiBusy(true);
                _progress.Value = 0;

                _cts?.Cancel();
                _cts = new CancellationTokenSource();
                var token = _cts.Token;

                try
                {
                    // Export
                    await Task.Run(() =>
                    {
                        // ✅ QUICK SYNC: Solo blocchi selezionati, SENZA tag/TO/UDT e SENZA prune
                        var options = new Openness.TiaExporter.ExportOptionsModel
                        {
                            ExportBlocksXml = true,
                            ExportPlcTagsXml = false,           // ❌ NO tag tables
                            ExportTechnologyObjectsXml = false, // ❌ NO technology objects
                            ExportPlcTypesXml = false,          // ❌ NO UDT
                            PruneOrphanFiles = false,           // ❌ NO prune (solo Full Export fa prune)
                            PruneEmptyDirectories = false
                        };

                        Openness.TiaExporter.ExportSelectedBlocks(
                            projectPath,
                            exportDir,
                            plc,
                            selectedBlocks,
                            options,
                            progress =>
                            {
                                if (InvokeRequired)
                                    Invoke(new Action(() =>
                                    {
                                        int percentage = (int)(100.0 * progress.Done / progress.Total);
                                        _progress.Value = Math.Min(100, Math.Max(0, percentage)); // Clamp 0-100
                                        if (!string.IsNullOrWhiteSpace(progress.Message))
                                            Log(progress.Message);
                                    }));
                            },
                            () => token.IsCancellationRequested
                        );
                    }, token);

                    if (token.IsCancellationRequested) return;

                    Log("✓ Export completed");

                    // Commit con messaggio personalizzato
                    string userName = Environment.UserName;
                    string fullCommitMsg = $"[{userName}] {commitMessage}";

                    Log($"GIT: Committing with message: \"{commitMessage}\"");

                    // Add all changes
                    var addResult = Openness.GitService.AddAll(exportDir);
                    if (!addResult.Ok)
                    {
                        Log($"GIT: ⚠️ Add failed - {addResult.StdErr}");
                        return;
                    }

                    // Commit with custom message
                    var commitResult = Openness.GitService.Commit(exportDir, fullCommitMsg);

                    if (commitResult.Ok)
                    {
                        Log("GIT: ✓ Changes committed");

                        // Push se richiesto
                        if (shouldPush)
                        {
                            Log("GIT: Pushing to remote...");
                            var branch = Openness.GitService.GetCurrentBranch(exportDir);
                            var pushResult = Openness.GitService.Push(exportDir, "origin", branch);

                            if (pushResult.Ok)
                            {
                                Log("GIT: ✓ Pushed to remote");
                                MessageBox.Show(this,
                                    $"Quick Sync completed!\n\n" +
                                    $"Commit: \"{commitMessage}\"\n" +
                                    $"Pushed to remote successfully.",
                                    "Success",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Information);
                            }
                            else
                            {
                                Log($"GIT: ⚠️ Push failed - {pushResult.StdErr}");
                                MessageBox.Show(this,
                                    $"Commit succeeded but push failed:\n\n{pushResult.StdErr}\n\n" +
                                    "You can push manually later with 'Backup Cloud'.",
                                    "Push Failed",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Warning);
                            }
                        }
                        else
                        {
                            Log("✓ Quick Sync completed (not pushed)");
                            MessageBox.Show(this,
                                $"Quick Sync completed!\n\n" +
                                $"Commit: \"{commitMessage}\"\n\n" +
                                "Changes are committed locally. Use 'Backup Cloud' to push.",
                                "Success",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                        }
                    }
                    else
                    {
                        Log($"GIT: ⚠️ Commit warning - {commitResult.StdErr}");
                    }
                }
                catch (OperationCanceledException)
                {
                    Log("Quick Sync cancelled");
                }
                catch (Exception ex)
                {
                    Log($"ERROR: {ex.Message}");

                    // Messaggio specifico se progetto aperto
                    if (ex.Message.Contains("già aperto") || ex.Message.Contains("already"))
                    {
                        MessageBox.Show(this,
                            "⚠️ TIA PROJECT IS OPEN\n\n" +
                            "The TIA project is currently open in TIA Portal.\n\n" +
                            "SOLUTION:\n" +
                            "1. Save your work in TIA Portal (Ctrl+S)\n" +
                            "2. CLOSE TIA Portal completely\n" +
                            "3. Try Quick Sync again\n\n" +
                            "Alternative: Wait 2 minutes for TIA to release the lock.",
                            "Project Locked",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }
                    else
                    {
                        MessageBox.Show(this, ex.ToString(), "Quick Sync Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
                finally
                {
                    _progress.Value = 0;
                    SetUiBusy(false);
                }
            }
        }

        // ===== KEYBOARD SHORTCUTS =====
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.F5:
                    if (!IsUiBusy())
                        QuickExport(null, null);
                    return true;

                case Keys.F6:
                    if (!IsUiBusy())
                        QuickSync(null, null);
                    return true;

                default:
                    return base.ProcessCmdKey(ref msg, keyData);
            }
        }

        private bool IsUiBusy()
        {
            return !_btnExport.Enabled; // Se export è disabilitato, siamo busy
        }
        private void MainForm_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.O) { e.Handled = true; BrowseProject(null, null); }
            else if (e.KeyCode == Keys.F5) { e.Handled = true; QuickExport(null, null); }
            else if (e.KeyCode == Keys.F6) { e.Handled = true; ExportBlocks(null, null); }
            else if (e.KeyCode == Keys.F7) { e.Handled = true; InitGitRepo(null, null); }
            else if (e.KeyCode == Keys.F8) { e.Handled = true; SetRemote(null, null); }
            else if (e.KeyCode == Keys.F9) { e.Handled = true; PushToRemote(null, null); }
            else if (e.KeyCode == Keys.F10) { e.Handled = true; ArchiveTiaProject(null, null); }
            else if (e.KeyCode == Keys.F11) { e.Handled = true; ShowCommitHistory(); }
            else if (e.KeyCode == Keys.F12) { e.Handled = true; SyncFromCloud(); }
        }

        // ===== Minimal SVG icon helper (dependency-free) =====
        private static class SvgIcons
        {
            // NOTE: These are simple, dependency-free SVG PATHS (only M/L/H/V/Z + relative variants).
            // They render crisp at small sizes and keep the UI emoji-free.

            public const string Folder = "M2 7 L2 19 L22 19 L22 8 L12 8 L10 6 L2 6 Z";
            public const string Export = "M4 19 L20 19 L20 11 L18 11 L18 17 L6 17 L6 5 L12 5 L12 3 L4 3 Z M13 3 L21 3 L21 11 L19 11 L19 5 L13 5 Z";
            public const string Download = "M11 3 L13 3 L13 11 L17 11 L12 16 L7 11 L11 11 Z M4 19 L20 19 L20 21 L4 21 Z";
            public const string Upload = "M11 16 L13 16 L13 8 L17 8 L12 3 L7 8 L11 8 Z M4 19 L20 19 L20 21 L4 21 Z";
            public const string Search = "M10 4 L14 4 L16 6 L16 10 L14 12 L10 12 L8 10 L8 6 Z M15 13 L21 19 L19 21 L13 15 Z";
            public const string Play = "M7 5 L19 12 L7 19 Z";
            public const string Sync = "M6 8 L10 4 L10 7 L16 7 L16 4 L20 8 L16 12 L16 9 L10 9 L10 12 Z M18 16 L14 20 L14 17 L8 17 L8 20 L4 16 L8 12 L8 15 L14 15 L14 12 Z";
            public const string History = "M12 3 L12 5 L18 5 L18 11 L16 11 L16 7 L8 7 L8 17 L14 17 L14 19 L6 19 L6 5 L10 5 L10 3 Z M12 9 L14 9 L14 13 L16 13 L16 15 L12 15 Z";
            public const string Archive = "M4 4 L20 4 L22 8 L22 10 L2 10 L2 8 Z M4 12 L20 12 L20 20 L4 20 Z M9 14 L15 14 L15 16 L9 16 Z";
            public const string Git = "M12 2 L22 12 L12 22 L2 12 Z M8 12 L12 8 L16 12 L12 16 Z";
            public const string Cloud = "M7 18 L18 18 L21 15 L21 12 L19 10 L16 10 L14 7 L11 7 L9 9 L7 9 L4 11 L4 15 Z";
            public const string Compare = "M6 4 L10 4 L10 20 L6 20 Z M14 4 L18 4 L18 20 L14 20 Z M3 9 L5 9 L5 15 L3 15 Z M19 9 L21 9 L21 15 L19 15 Z";
            public const string Bolt = "M13 2 L6 13 L11 13 L9 22 L18 10 L13 10 Z";
            public const string Chevron = "M6 9 L12 15 L18 9 L20 11 L12 19 L4 11 Z";

            public static Bitmap Render(string pathData, int sizePx, Color stroke)
            {
                var bmp = new Bitmap(sizePx, sizePx);
                using (var g = Graphics.FromImage(bmp))
                using (var pen = new Pen(stroke, Math.Max(1f, sizePx / 12f)))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    var gp = BuildPath(pathData);
                    if (gp.PointCount == 0)
                        return bmp;

                    // Normalize to fit square
                    var bounds = gp.GetBounds();
                    var scale = Math.Min((sizePx - 2f) / Math.Max(1f, bounds.Width), (sizePx - 2f) / Math.Max(1f, bounds.Height));
                    var tx = (sizePx - bounds.Width * scale) / 2f - bounds.X * scale;
                    var ty = (sizePx - bounds.Height * scale) / 2f - bounds.Y * scale;

                    using (var m = new Matrix())
                    {
                        m.Translate(tx, ty);
                        m.Scale(scale, scale);
                        gp.Transform(m);
                    }

                    g.DrawPath(pen, gp);
                }
                return bmp;
            }

            private static GraphicsPath BuildPath(string d)
            {
                var gp = new GraphicsPath();
                if (string.IsNullOrWhiteSpace(d))
                    return gp;

                var tokens = TokenizePath(d);
                float cx = 0, cy = 0;
                float sx = 0, sy = 0;
                char cmd = 'M';

                int i = 0;
                while (i < tokens.Count)
                {
                    var t = tokens[i];
                    if (t.Length == 1 && char.IsLetter(t[0]))
                    {
                        cmd = t[0];
                        i++;
                        if (cmd == 'Z' || cmd == 'z')
                        {
                            gp.CloseFigure();
                            cx = sx; cy = sy;
                        }
                        continue;
                    }

                    bool rel = char.IsLower(cmd);
                    char c = char.ToUpperInvariant(cmd);

                    float ReadFloat()
                    {
                        if (i >= tokens.Count) return 0;
                        var s = tokens[i++];
                        return float.Parse(s, CultureInfo.InvariantCulture);
                    }

                    if (c == 'M')
                    {
                        cx = ReadFloat();
                        cy = ReadFloat();
                        if (rel) { cx += sx; cy += sy; }
                        sx = cx; sy = cy;
                        gp.StartFigure();
                        // After initial moveto, implicit lineto for subsequent pairs
                        cmd = (char)(rel ? 'l' : 'L');
                    }
                    else if (c == 'L')
                    {
                        var x = ReadFloat();
                        var y = ReadFloat();
                        if (rel) { x += cx; y += cy; }
                        gp.AddLine(cx, cy, x, y);
                        cx = x; cy = y;
                    }
                    else if (c == 'H')
                    {
                        var x = ReadFloat();
                        if (rel) x += cx;
                        gp.AddLine(cx, cy, x, cy);
                        cx = x;
                    }
                    else if (c == 'V')
                    {
                        var y = ReadFloat();
                        if (rel) y += cy;
                        gp.AddLine(cx, cy, cx, y);
                        cy = y;
                    }
                    else
                    {
                        // Unsupported command in our minimal renderer: skip one number token to avoid infinite loop
                        i++;
                    }
                }

                return gp;
            }

            private static List<string> TokenizePath(string d)
            {
                var list = new List<string>();
                var rx = new Regex(@"[A-Za-z]|-?\d+(?:\.\d+)?", RegexOptions.Compiled);
                foreach (Match m in rx.Matches(d))
                    list.Add(m.Value);
                return list;
            }
        }
    }
}
