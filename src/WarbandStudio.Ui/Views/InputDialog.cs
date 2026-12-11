using System.Windows;
using System.Windows.Controls;

namespace WarbandStudio.Ui.Views;

/// <summary>
/// 主题统一的短文本输入弹窗（跨平台友好，不依赖 WinForms）。
/// </summary>
public static class InputDialog
{
    public static string? Ask(string title, string prompt, string initial = "", Window? owner = null)
    {
        var win = new Window
        {
            Title = title,
            Width = 480,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = owner ?? Application.Current?.MainWindow,
            ResizeMode = ResizeMode.NoResize,
        };
        win.SetResourceReference(Window.BackgroundProperty, "AeBrush.Canvas");
        win.SetResourceReference(Window.ForegroundProperty, "AeBrush.TextPrimary");
        win.SetResourceReference(Window.FontFamilyProperty, "AppFont");

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };

        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        var bar = new Border { Width = 3, Height = 15, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 8, 0) };
        bar.SetResourceReference(Border.BackgroundProperty, "AeBrush.Accent");
        header.Children.Add(bar);
        header.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(header);

        var promptText = new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, 0, 0, 10) };
        promptText.SetResourceReference(TextBlock.ForegroundProperty, "AeBrush.TextSecondary");
        panel.Children.Add(promptText);

        var box = new TextBox { Text = initial, MinHeight = 30 };
        box.SelectAll();
        panel.Children.Add(box);

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = "取消", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var ok = new Button { Content = "确定", Padding = new Thickness(18, 4, 18, 4), IsDefault = true };
        ok.SetResourceReference(FrameworkElement.StyleProperty, "AeButton.Primary");

        string? result = null;
        ok.Click += (_, _) => { result = box.Text; win.DialogResult = true; };
        cancel.Click += (_, _) => { win.DialogResult = false; };
        row.Children.Add(cancel);
        row.Children.Add(ok);
        panel.Children.Add(row);

        win.Content = panel;
        box.Focus();
        return win.ShowDialog() == true ? result : null;
    }
}
