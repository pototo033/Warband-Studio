using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WarbandStudio.Ui.ViewModels;

namespace WarbandStudio.Ui.Views;

/// <summary>Fixed design coordinates inside a scalable Viewbox. All strokes, glyphs and panels stay vector.</summary>
internal sealed class WhatsNewDiagrams
{
    private const string Ink = "TextPrimary", Muted = "TextSecondary", Blue = "Accent", Gold = "Gold", Red = "Danger";
    private const string Panel = "Surface2", Field = "Surface3", Edge = "BorderStrong", Dark = "Canvas";
    private static Brush Color(string key) => (Brush)Application.Current.FindResource("AeBrush." + key);
    private readonly Canvas _root = new() { Width = 360, Height = 208, Background = Color(Dark), ClipToBounds = true };

    private void Put(FrameworkElement item, double x, double y, double width, double height)
    {
        item.Width = width;
        item.Height = height;
        Canvas.SetLeft(item, x);
        Canvas.SetTop(item, y);
        _root.Children.Add(item);
    }

    private void Box(double x, double y, double w, double h, string fill = Panel, string edge = "Border", int radius = 4) =>
        Put(new Border { Background = Color(fill), BorderBrush = Color(edge), BorderThickness = new(1), CornerRadius = new(radius) }, x, y, w, h);

    private void Label(double x, double y, double w, string value, string color = Ink, double size = 12, bool strong = false)
    {
        Put(new TextBlock
        {
            Text = value, Foreground = Color(color), FontSize = size, TextAlignment = TextAlignment.Center,
            FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal
        }, x, y, w, size + 5);
    }

    private void Chip(double x, double y, double w, string text, string color = Muted, double size = 11, double h = 21)
    {
        var (fill, edge) = color switch
        {
            Blue => ("AccentSoft", "AccentBorder"), Gold => ("GoldSoft", "GoldBorder"),
            Red => ("DangerSoft", "DangerBorder"), "Success" => ("SuccessSoft", "Success"),
            _ => (Field, Edge)
        };
        Box(x, y, w, h, fill, edge, 5);
        Label(x, y + (h - size - 3) / 2, w, text, color, size, color != Muted);
    }

    private void Stroke(string geometry, string color, double weight = 1.5) =>
        _root.Children.Add(new Path { Data = Geometry.Parse(geometry), Stroke = Color(color), StrokeThickness = weight,
            StrokeLineJoin = PenLineJoin.Round, StrokeEndLineCap = PenLineCap.Round });

    private void Shape(double x, double y, double w, double h, string path, Brush fill) =>
        Put(new Path { Data = Geometry.Parse(path), Stretch = Stretch.Fill, Fill = fill }, x, y, w, h);

    // Three different heraldic silhouettes keep the source and tier badges easy to distinguish.
    private static readonly string[] Crests =
    [
        "M0 0 L10 3 20 0 19 14 10 23 1 14 Z M4 5 L6 13 10 18 10 7 Z",
        "M0 2 L8 6 11 0 14 6 22 2 20 10 15 12 18 16 12 15 11 22 10 15 4 16 7 12 2 10 Z",
        "M0 2 L6 7 10 0 14 7 20 2 17 14 3 14 Z M3 16 H17 V19 H3 Z"
    ];

    private void Card(int x, int y, int w, int h, int variant, string? badge = null)
    {
        var tint = (variant % 3) switch { 0 => Gold, 1 => Blue, _ => "Success" };
        Box(x, y, w, h, "Surface1", tint, 3);
        Box(x + 2, y + 2, w - 4, h - 4, (variant % 3) switch { 0 => "GoldSoft", 1 => "AccentSoft", _ => "SuccessSoft" }, "Surface1", 2);
        Shape(x + w * .2, y + h * .22, w * .6, h * .48, Crests[variant % 3], Color(tint));
        Box(x + 4, y + h - 6, w - 8, 2, tint, tint, 1);
        if (badge == null) return;
        Brush tag = badge == "扩" ? Brushes.Plum : Color(tint);
        Put(new Border { Background = tag, CornerRadius = new(3) }, x + w - 13, y - 3, 16, 16);
        Label(x + w - 13, y - 3, 16, badge, Dark, 11, true);
    }

    private void Tree(int x, int y, int width, int height)
    {
        Box(x, y, width, height, "Surface1");
        for (int i = 16; i < width; i += 22)
            Put(new Border { Background = Color("BorderSubtle") }, x + i, y + 1, 1, height - 2);
        for (int i = 12; i < height; i += 22)
            Put(new Border { Background = Color("BorderSubtle") }, x + 1, y + i, width - 2, 1);
        int a = x + width / 4, b = x + 3 * width / 4, m = x + width / 2;
        int top = y + 7, bottom = y + height - 37, mid = y + height / 2;
        Stroke(FormattableString.Invariant($"M{a} {top+30} V{mid} H{b} V{top+30} M{m} {mid} V{bottom}"), Gold, 2);
        foreach (var n in new[] {a,b})
            Shape(n-4,top+30,8,6,"M0 6 L4 0 8 6 Z",Color(Gold));
        Card(a-10, top, 20, 30, 0);
        Card(b-10, top, 20, 30, 1);
        Card(m-10, bottom, 20, 30, 2);
    }

