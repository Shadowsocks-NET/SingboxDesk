using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SingboxGui.Services;
using SingboxGui.UiKit;
using SingboxGui.Views.Pages;

namespace SingboxGui.Views;

public class MainWindow : Window
{
    private static readonly (string key, string icon, string zh, string en)[] NavItems =
    {
        ("home", "home", "概览", "Overview"),
        ("profiles", "layers", "配置", "Profiles"),
        ("subscriptions", "globe", "订阅", "Subscriptions"),
        ("rulesets", "rules", "规则集", "Rule sets"),
        ("settings", "settings", "设置", "Settings")
    };

    private readonly AppServices _app;
    private ContentControl _content = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    private StackPanel _navPanel = new() { Spacing = 3 };
    private StackPanel _statusHost = new() { Spacing = 4 };
    private Border? _brandCard;
    private Border? _brandLogo;
    private TextBlock? _brandDefaultLogoText;
    private SeasonalPixelIcon? _brandSeasonalIcon;
    private TextBlock? _brandTitle;
    private Border? _brandSplashBadge;
    private TextBlock? _brandSplashText;
    private SeasonalParticleCanvas? _brandParticles;
    private ScaleTransform _brandSplashScale = new(1, 1);
    private readonly DispatcherTimer _seasonalPulseTimer;
    private readonly DispatcherTimer _seasonalDateTimer;
    private WindowIcon? _defaultIcon;
    private WindowIcon? _defaultTrayIcon;
    private SeasonalKind _activeSeason = SeasonalKind.None;
    private DateTime _lastSeasonalDate = DateTime.Now.Date;
    private int _splashIndex;
    private int _titleTapCount;
    private DateTime _lastTitleTapUtc;
    private bool _secretEggActive;
    private double _pulsePhase;
    private Control? _current;
    private string _currentKey = "home";
    private TrayIcon? _tray;
    private bool _reallyClose;
    private bool _openedOnce;
    private bool _suppressProxy;

    public SeasonalKind ActiveSeason => _activeSeason;
    public int SplashIndex => _splashIndex;
    public bool IsSeasonalAnimationActive =>
        !_reallyClose && IsVisible && WindowState != WindowState.Minimized && _activeSeason != SeasonalKind.None;

    public event Action? SeasonChanged;

    public MainWindow(AppServices app)
    {
        _app = app;
        Title = AppServices.DisplayName;
        Width = 1220;
        Height = 800;
        MinWidth = 860;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Palette.Bg;
        FontFamily = UiFont;
        _defaultIcon = Branding.CreateIcon();
        Icon = _defaultIcon;

        _seasonalPulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _seasonalPulseTimer.Tick += (_, _) =>
        {
            _pulsePhase += 0.14;
            var s = 1.0 + Math.Sin(_pulsePhase) * 0.04;
            _brandSplashScale.ScaleX = s;
            _brandSplashScale.ScaleY = s;
        };

        _seasonalDateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _seasonalDateTimer.Tick += (_, _) => CheckSeasonalDateRollover();
        _seasonalDateTimer.Start();

        BuildShell();
        ApplySeasonalTheme();
        UpdateStatus();
        Navigate("home");

        _app.Core.StateChanged += OnCoreStateChanged;
        _app.Settings.Changed += OnSettingsChanged;
        _app.Profiles.Changed += OnProfilesChanged;
        _app.SeasonalSettingsChanged += OnSeasonalSettingsChanged;
        PropertyChanged += OnWindowPropertyChanged;

        Closing += OnClosing;
        Opened += OnOpened;
        SetupTray();
    }

    private static FontFamily UiFont => Ui.UiFont;

    // ---------------------------------------------------------------- shell

    private void BuildShell()
    {
        // RebuildAll 会重建整个窗口；这些控件不能复用，否则仍挂在旧的可视树上。
        _brandParticles?.Dispose();
        _brandParticles = null;
        _content = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        _navPanel = new StackPanel { Spacing = 3 };
        _statusHost = new StackPanel { Spacing = 4 };

        var root = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("248,*")
        };

