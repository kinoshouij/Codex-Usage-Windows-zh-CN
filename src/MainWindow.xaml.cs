using Microsoft.Win32;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace CodexUsage;
public partial class MainWindow : Window
{
    private readonly Storage storage;
    private readonly CodexApi api;
    private readonly bool demo;
    private readonly string? smokeOutput;
    private readonly Forms.NotifyIcon tray = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? login;
    private Settings settings = new();
    private Usage? usage;
    private bool busy, signedIn, expanded, dragging, closing, pendingReset, recovery;
    private Point? dragStart;
    private DateTimeOffset lastAttempt;
    private string? error;
    private string? trayPercent;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public MainWindow(Storage storage, bool demo, string? smokeOutput)
    {
        this.storage = storage; this.demo = demo; this.smokeOutput = smokeOutput;
        api = new(storage);
        InitializeComponent();
        SizeChanged += (_, _) => { if (IsLoaded && double.IsFinite(Left) && double.IsFinite(Top)) Dispatcher.BeginInvoke(KeepVisible); };
        try { settings = storage.Read<Settings>("settings.json") ?? new(); var session = storage.LoadSession(); signedIn = session != null; if (session != null) { usage = storage.Read<Usage>("usage.json"); pendingReset = storage.HasPendingReset(session.AccountId); } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or CryptographicException) { error = "无法读取保存的数据，请退出登录后重新登录。"; recovery = true; }
        FullscreenCheck.IsChecked=settings.YieldFullscreen;
        Swatches();
        screenTimer.Tick += (_,_) => UpdatePin();
        IsVisibleChanged += (_,_) => UpdatePin();
        Topmost = settings.Pinned; PinnedCheck.IsChecked = settings.Pinned;
        NotifyCheck.IsChecked = settings.Notify;
        IntervalBox.SelectedIndex = ClampIntervalIndex(settings.RefreshMinutes);
        using (var key = Registry.CurrentUser.OpenSubKey(RunKey)) StartupCheck.IsChecked = key?.GetValue("CodexUsage") != null;
        ApplyTheme();
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("显示或隐藏", null, (_, _) => { if (IsVisible) Hide(); else ShowPanel(); });
        menu.Items.Add("立即刷新", null, async (_, _) => await Refresh("manual"));
        menu.Items.Add("移到任务栏旁", null, (_, _) => { Dock(); Show(); SaveSettings(); });
        menu.Items.Add("退出", null, (_, _) => Close());
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) { if (IsVisible && expanded) { SetExpanded(false); } else ShowPanel(); } };
        tray.BalloonTipClicked += (_, _) => ShowPanel();
        UpdateTray("—"); tray.Visible = true;
        var context = new ContextMenu();
        void Item(string label, Action action) { var item = new MenuItem { Header = label }; item.Click += (_, _) => action(); context.Items.Add(item); }
        Item("刷新", async () => await Refresh("manual")); Item("移到任务栏旁", () => { Dock(); SaveSettings(); }); Item("隐藏到托盘", Hide); Item("退出", Close);
        Handle.ContextMenu = context;
        Loaded += OnLoaded;
        timer.Tick += async (_, _) => { Render(); if (DateTimeOffset.UtcNow - lastAttempt >= TimeSpan.FromMinutes(settings.RefreshMinutes)) await Refresh("timer"); };
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        Closed += (_, _) => {
            closing = true; lifetime.Cancel(); login?.Cancel(); timer.Stop(); screenTimer.Stop();
            SystemEvents.SessionSwitch -= OnSessionSwitch; SystemEvents.PowerModeChanged -= OnPowerChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged; NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
            tray.Visible = false; tray.Icon?.Dispose(); tray.Dispose();
            try { SaveSettings(); } catch (IOException) { /* No credentials or usage are modified during shutdown. */ }
            lifetime.Dispose();
        };
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Wait until WPF finishes creating the native window before resizing it.
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        if (settings.Left is double x && settings.Top is double y && double.IsFinite(x) && double.IsFinite(y)) { Left = x; Top = y; KeepVisible(); } else Dock();
        if (demo && smokeOutput == null) { usage = DemoUsage(); signedIn = true; }
        Render();
        if (!signedIn) SetExpanded(true);
        if (smokeOutput != null) { await RunSmoke(); return; }
        timer.Start();
        await Refresh("startup");
    }
    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionUnlock) QueueRefresh("unlock"); }
    private void OnPowerChanged(object sender, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) QueueRefresh("resume"); }
    private void OnNetworkChanged(object? sender, NetworkAvailabilityEventArgs e) { if (e.IsAvailable) QueueRefresh("network-restored"); }
    private void OnDisplayChanged(object? sender, EventArgs e) { if (!closing) Dispatcher.BeginInvoke(KeepVisible); }
    private void QueueRefresh(string trigger) { if (!closing) Dispatcher.BeginInvoke(async () => await Refresh(trigger)); }
    private void Dock() { if(expanded)SetExpanded(false); Left = SystemParameters.WorkArea.Right - Width - 18; Top = SystemParameters.WorkArea.Bottom - ActualHeight - 12; }
    private void KeepVisible()
    {
        // WPF coordinates are device independent; screen coordinates are physical pixels.
        var dpi = VisualTreeHelper.GetDpi(this);
        var screen = Forms.Screen.FromPoint(new Drawing.Point((int)(Left * dpi.DpiScaleX), (int)(Top * dpi.DpiScaleY)));
        var area = screen.WorkingArea;
        var left = area.Left / dpi.DpiScaleX; var top = area.Top / dpi.DpiScaleY;
        Left = Math.Clamp(Left, left, Math.Max(left, area.Right / dpi.DpiScaleX - ActualWidth));
        Top = Math.Clamp(Top, top, Math.Max(top, area.Bottom / dpi.DpiScaleY - ActualHeight));
    }
    public void ShowPanel() { Show(); SetExpanded(true); Activate(); }
    private void SetExpanded(bool value)
    {
        if (value && !expanded) compactPosition = new Point(Left,Top);
        var anchor = compactPosition ?? new Point(Left,Top);
        expanded = value; Details.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        Width = value ? 320 : 174;
        Mini.Visibility=value?Visibility.Collapsed:Visibility.Visible;
        PanelTitle.Visibility=Details.Visibility;
        if(!value){ Preferences.Visibility=Visibility.Collapsed; SettingsToggle.Content="外观与设置"; Details.ScrollToTop(); }
        Details.MaxHeight = Math.Max(150, Math.Min(650, SystemParameters.WorkArea.Height - 80));
        if (value) Render(); else LimitCards.Children.Clear();
        UpdateLayout();
        Left = anchor.X; Top = anchor.Y;
        if(!value)compactPosition=null;
        KeepVisible();
        // 收起后保留桌面胶囊，隐藏由托盘菜单控制。
    }
    private void SaveSettings()
    {
        // Persist the compact position even if the details panel is open.
        var p=compactPosition??new Point(Left,Top);
        settings = settings with { Left=p.X, Top=p.Y };
        storage.Save("settings.json", settings);
    }
    private void HandleDown(object sender, MouseButtonEventArgs e) { dragStart = e.GetPosition(this); dragging = false; Handle.Focus(); }
    private void HandleMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (dragStart is not Point start || e.LeftButton != MouseButtonState.Pressed || dragging) return;
        var now = e.GetPosition(this);
        if (Math.Abs(start.X - now.X) + Math.Abs(start.Y - now.Y) < 5) return;
        dragging = true; DragMove(); dragStart = null; KeepVisible(); if(expanded)compactPosition=new Point(Left,Top); TrySaveSettings();
    }
    private void HandleUp(object sender, MouseButtonEventArgs e) { if (!dragging) SetExpanded(!expanded); dragStart = null; }
    private void HandleKey(object sender, System.Windows.Input.KeyEventArgs e) { if (e.Key is Key.Enter or Key.Space) { SetExpanded(!expanded); e.Handled = true; } }
    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e) { base.OnKeyDown(e); if (e.Key == Key.Escape) SetExpanded(false); }
    private void PinChanged(object sender, RoutedEventArgs e) { settings=settings with{Pinned=PinnedCheck.IsChecked==true,YieldFullscreen=FullscreenCheck.IsChecked==true}; UpdatePin(); TrySaveSettings(); }
    private void NotifyChanged(object sender, RoutedEventArgs e) { settings = settings with { Notify = NotifyCheck.IsChecked == true }; TrySaveSettings(); }
    private void IntervalChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // The constructor preselects the saved interval before the window has coordinates; saving then would persist NaN.
        if (!IsLoaded) return;
        if (IntervalBox.SelectedItem is System.Windows.Controls.ComboBoxItem item && item.Tag is string tag && int.TryParse(tag, out var minutes))
        {
            settings = settings with { RefreshMinutes = minutes };
            TrySaveSettings();
        }
    }
    private static int ClampIntervalIndex(int minutes) => minutes switch { <= 1 => 0, <= 3 => 1, <= 5 => 2, <= 10 => 3, <= 15 => 4, <= 30 => 5, _ => 6 };
    private void TrySaveSettings() { try { SaveSettings(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { StatusLabel.Text = "无法保存偏好设置。"; } }
    private void StartupChanged(object sender, RoutedEventArgs e)
    {
        if (demo) { StartupCheck.IsChecked = false; return; }
        try {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (StartupCheck.IsChecked == true) key.SetValue("CodexUsage", "\"" + Environment.ProcessPath + "\""); else key.DeleteValue("CodexUsage", false);
        } catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { StartupCheck.IsChecked = false; StatusLabel.Text = "Windows 不允许更改开机启动设置。"; }
    }
    private void HideClick(object sender, RoutedEventArgs e) { SetExpanded(false); Hide(); }
    private void ExitClick(object sender, RoutedEventArgs e) => Close();
    private async void RefreshClick(object sender, RoutedEventArgs e) => await Refresh("manual");
    private async Task Refresh(string trigger)
    {
        if (busy) { if (signedIn && !demo && !closing) storage.Log.RecordSkipped(trigger, "busy"); return; }
        if (!signedIn || demo || closing) return;
        busy = true; lastAttempt = DateTimeOffset.UtcNow; Render();
        try { await FetchAndRender(trigger); }
        catch (Exception e) { error = FriendlyError(e); }
        finally { busy = false; if (!closing) Render(); }
    }
    private async Task FetchAndRender(string trigger, bool manualReset = false)
    {
        var started = Stopwatch.GetTimestamp();
        var previous = usage;
        Usage? next = null;
        List<string> reminders;
        try {
            next = await api.Fetch(lifetime.Token);
            reminders = Usage.Reminders(previous, next, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), manualReset);
            storage.Save("usage.json", next);
        } catch (Exception e) {
            storage.Log.RecordFetch(trigger, Stopwatch.GetElapsedTime(started), previous, next, e);
            throw;
        }
        var updated = next!;

        usage = updated; error = null;
        storage.Log.RecordFetch(trigger, Stopwatch.GetElapsedTime(started), previous, updated, null);
        if (settings.Notify && reminders.Count > 0 && !manualReset)
            tray.ShowBalloonTip(5000, "Codex 额度提醒", string.Join("\n", reminders), Forms.ToolTipIcon.Info);
    }
    private static string FriendlyError(Exception e) => e switch {
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "登录已失效，请退出后重新登录。",
        HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "请求过于频繁，请稍后再试。",
        HttpRequestException { StatusCode: not null } h => $"服务返回 HTTP {(int)h.StatusCode!}，请稍后再试。",
        HttpRequestException => "网络或服务不可用，当前显示上次获取的数据。",
        OperationCanceledException => "请求已取消或超时，请重试。",
        CryptographicException => "Windows 无法解密登录凭据，请退出后重新登录。",
        IOException or UnauthorizedAccessException => "无法保存本地数据，请检查磁盘空间和权限。",
        FormatException or JsonException or InvalidOperationException => "服务响应异常，请刷新或重新登录。",
        _ => "操作失败，请重试。"
    };
    private void Render()
    {
        if (closing) return;
        var selected = usage?.Windows.ElementAtOrDefault(Math.Clamp(settings.WindowIndex, 0, Math.Max(0, usage.Windows.Count - 1)));
        var stale = usage != null && (error != null || DateTimeOffset.UtcNow - usage.FetchedAt > TimeSpan.FromMinutes(Math.Max(16, settings.RefreshMinutes + 1)));
        Percent.Text = selected == null ? signedIn ? "—" : "登录" : $"{selected.Remaining}%";
        DrawMini(selected,stale);
        Handle.ToolTip = selected == null ? "点击使用 ChatGPT 登录" : $"{selected.Name}：剩余 {selected.Remaining}%\n{(stale ? "数据已过期 · " : "")}{error ?? "点击查看详情，拖动可移动"}";
        UpdateTray(selected == null ? "—" : stale ? "!" : selected.Remaining.ToString());
        tray.Text = selected == null ? "Codex 额度 · 请登录" : $"Codex · 剩余 {selected.Remaining}% · {Usage.Countdown(selected.ResetAt, DateTimeOffset.UtcNow)}{(stale ? " · 数据已过期" : "")}";
        if (!expanded) return;
        PlanLabel.Text = demo ? "演示数据" : usage?.Plan.ToUpperInvariant() ?? "";
        StatusLabel.Text = error ?? (login != null ? "等待浏览器授权…" : busy ? "正在刷新…" : usage != null ? $"{(stale ? "数据已过期 · " : "")}更新于 {usage.FetchedAt.LocalDateTime:MM月dd日 HH:mm}" : "请使用 ChatGPT 账号登录以查看额度。");
        if (signedIn) AccountLabel.Text = demo ? "预览模式 · 未连接账号" : "已连接 ChatGPT";
        CreditsLabel.Text = usage == null ? "" : $"可用重置次数：{usage.Resets}" + (usage.ResetExpiry is long expiry ? $" · 最近到期时间 {DateTimeOffset.FromUnixTimeSeconds(expiry).LocalDateTime:g}" : "") + (usage.Balance == null ? "" : $" · 点数余额：{usage.Balance}");
        SignInButton.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        SignInButton.IsEnabled = !busy;
        foreach (var b in new[] { RefreshButton, ResetButton, SignOutButton }) { b.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed; b.IsEnabled = !busy && !demo; }
        SignOutButton.Visibility = signedIn || recovery ? Visibility.Visible : Visibility.Collapsed;
        ResetButton.IsEnabled = !busy && !demo && (usage?.Resets > 0 || pendingReset);
        ResetButton.Content = pendingReset ? "重试重置" : "使用重置次数";
        LimitCards.Children.Clear();
        if (usage == null) return;
        for (int i = 0; i < usage.Windows.Count; i++)
        {
            var index = i; var w = usage.Windows[i];
            var panel=QuotaRow(w,w==selected);
            var button=new Button{Content=panel,HorizontalContentAlignment=HorizontalAlignment.Stretch,Margin=new Thickness(0,0,0,6),Padding=new Thickness(12,10,12,10),Background=Brush(w==selected?"#212226":"#131317"),BorderThickness=new Thickness(0),ToolTip=w.ResetAt is long at?$"{w.Name} · {DateTimeOffset.FromUnixTimeSeconds(at).LocalDateTime:MM月dd日 HH:mm} 重置，点击常驻":w.Name};
            button.Click += (_, _) => { settings = settings with { WindowIndex = index }; TrySaveSettings(); Render(); };
            System.Windows.Automation.AutomationProperties.SetName(button, $"{w.Name}，剩余 {w.Remaining}%，点击在悬浮窗中显示");
            LimitCards.Children.Add(button);
        }
    }
    private async void SignIn(object sender, RoutedEventArgs e)
    {
        if (busy || demo) return;
        busy = true; error = null; login = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token); Render();
        try {
            var code = await api.StartLogin(login.Token);
            DeviceCodeText.Text = code.Code; LoginPanel.Visibility = Visibility.Visible;
            StatusLabel.Text = "等待浏览器授权…";
            OpenBrowser();
            await api.FinishLogin(code, login.Token);
            signedIn = true; recovery = false; pendingReset = false; usage = null; await FetchAndRender("sign-in");
        } catch (Exception ex) { error = FriendlyError(ex); }
        finally { login.Dispose(); login = null; busy = false; LoginPanel.Visibility = Visibility.Collapsed; DeviceCodeText.Clear(); if (!closing) Render(); }
    }
    private void OpenBrowser() { try { Process.Start(new ProcessStartInfo("https://auth.openai.com/codex/device") { UseShellExecute = true }); } catch { StatusLabel.Text = "请用浏览器打开 https://auth.openai.com/codex/device"; } }
    private void OpenLoginBrowser(object sender, RoutedEventArgs e) => OpenBrowser();
    private void CopyCode(object sender, RoutedEventArgs e) { try { System.Windows.Clipboard.SetText(DeviceCodeText.Text); } catch (COMException) { StatusLabel.Text = "剪贴板正忙，请手动选择并复制验证码。"; } }
    private void CancelLogin(object sender, RoutedEventArgs e) => login?.Cancel();
    private void SignOut(object sender, RoutedEventArgs e)
    {
        if (busy || demo) return;
        try { storage.ClearSession(); signedIn = false; recovery = false; pendingReset = false; usage = null; error = null; AccountLabel.Text = "随时查看剩余额度和重置倒计时"; }
        catch (Exception ex) { error = FriendlyError(ex); }
        Render();
    }
    private async void ResetClick(object sender, RoutedEventArgs e)
    {
        if (busy || !signedIn || demo) return;
        busy = true; Render();
        try {
            await FetchAndRender("reset-precheck"); Render();
            if (usage!.Resets < 1 && !pendingReset) { error = "没有可用的重置次数。"; return; }
            var message = pendingReset ? "是否用原请求编号重试？如果此前已重置成功，不会重复扣除次数。" : "确定消耗 1 次重置机会，重置所有符合条件的额度吗？";
            if (System.Windows.MessageBox.Show(this, message, "确认重置额度", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            pendingReset = true;
            var result = await api.ConsumeReset(lifetime.Token);
            pendingReset = false;
            error = null;
            System.Windows.MessageBox.Show(this, result switch { "reset" => "额度已重置。", "already_redeemed" => "该请求已处理，未重复扣除次数。", "no_credit" => "没有可用的重置次数。", _ => "当前没有需要重置的额度。" }, "Codex 额度");
            await FetchAndRender("reset-postcheck", result is "reset" or "already_redeemed");
        } catch (Exception ex) { error = FriendlyError(ex) + "如已发送重置请求，可用原请求编号重试。"; }
        finally { busy = false; if (!closing) Render(); }
    }
    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
    private void ApplyTheme()
    {
        Resources["SurfaceBrush"]=Brush("#070709"); Resources["TextBrush"]=Brush("#F7F7FA");
        Resources["MutedBrush"]=Brush("#ADB0BA"); Resources["LineBrush"]=Brush("#28282E");
        Resources["CardBrush"]=Brush("#1B1B20"); Resources["AccentBrush"]=Brush("#65E6B4");
    }
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    private void UpdateTray(string text)
    {
        if (trayPercent == text) return;
        using var bitmap = new Drawing.Bitmap(32, 32);
        using (var g = Drawing.Graphics.FromImage(bitmap)) {
            g.Clear(Drawing.Color.FromArgb(20, 30, 28)); g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var family = new Drawing.FontFamily("Segoe UI");
            using var glyphs = new Drawing.Drawing2D.GraphicsPath();
            glyphs.AddString(text, family, (int)Drawing.FontStyle.Bold, 32, Drawing.PointF.Empty, Drawing.StringFormat.GenericTypographic);
            var bounds = glyphs.GetBounds();
            var height = text == "—" ? 5f : 28f;
            var width = Math.Min(30f, bounds.Width * height / bounds.Height);
            using var transform = new Drawing.Drawing2D.Matrix(width / bounds.Width, 0, 0, height / bounds.Height,
                (32 - width) / 2 - bounds.X * width / bounds.Width, (32 - height) / 2 - bounds.Y * height / bounds.Height);
            glyphs.Transform(transform);
            using var brush = new Drawing.SolidBrush(Drawing.Color.FromArgb(226, 255, 245));
            g.FillPath(brush, glyphs);
        }
        var handle = bitmap.GetHicon();
        try { using var borrowed = Drawing.Icon.FromHandle(handle); var previous = tray.Icon; tray.Icon = (Drawing.Icon)borrowed.Clone(); previous?.Dispose(); }
        finally { DestroyIcon(handle); }
        trayPercent = text;
    }
    private static Usage DemoUsage()
    {
        var now = DateTimeOffset.UtcNow;
        return new("pro", new() { new("Codex · 5 小时", 86, now.AddHours(2).AddMinutes(15).ToUnixTimeSeconds(), 18000), new("Codex · 每周", 74, now.AddDays(5).AddHours(11).ToUnixTimeSeconds(), 604800), new("Spark · 每周", 62, now.AddDays(3).ToUnixTimeSeconds(), 604800) }, 2, "0", now);
    }
    private async Task RunSmoke()
    {
        try {
            Directory.CreateDirectory(smokeOutput!);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (ActualWidth != 320 || Details.Visibility != Visibility.Visible) throw new Exception($"Initial sign-in panel is clipped: {ActualWidth}");
            Capture("login.png");
            usage = DemoUsage(); signedIn = true;
            UpdateTray("84");
            using (var iconBitmap = tray.Icon!.ToBitmap()) {
                var top = iconBitmap.Height; var bottom = -1;
                for (var y = 0; y < iconBitmap.Height; y++) for (var x = 0; x < iconBitmap.Width; x++) {
                    var pixel = iconBitmap.GetPixel(x, y);
                    if (pixel.R > 150 && pixel.G > 150 && pixel.B > 150) { top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
                }
                if (bottom - top + 1 < 26) throw new Exception($"Tray digits too small: {bottom - top + 1}px");
                iconBitmap.Save(Path.Combine(smokeOutput!, "tray-84.png"));
            }
            SetExpanded(false); Render(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (Percent.Text != "86%" || Width != 174 || Details.Visibility != Visibility.Collapsed || !tray.Visible) throw new Exception("Compact view / tray");
            Capture("compact.png");
            if (!IsVisible || LimitCards.Children.Count != 0 || !Countdown.Text.Contains(":")) throw new Exception("常驻胶囊或中文倒计时异常");
            SetExpanded(true); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            if (LimitCards.Children.Count != 3 || Width != 320 || Details.Visibility != Visibility.Visible) throw new Exception("Details");
            Capture("expanded.png");
            ToggleSettings(this,new()); UpdateLayout(); Capture("settings.png");
            SetExpanded(false);
            Left=SystemParameters.WorkArea.Left+40; Top=SystemParameters.WorkArea.Top+10;
            var original=new Point(Left,Top);
            for(int k=0;k<3;k++){
                SetExpanded(true); ToggleSettings(this,new()); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                SaveSettings(); SetExpanded(false); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                if(Math.Abs(Left-original.X)>1||Math.Abs(Top-original.Y)>1||Math.Abs(settings.Top!.Value-original.Y)>1)throw new Exception("位置漂移");
            }
            if(Tone(10,false)!=Palette()[2]||Tone(0,true)!=Palette()[3]||Tone(5,true)==Tone(10,true))throw new Exception("渐变");
            UpdatePin(true);SaveSettings();if(Topmost||!settings.Pinned)throw new Exception("全屏暂停");
            UpdatePin(false);if(!Topmost)throw new Exception("退出全屏");
            var old=usage; usage=usage! with {Windows=new(){new("Codex · 5 小时",5,DateTimeOffset.UtcNow.AddMinutes(34).ToUnixTimeSeconds(),18000)}};
            Render();Capture("warning.png"); usage=usage with{Windows=new(){usage.Windows[0] with {Remaining=0}}};Render();Capture("empty.png"); SetColor(2,"#EEAA11");if(storage.Read<Settings>("settings.json")?.WarnColor!="#EEAA11")throw new Exception("配色保存");
            SetColor(2,"#FFB34A");usage=old;Render();SetExpanded(true);
            if (FindName("FloatingCheck") is not null) throw new Exception("Floating window switch should be removed");
            ShowPanel(); SetExpanded(false); if (!IsVisible) throw new Exception("收起时应保留胶囊");
            ShowPanel(); if (!IsVisible || !expanded) throw new Exception("Tray click should restore the details panel");
            SetExpanded(true);
            ((System.Windows.Controls.Button)LimitCards.Children[1]).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            if (Percent.Text != "74%") throw new Exception("Limit selection");
            if (FindName("IntervalBox") is not System.Windows.Controls.ComboBox interval) throw new Exception("Missing auto-refresh interval selector");
            if (interval.SelectedIndex != 2) throw new Exception($"Default interval should be 5 min, got index {interval.SelectedIndex}");
            interval.SelectedIndex = 0;
            if (storage.Read<Settings>("settings.json")?.RefreshMinutes != 1) throw new Exception("1-minute interval was not saved");
            interval.SelectedIndex = 1;
            if (storage.Read<Settings>("settings.json")?.RefreshMinutes != 3) throw new Exception("3-minute interval was not saved");
            interval.SelectedIndex = 2;
            if (storage.Read<Settings>("settings.json")?.RefreshMinutes != 5) throw new Exception("Interval preference was not restored");
            ToggleSettings(this,new()); Render(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); Capture("light.png");
            usage = usage! with { FetchedAt = DateTimeOffset.UtcNow.AddHours(-1) }; Render();
            if (!Countdown.Text.StartsWith("! ")) throw new Exception("Stale indicator");
            PinnedCheck.IsChecked = false; PinChanged(this, new()); if (Topmost) throw new Exception("Unpin");
            HideClick(this, new()); if (IsVisible) throw new Exception("Hide"); ShowPanel(); if (!IsVisible) throw new Exception("Restore");
            SetExpanded(false); SaveSettings();
            var saved = storage.Read<Settings>("settings.json"); if (saved?.WindowIndex != 1 || saved.Pinned) throw new Exception("Preferences persistence");
            File.WriteAllText(Path.Combine(smokeOutput!, "smoke-result.txt"), "PASS: initial sign-in width, large tray digits, persistent pill, compact, expand, three limit cards, select limit, auto-refresh interval, settings render, stale indicator, pin, hide/restore, settings persistence, tray.\n");
            Close();
        } catch (Exception e) { File.WriteAllText(Path.Combine(smokeOutput!, "smoke-result.txt"), e.ToString()); System.Windows.Application.Current.Shutdown(1); }
    }
    private void Capture(string name)
    {
        UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(ActualWidth * 2), (int)Math.Ceiling(ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(this); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(smokeOutput!, name)); encoder.Save(stream);
    }
}