    public static FrameworkElement Workspace(bool after)
    {
        var d = new WhatsNewDiagrams();
        if (!after)
        {
            d.Chip(4, 4, 352, "工程     保存     加载兵种 MOD     诊断     教程");
            d.Box(4,30,65,174);
            d.Label(4,38,65,"Pack 文件",Muted,11);
            d.Chip(8,61,57,"▾  db");
            d.Chip(8,86,57,"▸  ui");
            d.Tree(74,30,155,174);
            d.Box(234,30,122,174,"DangerSoft",Red);
            d.Label(236,36,118,"种族 / 派系树",Red,12,true);
            d.Label(236,60,118,"▾  帝国");
            d.Label(236,81,118,"└  瑞克领",Muted);
            d.Label(236,102,118,"▸  震旦");
            d.Chip(240,128,110,"兵种库   /   MOD 兵种",Red,10);
            for (int i = 0; i < 3; i++) d.Card(245 + 35*i,155,27,41,i);
        }
        else
        {
            d.Chip(4,4,122,"◧   搜索种族    ⌄",Blue);
            d.Chip(130,4,95,"瑞克领    ⌄");
            d.Chip(229,4,127,"基底 MOD  4    ◨",Gold);
            d.Tree(4,30,352,92);
            d.Box(4,126,352,78,"Surface1","AccentBorder");
            d.Label(7,132,89,"宽幅军械库",Blue,12,true);
            d.Chip(156,130,62,"↓ 底部",Blue);
            d.Chip(222,130,62,"→ 右侧");
            d.Chip(288,130,62,"❐ 浮窗");
            for (int i = 0; i < 11; i++) d.Card(11+31*i,156,27,42,i);
        }
        return d._root;
    }

    public static FrameworkElement ModStack(bool after)
    {
        var d = new WhatsNewDiagrams();
        if (!after)
        {
            d.Box(5,5,168,157);
            d.Label(5,14,168,"常规种族",Muted,13,true);
            for (int i=0; i<3; i++) d.Card(21+48*i,48,39,60,i);
            d.Label(5,124,168,"找不到改写与新增兵种",Red);
            d.Box(183,5,172,157,"DangerSoft","DangerBorder");
            d.Label(183,14,172,"MOD 兵种",Red,13,true);
            for (int i=0; i<4; i++) d.Chip(194,40+29*i,150,$"Radious  ·  Part {i+1}");
            d.Chip(5,170,350,"重新打开工程   →   重新解码各卷 DB",Red,12,31);
        }
        else
        {
            d.Box(5,5,132,164);
            d.Label(6,10,130,"MOD 栈",Ink,12,true);
            d.Chip(11,32,120,"基底 MOD",Gold);
            d.Label(10,57,122,"Radious  1 → 2 → 3 → 4",Ink,10);
            d.Label(10,75,122,"后卷覆盖前卷",Muted,11);
            d.Chip(11,101,120,"扩展 MOD",Blue);
            d.Label(10,132,122,"☑ 并入种族",Blue);
            d.Label(137,67,29,"→",Blue,18);
            d.Box(166,5,189,164,"Surface1","AccentBorder");
            d.Label(166,11,189,"常规种族",Blue,12,true);
            string[] tags = ["改","新","扩"];
            for (int i=0; i<3; i++) d.Card(181+55*i,38,45,65,i,tags[i]);
            d.Box(173,111,175,51,Field,"GoldBorder");
            d.Label(173,116,175,"◆ 相对原版已改写",Gold,12,true);
            d.Label(173,137,175,"兵牌、名称、阶位",Ink,11);
            d.Chip(5,176,350,"⚡ .cache/ 毫秒热启动 · 绝不写入导出包","Success",12,27);
        }
        return d._root;
    }

