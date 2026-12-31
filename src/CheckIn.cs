using System;
using System.Drawing;
using System.Threading;

internal sealed class CheckIn
{
    private readonly Func<Screen> read;
    private readonly Action<Point> click;
    private readonly Action<int> delay;

    internal CheckIn(Func<Screen> read, Action<Point> click, Action<int> delay)
        { this.read = read; this.click = click; this.delay = delay; }

    private Screen WaitFor(Func<Screen,bool> accept, int attempts)
    {
        Screen result = null;
        for (int i = 0; i < attempts; i++) {
            if (i > 0) delay(500);
            result = read();
            if (accept(result)) break;
        }
        return result;
    }

    private void Press(Screen expected, bool close = false)
    {
        var fresh = read();
        var before = close ? expected.Close : expected.Target;
        var now = close ? fresh.Close : fresh.Target;
        if (expected.State != fresh.State || now.IsEmpty ||
            Math.Abs(before.X - now.X) > 3 || Math.Abs(before.Y - now.Y) > 3)
            throw new InvalidOperationException("TRAE 界面已变化，本次操作已停止。");
        click(now);
        delay(520);
    }

    private Screen Navigate(Screen s)
    {
        if (s.State == View.Agent) {
            Press(s);
            s = WaitFor(v => v.State == View.Menu || IsCard(v), 4);
        }
        if (s.State == View.Menu) {
            Press(s);
            s = WaitFor(IsCard, 5);
        }
        return s;
    }

    private static bool IsCard(Screen s) => s.State == View.Done || s.State == View.Offer;

    internal string Run(bool started, bool locked = false)
    {
        var s = WaitFor(v=> v.State != View.Unknown, started ? 25 : 3);
        if (s.State == View.Done || (locked && s.State == View.Offer)) {
            // Require a fresh navigation transition before acting on a possibly frozen card.
            Press(s, true);
            s = WaitFor(v=>v.State == View.Agent || v.State == View.Menu, 4);
            if (s.State != View.Agent && s.State != View.Menu)
                throw new InvalidOperationException("未能刷新上次的签到弹窗。");
        }
        s = Navigate(s);
        bool submitted = false;
        if (s.State == View.Offer) {
            Press(s);
            submitted = true;
            s = WaitFor(v=>v.State == View.Done, 6);
            // Some versions dismiss the panel immediately after the click.
            if (s.State == View.Agent || s.State == View.Menu) s = Navigate(s);
        }
        if (s.State != View.Done) {
            if (submitted) throw new InvalidOperationException("已点击领取，但未看到成功回执。请在 TRAE 核实。");
            if (s.State == View.Unreadable) throw new InvalidOperationException("签到按钮文字无法确认，未点击。");
            throw new InvalidOperationException("未识别签到入口，请确认 TRAE 已登录并展开左侧栏。");
        }
        // Confirmation is authoritative even if the panel closes by itself.
        try { Press(s, true); } catch (InvalidOperationException) { }
        return submitted ? "签到成功，已确认领取" : "TRAE 显示已领取";
    }

    internal static string Execute(DesktopMode mode)
    {
        using var client = Client.Open(true, out bool started, mode);
        if (started) Thread.Sleep(2000);
        var sidebar = new Sidebar(client.Height,client.Scale);
        Screen Scan() {
            using var frame = client.Capture();
            return sidebar.Scan(frame);
        }
        return new CheckIn(Scan,client.Click,Thread.Sleep).Run(started,mode == DesktopMode.Locked);
    }
}
