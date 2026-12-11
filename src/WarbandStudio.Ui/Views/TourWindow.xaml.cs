using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace WarbandStudio.Ui.Views;

/// <summary>
/// 交互式暗幕聚光灯引导窗口：
///   · 镂空暗幕聚焦主窗口指定区域，自动适配 DPI 与窗口缩放；
///   · 支持步骤前置动作（自动切换对应 Tab 页签后再定位目标）；
///   · 支持键盘 ← / → / Enter / Esc 导航，同时复用为面板小问号「?」的单步帮助卡。
/// </summary>
public partial class TourWindow : Window
{
    public sealed record Step(
        string Target,
        string Badge,
        string Title,
        string Body,
        string? Tip = null,
        Action? BeforeShow = null);

    private readonly Window _owner;
    private readonly List<Step> _steps;
    private readonly bool _single;
    private readonly Action? _openManual;
    private int _at;

    public TourWindow(Window owner, List<Step> steps, bool single = false, Action? openManual = null)
    {
        InitializeComponent();
        _owner = owner;
        _steps = steps;
        _single = single;
        _openManual = openManual;

        if (single)
        {
            BtnPrev.Visibility = Visibility.Collapsed;
            BtnSkip.Visibility = Visibility.Collapsed;
            DotsPanel.Visibility = Visibility.Collapsed;
            BtnNext.Content = "知道了";
        }
        if (openManual is null)
            BtnOpenManual.Visibility = Visibility.Collapsed;

        Owner = owner;
        Loaded += (_, _) =>
        {
            SyncBounds();
            _ = ShowStepAsync(0);
            Focus();
        };
        owner.LocationChanged += (_, _) => { SyncBounds(); UpdateCurrentGeometry(); };
        owner.SizeChanged += (_, _) => { SyncBounds(); UpdateCurrentGeometry(); };
    }

