using System.Windows;
using System.Windows.Controls;

namespace WarbandStudio.Ui.Views;

public sealed class SaveFailureDialog : Window
{
    public SaveFailureDialog(string detail)
    {
        Title = "保存 / 导出失败";
        Width = 860;
        Height = 480;
        MinWidth = 560;
        MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "AeBrush.Canvas");
        SetResourceReference(ForegroundProperty, "AeBrush.TextPrimary");
        SetResourceReference(FontFamilyProperty, "AppFont");

        var panel = new DockPanel { Margin = new Thickness(20, 18, 20, 18) };

        var header = new Border
        {
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 12)
        };
        header.SetResourceReference(Border.BackgroundProperty, "AeBrush.DangerSoft");
        header.SetResourceReference(Border.BorderBrushProperty, "AeBrush.DangerBorder");
        var headerStack = new StackPanel();
        var title = new TextBlock { Text = "保存校验未通过，原包与未保存编辑均已安全保留", FontSize = 14, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.Danger");
        var sub = new TextBlock { Text = "请根据下方表路径、行号与 key 修正后重试，或导出编辑与日志 ZIP 用于复现排查。", FontSize = 11.5, Margin = new Thickness(0, 3, 0, 0) };
        sub.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.TextSecondary");
        headerStack.Children.Add(title);
        headerStack.Children.Add(sub);
        header.Child = headerStack;
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var copy = new Button { Content = "复制错误信息", Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) => { try { Clipboard.SetText(detail); copy.Content = "已复制 ✓"; } catch { } };
        var export = new Button { Content = "导出编辑与日志…", Padding = new Thickness(14, 5, 14, 5), Margin = new Thickness(0, 0, 8, 0) };
        export.SetResourceReference(StyleProperty, "AeButton.Gold");
        export.Click += (_, _) => DialogResult = true;
        var close = new Button { Content = "关闭", IsCancel = true, Padding = new Thickness(14, 5, 14, 5) };
        close.SetResourceReference(StyleProperty, "AeButton.Primary");
        buttons.Children.Add(copy);
        buttons.Children.Add(export);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);

        var text = new TextBox
        {
            Text = detail,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            FontSize = 12,
            Padding = new Thickness(10, 8, 10, 8),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        text.SetResourceReference(FontFamilyProperty, "AeFont.Technical");
        panel.Children.Add(text);
        Content = panel;
    }
}