        var sidebar = new Border
        {
            Background = Palette.SidebarBg,
            BorderBrush = Palette.CardBorder,
            BorderThickness = new Thickness(0, 0, 1, 0)
        };
        var sidebarGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        sidebarGrid.Children.Add(BuildBrand());
        Grid.SetRow(_navPanel, 1);
        _navPanel.Margin = new Thickness(12, 6, 12, 12);
        sidebarGrid.Children.Add(_navPanel);
        Grid.SetRow(_statusHost, 2);
        _statusHost.Margin = new Thickness(12, 0, 12, 14);
        sidebarGrid.Children.Add(_statusHost);
        sidebar.Child = sidebarGrid;
        root.Children.Add(sidebar);

        var contentBorder = new Border { Background = Palette.Bg };
        contentBorder.Child = _content;
        Grid.SetColumn(contentBorder, 1);
        root.Children.Add(contentBorder);

        Content = root;
        RebuildNav();
    }

    private Control BuildBrand()
    {
        _brandDefaultLogoText = new TextBlock
        {
            Text = "S",
            FontSize = 22,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily("Segoe UI, Inter")
        };
        _brandSeasonalIcon = new SeasonalPixelIcon(28)
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var logoHost = new Grid();
        logoHost.Children.Add(_brandDefaultLogoText);
        logoHost.Children.Add(_brandSeasonalIcon);

        _brandLogo = new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(11),
            Background = Palette.AccentGradient(),
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = logoHost
        };
        _brandLogo.PointerPressed += (_, _) => OnTitleClicked();

        _brandTitle = Ui.T(AppServices.DisplayName, 15.5, Palette.TextPrimary, FontWeight.SemiBold);
        _brandTitle.Cursor = new Cursor(StandardCursorType.Hand);
        _brandTitle.PointerPressed += (_, _) => OnTitleClicked();
        var subtitle = Ui.T(L.T("sing-box 图形客户端 · v", "sing-box GUI · v") + AppServices.Version, 10.5, Palette.TextMuted);
        var textCol = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { _brandTitle, subtitle } };

        _brandSplashText = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeight.Bold,
            FontFamily = UiFont,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        _brandSplashScale = new ScaleTransform(1, 1);
        var splashTransform = new TransformGroup();
        splashTransform.Children.Add(_brandSplashScale);
        splashTransform.Children.Add(new RotateTransform(-2.0));
        _brandSplashBadge = new Border
        {
            Child = _brandSplashText,
            Padding = new Thickness(7, 2),
            CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 0),
            Cursor = new Cursor(StandardCursorType.Hand),
            IsVisible = false,
            RenderTransform = splashTransform,
            RenderTransformOrigin = RelativePoint.Center
        };
        _brandSplashBadge.PointerPressed += (_, _) => CycleSeasonalSplash();

        var inner = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(16, 16, 14, 14),
            Children =
            {
                Ui.Row(11, _brandLogo, textCol),
                _brandSplashBadge
            }
        };

        _brandParticles = new SeasonalParticleCanvas(particleCount: 8);
        var host = new Grid();
        host.Children.Add(_brandParticles);
        host.Children.Add(inner);

        _brandCard = new Border
        {
            Margin = new Thickness(8, 8, 8, 4),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent,
            ClipToBounds = true,
            Child = host
        };
        return _brandCard;
    }

    private void RebuildNav()
    {
        _navPanel.Children.Clear();
        foreach (var (key, icon, zh, en) in NavItems)
        {
            _navPanel.Children.Add(BuildNavItem(key, icon, L.T(zh, en)));
        }
    }

    private Control BuildNavItem(string key, string icon, string label)
    {
        var selected = key == _currentKey;
        var border = new Border
        {
            Height = 42,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 0, 10, 0),
            Background = selected ? Palette.AccentSoft : Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand)
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*,4") };
        grid.Children.Add(Ui.Icon(icon, 17, selected ? Palette.Accent : Palette.TextSecondary));
        var text = Ui.T(label, 13, selected ? Palette.Accent : Palette.TextPrimary, selected ? FontWeight.SemiBold : FontWeight.Normal);
        Grid.SetColumn(text, 1);
        text.Margin = new Thickness(10, 0, 0, 0);
        grid.Children.Add(text);
        if (selected)
        {
            var dot = new Border
            {
                Width = 4,
                Height = 16,
                CornerRadius = new CornerRadius(2),
                Background = Palette.Accent,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(dot, 2);
            grid.Children.Add(dot);
        }
        border.Child = grid;

        border.PointerPressed += (_, _) => Navigate(key);
        border.PointerEntered += (_, _) => { if (key != _currentKey) border.Background = Palette.HoverBg; };
        border.PointerExited += (_, _) => { if (key != _currentKey) border.Background = Brushes.Transparent; };
        return border;
    }

    private void UpdateStatus()
    {
        _statusHost.Children.Clear();
        var state = _app.Core.State;
        var (color, text) = state switch
        {
            CoreState.Running => (Palette.Success, L.T("内核运行中", "Core running")),
            CoreState.Starting => (Palette.Warning, L.T("正在启动…", "Starting…")),
            CoreState.Stopping => (Palette.Warning, L.T("正在停止…", "Stopping…")),
            CoreState.Error => (Palette.Danger, L.T("内核异常", "Core error")),
            _ => (Palette.TextMuted, L.T("内核未运行", "Core stopped"))
        };

        var top = Ui.Row(8, Ui.Dot(color, 8), Ui.T(text, 12.5, Palette.TextPrimary, FontWeight.Medium));
        var sub = Ui.T(
            _app.Core.CoreVersion ?? (_app.Core.CorePath is null ? L.T("未找到内核", "Core not found") : L.T("已找到内核", "Core found")),
            10.5, Palette.TextMuted);
        sub.TextTrimming = TextTrimming.CharacterEllipsis;

        var card = new Border
        {
            Background = Palette.Bg,
            BorderBrush = Palette.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(11, 9),
            Child = new StackPanel { Spacing = 4, Children = { top, sub } }
        };
        _statusHost.Children.Add(card);
    }

    private void OnProfilesChanged() => Dispatcher.UIThread.Post(() =>
    {
        UpdateStatus();
        RebuildTrayMenu();
    });

    // ---------------------------------------------------------------- navigation

    public void Navigate(string key)
    {
        _currentKey = key;
        RebuildNav();

        if (_current is IDisposable disposable) disposable.Dispose();
        _current = key switch
        {
            "profiles" => new ProfilesPage(this),
            "subscriptions" => new SubscriptionsPage(this),
            "rulesets" => new RuleSetsPage(this),
            "settings" => new SettingsPage(this),
            _ => new HomePage(this)
        };
        _content.Content = _current;
    }

    public void RebuildAll()
    {
        if (_current is IDisposable d) d.Dispose();
        _current = null;
        Content = null;
        BuildShell();
        ApplySeasonalTheme();
        UpdateStatus();
        Navigate(_currentKey);
        SetupTray();
        RebuildTrayMenu();
    }

    // ---------------------------------------------------------------- seasonal easter eggs

    private void OnSeasonalSettingsChanged() =>
        Dispatcher.UIThread.Post(() =>
        {
            if (_reallyClose) return;
            _secretEggActive = false;
            ApplySeasonalTheme();
        });

    private void CheckSeasonalDateRollover()
    {
        if (_reallyClose || _secretEggActive)
            return;

        var now = DateTime.Now;
        if (now.Date == _lastSeasonalDate)
            return;

        _lastSeasonalDate = now.Date;
        var resolved = SeasonalTheme.Resolve(now, _app.Settings.Current.SeasonalEasterEgg);
        if (resolved != _activeSeason)
        {
            _splashIndex = 0;
            ApplySeasonalTheme();
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty || e.Property == IsVisibleProperty)
        {
            CheckSeasonalDateRollover();
            SyncSeasonalAnimation();
        }
    }

    private void OnTitleClicked()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastTitleTapUtc).TotalMilliseconds > 1500)
            _titleTapCount = 0;
        _lastTitleTapUtc = now;
        _titleTapCount++;

        if (_titleTapCount < 5)
            return;

        _titleTapCount = 0;
        _secretEggActive = !_secretEggActive;
        _splashIndex = Random.Shared.Next(16);
        ApplySeasonalTheme();
    }

    public void CycleSeasonalSplash()
    {
        if (_activeSeason == SeasonalKind.None)
            return;
        _splashIndex++;
        UpdateSeasonalSplashText();
        SeasonChanged?.Invoke();
    }

    private void ApplySeasonalTheme()
    {
        var now = DateTime.Now;
        _lastSeasonalDate = now.Date;
        var kind = _secretEggActive
            ? SeasonalKind.Secret
            : SeasonalTheme.Resolve(now, _app.Settings.Current.SeasonalEasterEgg);

        _activeSeason = kind;
        var isDark = Palette.IsDark;

        if (_brandSeasonalIcon is not null) _brandSeasonalIcon.Kind = kind;
        if (_brandDefaultLogoText is not null) _brandDefaultLogoText.IsVisible = kind == SeasonalKind.None;

        if (kind == SeasonalKind.None)
        {
            if (_brandCard is not null)
            {
                _brandCard.Background = Brushes.Transparent;
                _brandCard.BorderBrush = Brushes.Transparent;
            }
            if (_brandLogo is not null)
                _brandLogo.Background = Palette.AccentGradient();
            if (_brandSplashBadge is not null)
                _brandSplashBadge.IsVisible = false;
            if (_brandTitle is not null)
                _brandTitle.Text = AppServices.DisplayName;
            _brandParticles?.Configure(SeasonalKind.None, isDark);
            ApplySeasonalIcons(SeasonalKind.None);
            SyncSeasonalAnimation();
            SeasonChanged?.Invoke();
            return;
        }

        var palette = SeasonalTheme.GetPalette(kind);
        var bgStart = Color.Parse(isDark ? palette.DarkBgStart : palette.LightBgStart);
        var bgEnd = Color.Parse(isDark ? palette.DarkBgEnd : palette.LightBgEnd);
        var borderColor = Color.Parse(isDark ? palette.DarkBorder : palette.LightBorder);
        var splashColor = Color.Parse(isDark ? palette.DarkSplash : palette.LightSplash);

        if (_brandCard is not null)
        {
            _brandCard.Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(bgStart, 0),
                    new GradientStop(bgEnd, 1),
                ],
            };
            _brandCard.BorderBrush = new SolidColorBrush(borderColor);
        }
        if (_brandLogo is not null)
            _brandLogo.Background = new SolidColorBrush(Color.FromArgb(isDark ? (byte)64 : (byte)200, bgEnd.R, bgEnd.G, bgEnd.B));

        if (_brandSplashText is not null)
            _brandSplashText.Foreground = new SolidColorBrush(splashColor);
        if (_brandSplashBadge is not null)
        {
            _brandSplashBadge.Background = new SolidColorBrush(Color.FromArgb(isDark ? (byte)56 : (byte)42, splashColor.R, splashColor.G, splashColor.B));
            _brandSplashBadge.BorderBrush = new SolidColorBrush(Color.FromArgb(isDark ? (byte)110 : (byte)90, splashColor.R, splashColor.G, splashColor.B));
            _brandSplashBadge.IsVisible = true;
        }

        if (_brandTitle is not null)
            _brandTitle.Text = SeasonalTheme.FormatTitleForEasterEgg(AppServices.DisplayName, kind, _splashIndex);

        UpdateSeasonalSplashText();
        _brandParticles?.Configure(kind, isDark);
        ApplySeasonalIcons(kind);
        SyncSeasonalAnimation();
        SeasonChanged?.Invoke();
    }

    private void UpdateSeasonalSplashText()
    {
        if (_activeSeason == SeasonalKind.None)
            return;
        if (_brandSplashText is not null)
            _brandSplashText.Text = SeasonalTheme.PickSplash(_activeSeason, L.IsChinese, _splashIndex);
        if (_brandSplashBadge is not null)
        {
            var seasonName = SeasonalTheme.DisplayName(_activeSeason);
            var tip = seasonName.Length > 0
                ? $"{seasonName} · {SeasonalTheme.ClickHint}"
                : SeasonalTheme.ClickHint;
            ToolTip.SetTip(_brandSplashBadge, tip);
        }
        if (_activeSeason == SeasonalKind.Secret && _brandTitle is not null)
            _brandTitle.Text = SeasonalTheme.FormatTitleForEasterEgg(AppServices.DisplayName, _activeSeason, _splashIndex);
    }

    private void ApplySeasonalIcons(SeasonalKind kind)
    {
        try
        {
            var windowIcon = kind == SeasonalKind.None
                ? _defaultIcon
                : SeasonalIconFactory.GetWindowIcon(kind) ?? _defaultIcon;
            if (windowIcon is not null)
                Icon = windowIcon;
        }
        catch (Exception ex)
        {
            Log.Warn($"切换窗口节日图标失败：{ex.Message}");
        }

        if (_tray is not null)
        {
            var trayIcon = kind == SeasonalKind.None
                ? _defaultTrayIcon
                : SeasonalIconFactory.GetWindowIcon(kind) ?? _defaultTrayIcon;
            if (trayIcon is not null)
                _tray.Icon = trayIcon;
            _tray.ToolTipText = BuildTrayToolTip();
        }
    }

    private string BuildTrayToolTip()
    {
        var seasonName = SeasonalTheme.DisplayName(_activeSeason);
        return seasonName.Length > 0
            ? $"{AppServices.DisplayName} · {seasonName}"
            : AppServices.DisplayName;
    }

    private void SyncSeasonalAnimation()
    {
        var active = IsSeasonalAnimationActive;
        _brandParticles?.SetHostActive(active);
        if (active)
        {
            _seasonalPulseTimer.Start();
        }
        else
        {
            _seasonalPulseTimer.Stop();
            _brandSplashScale.ScaleX = 1;
            _brandSplashScale.ScaleY = 1;
        }
    }

    // ---------------------------------------------------------------- lifecycle

    private void OnOpened(object? sender, EventArgs e)
    {
        if (_openedOnce) return;
        _openedOnce = true;

        var minimized = App.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)) ||
                        _app.Settings.Current.StartMinimized;
        if (minimized && _app.Settings.Current.TrayEnabled) Hide();

        if (_app.Settings.Current.AutoConnect && _app.Core.State == CoreState.Stopped)
        {
            Dispatcher.UIThread.Post(async () =>
            {
                try { await StartCurrentAsync(); }
                catch (Exception ex) { Log.Error($"自动连接失败：{ex}"); }
            });
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        var allowTray = e.CloseReason is not (WindowCloseReason.OSShutdown or WindowCloseReason.ApplicationShutdown);
        if (!_reallyClose && allowTray && _app.Settings.Current.CloseToTray && _app.Settings.Current.TrayEnabled)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        Shutdown();
    }

    public void Shutdown()
    {
        if (_reallyClose) return;
        _reallyClose = true;
        _app.Core.StateChanged -= OnCoreStateChanged;
        _app.Settings.Changed -= OnSettingsChanged;
        _app.Profiles.Changed -= OnProfilesChanged;
        _app.SeasonalSettingsChanged -= OnSeasonalSettingsChanged;
        PropertyChanged -= OnWindowPropertyChanged;
        _seasonalPulseTimer.Stop();
        _seasonalDateTimer.Stop();
        _brandParticles?.Dispose();
        _brandParticles = null;
        if (_current is IDisposable disposable)
        {
            try { disposable.Dispose(); } catch { }
            _current = null;
        }
        try { _tray?.Dispose(); TrayIcon.SetIcons(Application.Current!, new TrayIcons()); } catch { }
        if (_app.Settings.Current.SystemProxy) SystemProxyService.Disable();
        _app.Settings.Flush();
        _app.Dispose();
        Log.Shutdown();
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
        else
            Close();
    }

    public void ShowMain()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    // ---------------------------------------------------------------- core / proxy

    private void EnsureVisibleForDialog()
    {
        if (!IsVisible || WindowState == WindowState.Minimized)
            ShowMain();
    }

    public async Task StartCurrentAsync(bool? useTun = null)
    {
        var profile = _app.CurrentProfile;
        if (profile is null)
        {
            EnsureVisibleForDialog();
            await Dialogs.MessageAsync(this, L.T("没有配置", "No profile"), L.T("请先在“配置”页创建一个配置。", "Create a profile first."), true);
            return;
        }

        var tun = useTun ?? _app.Settings.Current.EnableTun;
        if (tun && !AdminHelper.IsElevated())
        {
            EnsureVisibleForDialog();
            if (OperatingSystem.IsWindows())
            {
                var elevate = await Dialogs.ConfirmAsync(this, L.T("需要管理员权限", "Administrator required"),
                    L.T("TUN 模式需要管理员权限。是否以管理员身份重启？", "TUN requires administrator rights. Restart elevated?"),
                    L.T("重启", "Restart"), false);
                if (elevate && AdminHelper.RestartElevated(Array.Empty<string>())) Shutdown();
            }
            else
            {
                await Dialogs.MessageAsync(this, L.T("需要 root 权限", "Root privileges required"),
                    L.T("TUN 模式需要 root 权限，请使用 sudo 启动应用。", "TUN requires root privileges. Please launch the app with sudo."),
                    true);
            }
            return;
        }

        _app.Settings.Update(s => s.LastProfileId = profile.Id);
        try
        {
            await _app.Core.StartAsync(profile.Id, tun);
            ApplySystemProxy();
        }
        catch (Exception ex)
        {
            EnsureVisibleForDialog();
            await Dialogs.MessageAsync(this, L.T("启动失败", "Failed to start"), ex.Message, true);
        }
    }

    public async Task StopCurrentAsync()
    {
        await _app.Core.StopAsync();
        if (_app.Settings.Current.SystemProxy) SystemProxyService.Disable();
    }

    public void ApplySystemProxy()
    {
        if (_suppressProxy) return;
        if (_app.Core.State != CoreState.Running)
        {
            if (_app.Settings.Current.SystemProxy) SystemProxyService.Disable();
            return;
        }

        if (_app.Settings.Current.SystemProxy)
        {
            var port = _app.GetMixedPort(_app.Core.RunningProfileId);
            var host = _app.Settings.Current.AllowLan ? "0.0.0.0" : "127.0.0.1";
            if (host == "0.0.0.0") host = "127.0.0.1";
            var (ok, message) = SystemProxyService.Enable(host, port);
            if (!ok)
            {
                Log.Warn(message);
                _suppressProxy = true;
                try { _app.Settings.Update(s => s.SystemProxy = false); }
                finally { _suppressProxy = false; }
            }
        }
        else
        {
            SystemProxyService.Disable();
        }
    }

    public void SetSystemProxy(bool enabled)
    {
        _suppressProxy = true;
        try { _app.Settings.Update(s => s.SystemProxy = enabled); }
        finally { _suppressProxy = false; }
        ApplySystemProxy();
    }

    private void OnSettingsChanged()
    {
        var suppressProxy = _suppressProxy;
        Dispatcher.UIThread.Post(() =>
        {
            if (!suppressProxy) ApplySystemProxy();
            UpdateStatus();
            RebuildTrayMenu();
        });
    }

    private void OnCoreStateChanged(CoreState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            UpdateStatus();
            RebuildTrayMenu();

            if (state == CoreState.Running)
            {
                var profile = _app.Core.RunningProfileId ?? _app.CurrentProfile?.Id;
                try
                {
                    if (profile is not null)
                    {
                        var config = ConfigFactory.BuildRuntimeConfig(_app.Profiles.ReadConfig(profile), _app.Settings.Current);
                        var (host, port, secret) = ConfigFactory.ReadClashApi(config, _app.Settings.Current);
                        _app.Clash.Configure(host, port, secret);
                    }
                }
                catch { }
                _app.Clash.StartTraffic();
                ApplySystemProxy();
            }
            else if (state is CoreState.Stopped or CoreState.Error)
            {
                _app.Clash.StopTraffic();
                if (_app.Settings.Current.SystemProxy) SystemProxyService.Disable();
            }
            RebuildTrayMenu();
        });
    }

    // ---------------------------------------------------------------- tray

    private void SetupTray()
    {
        if (!_app.Settings.Current.TrayEnabled)
        {
            RemoveTray();
            return;
        }
        if (_tray is not null) return;

        if (_defaultTrayIcon is null)
        {
            using var stream = Branding.IconStream();
            if (stream is null) return;
            _defaultTrayIcon = new WindowIcon(stream);
        }
        var initialIcon = _activeSeason == SeasonalKind.None
            ? _defaultTrayIcon
            : SeasonalIconFactory.GetWindowIcon(_activeSeason) ?? _defaultTrayIcon;
        _tray = new TrayIcon
        {
            Icon = initialIcon,
            ToolTipText = BuildTrayToolTip(),
            IsVisible = true
        };
        _tray.Clicked += (_, _) => ShowMain();
        RebuildTrayMenu();
        try
        {
            TrayIcon.SetIcons(Application.Current!, new TrayIcons { _tray });
        }
        catch (Exception ex)
        {
            Log.Warn($"创建托盘图标失败：{ex.Message}");
        }
    }

    private void RemoveTray()
    {
        try { _tray?.Dispose(); } catch { }
        _tray = null;
        try { TrayIcon.SetIcons(Application.Current!, new TrayIcons()); } catch { }
    }

    /// <summary>设置页切换托盘开关后调用。</summary>
    public void RefreshTray()
    {
        if (_app.Settings.Current.TrayEnabled) SetupTray();
        else RemoveTray();
    }

    private void RebuildTrayMenu()
    {
        if (_tray is null) return;
        var menu = new NativeMenu();

        var show = new NativeMenuItem(L.T("显示主窗口", "Show window"));
        show.Click += (_, _) => ShowMain();
        menu.Add(show);
        menu.Add(new NativeMenuItemSeparator());

        if (_app.Core.State == CoreState.Running)
        {
            var stop = new NativeMenuItem(L.T("断开连接", "Disconnect"));
            stop.Click += (_, _) => Dispatcher.UIThread.Post(async () =>
            {
                try { await StopCurrentAsync(); } catch (Exception ex) { Log.Error($"托盘断开失败：{ex}"); }
            });
            menu.Add(stop);
        }
        else
        {
            var start = new NativeMenuItem(L.T("连接", "Connect"));
            start.Click += (_, _) => Dispatcher.UIThread.Post(async () =>
            {
                try { await StartCurrentAsync(); } catch (Exception ex) { Log.Error($"托盘连接失败：{ex}"); }
            });
            menu.Add(start);
        }

        var proxy = new NativeMenuItem(
            L.T("系统代理：", "System proxy: ") + (_app.Settings.Current.SystemProxy ? L.T("开", "on") : L.T("关", "off")));
        proxy.Click += (_, _) => Dispatcher.UIThread.Post(() => SetSystemProxy(!_app.Settings.Current.SystemProxy));
        menu.Add(proxy);
        menu.Add(new NativeMenuItemSeparator());

        var exit = new NativeMenuItem(L.T("退出", "Exit"));
        exit.Click += (_, _) => Dispatcher.UIThread.Post(Shutdown);
        menu.Add(exit);

        _tray.Menu = menu;
    }
}
