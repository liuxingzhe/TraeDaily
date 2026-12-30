using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;

internal static class Schedule
{
    private static readonly string User = WindowsIdentity.GetCurrent().Name;
    internal static readonly string Name = "TraeDaily-" + WindowsIdentity.GetCurrent().User.Value;
    private const string Source = "TraeDaily.CheckIn";
    private static dynamic Folder(out dynamic service)
    {
        service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
        service.Connect();
        return service.GetFolder(@"\");
    }

    private static dynamic Current(dynamic root)
    {
        try {
            dynamic task = root.GetTask(Name);
            if (task.Definition.RegistrationInfo.Source != Source)
                throw new InvalidOperationException("同名计划任务由其他程序创建，未修改。");
            return task;
        }
        catch (COMException ex) when ((uint)ex.ErrorCode == 0x80070002) { return null; }
        catch (FileNotFoundException) { return null; }
    }

    internal static string Time()
    {
        dynamic root = Folder(out dynamic service);
        dynamic task = Current(root);
        if (task == null || !task.Enabled) return null;
        string start = task.Definition.Triggers[1].StartBoundary;
        return DateTime.Parse(start,CultureInfo.InvariantCulture).ToString("HH:mm",CultureInfo.InvariantCulture);
    }

    internal static bool Valid(string time) =>
        DateTime.TryParseExact(time,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out _);

    internal static void Save(string time)
    {
        if (!Valid(time)) throw new ArgumentException("时间应为 00:00 至 23:59。");
        dynamic root = Folder(out dynamic service);
        Current(root);
        dynamic def = service.NewTask(0);
        def.RegistrationInfo.Source = Source;
        def.RegistrationInfo.Description = "TRAE 国内版每日签到。当日未完成时，登录、解锁或定时补查。";
        def.Principal.UserId = User;
        def.Principal.LogonType = 3; // TASK_LOGON_INTERACTIVE_TOKEN
        def.Principal.RunLevel = 0;
        def.Settings.StartWhenAvailable = true;
        def.Settings.DisallowStartIfOnBatteries = false;
        def.Settings.StopIfGoingOnBatteries = false;
        def.Settings.ExecutionTimeLimit = "PT3M";
        def.Settings.MultipleInstances = 2;
        def.Settings.WakeToRun = false;
        dynamic daily = def.Triggers.Create(2);
        daily.StartBoundary = DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture) + "T" + time + ":00";
        daily.DaysInterval = (short)1;
        int minutes = 1440 - (int)TimeSpan.ParseExact(time,@"hh\:mm",CultureInfo.InvariantCulture).TotalMinutes;
        if (minutes > 30) {
            daily.Repetition.Interval = "PT30M";
            daily.Repetition.Duration = "PT" + minutes + "M";
        }
        dynamic login = def.Triggers.Create(9);
        login.UserId = User;
        login.Delay = "PT45S";
        dynamic unlock = def.Triggers.Create(11);
        unlock.UserId = User;
        unlock.StateChange = 8;
        unlock.Delay = "PT15S";
        dynamic exec = def.Actions.Create(0);
        exec.Path = Assembly.GetExecutingAssembly().Location;
        exec.WorkingDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        exec.Arguments = "--scheduled " + time;
        root.RegisterTaskDefinition(Name, def, 6, User, null, 3, null);
    }

    internal static void Remove()
    {
        dynamic root = Folder(out dynamic service);
        if (Current(root) != null) root.DeleteTask(Name, 0);
    }
}
