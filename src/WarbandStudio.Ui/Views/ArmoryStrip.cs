using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WarbandStudio.Ui.ViewModels;

namespace WarbandStudio.Ui.Views;

// 回收期间 WPF 会先移除 ItemContainerStyle，再断开视觉树。
// 在容器本身设置对齐，避免默认样式查找已断开的 ItemsControl。
public sealed class ArmoryList : ListBox
{
    protected override DependencyObject GetContainerForItemOverride() => new ListBoxItem
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Top
    };
}

/// <summary>列表回收整行，行内复用单层兵牌，切分类时不再重建数百个绑定和图片解码器。</summary>
public sealed class ArmoryStrip : StackPanel
{
    public ArmoryStrip()
    {
        Orientation = Orientation.Horizontal;
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is not UnitArmoryControl.CardRow row) return;
            while (Children.Count < row.Cards.Length) Children.Add(new Tile());
            for (int i = 0; i < Children.Count; ++i)
            {
                var tile = (Tile)Children[i];
                tile.Visibility = i < row.Cards.Length ? Visibility.Visible : Visibility.Collapsed;
                if (i < row.Cards.Length) tile.Show(row.Cards[i], row.Width, row.Height);
            }
        };
    }

    private sealed class Tile : FrameworkElement
    {
        private static readonly ConditionalWeakTable<UnitCard, Task<BitmapSource?>> Images = new();
        private static readonly Brush Shade = Frozen(0xD0, 0x13, 0x19, 0x20);
        private static readonly Brush Green = Frozen(255, 86, 213, 160);
        private static readonly Brush Purple = Frozen(255, 199, 160, 255);
        private static Brush Frozen(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }

        private BitmapSource? _image;
        public Tile()
        {
            Margin = new Thickness(3);
            Cursor = Cursors.Hand;
            MouseEnter += (_, _) => InvalidateVisual();
            MouseLeave += (_, _) => InvalidateVisual();
        }

        public async void Show(UnitCard card, int width, int height)
        {
            Width = width;
            Height = height;
            DataContext = card;
            ToolTip = card.RichToolTip;
            System.Windows.Automation.AutomationProperties.SetName(this, card.Name);
            _image = null;
            InvalidateVisual();
            if (string.IsNullOrEmpty(card.Icon)) return;
            var image = await Images.GetValue(card, c => Task.Run(() => Load(c.Icon!)));
            if (image is null) Images.Remove(card);
            if (!ReferenceEquals(DataContext, card)) return;
            _image = image;
            InvalidateVisual();
        }

        private static BitmapSource? Load(string path)
        {
            try
            {
                using var input = File.OpenRead(path);
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = input;
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException or
                ArgumentException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
            {
                Services.FileLog.Write("兵牌解码失败 " + path, ex);
                return null;
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (DataContext is not UnitCard card) return;
            Brush Theme(string key) => (Brush)FindResource("AeBrush." + key);
            var accent = Theme("Accent");
            var gold = Theme("Gold");
            var bounds = new Rect(0.5, 0.5, Width - 1, Height - 1);
            dc.DrawRoundedRectangle(Theme("Surface2"), null, bounds, 5, 5);
            if (_image is { } image)
            {
                var scale = Math.Min((Width - 2) / image.PixelWidth, (Height - 2) / image.PixelHeight);
                double w = image.PixelWidth * scale, h = image.PixelHeight * scale;
                dc.DrawImage(image, new Rect((Width - w) / 2, (Height - h) / 2, w, h));
            }

            var font = new Typeface(TextBlock.GetFontFamily(this), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            void Badge(string label, Brush color, bool right = false, double top = 1, bool name = false)
            {
                if (label.Length == 0) return;
                var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    font, 11, color, dpi) { MaxLineCount = 1, MaxTextWidth = Width - 8, Trimming = TextTrimming.CharacterEllipsis };
                var width = name ? Width - 2 : text.Width + 6;
                var x = right ? Width - width - 1 : 1;
                dc.DrawRoundedRectangle(Shade, null, new Rect(x, top, width, 18), 3, 3);
                dc.DrawText(text, new Point(x + (width - text.Width) / 2, top + (18 - text.Height) / 2));
            }
            Badge(card.TierBadge, Brushes.White);
            Badge(card.SourceBadge, card.SourceBadgeKind switch {
                "Gold" => gold, "Green" => Green, "Purple" => Purple, _ => accent }, true);
            if (card.InTree) Badge("✓", Green, top: Height - 38);
            if (card.IsRoR) Badge("★", gold, true, Height - 38);
            Badge(card.Name, Brushes.White, top: Height - 19, name: true);
            dc.DrawRoundedRectangle(null, new Pen(IsMouseOver ? accent : card.InTree ? Green : Theme("Border"), 1), bounds, 5, 5);
        }
    }
}
