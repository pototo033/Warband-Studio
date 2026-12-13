using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WarbandStudio.Ui.Services;
using WarbandStudio.Ui.ViewModels;
using ModItem = WarbandStudio.Ui.ViewModels.MainViewModel.ModItem;

namespace WarbandStudio.Ui.Views;

public partial class UnitArmoryControl : UserControl
{
    public event Action<string>? DockRequested;
    public event Action? HelpRequested;
    private MainViewModel? _vm;
    private bool _sync = true;
    private bool _detached;
    private string _class = "";
    private UnitCard[] _cards = [];
    private int _columns;
    private (Point Point, UnitCard Card)? _drag;
    internal sealed record CardRow(UnitCard[] Cards, int Width, int Height);

    public UnitArmoryControl()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => { if (!_detached) Bind(e.NewValue as MainViewModel); };
        Loaded += (_, _) => { _detached = false; Bind(DataContext as MainViewModel); };
        Unloaded += (_, _) => { _detached = true; Bind(null); };
        foreach (var (key, label) in ArmoryFilter.Classes)
        {
            var chip = new ToggleButton { Content = label, Tag = key, Style = (Style)Resources["Chip"] };
            chip.Click += (_, _) => { _class = key; Refresh(); };
            Classes.Children.Add(chip);
        }
        for (int i = 1; i <= 5; ++i)
        {
            var chip = new ToggleButton { Content = $"T{i}", Tag = i, Style = (Style)Resources["Chip"] };
            chip.Click += Changed;
            Tiers.Children.Add(chip);
        }
        Layer.ItemsSource = new[] { "全部来源", "纯原版", "基底改写", "基底新增", "扩展改写", "扩展新增", "当前包" };
        Tree.ItemsSource = new[] { "全部状态", "未入树", "已在画布" };
        SortBy.ItemsSource = new[] { "按阶位", "按兵种大类", "按招募费", "按名称" };
        CardSize.ItemsSource = new[] { "紧凑", "标准", "大图" };
        Body.SizeChanged += (_, _) => Filters.MaxHeight = Math.Max(54, Body.ActualHeight - 80);
        Reset(this, new RoutedEventArgs());
    }

    public void Attach(MainViewModel vm) => DataContext = vm;

    private void Bind(MainViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm != null)
        {
            _vm.PropertyChanged -= ModelChanged;
            _vm.Mods.CollectionChanged -= ModsChanged;
        }
        _vm = vm;
        if (vm == null) return;
        vm.PropertyChanged += ModelChanged;
        vm.Mods.CollectionChanged += ModsChanged;
        SyncMods();
        Refresh();
    }

    private void ModsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => SyncMods();

    private void ModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedMod)) SyncMods();
        if (e.PropertyName is nameof(MainViewModel.LibraryTitle) or nameof(MainViewModel.ModLibraryTitle) or nameof(MainViewModel.SelectedFaction)) Refresh();
    }

    public void SetLayout(bool bottom, bool collapsed)
    {
        HeightTools.Visibility = bottom ? Visibility.Visible : Visibility.Collapsed;
        Body.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DockClick(object sender, RoutedEventArgs e) => DockRequested?.Invoke((string)((Button)sender).Tag);
    private void HelpClick(object sender, RoutedEventArgs e) => HelpRequested?.Invoke();

    public void ShowArea(bool addons)
    {
        (addons ? Addon : Regular).IsChecked = true;
        ChangeArea(this, new RoutedEventArgs());
    }

    private void ChangeArea(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        AddonTools.Visibility = Addon.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _vm.ShowUnassignedUnits = Loose.IsChecked == true;
        SyncMods();
        Refresh();
    }

    private void SyncMods()
    {
        if (_vm == null) return;
        _sync = true;
        var pack = _vm.Mods.FirstOrDefault(p => string.Equals(p.Key, _vm.SelectedMod?.Key, StringComparison.OrdinalIgnoreCase));
        Packages.ItemsSource = _vm.Mods.ToArray();
        Packages.SelectedItem = pack;
        Tables.ItemsSource = pack == null ? null : new[] { new ModItem(pack.Key, "全部表") }.Concat(pack.Children).ToArray();
        Tables.SelectedIndex = pack == null ? -1 : pack.Children.FindIndex(t => string.Equals(t.TablePath, _vm.SelectedMod?.TablePath, StringComparison.OrdinalIgnoreCase)) + 1;
        RaceFilter.IsChecked = pack?.RaceFilterEnabled == true;
        _sync = false;
    }

    private void PickPackage(object sender, SelectionChangedEventArgs e)
    {
        if (!_sync && Packages.SelectedItem is ModItem pack) _vm!.SelectedMod = pack;
    }

    private void PickTable(object sender, SelectionChangedEventArgs e)
    {
        if (!_sync && Tables.SelectedItem is ModItem table)
            _vm!.SelectedMod = table.IsFile ? table : Packages.SelectedItem as ModItem;
    }

    private void FilterRace(object sender, RoutedEventArgs e)
    {
        if (Packages.SelectedItem is ModItem pack) _vm!.SetModRaceFilter(pack, RaceFilter.IsChecked == true);
    }

    private void Reset(object sender, RoutedEventArgs e)
    {
        _sync = true;
        _class = Query.Text = "";
        Elite.IsChecked = Heroes.IsChecked = false;
        foreach (ToggleButton chip in Tiers.Children) chip.IsChecked = false;
        Layer.SelectedIndex = SortBy.SelectedIndex = Tree.SelectedIndex = 0;
        CardSize.SelectedIndex = 1;
        if (RaceFilter.IsChecked == true && Packages.SelectedItem is ModItem pack)
        {
            RaceFilter.IsChecked = false;
            _vm!.SetModRaceFilter(pack, false);
        }
        _sync = false;
        Refresh();
    }

    private void Changed(object sender, RoutedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (_sync || _vm == null) return;
        var addon = Addon.IsChecked == true;
        var cards = addon ? _vm.ModLibrary : _vm.Library;
        var filter = new ArmoryFilter(_class,
            Tiers.Children.Cast<ToggleButton>().Where(c => c.IsChecked == true).Select(c => (int)c.Tag).ToArray(),
            Layer.SelectedIndex > 0 ? (UnitSourceLayer)(Layer.SelectedIndex - 1) : null,
            Tree.SelectedIndex == 0 ? null : Tree.SelectedIndex == 2, Elite.IsChecked == true,
            Heroes.IsChecked == true, Query.Text, (ArmorySort)SortBy.SelectedIndex);
        _cards = filter.Apply(cards, out var counts);
        for (int i = 0; i < counts.Length; ++i)
        {
            var chip = (ToggleButton)Classes.Children[i];
            chip.IsChecked = (string)chip.Tag == _class;
            var label = $"{ArmoryFilter.Classes[i].Label} {counts[i]}";
            if (!Equals(chip.Content, label)) chip.Content = label;
        }
        var area = addon ? (Packages.SelectedItem as ModItem)?.Name ?? "扩展 MOD"
            : Loose.IsChecked == true ? "未分配归属" : _vm.SelectedFaction?.Display ?? "常规种族";
        Summary.Text = $"军械库 · {area}   {_cards.Length} / {cards.Count}";
        var missing = _cards.Where(c => string.IsNullOrEmpty(c.Icon)).Select(c => c.Key).ToArray();
        if (missing.Length > 0) Summary.Text += $" · 缺图 {missing.Length}";
        Summary.ToolTip = missing.Length == 0 ? Summary.Text :
            Summary.Text + "\n请检查提供兵牌的素材分卷是否也已加载。\n" + string.Join("\n", missing.Take(8));
        Empty.Text = _cards.Length > 0 ? "" : addon && Packages.SelectedItem == null ? "在 MOD 栈中添加扩展 MOD"
            : !_vm.PackOpen ? "打开战帮 Pack 后选兵" : !addon && Loose.IsChecked != true && _vm.SelectedFaction == null ? "在画布上方选择种族" : "没有符合筛选的兵种";
        Reflow(true);
    }

    private void ListResized(object sender, SizeChangedEventArgs e) => Reflow(false);
    private void Reflow(bool force)
    {
        var (width, height) = CardSize.SelectedIndex switch { 0 => (68,96), 2 => (98,138), _ => (82,116) };
        int columns = Math.Max(1, (int)((ListLibrary.ActualWidth - 24) / (width + 6)));
        if (!force && columns == _columns) return;
        _columns = columns;
        ListLibrary.ItemsSource = _cards.Chunk(columns).Select(row => new CardRow(row, width, height)).ToArray();
    }

    private void CardDown(object sender, MouseButtonEventArgs e)
    {
        _drag = null;
        if (e.OriginalSource is not FrameworkElement { DataContext: UnitCard card }) return;
        if (e.ClickCount == 2) _vm?.PickUnit(card);
        else _drag = (e.GetPosition(ListLibrary), card);
        e.Handled = true;
    }

    private void CardMove(object sender, MouseEventArgs e)
    {
        if (_drag is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        if ((e.GetPosition(ListLibrary) - start.Point).Length < 6) return;
        _drag = null;
        DragDrop.DoDragDrop(ListLibrary, new DataObject(DataFormats.UnicodeText, start.Card.Key), DragDropEffects.Copy);
    }
}
