using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WarbandStudio.Ui.Views;

/// <summary>
/// 战帮树工坊内置「帮助与实战教程」中心（v1.8.14 全功能对齐，支持检索与边查边做）。
/// </summary>
public partial class TutorialCenterWindow : Window
{
    public sealed record SectionBlock(string Heading, string Body, string? Callout = null, bool IsWarning = false);
    public sealed record KeyRow(string Shortcut, string Action);
    public sealed record Chapter(
        string Id,
        string Code,
        string ShortTitle,
        string Title,
        string Tagline,
        string Summary,
        IReadOnlyList<SectionBlock> Blocks,
        IReadOnlyList<KeyRow>? Shortcuts = null);

    private readonly List<Chapter> _allChapters;
    private readonly Action? _onLaunchTour;

    public TutorialCenterWindow(string appVersion, Action? onLaunchTour = null, string? initialChapterId = null)
    {
        InitializeComponent();
        _onLaunchTour = onLaunchTour;
        if (!string.IsNullOrWhiteSpace(appVersion))
            TxtVersionTag.Text = $"{appVersion} 全功能教程";

        _allChapters = BuildChapters();
        LstChapters.ItemsSource = _allChapters;

        var startIndex = 0;
        if (!string.IsNullOrWhiteSpace(initialChapterId))
        {
            var found = _allChapters.FindIndex(c => c.Id.Equals(initialChapterId, StringComparison.OrdinalIgnoreCase));
            if (found >= 0) startIndex = found;
        }
        LstChapters.SelectedIndex = startIndex;
    }

    public void SelectChapter(string chapterId)
    {
        TxtSearch.Text = "";
        LstChapters.ItemsSource = _allChapters;
        var idx = _allChapters.FindIndex(c => c.Id.Equals(chapterId, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) LstChapters.SelectedIndex = idx;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        var q = (TxtSearch.Text ?? "").Trim();
        if (q.Length == 0)
        {
            LstChapters.ItemsSource = _allChapters;
            if (LstChapters.SelectedItem is null && _allChapters.Count > 0) LstChapters.SelectedIndex = 0;
            return;
        }

        var filtered = _allChapters.Where(c =>
            c.ShortTitle.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            c.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            c.Tagline.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            c.Summary.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            c.Blocks.Any(b =>
                b.Heading.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                b.Body.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (b.Callout?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)) ||
            (c.Shortcuts?.Any(k =>
                k.Shortcut.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                k.Action.Contains(q, StringComparison.OrdinalIgnoreCase)) ?? false))
            .ToList();

        LstChapters.ItemsSource = filtered;
        if (filtered.Count > 0) LstChapters.SelectedIndex = 0;
    }

    private void OnChapterSelected(object sender, SelectionChangedEventArgs e)
    {
        if (LstChapters.SelectedItem is not Chapter ch) return;
        RenderChapter(ch);
        ReaderScroll.ScrollToTop();
    }

    private void RenderChapter(Chapter ch)
    {
        ContentHost.Children.Clear();

        var badge = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 2, 9, 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 8)
        };
        badge.SetResourceReference(Border.BackgroundProperty, "AeBrush.GoldSoft");
        badge.SetResourceReference(Border.BorderBrushProperty, "AeBrush.GoldBorder");
        var badgeTxt = new TextBlock
        {
            Text = $"CHAPTER {ch.Code} · {ch.Tagline}",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold
        };
        badgeTxt.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.Gold");
        badge.Child = badgeTxt;
        ContentHost.Children.Add(badge);