    public static FrameworkElement Armory(bool after)
    {
        var d = new WhatsNewDiagrams();
        if (!after)
        {
            d.Tree(5,5,183,198);
            d.Box(194,5,161,198,"Surface1","DangerBorder");
            d.Chip(201,12,147,"搜索名称或 key …");
            for (int i=0; i<9; i++) d.Card(203+45*(i%3),41+44*(i/3),32,39,i*2);
            d.Box(344,41,4,127,Field,Field);
            d.Box(344,50,4,15,Red,Red);
            d.Label(196,176,156,"1,000+ 单位混排",Red);
        }
        else
        {
            d.Chip(4,4,111,"● 常规种族",Blue);
            d.Chip(119,4,115,"○ 扩展 MOD");
            d.Chip(238,4,117,"○ 未分配归属");
            int[] counts = [320,64,53,41,25,37,42,36,22];
            for (int i=0; i<ArmoryFilter.Classes.Length; i++)
            {
                int row = i < 5 ? 0 : 1, w = row == 0 ? 70 : 88;
                d.Chip(4+(i-5*row)*w,31+21*row,w-3,$"{ArmoryFilter.Classes[i].Label} {counts[i]}",i==1?Blue:Muted,10,19);
            }
            for (int i=0; i<5; i++) d.Chip(4+34*i,77,31,$"T{i+1}",i is 1 or 2 ? Blue : Muted);
            d.Chip(175,77,84,"全部来源 ▾");
            d.Chip(263,77,92,"未入树 ▾");
            d.Chip(4,102,67,"★ RoR",Gold);
            d.Chip(75,102,96,"按阶位排序 ▾");
            d.Chip(175,102,180,"紧凑     ● 标准     大图");
            for (int i=0; i<7; i++) d.Card(7+50*i,132,44,70,i,i%2==0?"T2":"T3");
        }
        return d._root;
    }

    private void DropSlot(int x, int w, string title)
    {
        Label(x,32,w,title,Muted,11);
        Put(new Rectangle { Stroke = Color(Blue), StrokeDashArray = new DoubleCollection {4,3},
            Fill = Color("AccentSoft"), RadiusX = 5, RadiusY = 5 }, x,50,w,80);
        Shape(x+w/2-11,60,22,17,"M0 17 L7 4 12 11 16 0 22 17Z",Color(Blue));
        Label(x,81,w,"拖入 PNG",Ink,11);
        Label(x,102,w,"选 PNG…",Blue,11,true);
    }

    public static FrameworkElement Appearance(bool after)
    {
        var d = new WhatsNewDiagrams();
        if (!after)
        {
            d.Chip(50,7,260,"①   左下 UI 素材库",Muted,13,32);
            d.Label(50,40,260,"↓",Red,14);
            d.Chip(50,61,260,"②   右键添加到当前包",Red,13,32);
            d.Label(50,94,260,"↓",Red,14);
            d.Chip(50,115,260,"③   回画布右键换图",Muted,13,32);
            d.Label(5,160,350,"易留 @fp 临时文件",Red,12,true);
            d.Label(5,181,350,"强制保留 _1.png 旧图",Red,12);
        }
        else
        {
            d.Box(4,4,352,200,"Surface1","AccentBorder");
            d.Label(9,10,90,"页签外观",Blue,13,true);
            d.Chip(102,8,245,"目标页签      EMP · 帝国         ▾");
            d.DropSlot(12,128,"背景图   16:10");
            d.DropSlot(148,80,"按钮图  1:1");
            d.Label(235,52,116,"☑ 保留旧图 _1.png",Gold,11);
            d.Chip(238,77,109,"一键规范图名",Gold);
            d.Chip(238,105,109,"清理闲置图");
            d.Chip(12,138,162,"本包已有图",Blue);
            d.Chip(179,138,168,"本地素材库");
            d.Box(12,165,335,32);
            d.Shape(20,171,34,20,"M0 15 L10 3 17 9 22 0 34 13 V20 H0Z",Color(Blue));
            d.Label(58,174,182,"background_images_emp.png",Ink,11);
            d.Chip(266,170,75,"应用",Blue);
        }
        return d._root;
    }

    public static FrameworkElement Wizard(bool after)
    {
        var d = new WhatsNewDiagrams();
        if (!after)
        {
            d.Chip(73,11,214,"新建空工程",Ink,13,33);
            d.Stroke("M180 44 V62 M175 57 L180 62 185 57",Red);
            d.Chip(43,68,274,"先导入 WUU 模板",Red,13,32);
            d.Label(5,108,350,"只改一条路线也要准备整套模板",Muted);
            d.Box(32,142,296,52,"DangerSoft","DangerBorder");
            d.Label(32,150,296,"直接使用空包",Red,12,true);
            d.Label(32,171,296,"缺少界面文件，无法创建页签",Ink,11);
        }
        else
        {
            d.Label(4,6,352,"新建战帮 Pack",Ink,14,true);
            d.Box(6,33,157,168);
            d.Chip(12,41,145,"① 原版起步 · 零模板",Blue,12,32);
            d.Label(12,78,145,"推荐   ·   按需覆盖",Gold,11,true);
            d.Chip(12,105,145,"② 原版 + 本地 TWUI",Muted,11,32);
            d.Chip(12,149,145,"③ WUU 模板",Muted,11,32);
            d.Label(162,48,30,"→",Blue,19);
            d.Box(192,33,163,168,"Surface1","AccentBorder");
            d.Label(193,41,161,"纯空包显示原版战帮树",Blue,12,true);
            d.Tree(203,62,141,83);
            d.Label(192,149,163,"首次改页签或换图时",Muted,11);
            d.Label(192,165,163,"确认提取本机纯净 TWUI",Ink,11);
            d.Label(192,181,163,"自动补齐 WARBANDS 解锁","Success",10);
        }
        return d._root;
    }
}
