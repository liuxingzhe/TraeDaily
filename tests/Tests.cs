using System;
using System.Drawing;
using System.Collections.Generic;
using System.Drawing.Text;
using System.Linq;

internal static class Tests
{
    static int count;
    static void Assert(bool ok, string title)
    {
        if (!ok) throw new Exception("FAIL " + title);
        Console.WriteLine("OK " + title);
        count++;
    }

    [STAThread]
    static int Main(string[] args)
    {
        try {
            if (args.SequenceEqual(new[]{"--inspect"}) || args.SequenceEqual(new[]{"--inspect-locked"})) {
                Client.SetProcessDpiAwarenessContext((IntPtr)(-4));
                return System.Threading.Tasks.Task.Run(()=>Inspect(args[0]=="--inspect-locked")).GetAwaiter().GetResult();
            }
            Assert(Session.Classify(0,0,false) == DesktopMode.Locked, "local session locked");
            Assert(Session.Classify(0,1,true) == DesktopMode.Interactive, "interactive user desktop");
            Assert(Session.Classify(0,1,false) == DesktopMode.Unavailable, "unavailable user desktop");
            Assert(Session.Classify(4,0,false) == DesktopMode.Unavailable &&
                Session.Classify(0,-1,false) == DesktopMode.Unavailable, "disconnected or unknown session");
            TestLocked();
            Assert(Schedule.Valid("23:59") && Schedule.Valid("00:00") && !Schedule.Valid("24:99"), "valid times");
            Assert(Schedule.Time() == null || Schedule.Valid(Schedule.Time()), "task scheduler read");
            var today = new DateTime(2026,12,30,9,0,0);
            Assert(Program.Due("09:00",today) && !Program.Due("09:00",today.AddSeconds(-1)) &&
                Program.Due("09:00",today.AddHours(12)) && !Program.Due("09:00",today.AddHours(15)), "time boundary and midnight");
            string[][] log = { new[]{"2026-12-30 09:01:00","OK","confirmed"} };
            Assert(Journal.Done(log,today) && !Journal.Done(log,today.AddDays(1)) &&
                !Journal.Done(new[]{new[]{"2026-12-30 11:00:00","ERR","failed"}},today), "only same-day confirmation suppresses execution");
            Preview();
            Assert(new[]{"领取","签到","立即签到","领取50积分","签到领积分","签到领取","领取积分","签到 +50"}.All(x=>Sidebar.Button(x)==View.Offer),"claim text");
            Assert(new[]{"已领取","今日已签到","签到成功"}.All(x=>Sidebar.Button(x)==View.Done),"confirmation text");
            Assert(new[]{"","签到失败","未领取","升级权益","签到领取失败","已领","领取未成功","充值","立即登录","退出登录"}.All(x=>Sidebar.Button(x)==View.Unreadable),"reject unrelated and ambiguous controls");
            Flow(View.Agent, View.Menu, View.Offer, View.Done);
            Flow(View.Agent, View.Menu, View.Done);
            Flow(View.Done, View.Agent, View.Menu, View.Done);
            Flow(View.Offer, View.Agent, View.Menu, View.Done);
            Flow(View.Menu, View.Unreadable);
            Flow(View.Unknown);
            Flow(View.Offer, View.Offer);
            int reads = 0;
            var changed = new CheckIn(()=>new Screen(++reads==1 ? View.Offer : View.Unknown,new Point(234,967)),
                _=>throw new Exception("pressed changed control"), _=>{});
            try { changed.Run(false); throw new Exception("expected refusal"); }
            catch (InvalidOperationException) { Assert(true,"abort on layout change"); }

            var sidebar = new Sidebar(650,1);
            foreach (var text in new[]{"已领取","领取","签到","立即签到","领取积分","领取50积分","立即领取","签到领取","签到领积分","升级权益","退出登录","签到失败","领取未成功","未领取"}) {
                using var b = Card(text);
                var v = sidebar.Scan(b);
                Console.WriteLine($"  {text} => {v.State} {v.Target} {v.Close}");
                Assert(v.State == Sidebar.Button(text) && (v.State != View.Offer || v.Target.X>190),
                    "Windows OCR " + text);
            }
            WalkThrough(sidebar);
            using (var home = Home(false,"TRAE"))
                Assert(sidebar.Scan(home).State == View.Agent, "TRAE sidebar title");
            using (var home = Home(false,"Other"))
                Assert(sidebar.Scan(home).State == View.Unknown, "reject unrelated sidebar");
            Console.WriteLine($"{count} passed");
            return 0;
        }
        catch (Exception e) {
            Console.WriteLine(e.GetType().Name + " " + e.Message);
            if (e.InnerException != null) Console.WriteLine(e.InnerException.Message);
            return 1;
        }
    }

