using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using WarbandStudio.Pack;

namespace WarbandStudio.Ui.Views;

/// <summary>保存前显式选择冲突规则；关闭或取消都不会提交半份选择。</summary>
public sealed class UpgradeRulesWindow : Window
{
    public Dictionary<string, string> Choices { get; } = new();

    public UpgradeRulesWindow(IReadOnlyList<UpgradeRuleConflict> conflicts)
    {
        Title = "选择重复兵的升级规则";
        Width = 860;
        Height = 650;
        MinWidth = 620;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "AeBrush.Canvas");
        SetResourceReference(ForegroundProperty, "AeBrush.TextPrimary");
        SetResourceReference(FontFamilyProperty, "AppFont");

        var root = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };
        Content = root;

        var notice = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 14)
        };
        notice.SetResourceReference(Border.BackgroundProperty, "AeBrush.GoldSoft");
        notice.SetResourceReference(Border.BorderBrushProperty, "AeBrush.GoldBorder");
        var noticeStack = new StackPanel();
        var title = new TextBlock { Text = "检测到同一单位存在重叠的原生升级规则", FontSize = 14, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.Gold");
        var info = new TextBlock
        {
            Text = "同一实际单位的原生升级无法仅靠页签区分重叠规则。请为下方每项冲突明确选择适用规则；若取消，所有未保存编辑将完整保留。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            LineHeight = 18
        };
        info.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.TextSecondary");
        noticeStack.Children.Add(title);
        noticeStack.Children.Add(info);
        notice.Child = noticeStack;
        DockPanel.SetDock(notice, Dock.Top);
        root.Children.Add(notice);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);

        // 保持 apply 在首位、cancel 在后以兼容 UI 自动化测试契约
        var apply = new Button { Content = "应用选择并继续保存", Padding = new Thickness(18, 6, 18, 6), IsDefault = true };
        apply.SetResourceReference(StyleProperty, "AeButton.Primary");
        var cancel = new Button { Content = "取消保存", IsCancel = true, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(8, 0, 0, 0) };
        buttons.Children.Add(apply);
        buttons.Children.Add(cancel);

        var body = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var selectors = new List<(UpgradeRuleConflict Conflict, ComboBox Selector)>();
        foreach (var conflict in conflicts)
        {
            // 保持 StackPanel 直接作为 body 子元素、ComboBox 直接作为其子元素以兼容测试遍历
            var panel = new StackPanel { Margin = new Thickness(0, 0, 8, 14) };
            panel.SetResourceReference(Panel.BackgroundProperty, "AeBrush.Surface1");

            var descHeader = new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 9, 12, 8),
                Margin = new Thickness(0, 0, 0, 8)
            };
            descHeader.SetResourceReference(Border.BorderBrushProperty, "AeBrush.Border");
            descHeader.Child = new TextBlock
            {
                Text = conflict.Description,
                TextWrapping = TextWrapping.Wrap,
                FontWeight = FontWeights.SemiBold,
                LineHeight = 19
            };
            panel.Children.Add(descHeader);

            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding(nameof(UpgradeRuleOption.Label)));
            text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            text.SetValue(FrameworkElement.MaxWidthProperty, 720d);
            var selector = new ComboBox
            {
                ItemsSource = conflict.Options,
                ItemTemplate = new DataTemplate { VisualTree = text },
                SelectedIndex = -1,
                MinHeight = 34,
                MaxDropDownHeight = 320,
                Margin = new Thickness(12, 0, 12, 12)
            };
            panel.Children.Add(selector);
            selectors.Add((conflict, selector));
            body.Children.Add(panel);
        }

        apply.Click += (_, _) =>
        {
            if (selectors.Any(x => x.Selector.SelectedItem is not UpgradeRuleOption))
            {
                MessageBox.Show(this, "请为所有冲突选择适用规则，或取消保存。", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            foreach (var (conflict, selector) in selectors)
                Choices[conflict.Id] = ((UpgradeRuleOption)selector.SelectedItem).Id;
            DialogResult = true;
        };
    }
}
