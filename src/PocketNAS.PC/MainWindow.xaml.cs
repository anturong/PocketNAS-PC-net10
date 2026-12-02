using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PocketNAS.Shared;
using PocketNAS.PC.Views;
using WebDAVConfigurator;
using UserControl = System.Windows.Controls.UserControl;
using Brush = System.Windows.Media.Brush;

namespace PocketNAS.PC;

public partial class MainWindow : Window
{
    // 托盘唤醒用：只保留一个主窗口实例
    public static MainWindow Instance { get; private set; } = null!;

    // true 时才真正关闭（托盘菜单退出 / RenderShot 自截图）；点 X 只隐藏到托盘
    private bool _allowClose;

    private sealed class NavModule
    {
        public required string Key { get; init; }
        public required string Title { get; init; }
        public required string Subtitle { get; init; }
        public required string Status { get; init; }
        public required Brush Dot { get; init; }
        public required Brush TitleColor { get; init; }
        public string TagText { get; init; } = "";
        public Visibility TagVisibility { get; init; } = Visibility.Collapsed;
    }

    private readonly ObservableCollection<NavModule> _modules = new();
    private readonly Dictionary<string, UserControl> _views = new();
    private int _logCount;

    public MainWindow()
    {
        Instance = this;
        InitializeComponent();
        BuildModules();

        NavList.ItemsSource = _modules;
        var version = typeof(MainWindow).Assembly.GetName().Version;
        var versionText = $"v{version?.ToString(3) ?? "1.0.0"}";
        Title = $"PocketNAS-PC {versionText}";
        TxtVersion.Text = $"{versionText} · {BuildDate():yyyy-MM-dd}";

        LogService.Written += OnLogWritten;
        Closed += (_, _) => LogService.Written -= OnLogWritten;

        NavList.SelectedIndex = 0;
        LogService.Success("系统", "PocketNAS-PC 启动完成");

        var args = Environment.GetCommandLineArgs();
        var shotIndex = Array.IndexOf(args, "--shot");
        if (shotIndex >= 0 && shotIndex + 1 < args.Length)
        {
            var moduleArg = args.FirstOrDefault(a => a.StartsWith("--module="));
            if (moduleArg != null)
            {
                var index = _modules.ToList().FindIndex(m => m.Key == moduleArg["--module=".Length..]);
                if (index >= 0) NavList.SelectedIndex = index;
            }

            var path = args[shotIndex + 1];
            Loaded += (_, _) => Dispatcher.BeginInvoke(() => RenderShot(path),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }
    }

    /// <summary>托盘唤醒：显示并激活主窗口（已最小化则还原）。</summary>
    public void ShowAndActivate()
    {
        Dispatcher.Invoke(() =>
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Show();
            Activate();
        });
    }