    private void SyncBounds()
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(_owner);
            var origin = _owner.PointToScreen(new Point(0, 0));
            Left = origin.X / dpi.DpiScaleX;
            Top = origin.Y / dpi.DpiScaleY;
            Width = _owner.ActualWidth;
            Height = _owner.ActualHeight;
        }
        catch { }
    }

    private async Task ShowStepAsync(int i)
    {
        if (i < 0 || i >= _steps.Count) return;
        _at = i;
        var st = _steps[i];

        try { st.BeforeShow?.Invoke(); }
        catch { }

        // 等待主窗口切页/布局完成后再量坐标
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        RenderStep(st);
    }

    private void RenderStep(Step st)
    {
        TxtBadge.Text = string.IsNullOrWhiteSpace(st.Badge) ? "功能说明" : st.Badge;
        TxtTitle.Text = st.Title;
        TxtBody.Text = st.Body;
        TxtStepNo.Text = _single ? "" : $"{_at + 1:D2} / {_steps.Count:D2}";

        if (!string.IsNullOrWhiteSpace(st.Tip))
        {
            TxtTip.Text = st.Tip;
            TipBox.Visibility = Visibility.Visible;
        }
        else
        {
            TipBox.Visibility = Visibility.Collapsed;
        }

        if (!_single)
        {
            BtnPrev.IsEnabled = _at > 0;
            BtnNext.Content = _at >= _steps.Count - 1 ? "完成引导" : "下一步 →";
            RebuildDots();
        }

        UpdateCurrentGeometry();
    }

    private void RebuildDots()
    {
        DotsPanel.Children.Clear();
        var accent = TryFindResource("AeBrush.Accent") as Brush ?? Brushes.DeepSkyBlue;
        var muted = TryFindResource("AeBrush.BorderStrong") as Brush ?? Brushes.Gray;
        for (var idx = 0; idx < _steps.Count; idx++)
        {
            var active = idx == _at;
            DotsPanel.Children.Add(new Border
            {
                Width = active ? 20 : 6,
                Height = 5,
                CornerRadius = new CornerRadius(2.5),
                Margin = new Thickness(0, 0, 5, 0),
                Background = active ? accent : muted
            });
        }
    }

    private void UpdateCurrentGeometry()
    {
        if (_at < 0 || _at >= _steps.Count) return;
        var st = _steps[_at];
        var fullRect = new RectangleGeometry(new Rect(0, 0, Math.Max(1, Width), Math.Max(1, Height)));

        var target = string.IsNullOrWhiteSpace(st.Target) ? null : _owner.FindName(st.Target) as FrameworkElement;
        if (target is null || !target.IsVisible || target.ActualWidth < 2 || target.ActualHeight < 2)
        {
            BackdropPath.Data = fullRect;
            Spot.Visibility = Visibility.Collapsed;
            SpotOuter.Visibility = Visibility.Collapsed;
            Card.HorizontalAlignment = HorizontalAlignment.Center;
            Card.VerticalAlignment = VerticalAlignment.Center;
            Card.Margin = new Thickness(0);
            return;
        }

        try
        {
            var p = target.TransformToAncestor(_owner).Transform(new Point(0, 0));
            var pad = 4.0;
            var sx = Math.Max(0, p.X - pad);
            var sy = Math.Max(0, p.Y - pad);
            var sw = Math.Min(Width - sx, target.ActualWidth + pad * 2);
            var sh = Math.Min(Height - sy, target.ActualHeight + pad * 2);

            // 暗幕镂空聚光灯
            var hole = new RectangleGeometry(new Rect(sx, sy, Math.Max(1, sw), Math.Max(1, sh)), 7, 7);
            BackdropPath.Data = new CombinedGeometry(GeometryCombineMode.Exclude, fullRect, hole);

            Spot.Visibility = Visibility.Visible;
            Spot.Width = sw;
            Spot.Height = sh;
            Spot.Margin = new Thickness(sx, sy, 0, 0);

            SpotOuter.Visibility = Visibility.Visible;
            SpotOuter.Width = sw + 6;
            SpotOuter.Height = sh + 6;
            SpotOuter.Margin = new Thickness(Math.Max(0, sx - 3), Math.Max(0, sy - 3), 0, 0);

            // 计算卡片真实尺寸并智能避让高亮区（下 / 上 / 右 / 左 / 框内左下角）
            Card.HorizontalAlignment = HorizontalAlignment.Left;
            Card.VerticalAlignment = VerticalAlignment.Top;
            Card.Measure(new Size(Card.Width, double.PositiveInfinity));
            Card.UpdateLayout();
            var cardW = Card.Width;
            var cardH = Card.DesiredSize.Height > 10 ? Card.DesiredSize.Height : 260;
            var gap = 14.0;
            double sr = sx + sw, sb = sy + sh;

            double l, t;
            if (sb + gap + cardH <= Height - 10)
            {
                l = Math.Min(Math.Max(12, sx), Math.Max(12, Width - cardW - 12));
                t = sb + gap;
            }
            else if (sy - gap - cardH >= 10)
            {
                l = Math.Min(Math.Max(12, sx), Math.Max(12, Width - cardW - 12));
                t = sy - gap - cardH;
            }
            else if (sr + gap + cardW <= Width - 12)
            {
                l = sr + gap;
                t = Math.Min(Math.Max(12, sy), Math.Max(12, Height - cardH - 12));
            }
            else if (sx - gap - cardW >= 12)
            {
                l = sx - gap - cardW;
                t = Math.Min(Math.Max(12, sy), Math.Max(12, Height - cardH - 12));
            }
            else
            {
                l = Math.Min(Math.Max(16, sx + 16), Math.Max(16, Width - cardW - 16));
                t = Math.Max(sy + 16, Math.Min(Height - cardH - 16, sb - cardH - 16));
            }
            Card.Margin = new Thickness(l, t, 0, 0);
        }
        catch
        {
            BackdropPath.Data = fullRect;
            Spot.Visibility = Visibility.Collapsed;
            SpotOuter.Visibility = Visibility.Collapsed;
        }
    }

    private void OnPrev(object sender, RoutedEventArgs e) => _ = ShowStepAsync(_at - 1);

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (_single || _at >= _steps.Count - 1) { Close(); return; }
        _ = ShowStepAsync(_at + 1);
    }

    private void OnSkip(object sender, RoutedEventArgs e) => Close();

    private void OnOpenManual(object sender, RoutedEventArgs e)
    {
        Close();
        _openManual?.Invoke();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (e.Key is Key.Right or Key.Enter or Key.Space) { OnNext(sender, e); e.Handled = true; }
        else if (e.Key == Key.Left && !_single && _at > 0) { OnPrev(sender, e); e.Handled = true; }
    }
}