        ContentHost.Children.Add(new TextBlock
        {
            Text = ch.Title,
            FontSize = 23,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var summary = new TextBlock
        {
            Text = ch.Summary,
            FontSize = 13,
            LineHeight = 21,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 18)
        };
        summary.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.TextSecondary");
        ContentHost.Children.Add(summary);

        foreach (var b in ch.Blocks)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 14, 16, 14),
                Margin = new Thickness(0, 0, 0, 12)
            };
            card.SetResourceReference(Border.BackgroundProperty, "AeBrush.Surface1");
            card.SetResourceReference(Border.BorderBrushProperty, "AeBrush.Border");

            var stack = new StackPanel();
            var hRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var bar = new Border { Width = 3, Height = 14, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 8, 0) };
            bar.SetResourceReference(Border.BackgroundProperty, "AeBrush.Accent");
            hRow.Children.Add(bar);
            hRow.Children.Add(new TextBlock
            {
                Text = b.Heading,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            stack.Children.Add(hRow);

            var body = new TextBlock
            {
                Text = b.Body,
                FontSize = 12.5,
                LineHeight = 21,
                TextWrapping = TextWrapping.Wrap
            };
            body.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.TextPrimary");
            stack.Children.Add(body);

            if (!string.IsNullOrWhiteSpace(b.Callout))
            {
                var callout = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(11, 8, 11, 8),
                    Margin = new Thickness(0, 10, 0, 0)
                };
                callout.SetResourceReference(Border.BackgroundProperty, b.IsWarning ? "AeBrush.DangerSoft" : "AeBrush.GoldSoft");
                callout.SetResourceReference(Border.BorderBrushProperty, b.IsWarning ? "AeBrush.DangerBorder" : "AeBrush.GoldBorder");

                var cTxt = new TextBlock
                {
                    Text = b.Callout,
                    FontSize = 11.5,
                    LineHeight = 18,
                    TextWrapping = TextWrapping.Wrap
                };
                cTxt.SetResourceReference(TextBlock.ForegroundProperty, b.IsWarning ? "AeBrush.Danger" : "AeBrush.Gold");
                callout.Child = cTxt;
                stack.Children.Add(callout);
            }

            card.Child = stack;
            ContentHost.Children.Add(card);
        }

        if (ch.Shortcuts is { Count: > 0 })
        {
            var tableCard = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 14, 16, 12),
                Margin = new Thickness(0, 2, 0, 12)
            };
            tableCard.SetResourceReference(Border.BackgroundProperty, "AeBrush.Surface1");
            tableCard.SetResourceReference(Border.BorderBrushProperty, "AeBrush.Border");

            var tStack = new StackPanel();
            tStack.Children.Add(new TextBlock
            {
                Text = "快捷键一览表",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 10)
            });

            foreach (var row in ch.Shortcuts)
            {
                var g = new Grid { Margin = new Thickness(0, 0, 0, 7) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var keyBadge = new Border
                {
                    CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(8, 3, 8, 3),
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                keyBadge.SetResourceReference(Border.BackgroundProperty, "AeBrush.Surface2");
                keyBadge.SetResourceReference(Border.BorderBrushProperty, "AeBrush.BorderStrong");
                var keyTxt = new TextBlock { Text = row.Shortcut, FontSize = 11.5, FontWeight = FontWeights.SemiBold };
                keyTxt.SetResourceReference(TextBlock.FontFamilyProperty, "AeFont.Technical");
                keyTxt.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.Accent");
                keyBadge.Child = keyTxt;

                var desc = new TextBlock
                {
                    Text = row.Action,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                desc.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.TextSecondary");

                Grid.SetColumn(keyBadge, 0);
                Grid.SetColumn(desc, 1);
                g.Children.Add(keyBadge);
                g.Children.Add(desc);
                tStack.Children.Add(g);
            }

            tableCard.Child = tStack;
            ContentHost.Children.Add(tableCard);
        }
    }

    private void OnLaunchTour(object sender, RoutedEventArgs e)
    {
        _onLaunchTour?.Invoke();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private static List<Chapter> BuildChapters() =>
    [
        new("quickstart", "01", "5 分钟快速上手", "快速上手：从零完成第一个战帮 MOD",
            "首跑配置 · 创建工程 · 摆牌连线 · 保存验证",
            "WarbandStudio 内置原生 PFH5/DB 引擎、schema 与 rpfm_cli 4.7.4，无需提前安装 RPFM 或 Assembly Kit。按下面四步即可完成从打开到进游戏测试的完整闭环。",
            [
                new("第 1 步：配置《战锤 3》游戏根目录",
                    "首次启动时选择包含 data 文件夹的游戏根目录（例如 SteamLibrary\\steamapps\\common\\Total War WARHAMMER III）。\n" +
                    "工具会用它解析 100% 命中的兵牌图、中文地名/兵名、原版战帮继承、精英解锁，以及在保存前自动建立 RPFM 诊断依赖缓存。",
                    "如果首跑跳过了设置，随时可在左下「全局选项 → 选择目录…」补设。"),
                new("第 2 步：以「工程」方式打开或新建 MOD",
                    "• 改已有 MOD：在欢迎页点击「从 Pack 开始…」，选中你的 .pack。工坊会自动把源包复制到新工程的 packs/ 目录，原始文件绝对不会被改动。\n" +
                    "• 从零起步：点击「新建空工程…」，填写工程目录与「项目 key」（用于新兵组命名前缀），然后在「工程」菜单点击「导入 WUU 模板到工程」即可获得标准战帮骨架。",
                    "强烈建议给每个项目起一个简短唯一的英文字母项目 key（例如 myemp），新建/合并/拆出的兵组会自动按「项目key_页签_兵种」规范命名。"),
                new("第 3 步：加兵、摆位、建升级线",
                    "1. 在右侧「种族 / 派系」树中选择目标种族或传奇派系，画布会自动切到对应页签。\n" +
                    "2. 在右下「兵种库」搜兵种（支持中文名与 key），双击或直接拖进中间画布即可创建兵组。\n" +
                    "3. 左键拖动兵牌调整 1:1 游戏坐标；按住 Ctrl 或框选两个兵组，在左下角操作浮层点击「建立升级…」配置成本与等级条件。\n" +
                    "4. 如果需要新成本（金币 + 额外资源池），切换到右侧「成本工坊」创建，创建后立即出现在画布升级对话框的成本清单中。"),
                new("第 4 步：安全保存与进游戏测试",
                    "按 Ctrl+S 或点顶栏蓝色「保存 Pack」。保存时工具会自动完成：① 备份旧包到工程 old/；② 自动编译重复兵兼容与精英解锁；③ 校验战帮结构引用并跑一遍内置 RPFM 诊断；④ 无 Error 才原子替换目标 .pack。\n" +
                    "保存成功后，把工程 packs/ 下的 .pack 放进游戏 data 目录并在启动器勾选即可测试。",
                    "只要存在 Error（如坏引用或缺失外部兵种），保存会自动中止并弹出可复制的精确报错明细，绝不会损坏原包。", true),
            ]),

        new("projects", "02", "工程化与安全保存", "工程化管理、历史版本与多包协作",
            "目录隔离 · 自动备份 · 诊断包导出",
            "从 v1.5 起 WarbandStudio 采用工程化工作流：每个战帮 MOD 拥有独立工程目录、项目 key、历史版本库和记住的外部兵种 mod 列表。",
            [
                new("工程目录与识别清单",
                    "• project.json 记录工程的 Pack 目录、项目 key、已勾选的自动打开包列表以及记住的外部兵种 mod 路径。\n" +
                    "• 同一工程可放多个 .pack，在左侧文件树右键工程根节点 →「工程内的包…」可勾选下次打开工程时默认一并载入哪些包。\n" +
                    "• 点击顶栏「上次工程」可一键续接最近一次的工作现场。"),
                new("自动保存与 20 份历史版本还原",
                    "• 每次点击「保存 Pack」前，工具会自动把原包按时间戳备份到工程的 old/ 子文件夹（保留最近 20 份）。\n" +
                    "• 需要回滚时，点菜单「工程 → 历史版本…」或右键包节点选择「历史版本…」，双击任意备份即可一键安全还原。\n" +
                    "• 顶栏勾选「自动保存」后，每次编辑停顿约 2 秒会自动执行保存写回（同样保留备份）。"),
                new("保存前全量校验与诊断包导出",
                    "• 保存前同时执行「战帮结构引用校验（按最终覆盖结果检查，防悬空路线与残留科技/建筑条件）」和「内置 RPFM 诊断」。Error 阻止提交，Warning 提示并允许保存。\n" +
                    "• 遇到难以排查的异常时，点击工具栏「导出编辑与日志」，会打包一份包含底本 Pack、未保存编辑、撤销重做栈、外部兵种依赖和日志的 ZIP，方便离线复现与求助。"),
            ]),

        new("canvas", "03", "画布操作与原版继承", "1:1 战帮画布编辑与原版内容继承",
            "精确坐标 · 吸附对齐 · 连线拓扑 · 继承覆盖",
            "画布与《战锤 3》游戏内战帮面板 1:1 像素对齐：面板范围 1296×780，网格原点 (0,0) 锚定在 (316,43)，左侧 316px 为游戏选中信息区（兵牌切勿压入左侧虚线区）。",
            [
                new("原版战帮继承（v1.8.13+）",
                    "打开任意战帮 MOD 时，画布会自动合并显示当前 MOD 未替换的原版战帮页签、兵组、路线与成本；作者已在同页提供替代内容或显式删页时以当前 MOD 为准。\n" +
                    "纯浏览不会产生任何脏编辑；只有当你首次改动某个继承来的原版组或路线时，工坊才会在当前 MOD 中暂存覆盖记录，全程支持撤销/重做与保存重开。",
                    "这一机制让你无需整包抄写原版表，也能直观看到当前派系在游戏里的最终完整升级树。"),
                new("兵牌移动、吸附、多选与组管理",
                    "• 左键直接拖兵牌改坐标（松手即时生效）；按住 Shift 拖动可做精细微调；点选小幅手抖不会误挪。\n" +
                    "• 中键拖动画布平移，滚轮以鼠标为中心缩放；左键空白处拖拽可拉框多选整块兵组一起移动。\n" +
                    "• 左上角「吸附」按钮可展开 X 吸附 / Y 吸附 / 顶点吸附（50px 网格）；点选任意兵牌后也可在左下角浮层直接输入精确 X / Y 数值并「应用坐标」。\n" +
                    "• 多选多个组可「合并成一个组」（继承首个组坐标与页签，自动清理旧升级）；多兵组可在浮层或右键「拆分成单兵组」；右键支持「重命名兵组…」同步改写全部引用。"),
                new("升级路线、界面连线与「无连线」透视",
                    "• 连线箭头严格指向 parent → child；点中任意连线可打开升级对话框修改成本、最低等级、扣除等级、交换方向、添加反向「双向升级」或「调整画线」修改四个方向的出入口。\n" +
                    "• 选中连线后，若存在中间折线段，会出现暖金色方点手柄，拖动可调整 mid_link_offset（不同轴相向且 mid=0 的单折点无独立中间段，不显示手柄）。\n" +
                    "• 跨页升级无法在游戏内画线，工坊会自动勾选「只升级不连线」；同页也可以手动勾选只写升级逻辑不画线。\n" +
                    "• 点击左上角「无连线」开关，会把“有升级路线但没画界面线”的关系用临时黄色虚线透视出来（不写表），点击虚线即可直接编辑或补线。"),
            ]),

        new("tabs", "04", "页签、换图与显示隔离", "页签管理、TWUI 换图与派系显示控制",
            "新建/改名 · 落表文件 · 复制粘贴 · 反选隐藏",
            "战帮页签同时牵涉 DB（unit_upgrade_group_ui_categories）、TWUI（warband_upgrades.twui.xml）和两张图片（背景图 + 按钮图），工坊已将整条链路自动化。",
            [
                new("新建、重命名、复制粘贴与删除页签",
                    "• 在画布右侧悬空「页签」列点「＋ 新建页签」，可克隆现有母版页签，自动生成 TWUI 声明、两张贴图与 categories 行；支持自定义「落表文件名」（独占文件改名同步迁移，共享文件保留）。\n" +
                    "• 右键任意页签可执行：「重命名…」「换图…」「复制本页内容」「粘贴到此页」「从其他 mod 导入页签…」「删除页签…」。\n" +
                    "• 粘贴会生成独立兵组和升级 key，保留坐标、连线与科技/建筑条件（自动跳过跨页路线），不凭空改动军事组授权。\n" +
                    "• 删除页签会同步清理该页兵组、升级路线、连线及关联效果/科技/建筑条件，保存前可随时撤销。"),
                new("页签换图与左下 UI 素材库",
                    "• 在左下「UI 素材库」可导入自定义 .png 背景图或按钮图，右键「添加到当前包」放入工作包。\n" +
                    "• 在画布页签右键「换图…」时，缩略图面板会标出「🔒 在用」标记（复用别的页签在用图时会自动复制一份，绝不误覆盖原页签图）。\n" +
                    "• 右键换图网格里的多余素材还能直接「从包中删除」，保持包体整洁。"),
                new("允许显示的派系 / 种族（含反选模式）",
                    "• 右键页签 →「允许显示的派系 / 种族…」可精确控制该页签在游戏内对哪些种族或具体派系可见（底层自动写入带版本注释的 TWUI 回调）。\n" +
                    "• 默认（反选关闭）：种族名单 OR 派系名单 取并集显示；两者皆空则不限制。\n" +
                    "• 开启「反选」：改为隐藏名单——只选种族则隐藏整族；只选派系则隐藏所选派系；两者都选则仅隐藏“所选种族 ∩ 所选派系”的交集，其余按原条件显示。",
                    "页签显示名单仅控制游戏内界面可见性，不会篡改单位本身的军事组或派系专属许可。"),
            ]),

        new("units", "05", "兵种库、Mod 兵与权限", "兵种库、外部兵种 mod 与派系归属权限",
            "实时 DB · 工程记忆 · 蓝黄角标解读",
            "右侧「种族 / 派系」和「mod 兵种」直接读取原版、当前包和已加载参考包的实时数据库，无需任何离线静态缓存。",
            [
                new("原版兵种库与「未分配归属」",
                    "• 顶部「种族与派系」树按种族与传奇派系组织；下方兵种库支持按中文名或 unit key 实时检索。\n" +
                    "• 部分特殊单位或第三方兵种缺少标准种族/派系归属，切换单选框到「未分配归属」即可搜到并直接拖入画布。\n" +
                    "• 同一单位可以自由加入多个兵组、多个页签（已取消旧版灰显禁用限制），双击或拖拽即可加兵；从画布按住 Ctrl 拖回兵种库可移除该兵。"),
                new("外部兵种 mod 参考包（按工程自动记忆）",
                    "• 点顶栏「加载兵种 mod」导入其他作者的兵种包后，会自动切出它的新增单位并补齐兵牌图和中文名。\n" +
                    "• 工程会自动记住已加载的参考包路径，下次打开同一工程自动加载（若文件移动会提示跳过）；在「mod 兵种」树上可为单个 mod 勾选「按种族筛」，右键可卸载并取消自动加载记忆。"),
                new("彻底读懂画布兵牌的蓝 / 黄角标",
                    "• 无角标：该单位在当前所选种族/派系下拥有合法权限（军事组或正向专属许可）。\n" +
                    "• 蓝色角标（未分配派系权限）：该单位既不在任何军事组里，也没有任何派系专属正向许可（allowed=true）。\n" +
                    "• 黄色角标（非当前范围）：该单位有其他派系/种族的权限，但不包含当前所选范围。\n" +
                    "• 右键兵牌 →「添加归属」或「移除归属…」可精确管理军事组与派系专属许可（原版内置授权不可直接取消时会给出提示）。",
                    "记住核心原则：units_to_exclusive_faction_permissions 是“正向授予”，而不是黑名单限制；加兵时若单位已有当前范围归属，工坊会保留原状不会擅自扩权。"),
            ]),

        new("costs", "06", "成本工坊与多资源", "成本工坊：三表联动与多资源池配置",
            "金币符号 · 多资源追加/替换 · 改名迁移",
            "右侧第三页「成本工坊」用于创建和编辑战帮升级成本，一次提交自动维护三张底层表，告别手写表漏行与错位。",
            [
                new("确认目标包与三表关系",
                    "• 成本工坊顶部暖金提示条会明确显示当前正在写入哪一个 .pack（切换中间画布页签会跟着切换目标包）。\n" +
                    "• 每条成本对应三张表：resource_costs_tables（成本 ID 与金币 treasury_cost）、pooled_resource_factor_junctions_tables（资源池挂点）、resource_cost_pooled_resource_junctions_tables（成本与资源的扣费金额）。"),
                new("金币与多资源池编辑流程",
                    "1. 在「① 成本 ID」下拉选择已有成本（自动回填全部数值）或直接输入全新 ID。\n" +
                    "2. 在「② 金币消耗」填带符号整数：**负数 = 消耗金币**（如 -400），正数 = 获得金币，0 = 不花金币。\n" +
                    "3. 在「③ 选用其他资源」搜索或展开全量资源列表（例如骑士道、粮食、血吻、誓约金等），填带符号数额。\n" +
                    "4. 多资源操作：点「追加资源」新增一条而不覆盖旧资源；选中「已有资源关联」里的某条后可点「替换当前」或「移除选中」。\n" +
                    "5. 确认底部「落表预览」无误后点击「新建成本 / 保存修改」，最后记得保存 Pack 正式落盘。",
                    "切记：战锤 3 的消耗全部写负数！如果你填了正数 400，进游戏里升级反而会给玩家发 400 块钱。", true),
                new("成本 ID 重命名与安全删除",
                    "• 点击「重命名…」修改成本 ID 时，工坊会同步迁移该成本的所有资源关联并自动更新引用它的升级路线，旧 ID 会在保存时清理干净。\n" +
                    "• 删除成本仅对当前包已有成本启用；操作均进入待保存事务，支持撤销重做。"),
            ]),

        new("duplicates", "07", "重复兵兼容与冲突", "重复兵自动编译与规则冲突处理",
            "跨组复用 · 零 AI 开销 · 冲突引导",
            "《战锤 3》原版引擎不允许同一个单位同时拥有多套独立的战帮来源身份，WarbandStudio 从 v1.8.7 起内置了全自动兼容编译器。",
            [
                new("什么时候会触发重复兵编译？",
                    "只要你在画布拖拽、加兵、拆合组、复制页签或直接编辑表时，让同一个单位 key 同时出现在多个兵组或页签中，保存时工坊会自动检测并编译兼容方案，不需要你手动改脚本或写隐藏资源池。\n" +
                    "兼容源清单随 Pack 保存，下次重开自动还原成干净的逻辑视图；如果后续删掉重复位置，派生路线与预算配置也会自动清理。"),
                new("本地玩家专属账本（高性能零 AI 负担）",
                    "从 v1.8.8 起，重复兵兼容资源池仅对本地玩家派系初始化和刷新，完全跳过世界派系与 AI 回合遍历，不拖慢过回合速度，也不影响金币、血液、行省尸体或恶名等原版结算。"),
                new("保存时弹出「选择重复兵的升级规则」怎么办？",
                    "当同一派系在两个不同位置对同一个单位配置了重叠成本或共同升级条件，原生引擎无法仅凭页签区分时，保存前会弹出「选择重复兵的升级规则」窗口。\n" +
                    "请逐项展开下拉框明确选择你希望生效的规则后点「应用选择并继续保存」；若点「取消保存」，所有未保存编辑会原样保留不会丢失。"),
            ]),

        new("table_ai", "08", "原生表编辑与 MCP AI", "原生 DB 表编辑器与 MCP AI 协作接口",
            "双击改表 · 引用闭包 · AI 实时联动",
            "除了可视化画布，WarbandStudio 还提供原生高速 DB 表视图和标准 MCP AI 协议接口，满足精细调参和批量搭建需求。",
            [
                new("双击文件树直接编辑 DB 数据表",
                    "• 在左侧「工程与 Pack」文件树中双击任意 DB 表文件，中间栏会打开原生 DataGrid 表视图。\n" +
                    "• 直接双击单元格修改并回车提交，支持按 schema 类型安全回写；修改主键或重命名兵组时，会自动沿引用闭包同步所有直接与间接关联表。\n" +
                    "• 表格内同样支持 Ctrl+Z 撤销、Ctrl+Y 重做、Ctrl+S 保存，并会在保存前等待最后一个单元格提交完成。"),
                new("使用 MCP AI 接口协同搭建战帮树",
                    "• 点击顶栏「AI 接口」按钮打开 MCP 配置窗口，支持两种工作模式：\n" +
                    "  1. **当前工坊窗口（实时联动）**：点「启用当前窗口接口」后复制 JSON 配置给你的 MCP 客户端（如 Claude / Codex / Antigravity 等），AI 的每次操作都会实时反映在你的画布和表视图中，批量编辑合并为单步撤销。\n" +
                    "  2. **独立会话（后台无头）**：由 MCP 客户端自动拉起无头进程，共用同一套编辑、校验与保存管线。\n" +
                    "• 支持工程、兵组、路线、页签、成本、授权、表编辑、素材、历史版本、诊断与保存全套工具。"),
            ]),

        new("shortcuts", "09", "快捷键与排错速查", "快捷键速查与常见问题排错指南",
            "效率热键 · 常见报错 · 自救方案",
            "常用操作快捷键汇总，以及 MOD 作者最常遇到的 6 类问题排查清单。",
            [
                new("常见报错与排查 1：保存失败并弹出详细报错窗口",
                    "• 现象：保存中止，弹出具体表路径、数据行号、字段名与 unit key。\n" +
                    "• 原因：常见于引用了外部兵种 mod 的单位但未在工坊加载该参考包，或手改表造成了断链/非法枚举。\n" +
                    "• 解决：先点「加载兵种 mod」载入依赖包再保存；若为坏引用，双击左侧对应表定位行号修正。原包在报错时绝不会被覆盖。"),
                new("常见报错与排查 2：新建页签在游戏里不显示",
                    "• 原因：游戏只渲染 warband_upgrades.twui.xml 中声明过的页签，或当前派系被「允许显示的派系 / 种族」排除了。\n" +
                    "• 解决：务必通过工坊「＋ 新建页签」或「从其他 mod 导入页签」创建，切勿只在 categories 表手填未知 key；并右键页签核对「允许显示的派系 / 种族」设置。"),
                new("常见报错与排查 3：画布里看不到连线 / 成本扣成加钱 / 缺兵牌图",
                    "• 没连线：跨页路线游戏本身不能画线；同页可开启左上角「无连线」查看黄色虚线并点选补线。\n" +
                    "• 升级反而加钱：成本工坊里金币和资源消耗必须填**负数**（如 -500）。\n" +
                    "• 缺兵牌图：检查左下「全局选项」游戏目录是否正确指向含 data 的根目录，若为第三方兵种请加载其兵种 mod，并查看日志（工具 → 打开日志所在目录）中的缺失候选名。"),
            ],
            [
                new("Ctrl + S", "保存当前 Pack（画布、表视图与主窗口通用）"),
                new("Ctrl + Z / Ctrl + Y", "撤销 / 重做上一步编辑（画布与表视图统一事务栈）"),
                new("F1", "打开或切换到「帮助与实战教程」中心"),
                new("左键拖动兵牌", "移动兵组坐标（结合左上「吸附」对齐 50px 网格）"),
                new("Shift + 拖动兵牌", "精细微调兵组坐标"),
                new("鼠标中键拖动 / 滚轮", "平移画布视图 / 以光标为中心缩放画布"),
                new("空白处左键框选", "多选多个兵组（支持整块拖动、合并或批量改页签）"),
                new("Ctrl + 拖牌到右侧兵种库", "从当前兵组中快速移除该兵种"),
                new("右键兵牌 / 右键页签", "打开上下文菜单（归属授权、拆组、换图、复制粘贴、显示隔离等）"),
                new("双击文件树 DB 表", "在中间栏打开原生可编辑表视图"),
                new("← / → / Enter / Esc", "在交互式聚光灯引导中切换步骤或退出"),
            ]),
    ];
}
