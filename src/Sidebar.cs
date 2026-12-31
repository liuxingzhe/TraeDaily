using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.RegularExpressions;

internal enum View { Unknown, Agent, Menu, Offer, Done, Unreadable }
internal sealed class Screen
{
    internal readonly View State;
    internal readonly Point Target;
    internal readonly Point Close;
    internal Screen(View state, Point target = default, Point close = default)
        { State = state; Target = target; Close = close; }
}

internal sealed class Sidebar
{
    private readonly Reader reader = new Reader();
    private readonly float scale;
    private readonly int height;
    internal Sidebar(int height, float scale) { this.height = height; this.scale = scale; }

    private static readonly Regex ClaimLabel = new Regex(
        @"^(?:(?:立即|免费|点击|去|一键)?(?:签到(?:并?领取|得|领|获得)?|领取|领)(?:今日)?(?:[+＋]?\d{1,5})?(?:积分|奖励|签到奖励)?|每日签到)$");
    internal static View Button(string text)
    {
        string s = text.Replace(" ", "");
        if (Regex.IsMatch(s, @"^(?:今日|今天)?(?:已领取|已签到|签到成功|领取成功|已领完)$")) return View.Done;
        return ClaimLabel.IsMatch(s) && s != "领" ? View.Offer : View.Unreadable;
    }

    private int Gray(Bitmap image, int x, int y)
    {
        var c = image.GetPixel((int)(x * scale), (int)(y * scale));
        return (c.R * 77 + c.G * 150 + c.B * 29) >> 8;
    }

    // The card is aligned to the sidebar. Find its right edge above the title.
    private int CardRight(Bitmap b, int title)
    {
        var edges = new List<int>();
        foreach (int dy in new[]{-12, -10, 10}) {
            int y = title + dy;
            int shade = Gray(b, 170, y);
            for (int x = 215; x < 418; x++)
                if (Math.Abs(Gray(b,x,y) - shade) >= 6 && Math.Abs(Gray(b,x+1,y) - shade) >= 6) {
                    edges.Add(x);
                    break;
                }
        }
        return edges.Count >= 2 ? edges.OrderBy(x=>x).ElementAt(edges.Count / 2) : 313;
    }

    private bool HasText(Bitmap image, Rectangle zone)
    {
        int lo = 255, hi = 0;
        for (int x = zone.Left; x < zone.Right; x+=2)
            for (int y = zone.Top; y < zone.Bottom; y+=2) {
                int g = Gray(image,x,y);
                lo = Math.Min(g, lo);
                hi = Math.Max(g, hi);
            }
        return hi - lo >= 55;
    }

    private Screen Card(Bitmap image, List<Label> lines)
    {
        var title = lines.FirstOrDefault(l => (l.Text == "每日签到" || l.Text == "每日筌到") &&
            l.Center.X >= 48 && l.Center.X <= 110 &&
            l.Center.Y >= height - 254 && l.Center.Y <= height - 119);
        if (title == null) return null;
        int ty = title.Center.Y;
        var body = lines.Where(l => l.Center.Y > ty + 8 && l.Center.Y < height-94).ToList();
        if (!body.Any(l => l.Text.Contains("积分") || l.Text.Contains("会员") || l.Text.Contains("用户")))
            return null;
        int edge = CardRight(image, ty);
        var left = lines.FirstOrDefault(l=>l.Center.X < edge/2 && l.Center.Y > ty+28 &&
            Math.Abs(l.Center.Y - (height - 83)) <= 12 && l.Text.Contains("升级"));
        int y = left == null || Math.Abs(left.Center.Y - (height-83)) <= 2 ? height-83 : left.Center.Y;
        int split = (edge + 13) / 2;
        int x = (split + edge - 8) / 2;
        var close = new Point(edge - 22, ty);
        var area = new Rectangle(split+4, y-14, edge-13-(split+4), 28);
        // Tight crops isolate the action from the adjacent membership upgrade.
        // Boost contrast separately for the disabled "已领取" text.
        foreach (var sample in new[]{(3,6f,0), (2,1.4f,3), (4,2f,2), (3,1.2f,1), (2,1.3f,0), (3,1.3f,0), (2,3f,2)}) {
            var crop = Rectangle.Inflate(area, -sample.Item3, -sample.Item3);
            var words = reader.Read(image,scale,crop,sample.Item1,sample.Item2);
            string s = string.Concat(words.OrderBy(l=>l.Center.X).Select(l=>l.Text));
            var state = Button(s);
            if (state == View.Done) return new Screen(View.Done, default, close);
            if (state == View.Offer && HasText(image,Rectangle.Inflate(area,-8,-4)) &&
                words.All(l=>Math.Abs(l.Center.Y - y) < 8))
                return new Screen(View.Offer, new Point(x,y), close);
        }
        if (reader.ShortButton(image,scale,area) != null)
            return new Screen(View.Offer, new Point(x,y), close);
        return new Screen(View.Unreadable);
    }

    internal Screen Scan(Bitmap image)
    {
        var cardArea = new Rectangle(0, height-240, 322, 185);
        var card = Card(image, reader.Read(image, scale, cardArea, 2, 1.3f));
        if (card != null) return card;
        int start = Math.Max(0, height - 550);
        var panel = new Rectangle(0, start, 322, height - start - 60);
        var lines = reader.Read(image,scale,panel,2,1.3f);
        var entry = lines.FirstOrDefault(l=>l.Text == "每日签到" && l.Center.X >= 43 &&
            l.Center.X <= 110 && l.Center.Y < height - 208);
        bool menu = lines.Any(l=>l.Text.Contains("退出") || l.Text.StartsWith("升级权") ||
            l.Text.Contains("我的账户") || l.Text.Contains("报告问题"));
        if (menu) {
            if (entry == null) {
                var narrow = new Rectangle(45,start,128,panel.Height);
                entry = reader.Read(image,scale,narrow,3,1.3f).FirstOrDefault(l =>
                    l.Text == "每日签到" && l.Center.X <= 110 && l.Center.Y < height-208);
            }
            if (entry != null) return new Screen(View.Menu, entry.Center);
            return new Screen(View.Unknown);
        }
        var second = reader.Read(image,scale,new Rectangle(0,start,322,height-start),3,1.3f);
        card = Card(image,second);
        if (card != null) return card;
        var header = reader.Read(image,scale,new Rectangle(12,60,200,270),2,1.3f);
        bool agent = header.Any(l=>(l.Text == "Agent" || l.Text == "TRAE") &&
            l.Center.X < 96 && l.Center.Y < 125);
        bool nav = header.Any(l=>l.Text.Contains("TRAE宝") || l.Text.Contains("更多能力") ||
            l.Text.Contains("新建任务") || l.Text.Contains("插件市场") || l.Text.Contains("自动化"));
        if (agent && nav && HasText(image,new Rectangle(50,height-39,145,22)) &&
            HasText(image,new Rectangle(20,height-42,28,28)))
            return new Screen(View.Agent, new Point(34,height-28));
        return new Screen(View.Unknown);
    }
}