    /// <summary>
    /// 关窗行为：点 X 只隐藏到托盘（接收器继续跑），真正退出走托盘菜单。
    /// _allowClose 由 TrayService.Exit / 自截图流程置位。
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            TrayService.Instance.ShowBalloon("PocketNAS-PC", "已隐藏到托盘，投屏接收继续运行", 2000);
            return;
        }
        base.OnClosing(e);
    }

    /// <summary>允许真正关闭窗口（托盘退出 / 自截图调用）。</summary>
    public void AllowClose() => _allowClose = true;

    private void RenderShot(string path)
    {
        LogService.Info("系统", "界面自渲染快照");
        Dispatcher.BeginInvoke(() =>
        {
            var width = (int)Math.Ceiling(ActualWidth);
            var height = (int)Math.Ceiling(ActualHeight);
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(this);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path))
            {
                encoder.Save(stream);
            }

            AllowClose(); // 自截图完成后要真正退出，不能被"隐藏到托盘"拦截
            Application.Current.Shutdown();
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>构建日期：取程序文件的最后写入时间，取不到就退回当前日期</summary>
    private static DateTime BuildDate()
    {
        try
        {
            var location = Environment.ProcessPath ?? typeof(MainWindow).Assembly.Location;
            if (!string.IsNullOrEmpty(location) && File.Exists(location))
                return File.GetLastWriteTime(location);
        }
        catch { }
        return DateTime.Today;
    }

    private void BuildModules()
    {
        var blue = (Brush)FindResource("Accent.Blue");
        var green = (Brush)FindResource("Accent.Green");
        var muted = (Brush)FindResource("Fg.Muted");

        _modules.Add(new NavModule
        {
            Key = "webdav", Title = "WebDAV", Status = "就绪",
            Subtitle = "把本机目录通过 WebDAV 暴露给 PocketNAS",
            Dot = green, TitleColor = muted
        });
        _modules.Add(new NavModule
        {
            Key = "ssh", Title = "SSH", Status = "就绪",
            Subtitle = "sshd 一键配置、私钥部署与扫码导入",
            Dot = blue, TitleColor = muted
        });
        _modules.Add(new NavModule
        {
            Key = "ftps", Title = "FTPS", Status = "就绪",
            Subtitle = "FTPS 文件传输：显式 21 / 隐式 990，供 VLC 等客户端拉流",
            Dot = blue, TitleColor = muted
        });
        _modules.Add(new NavModule
        {
            Key = "cast", Title = "投屏接收", Status = "就绪",
            Subtitle = "手机发现这台 PC 并投送视频/音频，独立窗口播放",
            Dot = blue, TitleColor = muted
        });

        _views["webdav"] = new WebDavView();
        _views["ssh"] = new SshHelper.SshView();
        _views["ftps"] = new FtpsView();
        _views["cast"] = new CastView();
    }

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not NavModule module) return;

        TxtTitle.Text = module.Title;
        TxtSubtitle.Text = module.Subtitle;
        TxtStatus.Text = module.Status;
        StatusPill.BorderBrush = module.TagVisibility == Visibility.Visible
            ? (Brush)FindResource("Border.Strong")
            : (Brush)FindResource("Accent.Green");
        TxtStatus.Foreground = module.TagVisibility == Visibility.Visible
            ? (Brush)FindResource("Fg.Hint")
            : (Brush)FindResource("Accent.Green");

        ModuleHost.Content = _views.TryGetValue(module.Key, out var view) ? view : null;
        LogService.Info(module.Title, "切换到该模块");
    }

    private void OnLogWritten(LogEntry entry)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => AppendEntry(entry));
            return;
        }

        AppendEntry(entry);
    }

    private void AppendEntry(LogEntry entry)
    {
        var messageBrush = entry.Level switch
        {
            LogLevel.Success => new SolidColorBrush(Color.FromRgb(0x3f, 0xb9, 0x50)),
            LogLevel.Warn => new SolidColorBrush(Color.FromRgb(0xd2, 0x99, 0x22)),
            LogLevel.Error => new SolidColorBrush(Color.FromRgb(0xf8, 0x51, 0x49)),
            _ => new SolidColorBrush(Color.FromRgb(0xe6, 0xed, 0xf3))
        };
        messageBrush.Freeze();

        var timeBrush = new SolidColorBrush(Color.FromRgb(0x58, 0xa6, 0xff));
        timeBrush.Freeze();
        var moduleBrush = new SolidColorBrush(Color.FromRgb(0x6e, 0x76, 0x81));
        moduleBrush.Freeze();

        var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 3) };
        paragraph.Inlines.Add(new Run($"[{entry.Time:HH:mm:ss}] ") { Foreground = timeBrush });
        paragraph.Inlines.Add(new Run($"{entry.Module} ") { Foreground = moduleBrush });
        paragraph.Inlines.Add(new Run(entry.Message) { Foreground = messageBrush });

        LogConsole.Document.Blocks.Add(paragraph);
        _logCount++;
        TxtLogCount.Text = $"共 {_logCount} 条";
        LogConsole.ScrollToEnd();
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        if (_logCount == 0) return;
        var range = new TextRange(LogConsole.Document.ContentStart, LogConsole.Document.ContentEnd);
        Clipboard.SetText(range.Text);
        LogService.Info("系统", "日志已复制到剪贴板");
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        LogConsole.Document.Blocks.Clear();
        _logCount = 0;
        TxtLogCount.Text = "共 0 条";
    }
}
