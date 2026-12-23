using System.Globalization;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Threading;

namespace Daybook;

public partial class App : Application
{
    Mutex? instance;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int mode);
    static bool ActivateExistingWindow()
    {
        using var self = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName(self.ProcessName))
        {
            using (p)
            {
                if (p.Id == self.Id || p.SessionId != self.SessionId) continue;
                var handle = p.MainWindowHandle;
                if (handle == IntPtr.Zero || p.MainWindowTitle != "拾日 · Daybook") continue;
                if (IsIconic(handle)) ShowWindowAsync(handle, 9);
                SetForegroundWindow(handle);
                return true;
            }
        }
        return false;
    }
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        instance = new Mutex(true, @"Local\Daybook-ff6a2bba-2a07-4cba-85f3-48ba985c3f98", out bool first);
        if (!first)
        {
            if (!ActivateExistingWindow())
                MessageBox.Show("程序已打开，请从任务栏切换到现有窗口。", "拾日 · Daybook");
            Shutdown();
            return;
        }
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Daybook", "days");
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
            var journal = new Journal(folder);
            MainWindow = new MainWindow(journal);
            MainWindow.Show();
        }
        catch (Exception error)
        {
            MessageBox.Show($"无法打开记录。请检查以下目录的文件和访问权限。\n{folder}\n\n{error.Message}",
                "拾日 · Daybook", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        instance?.Dispose();
        base.OnExit(e);
    }
}
