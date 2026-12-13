using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using WarbandStudio.Pack;
using WarbandStudio.Ui.Services;
using WarbandStudio.Ui.ViewModels;
using WarbandStudio.Ui.Views;

namespace WarbandStudio.Ui.Tests;

public sealed partial class BackendSafetyTests
{
    private static T? VisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (VisualChild<T>(child) is { } match) return match;
        }
        return null;
    }

    [Fact]
    public Task OpeningProjectPumpsDispatcherAndPublishesOnce() => OnCostPickerSta(async () =>
    {
        var source = Environment.GetEnvironmentVariable("STUDIO_PROFILE_PACK") ?? await ArtFixture();
        var game = Environment.GetEnvironmentVariable("STUDIO_PROFILE_GAME") ?? _settings.GameDir;
        var dir = Path.Combine(_root, "open");
        var info = ProjectStore.Ensure(dir);
        var path = Path.Combine(ProjectStore.PackDirOf(dir, info), Path.GetFileName(source));
        File.Copy(source, path);
        info.LastPack = ProjectStore.RelPath(dir, path);
        info.OpenPacks = [info.LastPack];
        ProjectStore.AddPack(info, info.LastPack);
        ProjectStore.Save(dir, info);
        var window = new MainWindow(new AppSettings { GameDir = game, PersistChanges = false, AutoSave = false });
        var vm = (MainViewModel)window.DataContext;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        await using var backend = (Backend)typeof(MainViewModel).GetField("_backend", flags)!.GetValue(vm)!;
        try
        {
            var pushes = 0;
            vm.PackOpened += () => { if (vm.PackOpen) pushes++; };
            foreach (bool warm in new[] { false, true })
            {
                var watch = Stopwatch.StartNew();
                long prior = 0, gap = 0;
                void Tick() { var ms = watch.ElapsedMilliseconds; gap = Math.Max(gap, ms - prior); prior = ms; }
                var timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
                timer.Tick += (_, _) => Tick();
                timer.Start();
                var loading = vm.OpenProjectAsync(dir);
                Assert.True(vm.IsOpening);
                Assert.False(await vm.OpenProjectAsync(dir));
                try { Assert.True(await loading, vm.Status); }
                finally { timer.Stop(); }
                if (Environment.GetEnvironmentVariable("STUDIO_PROFILE_PACK") != null)
                    Assert.True(prior > 0, "打开大工程时未处理界面调度事件");
                Tick();
                Assert.False(vm.IsOpening);
                Assert.Equal(warm, backend.ModCacheStatus!.CacheHit);
                Assert.Equal(warm ? 2 : 1, pushes);
                Assert.Single(vm.CenterTabs);
                var canvas = (WarbandCanvas)window.FindName("CanvasHost");
                var payload = (string?)typeof(WarbandCanvas).GetField("_pendingJson", flags)!.GetValue(canvas);
                Assert.NotNull(payload);
                Assert.Contains("\"groups\"", payload);
                Assert.DoesNotContain("data:image/png;base64,", payload);
                Console.WriteLine($"warm={warm} open={watch.ElapsedMilliseconds}ms cache={backend.ModCacheStatus.ElapsedMilliseconds:F0}ms maxDispatcherGap={gap}ms chars={payload.Length}");
                if (warm && Environment.GetEnvironmentVariable("STUDIO_PROFILE_PACK") != null)
                    await CheckEmbeddedCanvasAsync(canvas);
                await vm.LoadFactionsAsync();
                await vm.RefreshPooledResourcesAsync();
            }
        }
        finally { window.Close(); }
    });

    private static async Task CheckEmbeddedCanvasAsync(WarbandCanvas canvas)
    {
        ((Panel)canvas.Parent).Children.Remove(canvas);
        var host = new Window { Content=canvas, Width=930, Height=580, ShowInTaskbar=false, ShowActivated=false, Left=-10000, Top=-10000 };
        using var view = (Microsoft.Web.WebView2.Wpf.WebView2)canvas.FindName("View");
        try
        {
            host.Show();
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(100);
                if (view.CoreWebView2 == null) continue;
                var ready = await view.ExecuteScriptAsync("""
                    (() => {
                      if (typeof DATA === 'undefined' || !DATA.groups.length) return false;
                      if (!window.testCard) {
                        window.testCard = new Image();
                        window.testCard.src = Object.values(DATA.icons).find(url => url.startsWith('http://catalog.local/'));
                      }
                      return window.testCard.naturalWidth > 0;
                    })()
                    """);
                if (ready == "true") return;
            }
            Assert.Fail("WebView2 未能显示工程兵牌");
        }
        finally { host.Close(); }
    }

    [Fact]
    public Task FileTreeAndRaceHintStayInSync() => OnCostPickerSta(async () =>
    {
        var window = new MainWindow(_settings);
        var vm = (MainViewModel)window.DataContext;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        await using var backend = (Backend)typeof(MainViewModel).GetField("_backend", flags)!.GetValue(vm)!;
        try
        {
            var tree = (TreeView)window.FindName("TreeFiles");
            var root = new TreeItem { Name = new string('X', 200), Path = "test", IsFolder = true };
            root.Children.Add(new TreeItem { Name = new string('Y', 200), Path = "test/Y" });
            vm.TreeRoots.Add(root);
            void Layout()
            {
                var grid = (Grid)window.Content;
                grid.Measure(new Size(1200,740));
                grid.Arrange(new Rect(0,0,1200,740));
                grid.UpdateLayout();
            }
            Layout();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var item = Assert.IsType<TreeViewItem>(tree.ItemContainerGenerator.ContainerFromIndex(0));
            var button = (ToggleButton)item.Template.FindName("Expander", item);
            Assert.NotNull(VisualTreeHelper.HitTest(button, new Point(1, 3)));
            button.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            Layout();
            Assert.True(root.IsExpanded);
            Assert.Equal(0, VisualChild<ScrollViewer>(tree)!.ScrollableWidth);
            var box = (ComboBox)window.FindName("RaceBox");
            var hint = (TextBlock)window.FindName("RaceHint");
            Assert.Equal("未选择种族", hint.Text);
            Assert.Equal(Visibility.Visible, hint.Visibility);
            box.Text = "emp";
            Assert.Equal(Visibility.Collapsed, hint.Visibility);
            var race = new FactionNode { Key = "race:emp", Race = "emp", Display = "帝国" };
            vm.Factions.Add(race);
            box.SelectedItem = race;
            Assert.Same(race, vm.SelectedFaction);
            Assert.Equal(Visibility.Collapsed, hint.Visibility);
            typeof(MainWindow).GetMethod("ClearRace", flags)!.Invoke(window, [box,new RoutedEventArgs()]);
            Assert.Null(vm.SelectedFaction);
            Assert.Equal(Visibility.Visible, hint.Visibility);
            Assert.Empty(((ComboBox)window.FindName("FactionBox")).Items);
        }
        finally { window.Close(); }
    });

    [Fact]
    public Task AssetListScrollbarFitsShortAndTallPanels() => OnCostPickerSta(async () =>
    {
        var vm = new MainViewModel(_settings);
        await using var backend = (Backend)typeof(MainViewModel).GetField("_backend", BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(vm)!;
        await backend.OpenPackAsync(await ArtFixture());
        var panel = new TabAppearanceControl { DataContext = vm };
        var host = new Window { Content = panel, Width = 230, Height = 470, ShowActivated=false, ShowInTaskbar=false, Top=-10000, Left=-10000 };
        host.Show();
        ((TabControl)panel.FindName("Sources")).SelectedIndex = 1;
        for (int i = 0; i < 117; i++) vm.UiAssets.Add(new UiAssetItem("bg", $"name{i}", "", "", "", 0));
        var list = (ListBox)panel.FindName("LocalList");
        foreach (var height in new[] { 470, 810 })
        {
            host.Height = height;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var scroll = VisualChild<ScrollViewer>(list)!;
            Assert.True(scroll.ScrollableHeight > 0);
            scroll.ScrollToBottom();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var bar = (ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
            Assert.True(bar.IsVisible);
            var end = bar.TranslatePoint(new Point(bar.ActualWidth, bar.ActualHeight),panel);
            Assert.InRange(end.Y, 1, panel.ActualHeight + 1);
            Assert.InRange(end.X, 1, panel.ActualWidth + 1);
            Assert.Equal(scroll.ScrollableHeight, scroll.VerticalOffset, 1);
        }
        host.Close();
    });
}
