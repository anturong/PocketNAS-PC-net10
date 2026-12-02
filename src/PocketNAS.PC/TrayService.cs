using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Forms;
using PocketNAS.Shared;
using WpfApplication = System.Windows.Application;

namespace PocketNAS.PC;

/// <summary>
/// 托盘常驻服务（2026-12-02 新增）。
///
/// 职责：
///  1. 任务栏图标 + 右键菜单（打开主窗口 / 退出）。
///  2. 关闭主窗口时"隐藏到托盘"而非退出；真正退出走菜单的"退出"。
///  3. 气泡提示（无人值守投屏、异常）。
///
/// 注意：WPF + WinForms 同名类型用别名消歧（见 AGENTS.md 踩坑记录）。
/// </summary>
public sealed class TrayService : IDisposable
{
    private static TrayService? _instance;
    public static TrayService Instance => _instance ??= new TrayService();

    private readonly NotifyIcon _icon;
    private bool _disposed;

    private TrayService()
    {
        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "PocketNAS-PC · 投屏接收常驻",
            Visible = true,
        };

        var menu = new ContextMenuStrip();
        menu.Items.Add("打开主窗口", null, (_, _) => MainWindow.Instance.ShowAndActivate());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出 PocketNAS-PC", null, (_, _) => Exit());
        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => MainWindow.Instance.ShowAndActivate();
    }

    private static System.Drawing.Icon LoadIcon()
    {
        try
        {
            // ApplicationIcon 已编译进 exe，从 exe 自身提取，不依赖磁盘上的 Assets 文件
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                if (icon is not null) return icon;
            }
        }
        catch { }
        // 取不到文件时用系统默认图标，不影响托盘功能
        return System.Drawing.SystemIcons.Application;
    }

    /// <summary>气泡提示（非阻塞，适合无人值守场景）。</summary>
    public void ShowBalloon(string title, string text, int ms = 3000)
    {
        if (_disposed) return;
        try { _icon.ShowBalloonTip(ms, title, text, ToolTipIcon.Info); }
        catch { }
    }

    /// <summary>真正退出：先停止接收/播放器，再释放托盘图标。</summary>
    public void Exit()
    {
        WpfApplication.Current?.Dispatcher.Invoke(() =>
        {
            // 先允许真正关闭，否则会被 MainWindow 的"隐藏到托盘"拦截
            MainWindow.Instance?.AllowClose();
            // OnExit 会停接收器和播放器；Shutdown 触发它
            WpfApplication.Current.Shutdown();
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _icon.Visible = false;
        _icon.Dispose();
        _instance = null;
    }
}
