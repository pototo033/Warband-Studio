using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using Microsoft.Win32;
using WarbandStudio.Pack;
using WarbandStudio.Ui.ViewModels;
using WarbandStudio.Ui.Views;

namespace WarbandStudio.Ui;

public partial class MainWindow
{
    private readonly UnitArmoryControl _armory = new();
    private ArmoryWindow? _floating;
    private string _dock = "";
    private bool _contextSync;
    private bool _closingWorkspace;
    private bool _changingStack;
    private ListCollectionView _races = null!;
    private const string ProjectHint = "先新建或打开工程以持久保存基底 MOD 与项目缓存";

    private void InitializeArmory()
    {
        _armory.Attach(_vm);
        _armory.DockRequested += DockArmory;
        _armory.HelpRequested += () => ShowPanelHelp("兵种库", "units");
        _armory.ListLibrary.Drop += OnLibraryDrop;
        _races = new ListCollectionView(_vm.Factions);
        RaceBox.ItemsSource = _races;
        _vm.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.ArmoryDockMode):
                    if (_dock != _vm.ArmoryDockMode) DockArmory(_vm.ArmoryDockMode, false);
                    break;
                case nameof(MainViewModel.ModCacheStatusText):
                case nameof(MainViewModel.Project):
                    RefreshStack();
                    break;
                case nameof(MainViewModel.Factions):
                case nameof(MainViewModel.SelectedFaction):
                    SyncContext();
                    break;
            }
        };
        _vm.PackOpened += async () =>
        {
            if (_vm.SelectedFaction is { } chosen && !_vm.ShowUnassignedUnits)
                await _vm.LoadLibraryAsync(chosen.Key);
        };
        Closed += (_, _) =>
        {
            _closingWorkspace = true;
            _floating?.Close();
        };
        RefreshStack();
        DockArmory("Bottom", false);
    }

    private void ResizeCanvas() => Dispatcher.InvokeAsync(() =>
    {
        AlignCanvasHost();
        CanvasHost.NudgeSize();
    }, DispatcherPriority.Loaded);

    private void DockMenu(object sender, RoutedEventArgs e) => DockArmory((string)((MenuItem)sender).Tag);
    private void DockArmory(string mode) => DockArmory(mode, true);

    private void DockArmory(string mode, bool save)
    {
        if (mode is "Expand" or "Standard" or "Collapse")
        {
            SetHeight(mode);
            return;
        }
        if (mode is not ("Right" or "Floating")) mode = "Bottom";
        if (mode == _dock)
        {
            if (mode == "Right") { SetPane(false, true); RightTabs.SelectedItem = RightArmoryTab; }
            else if (mode == "Bottom") SetHeight("Standard");
            else _floating?.Activate();
            return;
        }

        // 先释放旧 Content，避免 WPF 同一控件有两个逻辑父级。
        BottomArmoryHost.Content = RightArmoryHost.Content = null;
        if (_floating is { } old)
        {
            _floating = null;
            old.Host.Content = null;
            old.Close();
        }
        _dock = mode;
        bool bottom = mode == "Bottom", right = mode == "Right";
        RightArmoryTab.Visibility = right ? Visibility.Visible : Visibility.Collapsed;
        RightTabs.SelectedItem = right ? RightArmoryTab : CostTab;
        if (right || RightPane.Visibility == Visibility.Visible) SetPane(false, true);
        ArmorySplitter.Visibility = bottom ? Visibility.Visible : Visibility.Collapsed;
        SplitterRow.Height = new GridLength(bottom ? 6 : 0);
        ArmoryRow.MinHeight = 0;
        ArmoryRow.Height = new GridLength(0);
        _armory.SetLayout(bottom, false);
        if (bottom)
        {
            BottomArmoryHost.Content = _armory;
            SetHeight("Standard");
        }
        else if (right) RightArmoryHost.Content = _armory;
        else
        {
            var window = _floating = new ArmoryWindow();
            if (IsLoaded) window.Owner = this;
            window.Host.Content = _armory;
            window.Closed += (_, _) =>
            {
                if (_floating != window) return;
                _floating = null;
                window.Host.Content = null;
                if (!_closingWorkspace && (!IsLoaded || IsVisible)) DockArmory("Bottom");
            };
            window.Show();
        }
        if (save && _vm.HasProject) _ = _vm.SetArmoryDockModeAsync(mode);
        ResizeCanvas();
    }

    private void SetHeight(string action)
    {
        if (_dock != "Bottom") return;
        bool collapsed = action == "Collapse";
        _armory.SetLayout(true, collapsed);
        ArmorySplitter.IsEnabled = !collapsed;
        ArmoryRow.MinHeight = collapsed ? 36 : 175;
        ArmoryRow.Height = action == "Expand" ? new GridLength(1.65, GridUnitType.Star)
            : new GridLength(collapsed ? 36 : 300);
        ResizeCanvas();
    }

    private void ToggleLeft(object sender, RoutedEventArgs e) => SetPane(true, LeftPane.Visibility != Visibility.Visible);
    private void ToggleRight(object sender, RoutedEventArgs e) => SetPane(false, RightPane.Visibility != Visibility.Visible);
    private void SetPane(bool left, bool show)
    {
        var col = left ? ColLeft : ColRight;
        var pane = left ? LeftPane : RightPane;
        pane.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        col.MinWidth = !show ? 0 : left ? 216 : _dock == "Right" ? 375 : 250;
        col.MaxWidth = show ? double.PositiveInfinity : 0;
        col.Width = new GridLength(!show ? 0 : left ? 248 : _dock == "Right" ? 440 : 300);
        ResizeCanvas();
    }
    private void ShowLeft(TabItem tab)
    {
        if (LeftPane.Visibility != Visibility.Visible) SetPane(true, true);
        LeftTabs.SelectedItem = tab;
    }
    private void ShowCost()
    {
        if (RightPane.Visibility != Visibility.Visible) SetPane(false, true);
        RightTabs.SelectedItem = CostTab;
    }
    private void ShowLibrary(bool addons)
    {
        DockArmory(_dock);
        _armory.ShowArea(addons);
    }

    private void SyncContext()
    {
        _contextSync = true;
        try
        {
            var selected = _vm.SelectedFaction;
            var race = _vm.Factions.FirstOrDefault(f => f.Race == selected?.Race);
            _races.Filter = null;
            _races.Refresh();
            RaceBox.SelectedItem = race;
            RaceBox.Text = race?.Label ?? "";
            FactionBox.ItemsSource = race == null ? null : new[] { $"整个种族（全部） · {race.UnitCount}" }
                .Concat(race.Children.Select(f => f.Label)).ToArray();
            FactionBox.SelectedIndex = race == null ? -1 : race.Children.IndexOf(selected!) + 1;
            FactionBox.ToolTip = selected?.Tip ?? "选择派系与默认授权范围";
        }
        finally { _contextSync = false; }
    }

    private void PickRace(object sender, SelectionChangedEventArgs e)
    {
        if (!_contextSync && RaceBox.SelectedItem is FactionNode race) _vm.SelectedFaction = race;
    }

    private void PickFaction(object sender, SelectionChangedEventArgs e)
    {
        if (_contextSync || RaceBox.SelectedItem is not FactionNode race || FactionBox.SelectedIndex < 0) return;
        _vm.SelectedFaction = FactionBox.SelectedIndex == 0 ? race : race.Children[FactionBox.SelectedIndex - 1];
    }

    private void SearchRace(object sender, TextChangedEventArgs e)
    {
        if (_contextSync || e.OriginalSource is not TextBox input || !input.IsKeyboardFocused) return;
        var query = input.Text;
        if (query == (RaceBox.SelectedItem as FactionNode)?.Label) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (input.Text != query || !input.IsKeyboardFocused) return;
            if (query.Length == 0) _vm.SelectedFaction = null;
            _contextSync = true;
            try
            {
                var caret = input.CaretIndex;
                _races.Filter = obj => obj is FactionNode race && (race.Label.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || race.Race.Contains(query, StringComparison.OrdinalIgnoreCase));
                RaceBox.IsDropDownOpen = true;
                RaceBox.Text = query;
                input.CaretIndex = caret;
            }
            finally { _contextSync = false; }
        }, DispatcherPriority.Input);
    }

    private void RaceOpened(object sender, EventArgs e)
    {
        if (!_contextSync) _races.Filter = null;
    }

    private void ClearRace(object sender, RoutedEventArgs e)
    {
        _vm.SelectedFaction = null;
        RaceBox.SelectedIndex = -1;
        RaceBox.Focus();
        RaceBox.Text = "";
        _races.Filter = null;
        RaceBox.IsDropDownOpen = true;
    }

    private sealed record ModRow(string Label, string Path, bool Merged);

    private void RefreshStack()
    {
        ModRow Row(string path, int index) => new($"{index + 1:D2}   {Path.GetFileName(path)}",
            ProjectStore.FullPath(_vm.ProjectDir, path), _vm.MergedAddonMods.Contains(path, StringComparer.OrdinalIgnoreCase));
        BaseList.ItemsSource = _vm.BaseMods.Select(Row).ToArray();
        AddonList.ItemsSource = _vm.AddonMods.Select(Row).ToArray();
        BaseButton.Content = _vm.BaseMods.Count == 0 ? "⚙ 基底 MOD · 原版" : $"⚙ 基底 MOD ({_vm.BaseMods.Count})";
        BaseButton.ToolTip = !_vm.HasProject ? ProjectHint : _vm.BaseMods.Count == 0 ? "使用原版数据" :
            string.Join(Environment.NewLine, _vm.BaseMods.Select(Path.GetFileName));
        AddonButton.Content = $"＋ 扩展 MOD ({_vm.AddonMods.Count})";
        AddonButton.ToolTip = !_vm.HasProject ? ProjectHint : "选择一个或多个扩展包";
        BasePill.Content = $"基底 {(_vm.BaseMods.Count == 0 ? "原版" : _vm.BaseMods.Count)} · {(_vm.ModCacheStatusText.Contains("命中") ? "命中" : _vm.HasProject ? "缓存" : "单包")}";
        BasePill.ToolTip = _vm.HasProject ? _vm.ModCacheStatusText : ProjectHint;
    }

    private bool ProjectReady()
    {
        if (!_vm.HasProject) _vm.SetStatus(ProjectHint);
        return _vm.HasProject && !_changingStack;
    }
    private void FocusStack(object sender, RoutedEventArgs e)
    {
        ShowLeft(ModStackTab);
        ProjectReady();
    }

    private async void StackAction(object sender, RoutedEventArgs e)
    {
        if (!ProjectReady()) return;
        var tag = (string)((FrameworkElement)sender).Tag;
        bool basis = tag.StartsWith("Base");
        var list = basis ? BaseList : AddonList;
        _changingStack = true;
        try
        {
            if (tag.EndsWith('0'))
            {
                var picker = new OpenFileDialog { Filter = "Pack 文件|*.pack", Multiselect = true };
                if (picker.ShowDialog(this) != true) return;
                await _vm.AddModsAsync(picker.FileNames, basis);
                ShowLeft(ModStackTab);
            }
            else if (list.SelectedItem is ModRow row)
            {
                var next = list.SelectedIndex + (tag.EndsWith('1') ? -1 : 1);
                if (tag.EndsWith('3'))
                    await (basis ? _vm.RemoveBaseModAsync(row.Path) : _vm.RemoveAddonModAsync(row.Path));
                else if (next >= 0 && next < list.Items.Count)
                {
                    if (await (basis ? _vm.MoveBaseModAsync(row.Path, next) : _vm.MoveAddonModAsync(row.Path, next)))
                        list.SelectedIndex = next;
                }
            }
            else _vm.SetStatus("请先选择一个 MOD");
        }
        finally { _changingStack = false; }
    }

    private async void MergeAddon(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: ModRow row } box) return;
        if (!ProjectReady()) { box.IsChecked = row.Merged; return; }
        _changingStack = true;
        try { if (!await _vm.SetAddonMergedAsync(row.Path, box.IsChecked == true)) RefreshStack(); }
        finally { _changingStack = false; }
    }
    private async void RebuildCache(object sender, RoutedEventArgs e)
    {
        if (!ProjectReady()) return;
        _changingStack = true;
        try { await _vm.RebuildModCacheAsync(); }
        finally { _changingStack = false; }
    }

    private async void NewWarband(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasProject)
        {
            var project = new NewProjectDialog { Owner = this };
            if (project.ShowDialog() != true || !await _vm.NewProjectAsync(project.ProjectDir, project.PackDir, project.ProjectKey)) return;
        }
        var dialog = new NewWarbandPackDialog(_vm.ProjectKey) { Owner = this };
        if (dialog.ShowDialog() == true && !await _vm.CreateWarbandAsync(dialog.FileName, dialog.Mode))
            MessageBox.Show(this, _vm.Status, "创建战帮失败", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