    static void TestLocked()
    {
        foreach (var frozen in new[]{View.Unknown,View.Done,View.Offer,View.Agent,View.Menu}) {
            var frame = new Screen(frozen,new Point(50,50),new Point(290,470));
            int hits = 0;
            void Press(Point p) {
                if ((frozen == View.Offer || frozen == View.Done) && p != frame.Close)
                    throw new Exception("acted on a frozen card");
                hits++;
            }
            try { new CheckIn(()=>frame,Press,_=>{}).Run(false,true); throw new Exception("false success"); }
            catch (InvalidOperationException) { Assert(hits <= 1, "locked frozen " + frozen); }
        }
        int i = 0;
        var sequence = new[]{View.Offer,View.Agent,View.Menu,View.Offer,View.Done};
        Screen Read() => new Screen(sequence[i],new Point(40,600),new Point(280,490));
        void Click(Point p) {
            if ((i==0 || i==4) != (p.X==280)) throw new Exception("wrong locked control");
            i++;
        }
        string receipt = new CheckIn(Read, Click, _=>{}).Run(false,true);
        Assert(receipt.Contains("成功") && i==5, "locked refresh, claim and confirm");
    }

    // Explicit integration test. Never submit a claim or modify the user's journal.
    static int Inspect(bool waitForLock)
    {
        if (waitForLock) {
            Console.WriteLine("Waiting up to 180s for a manual lock.");
            if (!System.Threading.SpinWait.SpinUntil(()=> {
                System.Threading.Thread.Sleep(1000);
                return Session.Current() == DesktopMode.Locked;
            },180000)) return 3;
            System.Threading.Thread.Sleep(5000);
        }
        var mode = Session.Current();
        Console.WriteLine("Session: " + mode);
        if (mode != (waitForLock ? DesktopMode.Locked : DesktopMode.Interactive)) return 3;
        Console.WriteLine("Launch path available without a running process: " +
            Client.InstalledPaths().Any(System.IO.File.Exists));
        using var client = Client.Open(false,out _,mode);
        Console.WriteLine($"{client.Width}x{client.Height} scale {client.Scale}");
        var sidebar = new Sidebar(client.Height,client.Scale);
        Screen last = null;
        Screen Read() {
            using var frame = client.Capture();
            last = sidebar.Scan(frame);
            Console.WriteLine($"{last.State} {last.Target} {last.Close}");
            return last;
        }
        void Press(Point target) {
            if (last.State == View.Offer && target != last.Close)
                throw new InvalidOperationException("Offer found. Stopping before claim.");
            client.Click(target);
        }
        Console.WriteLine(new CheckIn(Read,Press,System.Threading.Thread.Sleep).Run(false,waitForLock));
        return 0;
    }

    static void WalkThrough(Sidebar sidebar)
    {
        using var home = Home(false);
        using var menu = Home(true);
        using var offer = Card("签到领取");
        using var done = Card("已领取");
        var frames = new[] {home,menu,offer,done};
        var targets = new[] {new Point(34,622),new Point(75,231),new Point(234,567),new Point(291,477)};
        int index=0;
        void Click(Point p) {
            if (Math.Abs(targets[index].X-p.X)>6 || Math.Abs(targets[index].Y-p.Y)>5)
                throw new Exception("unexpected click at " + p);
            index++;
        }
        Screen Scan() {
            var screen = sidebar.Scan(frames[index]);
            Console.WriteLine($"frame {index} {screen.State} {screen.Target}");
            return screen;
        }
        string receipt = new CheckIn(Scan,Click,_=>{}).Run(false);
        Assert(index==4 && receipt.Contains("成功"), "OCR check-in from Agent to receipt");
    }

