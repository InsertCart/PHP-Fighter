using System.Drawing;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using PhpFigher.Core.Models;
using PhpFigher.Core.Services;

namespace PhpFigher.Desktop;

public sealed class MainForm : Form
{
    private readonly StackPaths _paths;
    private readonly StackConfigStore _configStore;
    private readonly RuntimeManager _runtime;
    private readonly ConfigGenerator _configGen;
    private readonly StackServiceManager _services;
    private readonly WebApplication? _webApp;

    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _refreshTimer;
    private readonly Label _urlLinkLabel;
    private readonly Label _statusStripLabel;
    private readonly ComboBox _webServerCombo;

    private readonly Label _webBadge = CreateBadge();
    private readonly Label _webInfo = new() { AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139), Margin = new Padding(0, 4, 0, 0) };
    private readonly Button _webToggleBtn = CreateRowButton("Start");

    private readonly Label _mysqlBadge = CreateBadge();
    private readonly Label _mysqlInfo = new() { AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139), Margin = new Padding(0, 4, 0, 0) };
    private readonly Button _mysqlToggleBtn = CreateRowButton("Start");

    private readonly Label _phpBadge = CreateBadge();
    private readonly Label _phpInfo = new() { AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139), Margin = new Padding(0, 4, 0, 0) };
    private readonly Button _phpToggleBtn = CreateRowButton("Start");

    private bool _allowExit;
    private bool _shownTrayTip;
    private bool _busy;
    private bool _suppressComboEvent;

    public MainForm(
        StackPaths paths,
        StackConfigStore configStore,
        RuntimeManager runtime,
        ConfigGenerator configGen,
        StackServiceManager services,
        WebApplication? webApp)
    {
        _paths = paths;
        _configStore = configStore;
        _runtime = runtime;
        _configGen = configGen;
        _services = services;
        _webApp = webApp;

        var appIcon = LoadEmbeddedIcon();
        Icon = appIcon;
        Text = "PHP-Fighter Control Panel";
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(720, 480);
        ClientSize = new Size(800, 490);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(244, 246, 249);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = BackColor,
            Padding = new Padding(0)
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Header
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));  // Services Card
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Bottom Toolbar
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Status Strip

        // 1. Header
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            BackColor = Color.White,
            Padding = new Padding(16, 12, 16, 12),
            Margin = new Padding(0)
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Paint += (_, e) => e.Graphics.DrawLine(new Pen(Color.FromArgb(226, 232, 240)), 0, header.Height - 1, header.Width, header.Height - 1);

        var brandStack = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0)
        };
        var titleLbl = new Label
        {
            Text = "PHP-Fighter",
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2)
        };
        _urlLinkLabel = new Label
        {
            Text = "http://localhost/",
            ForeColor = Color.FromArgb(37, 99, 235),
            Cursor = Cursors.Hand,
            AutoSize = true,
            UseMnemonic = false,
            Margin = new Padding(0)
        };
        _urlLinkLabel.Click += (_, _) => OpenCurrentSite();
        brandStack.Controls.AddRange([titleLbl, _urlLinkLabel]);

        var headerActions = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(8, 4, 0, 0)
        };
        var startAllBtn = CreateActionButton("Start All", Color.FromArgb(22, 163, 74), Color.White);
        startAllBtn.Click += async (_, _) => await RunActionAsync("Starting all services...", () => _services.StartAllAsync(SetStatus));

        var stopAllBtn = CreateActionButton("Stop All", Color.White, Color.FromArgb(185, 28, 28));
        stopAllBtn.Click += async (_, _) => await RunActionAsync("Stopping all services...", () => _services.StopAllAsync(SetStatus));

        var webDashBtn = CreateActionButton("Web Panel", Color.FromArgb(37, 99, 235), Color.White);
        webDashBtn.Click += (_, _) => OpenWebDashboard();

        headerActions.Controls.AddRange([startAllBtn, stopAllBtn, webDashBtn]);
        header.Controls.Add(brandStack, 0, 0);
        header.Controls.Add(headerActions, 1, 0);

        // 2. Services Card Wrapper
        var cardMarginHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(16, 14, 16, 8)
        };
        var card = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            BackColor = Color.White,
            Padding = new Padding(14),
            CellBorderStyle = TableLayoutPanelCellBorderStyle.None
        };
        card.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(226, 232, 240));
            e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };
        card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33f));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 33.33f));
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 33.34f));

        var cardTop = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            Margin = new Padding(0, 0, 0, 10)
        };
        cardTop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        cardTop.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var cardHeader = new Label
        {
            Text = "Services",
            Font = new Font("Segoe UI", 11f, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Anchor = AnchorStyles.Left,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 0)
        };

        var wsFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0)
        };
        var wsLbl = new Label
        {
            Text = "Web Server:",
            ForeColor = Color.FromArgb(100, 116, 139),
            AutoSize = true,
            Margin = new Padding(0, 6, 8, 0)
        };
        _webServerCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 135,
            Margin = new Padding(0)
        };
        _webServerCombo.Items.AddRange(["Nginx", "Apache"]);
        _webServerCombo.SelectedIndexChanged += (_, _) => OnWebServerChanged();
        wsFlow.Controls.AddRange([wsLbl, _webServerCombo]);

        cardTop.Controls.Add(cardHeader, 0, 0);
        cardTop.Controls.Add(wsFlow, 1, 0);

        var webRow = CreateServiceRow("Web Server", _webBadge, _webInfo, _webToggleBtn,
            () => ToggleServiceAsync(_configStore.LoadOrCreate().WebServer.ToString()),
            btn => ShowConfigMenu(btn, ["httpd-conf", "httpd-vhosts", "nginx-conf", "nginx-vhosts"]));

        var mysqlRow = CreateServiceRow("MySQL", _mysqlBadge, _mysqlInfo, _mysqlToggleBtn,
            () => ToggleServiceAsync("MySQL"),
            btn => ShowConfigMenu(btn, ["my-ini", "phpmyadmin"]));

        var phpRow = CreateServiceRow("PHP", _phpBadge, _phpInfo, _phpToggleBtn,
            () => ToggleServiceAsync("PHP FastCGI"),
            btn => ShowConfigMenu(btn, ["php-ini"]));

        card.Controls.Add(cardTop, 0, 0);
        card.Controls.Add(webRow, 0, 1);
        card.Controls.Add(mysqlRow, 0, 2);
        card.Controls.Add(phpRow, 0, 3);
        cardMarginHost.Controls.Add(card);

        // 3. Bottom Toolbar (auto-wraps cleanly when resized narrow)
        var bottomBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            WrapContents = true,
            Padding = new Padding(16, 4, 16, 6),
            Margin = new Padding(0)
        };
        var publicBtn = CreateActionButton("Open public/ Folder", Color.White, Color.FromArgb(15, 23, 42));
        publicBtn.Click += (_, _) => ConfigFileHelper.OpenPathOnHost(_paths.ResolvePublicDir(_configStore.LoadOrCreate().PublicRoot), false);

        var configFolderBtn = CreateActionButton("Config & VHosts", Color.White, Color.FromArgb(15, 23, 42));
        configFolderBtn.Click += (s, _) => ShowConfigMenu((Button)s!, null);

        var pmaBtn = CreateActionButton("phpMyAdmin", Color.White, Color.FromArgb(15, 23, 42));
        pmaBtn.Click += (_, _) => OpenPhpMyAdmin();

        var hideBtn = CreateActionButton("Hide to Tray", Color.White, Color.FromArgb(71, 85, 105));
        hideBtn.Click += (_, _) => HideToTray();

        var exitBtn = CreateActionButton("Exit", Color.White, Color.FromArgb(185, 28, 28));
        exitBtn.Click += async (_, _) => await ExitApplicationAsync();

        bottomBar.Controls.AddRange([publicBtn, configFolderBtn, pmaBtn, hideBtn, exitBtn]);

        // 4. Status Strip
        _statusStripLabel = new Label
        {
            Text = "Ready — closing this window minimizes PHP-Fighter to the system tray.",
            ForeColor = Color.FromArgb(100, 116, 139),
            Dock = DockStyle.Top,
            AutoSize = true,
            UseMnemonic = false,
            Padding = new Padding(16, 2, 16, 12)
        };

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(cardMarginHost, 0, 1);
        root.Controls.Add(bottomBar, 0, 2);
        root.Controls.Add(_statusStripLabel, 0, 3);
        Controls.Add(root);

        // System Tray Icon & Right-Click Menu
        _trayIcon = new NotifyIcon
        {
            Icon = appIcon,
            Text = "PHP-Fighter Control Panel",
            Visible = true,
            ContextMenuStrip = BuildTrayMenu()
        };
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) RestoreFromTray();
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 2500 };
        _refreshTimer.Tick += (_, _) => RefreshUiState();
        _refreshTimer.Start();

        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized)
            {
                HideToTray();
            }
        };

        FormClosing += (_, e) =>
        {
            if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
            }
        };

        RefreshUiState();
    }

    private Panel CreateServiceRow(
        string name,
        Label badge,
        Label info,
        Button toggleBtn,
        Func<Task> onToggle,
        Action<Button> onConfigClick)
    {
        var row = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Color.FromArgb(248, 250, 252),
            Padding = new Padding(12, 8, 12, 8),
            Margin = new Padding(0, 0, 0, 8)
        };
        row.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(226, 232, 240));
            e.Graphics.DrawRectangle(pen, 0, 0, row.Width - 1, row.Height - 1);
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var leftStack = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            WrapContents = false,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0)
        };

        var titleLine = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Margin = new Padding(0)
        };
        var nameLbl = new Label
        {
            Text = name,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            AutoSize = true,
            UseMnemonic = false,
            Margin = new Padding(0, 1, 10, 0)
        };
        titleLine.Controls.AddRange([nameLbl, badge]);
        info.UseMnemonic = false;
        leftStack.Controls.AddRange([titleLine, info]);

        var rightBtns = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(8, 2, 0, 0)
        };

        toggleBtn.Click += async (_, _) => await onToggle();
        var cfgBtn = CreateRowButton("Config ▾");
        cfgBtn.Click += (_, _) => onConfigClick(cfgBtn);

        rightBtns.Controls.AddRange([toggleBtn, cfgBtn]);
        row.Controls.Add(leftStack, 0, 0);
        row.Controls.Add(rightBtns, 1, 0);
        return row;
    }

    private ContextMenuStrip BuildTrayMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Show Control Window", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Open Web Dashboard", null, (_, _) => OpenWebDashboard());
        menu.Items.Add("Open Website (localhost)", null, (_, _) => OpenCurrentSite());
        menu.Items.Add("Open phpMyAdmin", null, (_, _) => OpenPhpMyAdmin());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Start All Services", null, async (_, _) => await RunActionAsync("Starting all...", () => _services.StartAllAsync(SetStatus)));
        menu.Items.Add("Stop All Services", null, async (_, _) => await RunActionAsync("Stopping all...", () => _services.StopAllAsync(SetStatus)));
        menu.Items.Add(new ToolStripSeparator());

        var cfgMenu = new ToolStripMenuItem("Edit Config Files");
        cfgMenu.DropDownOpening += (_, _) => PopulateConfigMenuItems(cfgMenu.DropDownItems, null);
        menu.Items.Add(cfgMenu);
        menu.Items.Add("Open public/ Folder", null, (_, _) => ConfigFileHelper.OpenPathOnHost(_paths.ResolvePublicDir(_configStore.LoadOrCreate().PublicRoot), false));

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit (Stop All && Quit)", null, async (_, _) => await ExitApplicationAsync());
        return menu;
    }

    private void ShowConfigMenu(Button anchor, string[]? filterIds)
    {
        var menu = new ContextMenuStrip();
        PopulateConfigMenuItems(menu.Items, filterIds);
        menu.Show(anchor, new Point(0, anchor.Height));
    }

    private void PopulateConfigMenuItems(ToolStripItemCollection items, string[]? filterIds)
    {
        items.Clear();
        _services.RegenerateServerConfigs();
        var files = ConfigFileHelper.BuildConfigFileList(_paths, _configStore, _runtime, _configGen, _services);

        foreach (var file in files)
        {
            if (filterIds is not null && !filterIds.Contains(file.Id, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var sub = new ToolStripMenuItem(file.Label);
            sub.DropDownItems.Add("Edit File", null, (_, _) => ConfigFileHelper.OpenPathOnHost(file.Path, openFileInEditor: true));
            sub.DropDownItems.Add("Open Direct Folder", null, (_, _) => ConfigFileHelper.OpenPathOnHost(file.Path, openFileInEditor: false));
            items.Add(sub);
        }

        items.Add(new ToolStripSeparator());
        items.Add("Open config/ Folder", null, (_, _) => ConfigFileHelper.OpenPathOnHost(_paths.ConfigDir, openFileInEditor: false));
    }

    private void RefreshUiState()
    {
        if (IsDisposed) return;

        var cfg = _configStore.LoadOrCreate();
        _urlLinkLabel.Text = PlatformInfo.FormatLocalHttpUrl(cfg.Ports.HttpPort);

        _suppressComboEvent = true;
        _webServerCombo.SelectedItem = cfg.WebServer.ToString();
        _suppressComboEvent = false;

        var statuses = _services.GetStatus();
        var webSvc = statuses.FirstOrDefault(s => s.Name is "Nginx" or "Apache");
        var mysqlSvc = statuses.FirstOrDefault(s => s.Name == "MySQL");
        var phpSvc = statuses.FirstOrDefault(s => s.Name.StartsWith("PHP", StringComparison.OrdinalIgnoreCase));

        UpdateRow(webSvc, _webBadge, _webInfo, _webToggleBtn, isModPhp: false);
        UpdateRow(mysqlSvc, _mysqlBadge, _mysqlInfo, _mysqlToggleBtn, isModPhp: false);
        UpdateRow(phpSvc, _phpBadge, _phpInfo, _phpToggleBtn, isModPhp: phpSvc?.Name == "PHP (mod_php)");
    }

    private static void UpdateRow(ServiceStatus? svc, Label badge, Label info, Button toggleBtn, bool isModPhp)
    {
        if (svc is null)
        {
            badge.Text = "NOT INSTALLED";
            info.Text = "-";
            return;
        }

        badge.Text = svc.IsRunning ? "RUNNING" : "STOPPED";
        badge.BackColor = svc.IsRunning ? Color.FromArgb(220, 252, 231) : Color.FromArgb(241, 245, 249);
        badge.ForeColor = svc.IsRunning ? Color.FromArgb(21, 128, 61) : Color.FromArgb(71, 85, 105);

        info.Text = $"{svc.Name} {svc.Version ?? "not installed"}  •  Port {svc.Port?.ToString() ?? "-"}" +
                    (svc.ProcessId.HasValue ? $"  •  PID {svc.ProcessId}" : string.Empty);

        if (isModPhp)
        {
            toggleBtn.Text = "via Apache";
            toggleBtn.Enabled = false;
        }
        else
        {
            toggleBtn.Enabled = true;
            toggleBtn.Text = svc.IsRunning ? "Stop" : "Start";
            toggleBtn.ForeColor = svc.IsRunning ? Color.FromArgb(185, 28, 28) : Color.FromArgb(21, 128, 61);
        }
    }

    private void OnWebServerChanged()
    {
        if (_suppressComboEvent || _webServerCombo.SelectedItem is not string wsStr) return;
        if (!Enum.TryParse<WebServerType>(wsStr, true, out var ws)) return;

        var cfg = _configStore.LoadOrCreate();
        if (cfg.WebServer == ws) return;

        cfg.WebServer = ws;
        _configStore.Save(cfg);
        _services.RegenerateServerConfigs();
        SetStatus($"Web server switched to {ws}. Start/Restart to apply.");
        RefreshUiState();
    }

    private async Task ToggleServiceAsync(string serviceName)
    {
        var current = _services.GetStatus().FirstOrDefault(s => s.Name.Equals(serviceName, StringComparison.OrdinalIgnoreCase));
        var isRunning = current?.IsRunning == true;
        await RunActionAsync(
            isRunning ? $"Stopping {serviceName}..." : $"Starting {serviceName}...",
            () => isRunning ? _services.StopServiceAsync(serviceName, SetStatus) : _services.StartServiceAsync(serviceName, SetStatus));
    }

    private async Task RunActionAsync(string statusMessage, Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        SetStatus(statusMessage);
        try
        {
            await action();
            SetStatus("Done.");
        }
        catch (Exception ex)
        {
            SetStatus($"Error: {ex.Message}");
            MessageBox.Show(this, ex.Message, "PHP-Fighter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _busy = false;
            RefreshUiState();
        }
    }

    private void SetStatus(string text)
    {
        if (InvokeRequired)
        {
            BeginInvoke(() => _statusStripLabel.Text = text);
            return;
        }
        _statusStripLabel.Text = text;
    }

    private void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
        if (!_shownTrayTip)
        {
            _shownTrayTip = true;
            _trayIcon.ShowBalloonTip(2500, "PHP-Fighter", "Running in the system tray. Right-click icon to manage services or Exit.", ToolTipIcon.Info);
        }
    }

    private void RestoreFromTray()
    {
        Show();
        ShowInTaskbar = true;
        WindowState = FormWindowState.Normal;
        Activate();
        RefreshUiState();
    }

    private void OpenCurrentSite()
    {
        var cfg = _configStore.LoadOrCreate();
        ConfigFileHelper.OpenUrlInBrowser(PlatformInfo.FormatLocalHttpUrl(cfg.Ports.HttpPort));
    }

    private void OpenPhpMyAdmin()
    {
        var cfg = _configStore.LoadOrCreate();
        ConfigFileHelper.OpenUrlInBrowser(PlatformInfo.FormatLocalHttpUrl(cfg.Ports.HttpPort, "phpmyadmin/"));
    }

    private void OpenWebDashboard()
    {
        var cfg = _configStore.LoadOrCreate();
        ConfigFileHelper.OpenUrlInBrowser($"http://127.0.0.1:{cfg.Ports.DashboardPort}/");
    }

    public void ForceExitFromHost()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(ForceExitFromHost);
            return;
        }

        _allowExit = true;
        _refreshTimer.Stop();
        _trayIcon.Visible = false;
        Close();
    }

    private async Task ExitApplicationAsync()
    {
        _allowExit = true;
        _refreshTimer.Stop();
        SetStatus("Stopping all services...");
        try { await _services.StopAllAsync(); } catch { /* best effort */ }
        if (_webApp is not null)
        {
            try { await _webApp.StopAsync(); } catch { /* best effort */ }
        }
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refreshTimer.Dispose();
            _trayIcon.Dispose();
        }
        base.Dispose(disposing);
    }

    private static Icon LoadEmbeddedIcon()
    {
        var asm = Assembly.GetExecutingAssembly();
        var res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase));
        if (res is not null)
        {
            using var stream = asm.GetManifestResourceStream(res);
            if (stream is not null) return new Icon(stream);
        }
        return SystemIcons.Application;
    }

    private static Label CreateBadge() => new()
    {
        Text = "STOPPED",
        AutoSize = true,
        UseMnemonic = false,
        Padding = new Padding(6, 2, 6, 2),
        Margin = new Padding(0),
        Font = new Font("Segoe UI", 8f, FontStyle.Bold),
        BackColor = Color.FromArgb(241, 245, 249),
        ForeColor = Color.FromArgb(71, 85, 105)
    };

    private static Button CreateRowButton(string text)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(90, 34),
            Padding = new Padding(10, 4, 10, 4),
            Margin = new Padding(6, 0, 0, 0),
            UseMnemonic = false,
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        return b;
    }

    private static Button CreateActionButton(string text, Color back, Color fore)
    {
        var b = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(88, 34),
            Padding = new Padding(12, 5, 12, 5),
            Margin = new Padding(0, 0, 8, 6),
            UseMnemonic = false,
            FlatStyle = FlatStyle.Flat,
            BackColor = back,
            ForeColor = fore,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Cursor = Cursors.Hand
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        return b;
    }
}
