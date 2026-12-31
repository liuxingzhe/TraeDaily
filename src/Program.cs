using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

[assembly: AssemblyTitle("TRAE 每日签到")]
[assembly: AssemblyDescription("Windows 桌面签到助手")]
[assembly: AssemblyVersion("1.1.0.0")]

internal static class Journal
{
    internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "TraeDaily");
    internal static readonly string FileName = Path.Combine(Folder, "history.tsv");

    internal static string[][] Entries()
    {
        if (!File.Exists(FileName)) return Array.Empty<string[]>();
        using var stream = new FileStream(FileName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
        using var file = new StreamReader(stream);
        return file.ReadToEnd().Split('\n').Select(s => s.TrimEnd('\r').Split('\t'))
            .Where(p => p.Length == 3 && p[0].Length == 19).Reverse().ToArray();
    }

    internal static bool Done(string[][] entries, DateTime date)
    {
        string day = date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        return entries.Any(e=>e[1]=="OK" && e[0].StartsWith(day,StringComparison.Ordinal));
    }

    internal static void Write(string code, string message, DateTime? at = null)
    {
        Directory.CreateDirectory(Folder);
        var time = (at ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss",CultureInfo.InvariantCulture);
        File.AppendAllText(FileName,time + "\t" + code + "\t" +
            message.Replace('\n',' ').Replace('\r',' ').Replace('\t',' ') + Environment.NewLine);
    }

    internal static string Message(Exception ex) => ex.GetBaseException().Message;
}

internal static class Program
{
    internal static bool Due(string time,DateTime now) =>
        Schedule.Valid(time) && string.CompareOrdinal(now.ToString("HH:mm",CultureInfo.InvariantCulture),time)>=0;

    internal static int Run(string scheduled = null)
    {
        if (scheduled != null && !Due(scheduled,DateTime.Now)) return 0;
        using var guard = new Mutex(false,@"Local\TraeDaily.CheckIn");
        try { if (!guard.WaitOne(0)) return 2; }
        catch (AbandonedMutexException) { }
        try {
            var start = DateTime.Now;
            if (Journal.Done(Journal.Entries(),start)) return 0;
            var mode = Session.Current();
            if (mode == DesktopMode.Unavailable) {
                var latest = Journal.Entries().FirstOrDefault();
                if (latest == null || latest[1] != "WAIT" ||
                    !latest[0].StartsWith(start.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)))
                    Journal.Write("WAIT","当前会话不可用，等待登录或解锁");
                return scheduled == null ? 3 : 0; // The unlock trigger will pick this up.
            }
            string result;
            try { result = CheckIn.Execute(mode); }
            catch (Exception ex) when (mode == DesktopMode.Locked) {
                Journal.Write("WAIT","锁屏未确认，解锁后补查。" + Journal.Message(ex));
                return scheduled == null ? 3 : 0;
            }
            Journal.Write("OK",(mode == DesktopMode.Locked ? "锁屏后台 · " : "") + result,start);
            return 0;
        }
        catch (Exception e) { Journal.Write("ERR",Journal.Message(e)); return 1; }
        finally { guard.ReleaseMutex(); }
    }

    internal static void Configure(string time)
    {
        if (time == null) {
            Schedule.Remove();
            Journal.Write("PLAN","已暂停每日签到");
        } else {
            Schedule.Save(time);
            if (Schedule.Time()!=time) throw new InvalidOperationException("计划任务未能保存。");
            Journal.Write("PLAN","已设置每天 " + time + " 自动签到");
        }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try {
            Client.SetProcessDpiAwarenessContext((IntPtr)(-4));
            if (args.Length == 0) {
                var app = new Application();
                return app.Run(new Dashboard().Window);
            }
            if (args.Length==2 && args[0]=="--scheduled" && Schedule.Valid(args[1]))
                return Task.Run(()=>Run(args[1])).GetAwaiter().GetResult();
            if (args.Length==1 && args[0]=="--run") return Task.Run(()=>Run()).GetAwaiter().GetResult();
            if (args.Length==2 && args[0]=="--schedule") { Configure(args[1]); return 0; }
            if (args.Length==1 && args[0]=="--disable") { Configure(null); return 0; }
            return 64;
        }
        catch (Exception ex) {
            try { Journal.Write("ERR",Journal.Message(ex)); } catch { }
            if (args.Length == 0) MessageBox.Show(Journal.Message(ex),"TRAE 每日签到",MessageBoxButton.OK,MessageBoxImage.Warning);
            return 1;
        }
    }
}

internal sealed class Dashboard
{
    internal readonly Window Window;
    private readonly DispatcherTimer refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
    private T Find<T>(string key) where T:class => Window.FindName(key) as T;
    private TextBlock Text(string key) => Find<TextBlock>(key);
    private Button Button(string key) => Find<Button>(key);
    private TextBox Clock => Find<TextBox>("Clock");
    private bool busy;
    private string saved;
    private static Brush Color(string hex) => (Brush)new BrushConverter().ConvertFromString(hex);