    static Bitmap Home(bool menu, string title = "Agent")
    {
        var image = new Bitmap(650,650);
        using var g = Graphics.FromImage(image);
        g.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.FromArgb(38,38,38));
        using var font = new Font("Microsoft YaHei UI",13,FontStyle.Regular,GraphicsUnit.Pixel);
        using var bold = new Font("Microsoft YaHei UI",18,FontStyle.Bold,GraphicsUnit.Pixel);
        g.DrawString(title,bold,Brushes.White,17,74);
        g.DrawString("新建任务",font,Brushes.White,39,127);
        g.DrawString("TRAE 宝",font,Brushes.White,39,163);
        g.DrawString("更多能力",font,Brushes.White,39,307);
        g.FillEllipse(Brushes.MediumSeaGreen,22,610,24,24);
        g.DrawString("测试账号",font,Brushes.White,50,612);
        if (menu) {
            g.FillRectangle(Brushes.Black,13,119,300,474);
            g.FillRectangle(Brushes.White,20,177,286,32);
            g.DrawString("升级权益",font,Brushes.Black,135,184);
            g.DrawString("每日签到",font,Brushes.White,46,221);
            g.DrawString("我的账户",font,Brushes.White,46,311);
            g.DrawString("退出登录",font,Brushes.White,138,561);
        }
        return image;
    }

    static void Preview()
    {
        var dashboard=new Dashboard(Dashboard.Load());
        dashboard.Render(new[]{
            new[]{"2026-06-12 09:00:05","OK","签到成功，已确认领取"},
            new[]{"2026-06-11 09:00:07","OK","TRAE 显示已领取"},
            new[]{"2026-06-10 09:00:04","OK","签到成功，已确认领取"}
        }, new DateTime(2026,6,12,10,0,0), "09:00");
        var window=dashboard.Window;
        var content=(System.Windows.FrameworkElement)window.Content;
        content.Measure(new System.Windows.Size(532, double.PositiveInfinity));
        var size=new System.Windows.Size(532,content.DesiredSize.Height);
        content.Arrange(new System.Windows.Rect(size));
        content.UpdateLayout();
        Assert(size.Height > 380 && size.Height<620, "dashboard layout");
        var preview=new System.Windows.Media.Imaging.RenderTargetBitmap(532,(int)Math.Ceiling(size.Height),96,96,
            System.Windows.Media.PixelFormats.Pbgra32);
        var drawing=new System.Windows.Media.DrawingVisual();
        using(var g=drawing.RenderOpen()) {
            g.DrawRectangle(window.Background,null,new System.Windows.Rect(size));
            g.DrawRectangle(new System.Windows.Media.VisualBrush(content),null,new System.Windows.Rect(22,21,488,size.Height-40));
        }
        preview.Render(drawing);
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(preview));
        using(var file = System.IO.File.Create(@"obj\preview.png")) encoder.Save(file);
        window.Close();
    }

    static void Flow(params View[] states)
    {
        int i = 0, claims = 0;
        Screen Read() {
            View v = states[i];
            return new Screen(v,new Point(10+(int)v,100),new Point(300,50));
        }
        void Click(Point pt) {
            if (states[i]==View.Offer) claims++;
            if (states[i]==View.Done && pt.X!=300) throw new Exception("duplicate claim");
            if (i == states.Length-1 && states[i]!=View.Done) throw new Exception("unexpected click");
            if (i < states.Length-1) i++;
        }
        bool ok = false;
        try { new CheckIn(Read,Click,_=>{}).Run(false); ok = true; }
        catch (InvalidOperationException) { }
        Assert(i==states.Length-1 && ok==(states.Last()==View.Done) && claims==(states.Contains(View.Offer)?1:0),
            string.Join(" > ",states));
    }

    // Render a fixture from scratch. No TRAE account, screenshot or network needed.
    static Bitmap Card(string caption)
    {
        var b = new Bitmap(650,650);
        using var g = Graphics.FromImage(b);
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Color.FromArgb(38,38,38));
        void Fill(int shade,int x,int y,int w,int h) {
            using var brush = new SolidBrush(Color.FromArgb(shade,shade,shade));
            g.FillRectangle(brush,x,y,w,h);
        }
        void Label(string text,int x,int y,int px,int shade) {
            using var font = new Font("Microsoft YaHei UI",px,FontStyle.Regular,GraphicsUnit.Pixel);
            using var brush = new SolidBrush(Color.FromArgb(shade,shade,shade));
            using var center = new StringFormat {Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center};
            g.DrawString(text,font,brush,x,y,center);
        }
        Fill(23,13,455,300,138);
        Label("每日签到",73,477,13,230);
        Label("免费用户签到得 50 积分，会员用户签到额外得 100",156,500,12,203);
        Label("积分",37,518,12,203);
        Label("会员权益专享模型折扣、高峰期优先响应",132,536,12,203);
        Fill(33,25,553,134,28);
        Label("升级权益",92,567,13,229);
        bool disabled = caption == "已领取";
        Fill(disabled ? 33 : 229,167,553,134,28);
        Label(caption,234,567,13,disabled ? 85 : 22);
        return b;
    }
}
