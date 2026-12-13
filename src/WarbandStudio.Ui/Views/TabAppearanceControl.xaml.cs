using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using WarbandStudio.Ui.Services;
using WarbandStudio.Ui.ViewModels;

namespace WarbandStudio.Ui.Views;

public sealed class ArtThumbnail : IValueConverter
{
    public static BitmapImage? Read(string? file, int width)
    {
        if (!File.Exists(file)) return null;
        try
        {
            using var stream = File.OpenRead(file);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = width;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) { FileLog.Write("无法预览图片 " + file, ex); return null; }
    }
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture) => Read(value as string, 88);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public partial class TabAppearanceControl : UserControl
{
    private MainViewModel _vm => (MainViewModel)DataContext;
    private MainViewModel? _listening;
    private Backend.PackArt[] _files = [];
    private string[] _unused = [];
    private bool _sync;
    private string? _target;
    public string? Category => Target.SelectedValue as string;
    public bool BackgroundActive { get; private set; } = true;
    public event Action<string>? PageRequested;

    public TabAppearanceControl()
    {
        InitializeComponent();
        Loaded += (_, _) => Listen(DataContext as MainViewModel);
        Unloaded += (_, _) => Listen(null);
        DataContextChanged += (_, e) => { if (IsLoaded) Listen(e.NewValue as MainViewModel); };
        Activate(true);
    }

    private void Listen(MainViewModel? vm)
    {
        if (_listening != null)
        {
            _listening.PackOpened -= Refresh;
            _listening.AppearanceChanged -= Refresh;
        }
        _listening = vm;
        if (vm == null) return;
        vm.PackOpened += Refresh;
        vm.AppearanceChanged += Refresh;
        Refresh();
    }

    public void Refresh()
    {
        if (DataContext is not MainViewModel vm) return;
        _sync = true;
        try
        {
            var tabs = vm.AppearanceTabs();
            Target.ItemsSource = tabs.Select(k => new { Key = k, Label = vm.AppearanceLabel(k) }).ToArray();
            Target.SelectedValue = tabs.FirstOrDefault(k => string.Equals(_target, k, StringComparison.OrdinalIgnoreCase)) ?? tabs.FirstOrDefault();
            _target = Category;
            Empty.Text = vm.PackOpen ? "当前没有可编辑的页签，请先在画布新建页签。" : "请先打开一个战帮 Pack";
            Empty.Visibility = tabs.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Editor.Visibility = tabs.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            _files = vm.PackArtFiles();
            _unused = _files.Where(f => !f.Protected).Select(f => f.Inner).ToArray();
            Cleanup.Content = $"清理闲置图 ({_unused.Length})…";
            Cleanup.IsEnabled = _unused.Length > 0;
            Filter();
            Preview();
        }
        catch (Exception ex) { Notice.Text = ex.Message; FileLog.Write("刷新页签外观失败", ex); }
        finally { _sync = false; }
    }

    public void FollowCanvas(string? category)
    {
        if (string.IsNullOrWhiteSpace(category)) return;
        _target = category;
        if (!IsLoaded || category == Category) return;
        _sync = true;
        try { Target.SelectedValue = category; }
        finally { _sync = false; }
        if (Category == null) Refresh();
        else Preview();
    }

    private void TargetChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_sync || Category == null) return;
        _target = Category;
        Preview();
        PageRequested?.Invoke(Category);
    }

    private void Preview()
    {
        Notice.Text = "";
        if (Category == null) { BgImage.Source = BtnImage.Source = null; return; }
        var art = _vm.GetTabArtInfo(Category);
        Legacy.Visibility = art.NeedsCanonicalize ? Visibility.Visible : Visibility.Collapsed;
        Legacy.ToolTip = string.Join("\n", new[] { art.Background, art.Button }.Where(s => s.Legacy)
            .Select(s => $"{s.Name} → {Path.GetFileName(s.Standard)}"));
        BgImage.Source = ArtThumbnail.Read(art.Background.PreviewFile, 320);
        BtnImage.Source = ArtThumbnail.Read(art.Button.PreviewFile, 160);
        BgSlot.ToolTip = BgName.Text = art.Background.Name;
        BtnSlot.ToolTip = BtnName.Text = art.Button.Name;
        BgState.Text = art.Background.Badge;
        BtnState.Text = art.Button.Badge;
    }

    public void Activate(bool background)
    {
        BackgroundActive = background;
        BgSlot.SetResourceReference(Border.BorderBrushProperty, background ? "AeBrush.Accent" : "AeBrush.Border");
        BtnSlot.SetResourceReference(Border.BorderBrushProperty, !background ? "AeBrush.Accent" : "AeBrush.Border");
        Filter();
    }
    private void Filter(object? sender = null, RoutedEventArgs? e = null)
    {
        if (PackList == null) return;
        PackList.ItemsSource = _files.Where(f => (All.IsChecked == true || f.Background == BackgroundActive &&
            (f.Owners.Length > 0 || f.Name.StartsWith(BackgroundActive ? "background_images_" : "button_upgrade_", StringComparison.OrdinalIgnoreCase))) &&
            (f.Name + " " + f.Usage).Contains(Search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
    }
    private void SelectSlot(object sender, MouseButtonEventArgs e) => Activate(((FrameworkElement)sender).Tag as string == "Bg");
    private void Pick(object sender, RoutedEventArgs e)
    {
        Activate(((FrameworkElement)sender).Tag as string == "Bg");
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "PNG 图片|*.png" };
        if (dialog.ShowDialog() == true) Apply(dialog.FileName);
    }
    private static string? Dropped(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) is string[] files &&
        files.Length == 1 && files[0].EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? files[0] : null;
    private void DragPng(object sender, DragEventArgs e)
    {
        e.Effects = Dropped(e) == null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }
    private void DropPng(object sender, DragEventArgs e)
    {
        e.Handled = true;
        Activate(ReferenceEquals(sender, BgSlot));
        if (Dropped(e) is { } file) Apply(file);
    }

    public bool Apply(object item)
    {
        if (Category == null) { Notice.Text = "请先打开一个战帮 Pack 并选择页签。"; return false; }
        var source = item switch { Backend.PackArt p => p.Inner, UiAssetItem a => a.File, string f => f, _ => "" };
        var ok = _vm.ApplyTabArt(Category, source, BackgroundActive, item is string && Collect.IsChecked == true);
        if (!ok) Notice.Text = _vm.Status;
        else if (_listening == null) Refresh();
        return ok;
    }
    private void ApplyCard(object sender, RoutedEventArgs e) => Apply(((FrameworkElement)sender).DataContext);
    private void CardClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { e.Handled = true; ApplyCard(sender, e); }
    }
    private void CardMenu(object sender, MouseButtonEventArgs e)
    {
        var item = ((FrameworkElement)sender).DataContext;
        var menu = new ContextMenu();
        void Add(string label, RoutedEventHandler handler)
        {
            var entry = new MenuItem { Header = label, Tag = item };
            entry.Click += handler;
            menu.Items.Add(entry);
        }
        Add("应用为当前页签背景", (_, _) => { Activate(true); Apply(item); });
        Add("应用为当前页签按钮", (_, _) => { Activate(false); Apply(item); });
        menu.Items.Add(new Separator());
        if (item is Backend.PackArt p)
        {
            Add("复制包内路径", (_, _) =>
            {
                try { Clipboard.SetText(p.Inner); }
                catch (Exception ex) { Notice.Text = ex.Message; }
            });
            Add("从包中删除", (_, _) => _vm.DeleteArt(p));
        }
        else
        {
            Add("添加到当前包（仅入包不换图）", OnUiAssetAddToPack);
            Add("重命名…", OnUiAssetRename);
            Add("复制写进包时的路径", OnUiAssetCopyPath);
            Add("从素材库移除", OnUiAssetRemove);
        }
        menu.PlacementTarget = (UIElement)sender;
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void Reload(object sender, RoutedEventArgs e) => _vm.LoadUiAssets();
    private void Normalize(object sender, RoutedEventArgs e)
    {
        if (Category != null && !_vm.NormalizeArt(Category)) Notice.Text = _vm.Status;
    }
    private void Clean(object sender, RoutedEventArgs e) => _vm.CleanArt(_unused);
    private void Shortcut(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control || e.Key is not (Key.Z or Key.Y) || e.OriginalSource is TextBox) return;
        _vm.ApplyCanvasEdit(e.Key == Key.Z ? "{\"type\":\"undo\"}" : "{\"type\":\"redo\"}");
        e.Handled = true;
    }
    private void OnUiAssetAddToPack(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ViewModels.UiAssetItem item) return;
        _vm.AddUiAssetToPack(item);
    }

    /// <summary>本地素材库右键 → 复制"写进包时的路径"。</summary>
    private void OnUiAssetCopyPath(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ViewModels.UiAssetItem item) return;
        try
        {
            System.Windows.Clipboard.SetText(item.PackPath);
            _vm.SetStatus("已复制（写进包时的路径）：" + item.PackPath);
        }
        catch { /* 剪贴板被别的程序占着就算了 */ }
    }

    /// <summary>本地素材库右键 →「重命名…」：改素材库里的文件后缀（前缀按类型保留）。</summary>
    private void OnUiAssetRename(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ViewModels.UiAssetItem item) return;
        var prefix = item.Kind == "btn" ? "button_upgrade_" : item.Kind == "bg" ? "background_images_" : "ui_";
        var cur = item.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? item.Name[prefix.Length..].Replace(".png", "")
            : (item.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? item.Name[..^4] : item.Name);
        var input = Views.InputDialog.Ask("重命名素材",
            $"新的名字（后缀）：素材库里会叫 {prefix}<后缀>.png（注：这只改素材库里的名字）", cur, Window.GetWindow(this));
        if (input is null) return;
        _vm.RenameUiAsset(item, input.Trim());
    }

    /// <summary>本地素材库→「导入背景图…/导入按钮图…」：选 PNG 复制进本地素材库（按按钮上的 Tag 定类型）。</summary>
    private void OnUiAssetImport(object sender, RoutedEventArgs e)
    {
        var kind = (sender as FrameworkElement)?.Tag as string == "btn" ? "btn" : "bg";
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = kind == "btn" ? "导入按钮图（.png，可多选）" : "导入背景图（.png，可多选）",
            Filter = "PNG 图片 (*.png)|*.png",
            Multiselect = true,
        };
        if (dlg.ShowDialog() != true) return;
        _vm.ImportUiAssets(dlg.FileNames, kind);
    }

    /// <summary>本地素材库→「恢复内置素材」：把删掉的内置素材铺回来（删错了的救回来）。</summary>
    private void OnUiAssetReset(object sender, RoutedEventArgs e)
    {
        if (_vm.Confirm is not null &&
            !_vm.Confirm("把删掉的内置素材重新铺回来？\n（清空\"已移除\"名单；你自己导入的素材不受影响）")) return;
        _vm.ResetUiLibrary();
    }

    /// <summary>本地素材库右键 → 从素材库移除（只删本地那份）。</summary>
    private void OnUiAssetRemove(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ViewModels.UiAssetItem item) return;
        if (_vm.Confirm is not null && !_vm.Confirm($"从素材库移除「{item.Name}」？\n（只删本地那份，不动任何包）")) return;
        _vm.RemoveUiAsset(item);
    }

}
