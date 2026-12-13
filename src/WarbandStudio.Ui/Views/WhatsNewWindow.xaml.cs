using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WarbandStudio.Ui.Views;

public partial class WhatsNewWindow : Window
{
    public const string ReleaseKey = "v2.0-redesign";

    private sealed record Change(string Old, string New);
    private sealed record Topic(string Number, string Title, string Tag, string Summary,
        string Before, string After, Change[] Notes, string Location, string Chapter, Func<bool, FrameworkElement> Draw)
    {
        public override string ToString() => Title;
    }

    private static readonly Topic[] Pages =
    [
        new("01", "融合工作台布局", "顶部选派系 · 三态停靠", "把常用筛选放到画布上方，让兵牌和升级路线同时看得清。",
            "种族树挤占右栏，兵牌只能排成窄列。", "选择范围始终可见，军械库可按屏幕调整。",
            [new("在右侧树中逐级展开种族和派系。", "在顶部搜种族，再选派系，画布跟随切换。"),
             new("兵种库和成本工坊共用狭窄侧栏。", "军械库可放底部、右侧或浮窗，工程记住位置。")],
            "入口　画布上方的种族与派系栏 · 军械库右上角的停靠按钮", "units", WhatsNewDiagrams.Workspace),
        new("02", "基底 MOD 与项目缓存", "多卷顺序 · 改写对比", "按工程管理基础大修与扩展兵种，悬停兵牌即可核对改动来源。",
            "分卷混在一起，重开还要重新解码。", "多卷按序覆盖，项目索引可重复使用。",
            [new("需要逐个在 MOD 兵种里找大修单位。", "按作者顺序添加基底卷，后卷覆盖同名记录。"),
             new("重新打开工程要重复读取大量 DB。", "文件未变时复用 .cache/，必要时可手动重建。")],
            "入口　左侧「MOD 栈」或画布上方的基底 MOD 胶囊", "modstack", WhatsNewDiagrams.ModStack),
        new("03", "宽幅军械库多维筛选", "类别 · 阶位 · 来源 · 精锐", "先缩小兵种范围，再按名称、阶位或招募费排序。",
            "相似名字混排，长列表反复滚动。", "组合筛选后集中对比大兵牌。",
            [new("记不清兵种名时，只能逐张翻找。", "先选大类，再多选 T1–T5，结合来源与入树状态。"),
             new("缺少归属的单位难从种族列表找到。", "切到「未分配归属」，或单独浏览扩展 MOD。")],
            "入口　底部军械库的专区、分类与筛选栏 · 双击或拖入画布加兵", "units", WhatsNewDiagrams.Armory),
        new("04", "「页签外观」一步换图", "拖放 PNG · 即时预览", "先选目标页签和槽位，直接拖图或应用素材，保存前即可核对效果。",
            "先入包再换图，容易遗留中间文件。", "直写实际图名，旧图副本可选。",
            [new("导入、添加到包、回画布换图分三步。", "把 PNG 拖到背景或按钮槽，也可双击已有素材。"),
             new("旧名和备份图混在一起，整理费时。", "按需规范图名，核对闲置清单后可整批清理。")],
            "入口　左侧「页签外观」或右键画布页签 →「页签外观 / 换图…」", "tabs", WhatsNewDiagrams.Appearance),
        new("05", "零模板原版起步", "三种起点 · 按需提取", "制作原版兼容补丁时，可以从空白 Pack 开始，只保存需要覆盖的内容。",
            "空包缺界面，常要先导入完整模板。", "选空白包就能在工坊查看原版战帮树。",
            [new("只想改一条原版路线，也要先找底包。", "新建空白包，直接在继承的原版树上编辑。"),
             new("建页签前要自行准备界面和文化解锁。", "首次改界面时确认提取 TWUI，按需补齐文化解锁。")],
            "入口　新建工程后点工具栏「＋ 新建战帮…」，或从欢迎页选择原版起步", "quickstart", WhatsNewDiagrams.Wizard)
    ];

    private readonly Action? _launchTour;
    private readonly Action<string>? _openManual;
    private readonly Action? _markSeen;

    public WhatsNewWindow(string appVersion, Action? launchTour = null, Action<string>? openManual = null, Action? markSeen = null)
    {
        InitializeComponent();
        _launchTour = launchTour;
        _openManual = openManual;
        _markSeen = markSeen;
        Title = $"战帮树工坊 · 更新说明 {appVersion}";
        VersionLabel.Text = appVersion;
        Topics.ItemsSource = Pages;
        Topics.SelectedIndex = 0;
    }

    private void SelectTopic(object sender, SelectionChangedEventArgs e)
    {
        if (Topics.SelectedItem is not Topic page) return;
        int index = Topics.SelectedIndex;
        Stage.DataContext = page;
        BeforeVisual.Child = page.Draw(false);
        AfterVisual.Child = page.Draw(true);
        Stage.ScrollToTop();
        Topics.ScrollIntoView(page);
        ProgressLabel.Text = $"{page.Number} / {Pages.Length:00}";
        BtnPrevious.IsEnabled = index > 0;
        BtnNext.Content = index == Pages.Length - 1 ? "开始体验" : "下一步 →";
        Dots.Children.Clear();
        for (int i = 0; i < Pages.Length; i++)
        {
            var dot = new Border { Width = i == index ? 20 : 6, Height = 6, CornerRadius = new(3), Margin = new(2,0,2,0) };
            dot.SetResourceReference(Border.BackgroundProperty, i == index ? "AeBrush.Accent" : "AeBrush.BorderStrong");
            Dots.Children.Add(dot);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        if (ChkDontAutoShow.IsChecked == true) _markSeen?.Invoke();
        base.OnClosed(e);
    }

    private void LaunchTour(object sender, RoutedEventArgs e)
    {
        Close();
        _launchTour?.Invoke();
    }

    private void OpenManual(object sender, RoutedEventArgs e)
    {
        var chapter = Pages[Topics.SelectedIndex].Chapter;
        Close();
        _openManual?.Invoke(chapter);
    }

    private void Previous(object sender, RoutedEventArgs e) => Topics.SelectedIndex = Math.Max(0, Topics.SelectedIndex - 1);
    private void Next(object sender, RoutedEventArgs e)
    {
        if (Topics.SelectedIndex == Pages.Length - 1) Close();
        else Topics.SelectedIndex++;
    }

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left: Previous(sender, e); break;
            case Key.Right:
            case Key.Enter: Next(sender, e); break;
            case Key.Escape: Close(); break;
            default: return;
        }
        e.Handled = true;
    }
}