    internal static Window Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Main.xaml");
        return (Window)XamlReader.Load(stream);
    }

    internal Dashboard(Window window) => Window = window;

    internal Dashboard() : this(Load())
    {
        Button("Save").Click += (_,__)=>Configure(Clock.Text.Trim().Replace('：',':'));
        Button("Stop").Click += (_,__)=>Configure(null);
        Button("Check").Click += async (_,__)=>await Start();
        Button("Logs").Click += (_,__)=> {
            try {
                Directory.CreateDirectory(Journal.Folder);
                if (!File.Exists(Journal.FileName)) File.AppendAllText(Journal.FileName,"");
                Process.Start(new ProcessStartInfo("notepad.exe","\"" + Journal.FileName + "\"") {UseShellExecute=false});
            }
            catch (Exception e) { Warn(Journal.Message(e)); }
        };
        Clock.GotKeyboardFocus += (_,__)=>Clock.SelectAll();
        try {
            saved = Schedule.Time();
            Clock.Text = saved ?? "09:00";
        } catch (Exception e) { Warn(Journal.Message(e)); }
        refresh.Tick += (_,__)=>Refresh();
        Window.Closed += (_,__)=>refresh.Stop();
        Refresh();
        refresh.Start();
    }

    private void Warn(string message) => MessageBox.Show(Window,message,"TRAE 每日签到",MessageBoxButton.OK,MessageBoxImage.Warning);

    private void Configure(string time)
    {
        if (time != null && !Schedule.Valid(time)) {
            Warn("请按 24 小时制输入时间，例如 09:00。");
            return;
        }
        try {
            Program.Configure(time);
            saved = time;
            Refresh();
        } catch (Exception e) { Warn(Journal.Message(e)); }
    }

    private async Task Start()
    {
        busy = true;
        Refresh();
        try {
            int code = await Task.Run(()=>Program.Run());
            if (code==2) Warn("另一个签到任务正在运行。");
        }
        catch (Exception e) { Warn(Journal.Message(e)); }
        finally { busy = false; Refresh(); }
    }

    private void Refresh()
    {
        try { Render(Journal.Entries(), DateTime.Now, saved); }
        catch (IOException) { /* retry on next refresh while the log is being written */ }
    }

    internal void Render(string[][] entries, DateTime now, string saved)
    {
        bool done = Journal.Done(entries,now);
        string day = now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        var last = entries.FirstOrDefault(p=>p[0].StartsWith(day) && p[1]!="PLAN");
        bool error = last != null && last[1]=="ERR" && !done;
        Text("Date").Text = now.ToString("M 月 d 日  ·  dddd",CultureInfo.GetCultureInfo("zh-CN"));
        Text("State").Text = busy ? "正在核对签到…" : done ? "今日已领取" : error ? "签到待重试" : "今日待签到";
        Text("Detail").Text = busy ? "正在读取 TRAE 的签到弹窗" : done ?
            entries.First(e=>e[1]=="OK" && e[0].StartsWith(day))[0].Substring(11,5) + " 已确认领取状态" :
            last != null ? last[2] : saved == null ? "可立即签到，也可启用每日计划" :
            Program.Due(saved,now) ? "已到签到时间，等待执行" : "今天 " + saved + " 自动执行";
        Text("Mark").Text = done ? "\uE73E" : error ? "\uE7BA" : "\uE823";
        Find<Border>("Badge").Background = Color(error ? "#FFF1D5" : "#D8F7E7");
        Text("Mark").Foreground = Color(error ? "#965205" : "#007D54");
        Text("Plan").Text = saved != null ? "已开启  ·  每天 " + saved : "未开启";
        Text("Plan").Foreground = Color(saved != null ? "#007D54" : "#627573");
        Button("Check").Content = done ? "已完成" : busy ? "签到中" : "立即签到";
        Button("Check").IsEnabled = !done && !busy;
        Button("Save").Content = saved == null ? "开启计划" : "保存时间";
        Button("Stop").Visibility = saved == null ? Visibility.Collapsed : Visibility.Visible;
        Button("Stop").IsEnabled = Button("Save").IsEnabled = !busy;
        var list = Find<StackPanel>("History");
        list.Children.Clear();
        foreach (var item in entries.Take(3)) {
            var row = new DockPanel {Margin = new Thickness(0,5,0,5)};
            row.Children.Add(new TextBlock{Text=item[0].Substring(5,11),Width=112,Foreground=Color("#687975"),FontSize=13});
            row.Children.Add(new TextBlock{Text=item[2],TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=item[2],
                Foreground=Color(item[1]=="OK" ? "#007D54" : item[1]=="ERR" ? "#A65D05" : "#334A42"),FontSize=13});
            list.Children.Add(row);
        }
        if (entries.Length == 0) list.Children.Add(new TextBlock {Text="还没有执行记录",Foreground=Color("#687975")});
    }
}
