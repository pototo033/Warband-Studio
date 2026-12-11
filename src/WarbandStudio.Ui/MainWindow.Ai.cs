using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using WarbandStudio.Ui.Services.Ai;

namespace WarbandStudio.Ui;

public partial class MainWindow
{
    private AiPipeHost? _aiHost;
    private bool _aiExecuting;
    private bool _aiClosedHooked;

    private Task<object?> DispatchAiAsync(Func<Task<object?>> action) => Dispatcher.InvokeAsync(async () =>
    {
        var enabled = IsEnabled;
        _aiExecuting = true;
        IsEnabled = false;
        try { return await action(); }
        finally { _aiExecuting = false; IsEnabled = enabled; }
    }).Task.Unwrap();

    private void OnAiInterface(object sender, RoutedEventArgs e)
    {
        var dialog = new Window
        {
            Title = "AI 接口 · MCP",
            Owner = this,
            Width = 760,
            Height = 560,
            MinWidth = 600,
            MinHeight = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        dialog.SetResourceReference(BackgroundProperty, "AeBrush.Canvas");
        dialog.SetResourceReference(ForegroundProperty, "AeBrush.TextPrimary");
        dialog.SetResourceReference(FontFamilyProperty, "AppFont");

        var root = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };

        // 顶部标题与运行态提示卡
        var topStack = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        var accent = new Border { Width = 3.5, Height = 16, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 9, 0) };
        accent.SetResourceReference(Border.BackgroundProperty, "AeBrush.Gold");
        titleRow.Children.Add(accent);
        titleRow.Children.Add(new TextBlock { Text = "MCP AI 协作接口", FontSize = 17, FontWeight = FontWeights.SemiBold });
        var stateBadge = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(9, 2, 9, 2), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var stateBadgeText = new TextBlock { FontSize = 11, FontWeight = FontWeights.SemiBold };
        stateBadge.Child = stateBadgeText;
        titleRow.Children.Add(stateBadge);
        topStack.Children.Add(titleRow);

        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 19 };
        status.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.TextSecondary");
        topStack.Children.Add(status);
        DockPanel.SetDock(topStack, Dock.Top);
        root.Children.Add(topStack);

        // 底部说明 + 按钮栏
        var bottomStack = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var buttons = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        var enable = new Button { Content = "启用当前窗口接口", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 4) };
        enable.SetResourceReference(StyleProperty, "AeButton.Primary");
        var stop = new Button { Content = "关闭当前窗口接口", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 4) };
        stop.SetResourceReference(StyleProperty, "AeButton.Danger");
        var copy = new Button { Content = "复制所选 MCP 配置", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 4) };
        copy.SetResourceReference(StyleProperty, "AeButton.Gold");
        var close = new Button { Content = "关闭", Padding = new Thickness(12, 5, 12, 5), IsCancel = true, Margin = new Thickness(0, 0, 0, 4) };
        buttons.Children.Add(enable);
        buttons.Children.Add(stop);
        buttons.Children.Add(copy);
        buttons.Children.Add(close);
        bottomStack.Children.Add(buttons);

        var footerNote = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(10, 8, 10, 8) };
        footerNote.SetResourceReference(Border.BackgroundProperty, "AeBrush.Surface1");
        footerNote.SetResourceReference(Border.BorderBrushProperty, "AeBrush.Border");
        var noteText = new TextBlock
        {
            Text = "独立会话由 MCP 客户端拉起并共享同一套编辑核心。支持工程、兵组、路线、页签、成本、授权、表编辑、撤销重做、诊断与保存；批量编辑合并为单步撤销且失败原子回滚。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11.5,
            LineHeight = 17
        };
        noteText.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.TextSecondary");
        footerNote.Child = noteText;
        bottomStack.Children.Add(footerNote);
        DockPanel.SetDock(bottomStack, Dock.Bottom);
        root.Children.Add(bottomStack);

        // 中部 JSON 配置选项卡
        var tabs = new TabControl();
        var current = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(10, 8, 10, 8),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        current.SetResourceReference(FontFamilyProperty, "AeFont.Technical");
        var separate = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top,
            Padding = new Thickness(10, 8, 10, 8),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        separate.SetResourceReference(FontFamilyProperty, "AeFont.Technical");
        tabs.Items.Add(new TabItem { Header = "当前工坊窗口（实时联动）", Content = current });
        tabs.Items.Add(new TabItem { Header = "独立会话（后台无头）", Content = separate });
        root.Children.Add(tabs);

        var executable = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "WarbandStudio.exe");
        string Configuration(string[] arguments) => JsonSerializer.Serialize(new
        {
            mcpServers = new Dictionary<string, object> { ["warband-studio"] = new { command = executable, args = arguments } }
        }, new JsonSerializerOptions { WriteIndented = true });
        separate.Text = Configuration(["--mcp-stdio"]);

        void Refresh()
        {
            var running = _aiHost is not null;
            stateBadgeText.Text = running ? "● 接口已启用" : "○ 未启用";
            stateBadge.SetResourceReference(Border.BackgroundProperty, running ? "AeBrush.SuccessSoft" : "AeBrush.Surface3");
            stateBadge.SetResourceReference(Border.BorderBrushProperty, running ? "AeBrush.Success" : "AeBrush.BorderStrong");
            stateBadgeText.SetResourceReference(TextBlock.ForegroundProperty, running ? "AeBrush.Success" : "AeBrush.TextMuted");
            stop.IsEnabled = running;

            status.Text = running
                ? "当前窗口接口运行中。复制下方 JSON 到你的 MCP 客户端即可直连本窗口；关闭工坊后连接配置自动失效。"
                : "启用后，AI 可通过 MCP 查询和编辑当前工坊窗口。所有修改实时同步至画布与表视图，保存沿用备份及 RPFM 校验。";
            current.Text = running
                ? Configuration(["--mcp-stdio", "--connect", _aiHost!.PipeName])
                : "请先点击下方「启用当前窗口接口」以生成当前窗口连接配置。";
        }

        enable.Click += (_, _) =>
        {
            if (_aiHost is null)
            {
                _aiHost = new AiPipeHost(new AiSession(_vm, DispatchAiAsync));
                _aiHost.Start();
                if (!_aiClosedHooked)
                {
                    _aiClosedHooked = true;
                    Closed += async (_, _) => { if (_aiHost is { } host) await host.DisposeAsync(); };
                }
            }
            Refresh();
        };

        stop.Click += async (_, _) =>
        {
            var host = _aiHost;
            _aiHost = null;
            enable.IsEnabled = false;
            stop.IsEnabled = false;
            try { if (host is not null) await host.DisposeAsync(); }
            finally { enable.IsEnabled = true; Refresh(); }
        };

        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(tabs.SelectedIndex == 1 ? separate.Text : current.Text);
                copy.Content = "已复制到剪贴板 ✓";
            }
            catch { }
        };

        Refresh();
        dialog.Content = root;
        dialog.ShowDialog();
    }
}
