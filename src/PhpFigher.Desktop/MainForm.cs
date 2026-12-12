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
    private readonly Label _webInfo = new() { AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139) };
    private readonly Button _webToggleBtn = CreateSmallButton("Start");

    private readonly Label _mysqlBadge = CreateBadge();
    private readonly Label _mysqlInfo = new() { AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139) };
    private readonly Button _mysqlToggleBtn = CreateSmallButton("Start");

    private readonly Label _phpBadge = CreateBadge();
    private readonly Label _phpInfo = new() { AutoSize = true, ForeColor = Color.FromArgb(100, 116, 139) };
    private readonly Button _phpToggleBtn = CreateSmallButton("Start");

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
        ClientSize = new Size(640, 415);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(244, 246, 249);
        Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

        // Header panel
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 64,
            BackColor = Color.White,
            Padding = new Padding(16, 10, 16, 10)
        };
        header.Paint += (_, e) => e.Graphics.DrawLine(new Pen(Color.FromArgb(226, 232, 240)), 0, header.Height - 1, header.Width, header.Height - 1);

        var titleLbl = new Label
        {
            Text = "PHP-Fighter",
            Font = new Font("Segoe UI", 13f, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            AutoSize = true,
            Location = new Point(16, 10)
        };

        _urlLinkLabel = new Label
        {
            Text = "http://localhost/",
            ForeColor = Color.FromArgb(37, 99, 235),
            Cursor = Cursors.Hand,
            AutoSize = true,
            Location = new Point(18, 36)
        };
        _urlLinkLabel.Click += (_, _) => OpenCurrentSite();

        var startAllBtn = CreateActionButton("Start All", Color.FromArgb(22, 163, 74), Color.White, 340, 16, 86);
        startAllBtn.Click += async (_, _) => await RunActionAsync("Starting all services...", () => _services.StartAllAsync(SetStatus));

        var stopAllBtn = CreateActionButton("Stop All", Color.White, Color.FromArgb(185, 28, 28), 432, 16, 82);
        stopAllBtn.Click += async (_, _) => await RunActionAsync("Stopping all services...", () => _services.StopAllAsync(SetStatus));

        var webDashBtn = CreateActionButton("Web Panel", Color.FromArgb(37, 99, 235), Color.White, 520, 16, 104);
        webDashBtn.Click += (_, _) => OpenWebDashboard();

        header.Controls.AddRange([titleLbl, _urlLinkLabel, startAllBtn, stopAllBtn, webDashBtn]);

        // Services Card
        var card = new Panel
        {
            BackColor = Color.White,
            Location = new Point(16, 78),
            Size = new Size(608, 242),
            BorderStyle = BorderStyle.FixedSingle
        };

        var cardHeader = new Label
        {
            Text = "Services",
            Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Location = new Point(14, 12),
            AutoSize = true
        };

        var wsLbl = new Label
        {
            Text = "Web Server:",
            ForeColor = Color.FromArgb(100, 116, 139),
            Location = new Point(386, 14),
            AutoSize = true
        };
        _webServerCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(468, 10),
            Width = 122
        };
        _webServerCombo.Items.AddRange(["Nginx", "Apache"]);
        _webServerCombo.SelectedIndexChanged += (_, _) => OnWebServerChanged();

        card.Controls.AddRange([cardHeader, wsLbl, _webServerCombo]);

        // Service Row 1: Web Server (Apache/Nginx)
        var webRow = CreateServiceRow(46, "Web Server", _webBadge, _webInfo, _webToggleBtn,
            () => ToggleServiceAsync(_configStore.LoadOrCreate().WebServer.ToString()),
            btn => ShowConfigMenu(btn, ["httpd-conf", "httpd-vhosts", "nginx-conf", "nginx-vhosts"]));

        // Service Row 2: MySQL
        var mysqlRow = CreateServiceRow(108, "MySQL", _mysqlBadge, _mysqlInfo, _mysqlToggleBtn,
            () => ToggleServiceAsync("MySQL"),
            btn => ShowConfigMenu(btn, ["my-ini", "phpmyadmin"]));

        // Service Row 3: PHP
        var phpRow = CreateServiceRow(170, "PHP", _phpBadge, _phpInfo, _phpToggleBtn,
            () => ToggleServiceAsync("PHP FastCGI"),
            btn => ShowConfigMenu(btn, ["php-ini"]));

        card.Controls.AddRange([webRow, mysqlRow, phpRow]);

        // Bottom Toolbar
        var publicBtn = CreateActionButton("Open public/ Folder", Color.White, Color.FromArgb(15, 23, 42), 16, 334, 146);
        publicBtn.Click += (_, _) => ConfigFileHelper.OpenPathOnHost(_paths.ResolvePublicDir(_configStore.LoadOrCreate().PublicRoot), false);

        var configFolderBtn = CreateActionButton("Config & VHosts", Color.White, Color.FromArgb(15, 23, 42), 170, 334, 128);
        configFolderBtn.Click += (s, _) => ShowConfigMenu((Button)s!, null);

        var pmaBtn = CreateActionButton("phpMyAdmin", Color.White, Color.FromArgb(15, 23, 42), 306, 334, 104);
        pmaBtn.Click += (_, _) => OpenPhpMyAdmin();

        var hideBtn = CreateActionButton("Hide to Tray", Color.White, Color.FromArgb(71, 85, 105), 418, 334, 102);
        hideBtn.Click += (_, _) => HideToTray();

        var exitBtn = CreateActionButton("Exit", Color.White, Color.FromArgb(185, 28, 28), 528, 334, 96);
        exitBtn.Click += async (_, _) => await ExitApplicationAsync();

        _statusStripLabel = new Label
        {
            Text = "Ready — closing this window minimizes PHP-Fighter to the system tray.",
            ForeColor = Color.FromArgb(100, 116, 139),
            Location = new Point(16, 380),
            Size = new Size(608, 22),
            AutoEllipsis = true
        };

        Controls.AddRange([header, card, publicBtn, configFolderBtn, pmaBtn, hideBtn, exitBtn, _statusStripLabel]);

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
        int top,
        string name,
        Label badge,
        Label info,
        Button toggleBtn,
        Func<Task> onToggle,
        Action<Button> onConfigClick)
    {
        var row = new Panel
        {
            Location = new Point(14, top),
            Size = new Size(578, 54),
            BackColor = Color.FromArgb(248, 250, 252),
            BorderStyle = BorderStyle.FixedSingle
        };

        var nameLbl = new Label
        {
            Text = name,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            ForeColor = Color.FromArgb(15, 23, 42),
            Location = new Point(12, 8),
            AutoSize = true
        };

        badge.Location = new Point(112, 8);
        info.Location = new Point(12, 30);

        toggleBtn.Location = new Point(406, 12);
        toggleBtn.Click += async (_, _) => await onToggle();

        var cfgBtn = CreateSmallButton("Config ▾");
        cfgBtn.Location = new Point(488, 12);
        cfgBtn.Click += (_, _) => onConfigClick(cfgBtn);

        row.Controls.AddRange([nameLbl, badge, info, toggleBtn, cfgBtn]);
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
        Padding = new Padding(6, 2, 6, 2),
        Font = new Font("Segoe UI", 8f, FontStyle.Bold),
        BackColor = Color.FromArgb(241, 245, 249),
        ForeColor = Color.FromArgb(71, 85, 105)
    };

    private static Button CreateSmallButton(string text) => new()
    {
        Text = text,
        Size = new Size(76, 28),
        FlatStyle = FlatStyle.Flat,
        BackColor = Color.White,
        Cursor = Cursors.Hand
    };

    private static Button CreateActionButton(string text, Color back, Color fore, int x, int y, int width)
    {
        var b = new Button
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(width, 32),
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
