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
    private WhatsNewWindow? _whatsNewWindow;
    private readonly AppSettings _settings;
    private bool _helpOpened;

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
        _settings = settings;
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
        CanvasHost.ResolveProjectIcon = _vm.EnableCanvasIconHost();
        _vm.PrepareOpeningCanvasAsync = PushOpeningCanvasAsync;
        _vm.PackOpened += () => { if (!_vm.PublishingOpenedPack) PushCanvasData(); };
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
        Appearance.PageRequested += async category => await CanvasHost.SelectAppearancePageAsync(category);
        CanvasHost.EditRequested += json =>
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("type", out var type) && type.GetString() is "activeTabChanged" or "openTabAppearance")
            {
                var category = doc.RootElement.GetProperty("category").GetString();
                if (type.GetString() == "openTabAppearance" && !string.IsNullOrEmpty(category))
                {
                    ShowLeft(LeftAssetTab);
                    _ = CanvasHost.SelectAppearancePageAsync(category);
                }
                Appearance.FollowCanvas(category);
                return;
            }
            _vm.ApplyCanvasEdit(json);
        };
        InitializeArmory();
        Loaded += async (_, _) =>
        {
            await _vm.InitializeAsync();      // 里面会打开原版战帮升级 → 触发 PackOpened → 推画布数据
            await _vm.RestoreUpdateRecoveryAsync();
            await RunStartupArgsAsync();
            if (!IsLoaded) return;
            var args = Environment.GetCommandLineArgs();
            if (!_helpOpened && ShouldAutoShowWhatsNew(settings, args)) OpenWhatsNew();
            else if (!_helpOpened && ShouldAutoStartTour(settings, args))
            {
                await Task.Delay(700);
                if (IsLoaded && !_helpOpened && !_vm.TourDone) StartTour();
            }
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
        if (_vm.IsOpening) { e.Cancel = true; _vm.SetStatus("正在打开工程或 Pack，请加载完成后关闭。"); return; }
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

    /// <summary>
    /// 分栏拖动完成 → 逼画布（WebView2）重算尺寸。
    /// WebView2 是独立合成面，拖分栏时它不会跟着 Grid 实时重算，看起来就是"只有画布动了、左右栏没变"。
    /// </summary>
    private void OnSplitterDragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        => ResizeCanvas();

    /// <summary>文件树右键 →「删除（这个文件）」：待导出新增的撤掉；包内条目会在导出时跳过。</summary>
    private void OnTreeDeleteFile(object sender, RoutedEventArgs e)
    {
        if (TreeFiles.SelectedItem is not ViewModels.TreeItem item || item.IsFolder) return;
        if (System.Windows.MessageBox.Show($"删除这个文件？{item.Path}　（导出时不再写进包里；保存后才会从原包消失）",
                "删除文件", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        _vm.RemovePackFile(item);
    }

    /// <summary>聚光灯只在需要时临时展开对应区域，不改工程的停靠偏好。</summary>
    private List<Views.TourWindow.Step> TourSteps() =>
    [
        new("MainToolbar", "01 / 10", "顶部工作台",
            "新建工程后点「新建战帮」，可选纯原版空白包、附带本地原版 TWUI 或 WUU 模板。也可以从已有 Pack 开始。",
            "在工具栏管理 MOD 栈、重建缓存、保存 Pack 或打开教程中心。"),
        new("TreeFiles", "02 / 10", "工程与 Pack 文件树",
            "展开 Pack 查看 DB 和 UI 文件。双击表格进入编辑器，红色文件表示待写入。保存前会备份到工程 old/。",
            "工程保留最近 20 份历史版本。", () => ShowLeft(LeftPackTab)),
        new("ModStackTab", "03 / 10", "基底 MOD 与扩展 MOD",
            "多卷大修按顺序加入基底 MOD，靠后覆盖靠前。扩展 MOD 可单独浏览，也能逐包勾选「并入种族」。",
            "工程 .cache/ 加速下次打开，不会写进导出包。", () => ShowLeft(ModStackTab)),
        new("LeftAssetTab", "04 / 10", "页签外观与一步换图",
            "选背景或按钮槽位，拖入 PNG 或点「选 PNG…」。也可以双击本包图片或本地素材直接应用。默认保留旧图为 _1.png。",
            "图名有差异时可一键规范图名。清理闲置图前先核对清单。", () => ShowLeft(LeftAssetTab)),
        new("ContextBar", "05 / 10", "种族与派系上下文栏",
            "输入种族名或 key，再选择派系。画布与军械库跟随当前范围，基底 MOD 胶囊可直达 MOD 栈。",
            "两端的按钮可以折叠或展开侧栏。"),
        new("CenterWorkspace", "06 / 10", "1:1 战帮画布与原版继承",
            "零模板原版起步会显示尚未被覆盖的原版内容。首次修改界面时确认提取本机纯净 TWUI。拖牌摆位，框选两组建立升级。",
            "中键平移、滚轮缩放。右键页签可复制、换图或限制显示。"),
        new("BottomArmoryHost", "07 / 10", "宽幅军械库与兵种库",
            "按类型、阶位、来源、精锐与角色筛选。悬停「改」查看 Diff，双击或拖牌至画布。蓝标表示没有归属，黄标表示不在当前范围。",
            "可停靠底部、右侧或独立浮窗，工程会记住选择。", () => DockArmory("Bottom", false)),
        new("CostTab", "08 / 10", "三表联动成本工坊",
            "核对目标 Pack，填写金币和资源数额。负数消耗，正数获得。追加会保留其他资源，替换只改选中关联。",
            "在落表预览核对成本、资源池和关联三张表。", ShowCost),
        new("LeftTabs", "09 / 10", "全局选项与 RPFM 诊断",
            "在全局选项设置游戏根目录和项目 key。保存受阻时查看「诊断 · 引用」中的表、行和单位 key。",
            "Error 会阻止写入，Warning 可保留提示继续保存。", () => ShowLeft(LeftGlobalTab)),
        new("BtnHelpCenter", "10 / 10", "教程中心与单步帮助",
            "按 F1 打开教程中心，输入关键词查找实战步骤。各区的「?」可单独查看对应引导。",
            "可让教程窗口停留在工作台旁，边查边做。", () => ShowLeft(LeftPackTab))
    ];

    private void ShowGuide(List<TourWindow.Step> steps, bool single, string? chapter)
    {
        _helpOpened = true;
        _whatsNewWindow?.Close();
        var dock = _dock;
        var height = ArmoryRow.Height;
        var guide = new TourWindow(this, steps, single, () => OpenTutorialCenter(chapter));
        guide.Closed += (_, _) =>
        {
            if (_closingWorkspace) return;
            if (_dock != dock) DockArmory(dock, false);
            if (dock == "Bottom" && ArmoryRow.Height != height)
            {
                SetHeight(height.IsAbsolute && height.Value <= 36 ? "Collapse" : "Standard");
                ArmoryRow.Height = height;
            }
        };
        guide.Show();
    }

    /// <summary>全局选项 →「检查更新」（启动时也会自动查一次）。</summary>
    private void OnCheckUpdates(object sender, RoutedEventArgs e) => _ = _vm.CheckUpdatesAsync();

    private static readonly HashSet<string> AutomationOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--ui-selftest", "--open-pack", "--export-to", "--open-table", "--library", "--canvas-edit"
    };

    private static bool IsAutomation(IEnumerable<string> args) =>
        args.Any(arg => AutomationOptions.Contains(arg.Split('=', 2)[0]));

    public static bool ShouldAutoShowWhatsNew(AppSettings settings, IEnumerable<string> args) =>
        settings.PersistChanges && !IsAutomation(args) && settings.LastSeenWhatsNew != WhatsNewWindow.ReleaseKey;

    public static bool ShouldAutoStartTour(AppSettings settings, IEnumerable<string> args) =>
        settings.PersistChanges && !settings.TourDone && settings.LastSeenWhatsNew == WhatsNewWindow.ReleaseKey && !IsAutomation(args);

    private void OnWhatsNew(object sender, RoutedEventArgs e) => OpenWhatsNew();

    private WhatsNewWindow GetOrCreateWhatsNewWindow()
    {
        if (_whatsNewWindow != null) return _whatsNewWindow;
        var window = new WhatsNewWindow(_vm.AppVersion, StartTour, OpenTutorialCenter, () =>
        {
            _settings.LastSeenWhatsNew = WhatsNewWindow.ReleaseKey;
            _settings.Save();
        });
        window.Closed += (_, _) => _whatsNewWindow = null;
        return _whatsNewWindow = window;
    }

    private void OpenWhatsNew()
    {
        try
        {
            var window = GetOrCreateWhatsNewWindow();
            if (window.IsVisible)
            {
                if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
                window.Activate();
                return;
            }
            window.Owner = this;
            window.Show();
            _helpOpened = true;
        }
        catch (Exception ex)
        {
            _whatsNewWindow = null;
            _vm.SetStatus("更新说明打开失败：" + ex.Message);
            FileLog.Write("更新说明打开失败", ex);
        }
    }

    /// <summary>打开独立「帮助与实战教程」中心窗口（单实例，可指定起始章节）。</summary>
    private void OpenTutorialCenter(string? chapterId = null)
    {
        _helpOpened = true;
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
    private void OnFocusLeftGlobal(object sender, RoutedEventArgs e) => ShowLeft(LeftGlobalTab);
    private void OnFocusLeftDiag(object sender, RoutedEventArgs e) => ShowLeft(LeftDiagTab);
    private void OnFocusLeftAssets(object sender, RoutedEventArgs e) => ShowLeft(LeftAssetTab);
    private void OnFocusRightFaction(object sender, RoutedEventArgs e) => RaceBox.Focus();
    private void OnFocusRightMods(object sender, RoutedEventArgs e) => ShowLibrary(true);
    private void OnFocusRightCost(object sender, RoutedEventArgs e) => ShowCost();
    private void OnResetLayout(object sender, RoutedEventArgs e)
    {
        SetPane(true, true);
        SetPane(false, true);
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
            ShowGuide(TourSteps(), false, null);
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
            ShowGuide([step], true, manualChapter);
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
                    _vm.ApplyCanvasEdit(JsonSerializer.Serialize(new { type = "removeUnit", group, unit }));
                    e.Handled = true;
                    return;
                }
            }
        }
        catch { /* 不是我们的载荷就按普通文本处理 */ }
        _vm.SetStatus("拖进来的不是兵牌（只有从画布拖来的兵牌会被当成删除）");
    }

    private async Task PushOpeningCanvasAsync()
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var json = await _vm.ReadCanvasAsync();
            FileLog.Write($"画布数据已生成（{json.Length} 字符，后台 {timer.ElapsedMilliseconds} ms）");
            CanvasHost.Render(json);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { FileLog.Write("画布数据构建失败（可能没打开包或缺表）", ex); }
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
