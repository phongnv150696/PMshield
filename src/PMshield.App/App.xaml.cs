using System.IO;
using System.Windows;
using PMshield.App.Services;

namespace PMshield.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? mode = e.Args.FirstOrDefault();
        bool adminUsb = mode == HistoryLogonTask.AdminUsbArgument;
        if (!adminUsb && mode != HistoryLogonTask.Argument)
        {
            MainWindow = new MainWindow();
            MainWindow.Show();
            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (adminUsb ? e.Args.Length != 1 : e.Args.Length != 2 || !HistoryScheduler.Scopes.Contains(e.Args[1]))
        {
            Shutdown(2);
            return;
        }

        try
        {
            if (adminUsb)
            {
                HistoryLogonTask.RequireAdminInstallation();
                string scheduleDirectory = HistoryLogonTask.AdminScheduleDirectory;
                if (!Directory.Exists(scheduleDirectory))
                {
                    Shutdown();
                    return;
                }

                // Giữ tệp tạm của tiến trình quản trị trong thư mục được bảo vệ.
                Environment.SetEnvironmentVariable("TEMP", scheduleDirectory);
                Environment.SetEnvironmentVariable("TMP", scheduleDirectory);
                Environment.SetEnvironmentVariable("ProgramData",
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
                string system = Environment.SystemDirectory;
                Environment.SetEnvironmentVariable("PATH", system);
                Environment.SetEnvironmentVariable("PSModulePath", Path.Combine(system, "WindowsPowerShell", "v1.0", "Modules"));

                var license = new LicenseService();
                var scheduler = new HistoryScheduler(scheduleDirectory, new HistoryBackend(),
                    async () => (await license.GetStatusAsync()).IsUsable);
                await scheduler.RunAdminUsbAtLogonAsync();
            }
            else
            {
                var license = new LicenseService();
                var scheduler = new HistoryScheduler(new HistoryBackend(), async () => (await license.GetStatusAsync()).IsUsable);
                await scheduler.RunAtLogonAsync(e.Args[1]);
            }
            Shutdown();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"PMshield logon schedule: {ex}");
            Shutdown(1);
        }
    }
}