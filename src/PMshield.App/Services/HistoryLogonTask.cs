using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using PMshield.App.Models;

namespace PMshield.App.Services;

internal static class HistoryLogonTask
{
    internal const string Argument = "--history-at-logon";

    internal const string AdminUsbArgument = "--history-usb-at-logon";
    private static string InstallDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PMshield");

    internal static string AdminScheduleDirectory =>
        Path.Combine(InstallDirectory, "AdminSchedules", CurrentSid());

    private static string CurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new InvalidOperationException("Không xác định được tài khoản Windows.");
    }

    internal static void RequireAdminInstallation()
    {
        if (!HistoryBackend.IsAdministrator())
            throw new ScheduleFormatException("Hãy mở PMshield bằng quyền quản trị để bật, sửa hoặc tắt lịch xóa USB khi đăng nhập.");

        string launcher = Path.Combine(InstallDirectory, "PMshield.exe");
        if (!string.Equals(Environment.ProcessPath, launcher, StringComparison.OrdinalIgnoreCase) ||
            Directory.GetParent(InstallDirectory) is not { Exists: true } programs ||
            (programs.Attributes & FileAttributes.ReparsePoint) != 0 ||
            Directory.EnumerateFileSystemEntries(InstallDirectory, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = 0,
                IgnoreInaccessible = false,
            }).Prepend(InstallDirectory).Any(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
        {
            throw new ScheduleFormatException("Lịch xóa USB khi đăng nhập yêu cầu mở PMshield.exe từ bản cài trong Program Files\\PMshield.");
        }
    }

    internal static void SetAdminUsbEnabled(bool enabled) => SetEnabled("usb", enabled, elevatedUsb: true);

    internal static void SetEnabled(string scope, bool enabled) => SetEnabled(scope, enabled, elevatedUsb: false);

    private static void SetEnabled(string scope, bool enabled, bool elevatedUsb)
    {
        if (elevatedUsb) RequireAdminInstallation();
        string sid = CurrentSid();
        string name = elevatedUsb ? $"PMshield-history-usb-admin-{sid}" : $"PMshield-history-{scope}-{sid}";

        Type serviceType = Type.GetTypeFromProgID("Schedule.Service", throwOnError: true)!;
        dynamic service = Activator.CreateInstance(serviceType)!;
        service.Connect();
        dynamic folder = service.GetFolder(@"\");
        if (!enabled)
        {
            try { folder.DeleteTask(name, 0); }
            catch (COMException ex) when (ex.HResult == unchecked((int)0x80070002)) { }
            return;
        }

        dynamic task = service.NewTask(0);
        task.RegistrationInfo.Description = $"Chạy lịch {HistoryScheduleStatus.ScopeLabel(scope)} của PMshield khi đăng nhập Windows.";
        task.Principal.UserId = sid;
        task.Principal.LogonType = 3; // TASK_LOGON_INTERACTIVE_TOKEN
        task.Principal.RunLevel = elevatedUsb ? 1 : 0; // TASK_RUNLEVEL_HIGHEST / LUA
        task.Settings.DisallowStartIfOnBatteries = false;
        task.Settings.StopIfGoingOnBatteries = false;
        task.Settings.ExecutionTimeLimit = "PT15M";
        task.Settings.MultipleInstances = 2; // TASK_INSTANCES_IGNORE_NEW

        dynamic trigger = task.Triggers.Create(9); // TASK_TRIGGER_LOGON
        trigger.UserId = sid;
        trigger.Delay = "PT30S";

        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Không tìm thấy tệp chạy PMshield.");
        string arguments = elevatedUsb ? AdminUsbArgument : $"{Argument} {scope}";
        if (Path.GetFileName(executable).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            string dll = typeof(App).Assembly.Location;
            arguments = $"\"{dll}\" {arguments}";
        }
        dynamic action = task.Actions.Create(0); // TASK_ACTION_EXEC
        action.Path = executable;
        action.Arguments = arguments;
        action.WorkingDirectory = AppContext.BaseDirectory;
        folder.RegisterTaskDefinition(name, task, 6, sid, null, 3, null); // TASK_CREATE_OR_UPDATE
    }
}