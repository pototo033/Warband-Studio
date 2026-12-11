using System.Text.Json;
using System.Windows;
using WarbandStudio.Ui.Services;
using WarbandStudio.Ui.ViewModels;
using WarbandStudio.Ui.Views;

namespace WarbandStudio.Ui;

/// <summary>
/// 主窗口：三栏壳 + 启动流程（起后端 → 首跑问游戏目录 → schema 自举）。
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private TutorialCenterWindow? _tutorialWindow;
    private System.Windows.Point? _dragFrom;   // 兵种库拖拽起点（判断是不是"拖"而不是"点"）
    private Task _tableCommit = Task.CompletedTask;
    private System.Windows.Controls.DataGrid? _editingTable;
    private void OnTableBeginningEdit(object sender, System.Windows.Controls.DataGridBeginningEditEventArgs e)
    {
        if (_vm.IsBusy) { e.Cancel = true; return; }
        _editingTable = (System.Windows.Controls.DataGrid)sender;
    }
    private void OnTableCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction != System.Windows.Controls.DataGridEditAction.Commit || sender is not System.Windows.Controls.DataGrid grid ||
            grid.DataContext is not TableTab tab || e.Row.Item is not System.Data.DataRowView row || e.EditingElement is not System.Windows.Controls.TextBox input) return;
        e.Cancel = true; // 数据源只由成功的后端事务刷新；Esc 或失败不能留下未保存的 UI 值。
        var expected = row.Row.ItemArray.Select(v => v?.ToString() ?? "").ToArray();
        var index = row.Row.Table.Rows.IndexOf(row.Row);
        var column = e.Column.SortMemberPath;
        var value = input.Text;
        _tableCommit = Dispatcher.InvokeAsync(async () =>
        {
            grid.CancelEdit(System.Windows.Controls.DataGridEditingUnit.Cell);
            grid.CancelEdit(System.Windows.Controls.DataGridEditingUnit.Row);
            await _vm.CommitTableCellAsync(tab, index, column, expected, value);
        }).Task.Unwrap();
    }
    private async void OnTableKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == 0 || sender is not System.Windows.Controls.DataGrid grid) return;
        if (e.Key is not (System.Windows.Input.Key.Z or System.Windows.Input.Key.Y or System.Windows.Input.Key.S)) return;
        e.Handled = true;
        grid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true);
        await _tableCommit;
        var message = e.Key == System.Windows.Input.Key.S ? "{\"type\":\"hotkey\",\"key\":\"save\"}" : e.Key == System.Windows.Input.Key.Z ? "{\"type\":\"undo\"}" : "{\"type\":\"redo\"}";
        _vm.ApplyCanvasEdit(message);
    }

    public MainWindow() : this(AppSettings.Load()) { }

    public MainWindow(AppSettings settings)
    {
        _vm = new MainViewModel(settings);
        InitializeComponent();
        DataContext = _vm;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.F1)
            {
                OpenTutorialCenter();
                e.Handled = true;
            }
        };
        _vm.UpdateRestartRequested += () => { _forceClosing = true; Close(); };
        _vm.UpdateSessionLockChanged += locked => IsEnabled = !locked;
        _vm.SaveFailureReported += detail => Dispatcher.BeginInvoke(() =>
        {
            var dialog = new Views.SaveFailureDialog(detail) { Owner = this };
            if (dialog.ShowDialog() == true) _vm.ExportDiagnosticBundleCommand.Execute(null);
        });
        _vm.FlushTableEdits = async () =>
        {
            // 工具栏保存/关闭同样等待最后一个单元格事务，不能只依靠焦点变化。
            _editingTable?.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Cell, true);
            await _tableCommit;
        };
        _vm.GameDirRequested += AskGameDirAsync;
        _vm.PackOpened += PushCanvasData;
        _vm.CanvasChanged += PushCanvasData;
        LayoutUpdated += (_, _) => AlignCanvasHost();
        _vm.UnitPicked += (unit, url) => CanvasHost.SendAddUnit(unit, url);
        _vm.FilterRequested += (race, faction) => CanvasHost.SendFilter(race, faction);
        // **自检模式（--ui-selftest）无人值守**：所有确认自动应答（否则某个确认框一弹就卡死整轮自检 —— ⑱ 踩过）
        var selfTest = Environment.GetCommandLineArgs().Contains("--ui-selftest");
        _vm.MilitaryRemovalBlocked += message =>
        {
            if (!selfTest) MessageBox.Show(this, message, "军事组授权", MessageBoxButton.OK, MessageBoxImage.Information);
        };
        // 一般性确认（是/否）：素材库移除、换图里删"还在用"的图等都走它（以前只在代码里预留、没接线 → 那些确认被静默跳过）
        _vm.Confirm = msg => selfTest
            || MessageBox.Show(this, msg, "WarbandStudio", MessageBoxButton.YesNo, MessageBoxImage.Question)
                == MessageBoxResult.Yes;

        // 关闭/切换前的未导出编辑怎么办（**统一三选**:是=保存写回原包 / 否=放弃 / 取消=不关）——
        // 关画布 ×、关闭 Pack、关闭工程、切工程、还原历史版本、关窗口都走这一套（v1.5.3 统一）。
        _vm.AskSave = (title, summary) =>
        {
            if (selfTest) return 1;                 // 自检：自动"放弃编辑"（不弹框）
            var r = MessageBox.Show(
                $"「{title}」还有未导出的编辑：{summary}" + Environment.NewLine + Environment.NewLine +
                "「是」= 保存（写回原包；工程里会留一份历史版本）" + Environment.NewLine +
                "「否」= 放弃这些编辑" + Environment.NewLine +
                "「取消」= 什么都不做",
                "WarbandStudio", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            return r == MessageBoxResult.Yes ? 0 : r == MessageBoxResult.No ? 1 : 2;
        };
        // 切画布页签 → 切到那个包的画布（重推它的数据）
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ViewModels.MainViewModel.ActiveCenterTab)) _vm.OnCenterTabChanged(); };
        _vm.PackOpened += async () => await _vm.LoadFactionsAsync();
        CanvasHost.EditRequested += json => _vm.ApplyCanvasEdit(json);
        // 兵种库 ← 画布：把兵牌拖进兵种库 = 从组里删掉这个兵
        ListLibrary.AllowDrop = true;
        ListLibrary.Drop += OnLibraryDrop;
        Loaded += async (_, _) =>
        {
            await _vm.InitializeAsync();      // 里面会打开原版战帮升级 → 触发 PackOpened → 推画布数据
            await _vm.RestoreUpdateRecoveryAsync();
            await RunStartupArgsAsync();
            // 第一次打开：自动放一遍教程（放过就记上；工具栏/全局选项里能再看）
            if (!_vm.TourDone) { await Task.Delay(700); StartTour(); }
            // **启动时检查更新**（只提示、不自动替换；延迟几秒、后台跑，失败静默）
            await Task.Delay(5000);
            _vm.ReportUpdateInstallation();
            _ = _vm.CheckUpdatesOnStartupAsync();
        };
        // 成本工坊两个下拉展开时各记一行（含选项条数）：以后"点了没反应"看日志就能判 ——
        // 没有这一行 = 点击没到达下拉；有这一行但 0 条 = 清单是空的（v0.145 用户报的就是这种）。
        // **顺手清掉"和当前文字对不上的旧选中项"**：打字之后旧选中项还挂着，这时点回同一项
        // 不会触发 SelectionChanged → 看着就是"点了没反应"（用户实测）。
        CmbCostId.DropDownOpened += (_, _) =>
        {
            // 打字之后旧选中项还挂着：点回同一项不会触发 SelectionChanged（"点了没反应"）→ 展开时先清掉它。
            // **清完必须把文字补回来**：清选中项会让可编辑下拉把输入框也清空（用户实测"展开就清空我输入的 id"）。
            var text = CmbCostId.Text;
            if (CmbCostId.SelectedItem is Services.Backend.WarbandCost c &&
                !string.Equals(text, c.Id, StringComparison.Ordinal))
            {
                CmbCostId.SelectedItem = null;
                if (!string.Equals(CmbCostId.Text, text, StringComparison.Ordinal))
                {
                    CmbCostId.Text = text;
                    _vm.CostId = text;
                }
            }
            Services.FileLog.Write($"[ui] 成本 id 下拉展开：{CmbCostId.Items.Count} 条");
        };
    }

    /// <summary>成本工坊：「重命名…」→ 把当前成本 id 改成新名字（保存后旧 id 那条会被删掉）。</summary>
    private void OnRenameCost(object sender, RoutedEventArgs e)
    {
        var oldId = (_vm.CostId ?? "").Trim();
        if (oldId.Length == 0) { _vm.SetStatus("先在「成本 id」里选/填一个要改名的成本"); return; }
        var newId = Views.InputDialog.Ask("重命名成本 id", $"把「{oldId}」改成：", oldId, this);
        if (string.IsNullOrWhiteSpace(newId)) return;
        _vm.RenameCurrentCost(newId.Trim());
    }

    /// <summary>"选择游戏目录"框（由 VM 在需要时触发；启动时和左下「全局选项」都用它）。</summary>
    private Task<string?> AskGameDirAsync(string? current)
    {
        var dlg = new GameDirDialog(current) { Owner = this };
        dlg.ShowDialog();
        return Task.FromResult(dlg.Result);
    }

    private void OnExit(object sender, RoutedEventArgs e) => Close();

    private bool _forceClosing;   // "保存后关闭"流程里，保存完再真的关（别让 OnClosing 再拦一次）
    private bool _tableFlushedForClose;
    private async Task FlushTableThenCloseAsync()
    {
        if (_vm.FlushTableEdits is not null) await _vm.FlushTableEdits();
        _tableFlushedForClose = true;
        Close();
    }

    /// <summary>关窗口前：有未导出编辑就提醒（是=保存后关 / 否=放弃编辑关 / 取消=不关）。防丢失的最后一道。</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_aiExecuting) { e.Cancel = true; _vm.SetStatus("AI 操作执行中，请完成后关闭窗口。"); return; }
        if (_forceClosing) { base.OnClosing(e); return; }
        if (!_tableFlushedForClose && _editingTable is not null)
        { e.Cancel = true; Dispatcher.InvokeAsync(FlushTableThenCloseAsync); return; }
        _tableFlushedForClose = false;
        var (packs, edits) = _vm.UnsavedEdits();
        if (packs == 0) { base.OnClosing(e); return; }
        var r = MessageBox.Show(this,
            $"有 {edits} 处未导出的编辑（{packs} 个包）。\n\n是：保存后关闭\n否：放弃这些编辑并关闭\n取消：不关，回去处理",
            "未导出的编辑", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        if (r == MessageBoxResult.Cancel) { e.Cancel = true; return; }
        if (r == MessageBoxResult.Yes)
        {
            e.Cancel = true;                       // 先拦住，等异步保存完再真关
            _ = SaveAllThenCloseAsync();
        }
        // No → 直接关（编辑丢弃）
    }

    private async Task SaveAllThenCloseAsync()
    {
        var ok = await _vm.SaveAllEditsAsync();
        if (!ok) return;                           // 保存失败：不关（状态栏/日志给原因）
        _forceClosing = true;
        Close();
    }

    /// <summary>页签上的 × → 关页签（画布页签会先问未导出的编辑）。</summary>
    private async void OnCloseTab(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is ViewModels.CenterTab tab)
            await _vm.CloseTabAsync(tab);
    }

    /// <summary>文件树右键 → 在新画布中打开该包。</summary>
    private async void OnOpenCanvasForNode(object sender, RoutedEventArgs e)
    {
        if (TreeFiles.SelectedItem is ViewModels.TreeItem item) await _vm.OpenCanvasForNodeAsync(item);
    }

    /// <summary>文件树右键菜单打开时：把"只对某类节点有意义"的项开关一下
    /// （「关闭 pack」只在包根上；工程操作只在工程根上）。</summary>
    private void OnTreeContextOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e)
    {
        if (MenuClosePack is null) return;
        var it = TreeFiles.SelectedItem as ViewModels.TreeItem;
        var isPackRoot = it is { IsFolder: true, Path.Length: 0 } && it.PackPath is { Length: > 0 };
        var isProjectRoot = it is { IsFolder: true, Path.Length: 0, Tag: "工程" };
        MenuClosePack.IsEnabled = isPackRoot;
        if (MenuProjectImportWuu is not null) MenuProjectImportWuu.IsEnabled = isProjectRoot;
        if (MenuProjectImportPack is not null) MenuProjectImportPack.IsEnabled = isProjectRoot;
        if (MenuProjectFolder is not null) MenuProjectFolder.IsEnabled = isProjectRoot;
        if (MenuHistoryVersion is not null) MenuHistoryVersion.IsEnabled = isPackRoot;   // 历史版本 = 对某个包
        if (MenuProjectPacks is not null) MenuProjectPacks.IsEnabled = isProjectRoot;   // 工程内的包 = 对工程
    }

    /// <summary>文件树右键 →「工程内的包…」：勾选 = 识别（下次打开工程时一起打开）。</summary>
    private void OnShowProjectPacks(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasProject) { _vm.SetStatus("先新建/打开一个工程"); return; }
        new Views.ProjectPacksDialog(_vm) { Owner = this }.ShowDialog();
    }

    /// <summary>「历史版本…」：列出当前包在工程 old/ 里的备份，可还原（没工程/没包时对话框里会给提示）。</summary>
    private void OnShowHistory(object sender, RoutedEventArgs e)
    {
        if (!_vm.PackOpen) { _vm.SetStatus("先打开一个包（历史版本跟随工程）"); return; }
        new Views.HistoryDialog(_vm) { Owner = this }.ShowDialog();
    }

    // ── 工程入口（v1.5.0：选文件夹 → 新建成/打开工程）──────────────────

    /// <summary>弹一个"选文件夹"对话框（工程目录用）。</summary>
    private string? PickFolder(string title)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title, Multiselect = false };
        return dlg.ShowDialog(this) == true ? dlg.FolderName : null;
    }

    /// <summary>「打开上次工程」：直接开最近工程列表里的第一个。</summary>
    private async void OnOpenLastProject(object sender, RoutedEventArgs e) => await _vm.OpenLastProjectAsync();

    /// <summary>「从 Pack 打开工程」：先选源 .pack → 弹「新建工程」页（工程文件夹/Pack 目录/项目 key）→
    /// 把源包**复制**进工程再编辑（源文件不动）。</summary>
    private async void OnOpenProjectFromPack(object sender, RoutedEventArgs e)
    {
        var pick = new Microsoft.Win32.OpenFileDialog
        {
            Title = "第一步：选你的源 .pack（会复制进工程，源文件不动）",
            Filter = "Pack 文件 (*.pack)|*.pack|所有文件 (*.*)|*.*",
        };
        if (pick.ShowDialog(this) != true) return;
        var dlg = new Views.NewProjectDialog("从 Pack 打开工程", pick.FileName) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        await _vm.OpenProjectFromPackAsync(pick.FileName, dlg.ProjectDir, dlg.PackDir, dlg.ProjectKey);
    }

    /// <summary>「新建工程」：弹「新建工程」页（工程文件夹 / 生成 Pack 目录 / 项目 key）→ 建骨架（不自动放包）。</summary>
    private async void OnNewProject(object sender, RoutedEventArgs e)
    {
        var dlg = new Views.NewProjectDialog { Owner = this };
        if (dlg.ShowDialog() != true) return;
        await _vm.NewProjectAsync(dlg.ProjectDir, dlg.PackDir, dlg.ProjectKey);
    }

    /// <summary>「打开工程」：选已有工程目录（里面有 project.json）。</summary>
    private async void OnOpenProject(object sender, RoutedEventArgs e)
    {
        var dir = PickFolder("选择工程目录（里面有 project.json）");
        if (dir is not null) await _vm.OpenProjectAsync(dir);
    }

    /// <summary>「导入 WUU 模板到工程」：把内置 WUU 参考包放进当前工程并打开。</summary>
    private async void OnImportWuuTemplate(object sender, RoutedEventArgs e) => await _vm.ImportWuuTemplateAsync();

    /// <summary>「导入 Pack 到工程」：选一个外部 .pack → 拷进工程目录并打开。</summary>
    private async void OnImportPackToProject(object sender, RoutedEventArgs e)
    {
        if (!_vm.HasProject) { _vm.SetStatus("先新建/打开一个工程"); return; }
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择要导入工程的 .pack",
            Filter = "Pack 文件 (*.pack)|*.pack|所有文件 (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) == true) await _vm.ImportPackToProjectAsync(dlg.FileName);
    }

    /// <summary>欢迎面板「最近工程」点一下 → 直接打开那个工程。</summary>
    private async void OnRecentProjectClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is string dir && dir.Length > 0)
            await _vm.OpenRecentProjectAsync(dir);
    }

    /// <summary>文件树右键 →「打开工程文件夹」。</summary>
    private void OnTreeOpenProjectFolder(object sender, RoutedEventArgs e)
    {
        var dir = _vm.ProjectDir;
        if (dir.Length == 0) { _vm.SetStatus("还没打开工程"); return; }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"")
            { UseShellExecute = true });
        }
        catch (Exception ex) { _vm.SetStatus("打开工程文件夹失败：" + ex.Message); }
    }

    /// <summary>文件树里 pack 名右键 →「关闭这个 pack」：只关这一个包（别的已打开的包留着）。</summary>
    private async void OnTreeClosePack(object sender, RoutedEventArgs e)
    {
        if (TreeFiles.SelectedItem is not ViewModels.TreeItem it || it.PackPath is not { Length: > 0 } p)
        { _vm.SetStatus("先点一下 pack 名（树最上面那行）再右键"); return; }
        await _vm.ClosePackByPathAsync(p);
    }

    /// <summary>右栏选中种族/派系 → 刷新兵种库。</summary>
    private void OnFactionSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ViewModels.FactionNode node) _vm.SelectedFaction = node;
    }

    /// <summary>兵种库双击一张牌 → 放到画布（新开一组）。</summary>
    private void OnLibraryDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // 种族兵种库和 mod 兵种库用的是同一套处理（谁触发算谁的）
        if ((sender as System.Windows.Controls.ListBox)?.SelectedItem is ViewModels.UnitCard card) _vm.PickUnit(card);
    }

    /// <summary>「mod 兵种」页：选中包（= 全部表）或某个 main_units 表文件 → 换下面的兵种库。</summary>
    private void OnModSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ViewModels.MainViewModel.ModItem m) _vm.PickModNode(m);
    }

    private void OnAssignedLibraryPage(object sender, RoutedEventArgs e) => _vm.ShowUnassignedUnits = false;
    private void OnUnassignedLibraryPage(object sender, RoutedEventArgs e) => _vm.ShowUnassignedUnits = true;

    private void OnModRaceFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.CheckBox { DataContext: ViewModels.MainViewModel.ModItem mod } checkbox)
            _vm.SetModRaceFilter(mod, checkbox.IsChecked == true);
    }

    private async void OnUnloadReferenceMod(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem { DataContext: ViewModels.MainViewModel.ModItem mod })
            await _vm.UnloadReferenceModAsync(mod);
    }

    /// <summary>左下「UI 素材库」右键 → 把这张图加进当前编辑的包（导出时落盘；不动画布）。</summary>
    /// <summary>
    /// 可编辑 ComboBox 的"箭头区兜底"：点在最右侧 30px（箭头那一块）就把下拉展开。
    /// 主题里的 ComboBox 模板是手写的，箭头点了不弹（实测），这里不依赖模板行为直接开。
    /// </summary>
    private void OnComboArrowDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox cb) return;
        if (cb.IsDropDownOpen) return;
        if (e.GetPosition(cb).X < cb.ActualWidth - 30) return;     // 左侧文字区照常打字/选中，不抢
        cb.IsDropDownOpen = true;
        e.Handled = true;
    }

    // 成本工坊：创建（三张表一起写，预览在面板上；结果写进 CostStatus）
    private void OnCreateCost(object sender, RoutedEventArgs e) => _vm.CreateWarbandCost();

    /// <summary>切到「成本工坊」页就现算一遍清单（成本 id / 选用资源两个下拉）——
    /// 派生状态别只靠"打开包那一条路"刷新：切页签、切画布、保存重开后看到的都得是当前包的清单。</summary>
    private void OnRightTabsChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // 子级成本/资源下拉也会冒泡 SelectionChanged，不能当作切页重新回填表单。
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        if (ReferenceEquals(RightTabs.SelectedItem, CostTab) && _vm.PackOpen) _vm.RefreshPooledResources();
    }

    private void OnRefreshResources(object sender, RoutedEventArgs e) => _vm.RefreshPooledResources();

    // 成本 id 下拉里选了某个已有成本 → 交给 VM 预填（金币/资源/按钮文字），
    // 并把输入框**钉死成成本 id**：可编辑下拉默认会把选中项的 ToString 填进去（记录全文，是乱码），
    // 那段乱码会被 VM 的过滤链当成筛选词、把清单过滤成空 → 用户看到的"点了不填入"（实测）。
    private void OnCostPickChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox cb) return;
        var pick = (e.AddedItems.Count > 0 ? e.AddedItems[0] : null) as Services.Backend.WarbandCost
                   ?? cb.SelectedItem as Services.Backend.WarbandCost;
        if (pick is null) return;
        if (!string.Equals(cb.Text, pick.Id, StringComparison.Ordinal)) cb.Text = pick.Id;
        _vm.NotePickedCost(pick.Id);      // 过滤时保留这条（否则改字时被 ComboBox 连输入框一起清空）
        _vm.CostId = pick.Id;
    }


    // 删成本：先问一句（删的是原文件里的行，撤销不了）
    private void OnDeleteCost(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_vm.CostId)) return;
        var yes = System.Windows.MessageBox.Show(
            $"确定删除成本「{_vm.CostId}」吗？\n会删掉 resource_costs_tables 里那一行 + 它的资源关联（改原文件，保存后生效；资源池留着）。",
            "删除成本", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        if (yes) _vm.DeleteWarbandCost();
    }

    private void OnUiAssetAddToPack(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ViewModels.UiAssetItem item) return;
        // **不问名字了**：写进包的名字由后端自动定（素材 key + _1/_2… 防重名），
        // 真要改名用文件树右键「重命名」；要给页签用就走「换图」（那一步会按页签 key 命名）。
        _vm.AddUiAssetToPack(item);
    }

    /// <summary>
    /// 分栏拖动完成 → 逼画布（WebView2）重算尺寸。
    /// WebView2 是独立合成面，拖分栏时它不会跟着 Grid 实时重算，看起来就是"只有画布动了、左右栏没变"。
    /// </summary>
    private void OnSplitterDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        => CanvasHost.NudgeSize();

    /// <summary>文件树右键 →「删除（这个文件）」：待导出新增的撤掉；包内条目会在导出时跳过。</summary>
    private void OnTreeDeleteFile(object sender, RoutedEventArgs e)
    {
        if (TreeFiles.SelectedItem is not ViewModels.TreeItem item || item.IsFolder) return;
        if (System.Windows.MessageBox.Show($"删除这个文件？{item.Path}　（导出时不再写进包里；保存后才会从原包消失）",
                "删除文件", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        _vm.RemovePackFile(item);
    }

    /// <summary>使用引导（v1.8.14 全功能暗幕聚光灯引导：支持自动切换对应页签后再聚焦）。</summary>
    private List<Views.TourWindow.Step> TourSteps() =>
    [
        new("", "WELCOME · 战帮树工坊", "欢迎使用战帮树工坊（WarbandStudio）",
            "这是一款面向《全面战争：战锤 3》战帮升级 MOD 的专业可视化工作台：\n" +
            "支持工程化隔离、原版战帮继承覆盖、1:1 像素画布、三表联动成本工坊、重复兵自动兼容、原生 DB 改表与 MCP AI 协作。\n\n" +
            "接下来用 10 个步骤为你逐区亮灯导览，全程支持键盘 ← / → 切换，随时可跳过或打开完整实战教程中心。",
            "小贴士：首次使用建议先在左下「全局选项」确认《战锤 3》游戏根目录，即可自动解析原版兵牌图、中文译名与 RPFM 诊断缓存。"),

        new("MainToolbar", "STEP 01 · 顶部工作台", "工具栏：工程、保存、工具与教程",
            "顶部按工作流清晰分组：\n" +
            "• 工程：一键续接「上次工程」、新建或打开工程；\n" +
            "• 保存：「保存 Pack」（Ctrl+S）带自动备份与全量校验，可开启「自动保存」；\n" +
            "• 工具：「加载兵种 mod」「诊断」「AI 接口（MCP）」「导出编辑与日志」；\n" +
            "• 帮助：「✦ 教程中心」（F1）可边查边做，「界面引导」可随时重看本导览。",
            "顶部菜单栏的「工程 / 视图 / 工具 / 帮助」均已激活，可通过「视图」一键跳转面板或重置三栏宽度。"),

        new("TreeFiles", "STEP 02 · 左上文件树", "工程与 Pack 文件树",
            "以「工程 → Pack → 全量 DB / UI 文件」层级展示当前工作区。\n" +
            "• 双击任意 DB 表文件：在中间打开原生高速表视图，可直接改单元格并自动同步引用；\n" +
            "• 红色加粗文件 = 本次保存会修改到的文件；「（待导出）」= 尚未落盘的新建文件；\n" +
            "• 右键可导入 WUU 模板、管理工程自动打开清单、查看 20 份历史版本并一键还原。",
            "文件树已完整展示包内全部 DB 文件，改表和画布编辑共用同一条撤销/重做事务栈。"),

        new("CenterWorkspace", "STEP 03 · 中间主区", "1:1 战帮画布与原版继承",
            "画布与游戏内 1296×780 战帮面板 1:1 像素对齐，自动合并显示当前 MOD 未替换的原版战帮页签、兵组与路线——纯浏览不产生编辑，首次改动才暂存覆盖。\n" +
            "• 左键拖牌改坐标（Shift 精调），中键平移，滚轮缩放，空白处框选多选；\n" +
            "• 左上「选择 / 吸附 / 无连线」：吸附支持 X / Y / 50px 顶点，「无连线」以黄色虚线透视未画线的升级关系；\n" +
            "• 右侧悬空页签列：支持新建、重命名、换图、复制粘贴本页、跨 mod 导入页签、删除页签与「允许显示的派系 / 种族（含反选）」。",
            "点选两张兵牌即可建立升级（支持「只升级不连线」与「双向升级」）；点连线可拖动暖金手柄微调折点。"),

        new("TreeFactions", "STEP 04 · 右上视图", "种族与派系筛选",
            "在「种族 / 派系」树中选择任意种族或传奇派系，画布会自动切换到对应页签，并实时重算每张兵牌的权限角标：\n" +
            "• 无角标 = 在当前范围内拥有合法军事组或正向专属许可；\n" +
            "• 蓝色角标 = 没有任何军事组或专属许可；\n" +
            "• 黄色角标 = 属于其他派系/种族但不包含当前所选范围。",
            "右键画布兵牌即可「添加归属」或「移除归属…」，精确区分军事组与派系专属正向许可。",
            () => RightTabs.SelectedItem = RightFactionTab),

        new("ListLibrary", "STEP 05 · 右下兵种库", "实时兵种库与「未分配归属」",
            "直接读取游戏原版、当前包与参考包的实时数据库，支持按中文名或 unit key 瞬间检索。\n" +
            "• 双击或直接拖入画布即可创建兵组；按住 Ctrl 将画布兵牌拖回兵种库可快速移除；\n" +
            "• 切换上方单选到「未分配归属」可找到缺少标准种族/派系归属的特殊或第三方单位；\n" +
            "• 同一单位支持自由复用在多个兵组和页签中，保存时自动编译重复兵兼容方案。",
            "重复兵兼容账本仅对本地玩家派系生效，不遍历 AI 回合，零过回合性能负担。",
            () => RightTabs.SelectedItem = RightFactionTab),

        new("TreeMods", "STEP 06 · 外部兵种", "mod 兵种参考包（工程记忆）",
            "通过顶栏「加载兵种 mod」导入其他作者的兵种包后，这里会列出每个包新增的单位（自动解析卡图与中文名）。\n" +
            "• 工程会自动记住已加载的兵种包路径，下次打开同一工程自动加载；\n" +
            "• 每个 mod 可单独勾选「按种族筛」联动「种族 / 派系」过滤；右键可卸载并取消自动加载。",
            "若保存时提示外部单位引用缺失，先在这里加载对应兵种 mod，RPFM 校验就会自动识别外部单位。",
            () => RightTabs.SelectedItem = RightModTab),

        new("CostTab", "STEP 07 · 成本工坊", "三表联动成本工坊与多资源池",
            "一次提交同步写入 resource_costs、资源池挂点与成本↔资源关联三张表，顶部暖金提示条标明当前写入的目标 Pack。\n" +
            "• 金币与资源数额均带符号：**负数 = 消耗，正数 = 获得**；\n" +
            "• 支持多资源组合：「追加资源」保留已有条目，「替换当前」仅更新所选关联；\n" +
            "• 「重命名…」会自动迁移资源关联并同步改写引用该成本的升级路线。",
            "新建或修改后可直接在底部「落表预览」核对写入内容，并立即在画布的升级对话框里选用。",
            () => RightTabs.SelectedItem = CostTab),

        new("LeftTabs", "STEP 08 · 左下设置与诊断", "全局选项、诊断引用与 UI 素材库",
            "左下分页面板集成三大辅助模块：\n" +
            "• 全局选项：设置游戏目录、配置项目 key（新组命名「项目key_页签_兵种」）、检查更新与查看实时后端日志；\n" +
            "• 诊断 · 引用：查看内置 RPFM 4.7.4 与战帮引用完整性体检结果（Error 阻止保存保护原包）；\n" +
            "• UI 素材库：管理本地背景图与按钮图，导入 PNG 后右键即可添加到当前 Pack。",
            "保存前每次都会在工程 old/ 目录留存一份历史版本（保留最近 20 份），随时可在「工程 → 历史版本…」回滚。",
            () => LeftTabs.SelectedItem = LeftGlobalTab),

        new("BtnHelpCenter", "DONE · 随时查阅", "教程中心已就绪，开始创作吧！",
            "需要查阅更详细的实战步骤（例如页签显示反选真值表、重复兵冲突处理、MCP AI 接口配置、快捷键全表或报错排查）时，随时点击顶栏暖金按钮「✦ 教程中心」或按 F1。\n\n" +
            "教程中心支持独立停留在侧边，无需关闭即可边看边操作画布！",
            "每个主要面板右上角的「?」小问号按钮，也可以随时呼出该区域的单步精准帮助。",
            () => RightTabs.SelectedItem = RightFactionTab),
    ];

    /// <summary>全局选项 →「检查更新」（启动时也会自动查一次）。</summary>
    private void OnCheckUpdates(object sender, RoutedEventArgs e) => _ = _vm.CheckUpdatesAsync();

    /// <summary>打开独立「帮助与实战教程」中心窗口（单实例，可指定起始章节）。</summary>
    private void OpenTutorialCenter(string? chapterId = null)
    {
        try
        {
            if (_tutorialWindow is { IsLoaded: true })
            {
                if (!string.IsNullOrWhiteSpace(chapterId)) _tutorialWindow.SelectChapter(chapterId);
                if (_tutorialWindow.WindowState == WindowState.Minimized) _tutorialWindow.WindowState = WindowState.Normal;
                _tutorialWindow.Activate();
                return;
            }
            _tutorialWindow = new Views.TutorialCenterWindow(_vm.AppVersion, StartTour, chapterId) { Owner = this };
            _tutorialWindow.Closed += (_, _) => _tutorialWindow = null;
            _tutorialWindow.Show();
        }
        catch (Exception ex) { _vm.SetStatus("教程中心打开失败：" + ex.Message); }
    }

    private void OnOpenHelpCenter(object sender, RoutedEventArgs e) => OpenTutorialCenter();
    private void OnOpenShortcuts(object sender, RoutedEventArgs e) => OpenTutorialCenter("shortcuts");

    /// <summary>视图菜单：快速切换侧栏面板或重置默认列宽。</summary>
    private void OnFocusLeftGlobal(object sender, RoutedEventArgs e) => LeftTabs.SelectedItem = LeftGlobalTab;
    private void OnFocusLeftDiag(object sender, RoutedEventArgs e) => LeftTabs.SelectedItem = LeftDiagTab;
    private void OnFocusLeftAssets(object sender, RoutedEventArgs e) => LeftTabs.SelectedItem = LeftAssetTab;
    private void OnFocusRightFaction(object sender, RoutedEventArgs e) => RightTabs.SelectedItem = RightFactionTab;
    private void OnFocusRightMods(object sender, RoutedEventArgs e) => RightTabs.SelectedItem = RightModTab;
    private void OnFocusRightCost(object sender, RoutedEventArgs e) => RightTabs.SelectedItem = CostTab;
    private void OnResetLayout(object sender, RoutedEventArgs e)
    {
        ColLeft.Width = new GridLength(320);
        ColRight.Width = new GridLength(312);
        _vm.SetStatus("已重置三栏默认宽度");
    }

    /// <summary>工具菜单 / 后端日志卡片：打开应用日志目录。</summary>
    private void OnOpenLogFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WarbandStudio");
            System.IO.Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start("explorer.exe", dir);
        }
        catch (Exception ex) { _vm.SetStatus("打开日志目录失败：" + ex.Message); }
    }

    /// <summary>开始/再看引导（顶栏「界面引导」、菜单「帮助」、全局选项「再看引导」都调它）。</summary>
    private void OnStartTour(object sender, RoutedEventArgs e) => StartTour();

    private void StartTour()
    {
        try
        {
            _vm.TourDone = true;          // 放过一遍就记上（不再自动弹；随时能重看）
            new Views.TourWindow(this, TourSteps(), single: false, openManual: () => OpenTutorialCenter()).Show();
        }
        catch (Exception ex) { _vm.SetStatus("引导打开失败：" + ex.Message); }
    }

    /// <summary>面板上的小问号：单步精准说明卡（复用聚光灯引导窗口，并附带直达教程中心入口）。</summary>
    private void ShowPanelHelp(string key, string? manualChapter = null)
    {
        var step = TourSteps().FirstOrDefault(x => x.Title.Contains(key, StringComparison.Ordinal));
        if (step is null) return;
        try
        {
            new Views.TourWindow(
                this,
                [step],
                single: true,
                openManual: () => OpenTutorialCenter(manualChapter)).Show();
        }
        catch { }
    }
    private void OnHelpTree(object sender, RoutedEventArgs e) => ShowPanelHelp("文件树", "projects");
    private void OnHelpFaction(object sender, RoutedEventArgs e) => ShowPanelHelp("种族", "units");
    private void OnHelpLibrary(object sender, RoutedEventArgs e) => ShowPanelHelp("兵种库", "units");
    private void OnHelpCost(object sender, RoutedEventArgs e) => ShowPanelHelp("成本工坊", "costs");

    /// <summary>文件树右键 → 打开所在文件夹：包内条目没有真实目录 → 打开**这个包文件所在目录**并选中它。</summary>
    private void OnTreeOpenFolder(object sender, RoutedEventArgs e)
    {
        var packPath = _vm.CurrentPackPath;
        if (string.IsNullOrWhiteSpace(packPath) || !System.IO.File.Exists(packPath))
        { _vm.SetStatus("先打开一个包"); return; }
        try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + packPath + "\""); }
        catch (Exception ex) { _vm.SetStatus("打开文件夹失败：" + ex.Message); }
    }

    /// <summary>全局选项：选备份文件夹 / 打开它。</summary>
    private void OnTreeRenameFile(object sender, RoutedEventArgs e)
    {
        if (TreeFiles.SelectedItem is not ViewModels.TreeItem item || item.IsFolder) return;
        var cur = item.Path.Contains('/') ? item.Path[(item.Path.LastIndexOf('/') + 1)..] : item.Path;
        var name = Views.InputDialog.Ask("重命名文件", $"新文件名（导出时生效；目录不变）：", cur, this);
        if (string.IsNullOrWhiteSpace(name)) return;
        _vm.RenamePackFile(item, name);
    }

    /// <summary>左下「UI 素材库」右键 → 复制"写进包时的路径"。</summary>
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

    /// <summary>左下「UI 素材库」右键 →「重命名…」：改素材库里的文件后缀（前缀按类型保留）。</summary>
    private void OnUiAssetRename(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ViewModels.UiAssetItem item) return;
        var prefix = item.Kind == "btn" ? "button_upgrade_" : item.Kind == "bg" ? "background_images_" : "ui_";
        var cur = item.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? item.Name[prefix.Length..].Replace(".png", "")
            : (item.Name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? item.Name[..^4] : item.Name);
        var input = Views.InputDialog.Ask("重命名素材",
            $"新的名字（后缀）：素材库里会叫 {prefix}<后缀>.png（注：这只改素材库里的名字；写进包里的名字在「添加到当前包」时填）", cur, this);
        if (input is null) return;
        _vm.RenameUiAsset(item, input.Trim());
    }

    /// <summary>左下「UI 素材库」→「导入背景图…/导入按钮图…」：选 PNG 复制进本地素材库（按按钮上的 Tag 定类型）。</summary>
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

    /// <summary>左下「UI 素材库」→「恢复内置素材」：把删掉的内置素材铺回来（删错了的救回来）。</summary>
    private void OnUiAssetReset(object sender, RoutedEventArgs e)
    {
        if (_vm.Confirm is not null &&
            !_vm.Confirm("把删掉的内置素材重新铺回来？\n（清空\"已移除\"名单；你自己导入的素材不受影响）")) return;
        _vm.ResetUiLibrary();
    }

    /// <summary>左下「UI 素材库」右键 → 从素材库移除（只删本地那份）。</summary>
    private void OnUiAssetRemove(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ViewModels.UiAssetItem item) return;
        if (_vm.Confirm is not null && !_vm.Confirm($"从素材库移除「{item.Name}」？\n（只删本地那份，不动任何包）")) return;
        _vm.RemoveUiAsset(item);
    }

    /// <summary>从兵种库把一张牌拖出来（放到画布上 = 新开一组）。</summary>
    private void OnLibraryDragStart(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _dragFrom = e.GetPosition(sender as System.Windows.Controls.ListBox ?? ListLibrary);
    }

    private void OnLibraryMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed || _dragFrom is null) return;
        var lb = sender as System.Windows.Controls.ListBox ?? ListLibrary;
        var now = e.GetPosition(lb);
        if (Math.Abs(now.X - _dragFrom.Value.X) < 6 && Math.Abs(now.Y - _dragFrom.Value.Y) < 6) return;
        if (lb.SelectedItem is not ViewModels.UnitCard card) return;
        _dragFrom = null;
        // Chromium 是标准的 OLE 拖放目标：把兵种 key 当纯文本带过去，页面里 drop 就能收到
        var data = new System.Windows.DataObject(System.Windows.DataFormats.UnicodeText, card.Key);
        System.Windows.DragDrop.DoDragDrop(ListLibrary, data, System.Windows.DragDropEffects.Copy);
    }

    /// <summary>兵牌拖进兵种库 = 把这兵从它的组里删掉（记成待导出，导出时改 junction）。</summary>
    private void OnLibraryDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.UnicodeText)) return;
        var text = e.Data.GetData(System.Windows.DataFormats.UnicodeText) as string ?? "";
        try
        {
            if (text.StartsWith('{'))
            {
                using var doc = JsonDocument.Parse(text);
                var m = doc.RootElement;
                var unit = m.TryGetProperty("unit", out var u) ? u.GetString() ?? "" : "";
                var group = m.TryGetProperty("group", out var g) ? g.GetString() ?? "" : "";
                if (unit.Length > 0 && group.Length > 0)
                {
                    _vm.ApplyCanvasEdit($"{{\"type\":\"removeUnit\",\"group\":\"{group}\",\"unit\":\"{unit}\"}}");
                    return;
                }
            }
        }
        catch { /* 不是我们的载荷就按普通文本处理 */ }
        _vm.SetStatus("拖进来的不是兵牌（只有从画布拖来的兵牌会被当成删除）");
    }

    /// <summary>把当前包的战帮数据推给画布（没打开包/缺表就静默跳过）。</summary>
    private void PushCanvasData()
    {
        if (!_vm.PackOpen) return;      // v1.5.0 空状态（启动/关工程后没包）：不用推画布，也别记"构建失败"
        try
        {
            var json = _vm.BuildCanvasJson();
            FileLog.Write($"画布数据已生成（{json.Length} 字符）");
            CanvasHost.Render(json);
        }
        catch (Exception e)
        {
            FileLog.Write("画布数据构建失败（可能没打开包或缺表）", e);
        }
    }

    private void AlignCanvasHost()
    {
        // 同一 WebView2 持续承载，不按固定 30px 猜页签条高度（字体/DPI/主题均可改变它）。
        if (CenterTabsHost.Template?.FindName("PART_SelectedContentHost", CenterTabsHost) is not FrameworkElement content) return;
        var top = Math.Max(0, content.TranslatePoint(new System.Windows.Point(), CenterTabsHost).Y);
        var margin = new Thickness(0, top, 0, 0);
        if (CanvasHost.Margin != margin) CanvasHost.Margin = margin;
        if (WelcomeHost.Margin != margin) WelcomeHost.Margin = margin;
    }

    /// <summary>启动参数（自动化验收用）：--open-table &lt;包内路径&gt; 打开一张表的视图。</summary>
    private async Task RunStartupArgsAsync()
    {
        var args = Environment.GetCommandLineArgs();
        // 注意边界：以前的写法是 i &lt; args.Length - 1，**最后一个参数会被跳过**（无值参数像 --ui-selftest 就永远不触发）。
        for (var i = 0; i < args.Length; i++)
        {
            var next = i + 1 < args.Length ? args[i + 1] : null;
            if (args[i] == "--open-pack" && next is not null)
            {
                FileLog.Write("启动参数：打开 pack " + next);
                await _vm.OpenPackFromArgsAsync(next);
            }
            if (args[i] == "--canvas-edit" && next is not null)
            {
                FileLog.Write("启动参数：画布编辑 " + next);
                _vm.ApplyCanvasEdit(next);             // 自动化验收用：走的就是页面发消息那条路
            }
            if (args[i] == "--library" && next is not null)
            {
                FileLog.Write("启动参数：读兵种库 " + next);
                await _vm.LoadLibraryAsync(next);
            }
            if (args[i] == "--open-table" && next is not null)
            {
                FileLog.Write("启动参数：打开表 " + next);
                await _vm.OpenTableAsync(next);
                await Dispatcher.InvokeAsync(() =>
                {
                    UpdateLayout();
                    System.Windows.Controls.DataGrid? FindGrid(DependencyObject parent)
                    {
                        for (var child = 0; child < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); child++)
                        {
                            var node = System.Windows.Media.VisualTreeHelper.GetChild(parent, child);
                            if (node is System.Windows.Controls.DataGrid grid && grid.IsVisible) return grid;
                            if (FindGrid(node) is { } found) return found;
                        }
                        return null;
                    }
                    var tableGrid = FindGrid(this);
                    var ok = _vm.ActiveCenterTab is TableTab && WelcomeHost.Visibility == Visibility.Collapsed && tableGrid is not null;
                    FileLog.Write($"表视图自检：ok={ok}；welcome={WelcomeHost.Visibility}；gridVisible={tableGrid?.IsVisible}；rows={tableGrid?.Items.Count}");
                }, System.Windows.Threading.DispatcherPriority.Loaded);
            }
            if (args[i] == "--export-to" && next is not null)
            {
                FileLog.Write("启动参数：导出到 " + next);
                await _vm.ExportToAsync(next);
            }
            if (args[i] == "--ui-selftest")
            {
                FileLog.Write("启动参数：下拉自检（成本工坊）");
                await _vm.SelfTestPrepareAsync();      // v1.5.0 空状态启动：自检自己先备一个测试包（⑫~⑮ 都靠它）
                await RunDropDownSelfTestAsync();
            }
        }
    }

    /// <summary>自检：成本工坊两个下拉的"展开链路 + 选项清单"（--ui-selftest，无头可跑）。
    /// 盯的是"点箭头能看到选项"这条：清单为空（items=0）时弹层是个空条，看着就是"点了没反应"。</summary>
    private async Task RunDropDownSelfTestAsync()
    {
        CostTab.IsSelected = true;                                    // 选中页签 → 内容才会 realize/load
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        await Task.Delay(400);

        void Dump(string tag, System.Windows.Controls.ComboBox cb)
        {
            var popup = cb.Template.FindName("PART_Popup", cb) as System.Windows.Controls.Primitives.Popup;
            var toggle = cb.Template.FindName("Toggle", cb) as System.Windows.Controls.Primitives.ToggleButton;
            FileLog.Write($"[selftest] {tag}: loaded={cb.IsLoaded} items={cb.Items.Count} open={cb.IsDropDownOpen} " +
                          $"popup={(popup is null ? "无" : popup.IsOpen.ToString())} " +
                          $"popupChildVisible={(popup?.Child?.IsVisible.ToString() ?? "无")} " +
                          $"placementTarget={(popup?.PlacementTarget is null ? "null" : "ok")} " +
                          $"toggleChecked={(toggle is null ? "无" : toggle.IsChecked?.ToString() ?? "null")}");
            for (var i = 0; i < Math.Min(3, cb.Items.Count); i++)
                FileLog.Write($"[selftest]   [{i}] {cb.Items[i]}");
        }

        Dump("初始 CmbCostId", CmbCostId);
        FileLog.Write($"[selftest] 初始资源选择器：items={CmbCostRes.Items.Count} text={CmbCostRes.Text}");
        FileLog.Write("[selftest] 工坊「当前包」提示：" + _vm.CostPackLine);

        CmbCostId.IsDropDownOpen = true;                              // ① 直接设（等同"属性层能开吗"）
        await Task.Delay(400);
        Dump("① CmbCostId 设 open=true", CmbCostId);
        CmbCostId.IsDropDownOpen = false;
        await Task.Delay(250);

        if (CmbCostId.Template.FindName("Toggle", CmbCostId) is System.Windows.Controls.Primitives.ToggleButton tb)
        {
            // ② 拨模板里的 ToggleButton：这就是真实点击箭头的核心路径（OnToggle → IsChecked → IsDropDownOpen）
            var peer = new System.Windows.Automation.Peers.ToggleButtonAutomationPeer(tb);
            ((System.Windows.Automation.Provider.IToggleProvider)peer.GetPattern(
                System.Windows.Automation.Peers.PatternInterface.Toggle)).Toggle();
            await Task.Delay(400);
            Dump("② 拨 Toggle 后 CmbCostId", CmbCostId);
            CmbCostId.IsDropDownOpen = false;
            await Task.Delay(250);
        }
        else FileLog.Write("[selftest] 模板里找不到 Toggle 按钮");

        CmbCostRes.IsDropDownOpen = true;                             // ③ 资源下拉对照
        await Task.Delay(400);
        FileLog.Write($"[selftest] ③ 资源选择器：open={CmbCostRes.IsDropDownOpen} items={CmbCostRes.Items.Count}");
        CmbCostRes.IsDropDownOpen = false;
        await Task.Delay(250);

        // ④/⑤ 点下拉里的某一项（挑**带资源**的那条，顺带验证图标渲染）：
        //    走 Selector 层的选择路径（等同真实点击），看 Text / VM.CostId / 预填有没有跟上。
        CmbCostId.IsDropDownOpen = true;
        await Task.Delay(600);
        var pickIdx = 0;
        for (var i = 0; i < CmbCostId.Items.Count; i++)
            if (CmbCostId.Items[i] is Services.Backend.WarbandCost wc && wc.PoolId.Length > 0) { pickIdx = i; break; }
        if (CmbCostId.ItemContainerGenerator.ContainerFromIndex(pickIdx) is System.Windows.Controls.ComboBoxItem ci)
        {
            var img0 = FindImage(ci);
            FileLog.Write(img0 is null
                ? "[selftest] ⑤ 条目里找不到 Image（模板没渲染图标）"
                : $"[selftest] ⑤ 选中前图标：source={(img0.Source is null ? "null" : "有")} " +
                  $"visible={img0.IsVisible} size={img0.ActualWidth:0}x{img0.ActualHeight:0}");
            ci.IsSelected = true;        // 等同"点了这一项"
            await Task.Delay(500);
            FileLog.Write($"[selftest] ④ 点第 {pickIdx} 项后：text={CmbCostId.Text} " +
                          $"selected={(CmbCostId.SelectedItem as Services.Backend.WarbandCost)?.Id ?? "(空)"} " +
                          $"vmCostId={_vm.CostId} 预填金币={_vm.CostGold} 预填资源={_vm.CostResText} " +
                          $"items={CmbCostId.Items.Count} 按钮={_vm.CostActionText}");
            var img1 = FindImage(ci);
            FileLog.Write(img1 is null
                ? "[selftest] ⑤ 选中后条目里找不到 Image"
                : $"[selftest] ⑤ 选中后图标：source={(img1.Source is null ? "null" : "有")} " +
                  $"visible={img1.IsVisible} size={img1.ActualWidth:0}x{img1.ActualHeight:0}");
        }
        else FileLog.Write($"[selftest] ④ 拿不到第 {pickIdx} 项的容器（下拉没打开？）");
        CmbCostId.IsDropDownOpen = false;
        await Task.Delay(250);

        // ⑪ 打字后展开下拉：输入的文字不能被清掉（清旧选中项时要把文字补回来）
        CmbCostId.Text = "my_new_cost_id";
        await Task.Delay(120);
        CmbCostId.IsDropDownOpen = true;      // 触发 DropDownOpened（清旧选中项那一步）
        await Task.Delay(400);
        FileLog.Write($"[selftest] ⑪ 打字后展开下拉：text={CmbCostId.Text} vmCostId={_vm.CostId}（都应还是 my_new_cost_id）");
        CmbCostId.IsDropDownOpen = false;
        await Task.Delay(200);

        static System.Windows.Controls.Image? FindImage(System.Windows.DependencyObject root)
        {
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                if (child is System.Windows.Controls.Image im) return im;
                if (FindImage(child) is { } hit) return hit;
            }
            return null;
        }

        // ⑥ 创建一条"带资源"的成本（只在内存里，不保存）→ 工坊清单与画布成本数据里要**立刻**有它（含资源与图标）
        _vm.CostId = "studio_selftest_cost";
        _vm.CostGold = "-77";
        _vm.CostResText = "skaven_food";
        _vm.CostResAmount = "-2";
        _vm.CreateWarbandCost();
        await Task.Delay(400);
        var mine = _vm.CostListShown.Where(c => c.Id.StartsWith("studio_selftest", StringComparison.Ordinal)).ToList();
        FileLog.Write($"[selftest] ⑥ 创建后工坊清单 {_vm.CostListShown.Count} 条；自建的那条：" +
                      (mine.Count == 0 ? "(清单里没有 ✗)" : string.Join(" | ", mine.Select(c =>
                          $"{c.Id} 金={c.Gold} 资源={c.Resource} 数量={c.ResourceAmount} 图标={(c.ResourceIcon.Length > 0 ? "有" : "无")}"))));
        var cj = _vm.BuildCanvasJson();
        var at = cj.IndexOf("studio_selftest_cost", StringComparison.Ordinal);
        FileLog.Write("[selftest] ⑥ 画布成本数据：" +
                      (at < 0 ? "(没找到 ✗)" : cj.Substring(at, Math.Min(220, cj.Length - at))));

        // ⑦ 只改数量（资源不动）→ 必须能写回去（用户实测"保存后再次加载修改，数量改了没生效"）
        _vm.CostId = "studio_selftest_cost";        // 选中刚建的那条（带出它现在的资源/数量/池）
        await Task.Delay(200);
        _vm.CostResAmount = "-9";
        _vm.CreateWarbandCost();
        await Task.Delay(250);
        var q = _vm.CostListAll.FirstOrDefault(c => c.Id.Equals("studio_selftest_cost", StringComparison.OrdinalIgnoreCase));
        FileLog.Write($"[selftest] ⑦ 只改数量后：{(q is null ? "(清单里没有 ✗)" : $"数量={q.ResourceAmount} 资源={q.Resource} 池={q.PoolId}")}");

        // ⑧ 重命名 → 旧 id 消失、新 id 顶上（保存后包里也一样：旧行连同资源关联一起删）
        _vm.RenameCurrentCost("studio_selftest_renamed");
        await Task.Delay(250);
        var rn = _vm.CostListAll.FirstOrDefault(c => c.Id.Equals("studio_selftest_renamed", StringComparison.OrdinalIgnoreCase));
        var oldLeft = _vm.CostListAll.Any(c => c.Id.Equals("studio_selftest_cost", StringComparison.OrdinalIgnoreCase));
        FileLog.Write($"[selftest] ⑧ 重命名后：新 id {(rn is null ? "没有 ✗" : $"在（金={rn.Gold} 资源={rn.Resource} 数量={rn.ResourceAmount}）")}；" +
                      $"旧 id {(oldLeft ? "还在 ✗" : "已消失")}");

        // ⑧b 只改**大小写**的改名（用户实测：小写改大写后又被变回小写）
        _vm.RenameCurrentCost("Studio_SelfTest_RENAMED");
        await Task.Delay(250);
        var rn2 = _vm.CostListAll.FirstOrDefault(c => c.Id.Equals("Studio_SelfTest_RENAMED", StringComparison.OrdinalIgnoreCase));
        FileLog.Write($"[selftest] ⑧b 只改大小写后：清单里的 id = {(rn2 is null ? "(没有 ✗)" : rn2.Id)}（应为 Studio_SelfTest_RENAMED）");

        // ⑨ 重命名**包里已有的**成本（用户的真实场景）：旧行连同它的资源关联一起删、资源关联搬到新 id
        var packCost = _vm.CostListAll.FirstOrDefault(c => c.Id.Equals("beastmen_dummy", StringComparison.OrdinalIgnoreCase));
        if (packCost is not null)
        {
            _vm.CostId = packCost.Id;
            await Task.Delay(150);
            _vm.RenameCurrentCost("studio_selftest_packren");
            await Task.Delay(250);
            var pr = _vm.CostListAll.FirstOrDefault(c => c.Id.Equals("studio_selftest_packren", StringComparison.OrdinalIgnoreCase));
            var oldStill = _vm.CostListAll.Any(c => c.Id.Equals("beastmen_dummy", StringComparison.OrdinalIgnoreCase));
            FileLog.Write($"[selftest] ⑨ 包里成本改名后：新 id {(pr is null ? "没有 ✗" : $"在（金={pr.Gold} 资源={pr.Resource} 数量={pr.ResourceAmount} 池={pr.PoolId}）")}；" +
                          $"旧 id {(oldStill ? "还在 ✗" : "已消失")}");
        }

        // ⑩ 画布成本数据：改名删掉的旧 id 不能还挂在"选择升级的成本"下拉里（用户实测）
        {
            var cj2 = _vm.BuildCanvasJson();
            FileLog.Write($"[selftest] ⑩ 画布成本数据里：旧 id beastmen_dummy {(cj2.Contains("\"k\":\"beastmen_dummy\"") ? "还在 ✗" : "已去掉 ✓")}；" +
                          $"新 id studio_selftest_packren {(cj2.Contains("studio_selftest_packren") ? "在 ✓" : "没有 ✗")}");
        }


        FileLog.Write($"[selftest] 结论：CmbCostId 清单 {CmbCostId.Items.Count} 条 / CmbCostRes 清单 {CmbCostRes.Items.Count} 条" +
                      "（都 > 0 = 点箭头能看到选项；= 0 就是弹了个空条）");

        // ⑫ 换图落表目标：必须是 **twui 里这个页签实际用的那个文件**（不是按 key 拼的约定名）。
        //    用户实测"换图没生效"就是写到了页签不看的那个文件上（改名过的页签尤其明显）。
        var (arts, swap) = _vm.SelfTestTabArt();
        FileLog.Write($"[selftest] ⑫ 页签实际用图 {arts.Count} 个：" + string.Join("；", arts.Take(10)));
        FileLog.Write("[selftest] ⑫ 换图落表目标：" + swap);
        // ⑬ 改名的"计划名"（和落表同一套规则）：图跟新 key 走；撞名自动 _1/_2，绝不覆盖别人的图
        foreach (var line in _vm.SelfTestPlanArt()) FileLog.Write("[selftest] ⑬ 改名后图会叫：" + line);
        // ⑭ 换图**预览缓存**回归：来源选包内图 + 重推画布后，缓存必须还是来源那张
        //    （曾经被包里还没导出的旧图顶掉 → 用户实测"换图后画布背景没变化"）。
        FileLog.Write("[selftest] ⑭ 换图预览缓存：" + _vm.SelfTestSwapArt());
        // ⑮ 新组命名规则：<前缀>_<页签>_<兵种词…>（多兵依次接、撞名 _2 去重；没配前缀退回时间戳名）
        FileLog.Write("[selftest] ⑮ 新组命名：" + _vm.SelfTestGroupNaming());
        // ⑯ 工程目录往返：建临时工程 → 项目 key 落盘回读 → 历史版本保留 N 份（v1.5.0 工程化的最小闭环）
        FileLog.Write("[selftest] ⑯ 工程往返：" + _vm.SelfTestProjectRoundTrip());
        // ⑰ 换图"移动"语义：来源是没人用的包内素材 → 换完自动把来源从包里删掉（不留同内容不同名的重复）
        FileLog.Write("[selftest] ⑰ 换图移动：" + _vm.SelfTestArtMove());
        // ⑱ 工程多包：识别清单里的包，打开工程时一起开；没识别的不开
        FileLog.Write("[selftest] ⑱ 工程多包：" + await _vm.SelfTestMultiPackAsync());
        // ⑲ 素材库移除：内置素材删掉后不能被 seed 铺回来（"部分移除没有实时改变"的修复回归）
        FileLog.Write("[selftest] ⑲ 素材库移除：" + _vm.SelfTestUiLibraryRemove());
    }

    /// <summary>双击文件树里的 DB 表 → 中间栏开表视图（原生解码）。</summary>
    private async void OnTreeDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (TreeFiles.SelectedItem is TreeItem item && !item.IsFolder)
            await _vm.OpenTableAsync(item.Path, item.PackPath);
    }
}
