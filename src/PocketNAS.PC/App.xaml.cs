using System.IO;
using System.Windows;
using System.Windows.Threading;
using PocketNAS.PC.Cast;
using PocketNAS.Shared;
using Application = System.Windows.Application;

namespace PocketNAS.PC;

public partial class App : Application
{
    private static readonly string CrashLogPath =
        Path.Combine(AppContext.BaseDirectory, "pocketnas-crash.log");

    // 单实例互斥：计划任务开机拉起 + 用户手动双击时只保留一个，第二个唤醒第一个后退出。
    private static Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppDomain.CurrentDomain.UnhandledException += (_, a) =>
            WriteCrash("AppDomain.UnhandledException: " + a.ExceptionObject);
        DispatcherUnhandledException += (_, a) =>
        {
            WriteCrash("DispatcherUnhandledException: " + a.Exception);
            MessageBox.Show(a.Exception.ToString(), "PocketNAS-PC 异常");
            a.Handled = true;
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, a) =>
        {
            WriteCrash("UnobservedTaskException: " + a.Exception);
            a.SetObserved();
        };

        // 提权子进程：外壳以管理员权限重启自身时，只执行对应模块的服务操作，不显示界面
        if (e.Args.Length > 0)
        {
            switch (e.Args[0])
            {
                case "--install":
                case "--uninstall":
                case "--restart":
                    WebDAVConfigurator.Program.RunElevatedCommand(e.Args[0], e.Args.Skip(1).ToArray());
                    Shutdown();
                    return;

                case "--ftps-install":
                case "--ftps-uninstall":
                case "--ftps-restart":
                    FtpsServer.FtpsSetup.RunElevatedCommand(e.Args[0], e.Args.Skip(1).ToArray());
                    Shutdown();
                    return;
            }
        }

        // 单实例检查（放在提权子进程分支之后：那些短命进程不参与互斥）
        _singleInstanceMutex = new Mutex(true, "PocketNAS-PC-SingleInstance", out var createdNew);
        if (!createdNew)
        {
            // 已有实例在跑：静默退出，不弹窗打扰（托盘里的那个才是常驻实例）
            Shutdown();
            return;
        }

        // 托盘常驻：任务栏图标 + 右键菜单 + 关窗隐藏
        TrayService.Instance.ShowBalloon("PocketNAS-PC", "已启动，投屏接收常驻中", 2000);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        // 投屏接收默认随主程序启动：手机点投送时 PC 就该有反应，不能要求用户先切到那一页。
        // 用户可在「投屏接收」页里点「停止接收」关掉；关闭主窗口由 OnExit 一并停掉。
        try
        {
            CastReceiver.Instance.StartDefault();
        }
        catch (Exception ex)
        {
            LogService.Warn("投屏接收", "自动启动失败：" + ex.Message);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // 真正退出时停止接收与播放器（关窗只是隐藏到托盘，不触发这里）。
        // 外部播放器也一并关：只关本程序自己启动的那个进程，不误杀用户原本开着的窗口。
        CastPlayerLauncher.CloseCurrent();
        CastReceiver.Instance.Stop();
        TrayService.Instance.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static void WriteCrash(string text)
    {
        try
        {
            File.AppendAllText(CrashLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}\n\n");
        }
        catch
        {
            // 日志写不进去就写不进去，别再抛
        }
    }
}
