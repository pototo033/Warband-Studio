using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WarbandStudio.Ui.Services;
using WarbandStudio.Ui.ViewModels;
using WarbandStudio.Ui.Views;

namespace WarbandStudio.Ui.Tests;

public sealed partial class BackendSafetyTests
{
    private static void ShowWhatsNewFixture(WhatsNewWindow window)
    {
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -10000;
        window.Show();
        window.UpdateLayout();
    }

    private static void ClickNews(WhatsNewWindow window, string name) =>
        ((Button)window.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [Theory]
    [InlineData(1040,690)]
    [InlineData(900,590)]
    public Task WhatsNewAllPagesHaveScalableComparisonsAndNavigation(int width, int height) => OnCostPickerSta(async () =>
    {
        var news = new WhatsNewWindow("vTest");
        Assert.Equal(1040, news.Width);
        Assert.Equal(690, news.Height);
        Assert.Equal(900, news.MinWidth);
        Assert.Equal(590, news.MinHeight);
        Assert.Equal(WindowStartupLocation.CenterOwner, news.WindowStartupLocation);
        Assert.Contains("vTest", news.Title);
        Assert.Equal("vTest", ((TextBlock)news.FindName("VersionLabel")).Text);
        news.Width = width;
        news.Height = height;
        ShowWhatsNewFixture(news);
        var topics = (ListBox)news.FindName("Topics");
        var stage = (ScrollViewer)news.FindName("Stage");
        var prev = (Button)news.FindName("BtnPrevious");
        var next = (Button)news.FindName("BtnNext");
        string[] titles = ["融合工作台布局","基底 MOD 与项目缓存","宽幅军械库多维筛选","「页签外观」一步换图","零模板原版起步"];
        Assert.Equal(titles,topics.Items.Cast<object>().Select(x=>x.ToString()));
        Assert.False(prev.IsEnabled);
        var captions = new HashSet<string>();
        for (int i=0; i<5; i++)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            news.UpdateLayout();
            Assert.Equal(i,topics.SelectedIndex);
            Assert.Equal(i>0,prev.IsEnabled);
            Assert.Equal($"{i+1:00} / 05",((TextBlock)news.FindName("ProgressLabel")).Text);
            Assert.Equal(i==4 ? "开始体验" : "下一步 →",next.Content);
            var dots = (StackPanel)news.FindName("Dots");
            Assert.Equal(5,dots.Children.Count);
            Assert.Equal(20,((Border)dots.Children[i]).Width);
            Assert.Equal(0,stage.HorizontalOffset);
            Assert.True(next.TranslatePoint(new Point(next.ActualWidth,0),news).X <= news.ActualWidth);
            foreach (var name in new[]{"BeforeVisual","AfterVisual"})
            {
                var frame = (Viewbox)news.FindName(name);
                Assert.True(frame.ActualWidth > 200);
                var canvas = Assert.IsType<Canvas>(frame.Child);
                Assert.True(canvas.Children.Count >= 8);
                Assert.Empty(canvas.Children.OfType<Image>());
                var labels = canvas.Children.OfType<TextBlock>().ToArray();
                Assert.NotEmpty(labels);
                Assert.True(captions.Add(string.Join("|",labels.Select(t=>t.Text))));
                foreach (var label in labels)
                {
                    Assert.True(Canvas.GetLeft(label) + label.Width <= canvas.Width, label.Text);
                    Assert.True(Canvas.GetTop(label) + label.Height <= canvas.Height, label.Text);
                    var text = new FormattedText(label.Text, System.Globalization.CultureInfo.CurrentUICulture,
                        FlowDirection.LeftToRight, new Typeface(label.FontFamily,label.FontStyle,label.FontWeight,label.FontStretch),
                        label.FontSize, label.Foreground, VisualTreeHelper.GetDpi(label).PixelsPerDip);
                    Assert.True(text.Width <= label.Width + 1, $"{label.Text} requires {text.Width}, has {label.Width}");
                }
            }
            if (i < 4) ClickNews(news,"BtnNext");
        }
        ClickNews(news,"BtnPrevious");
        Assert.Equal(3,topics.SelectedIndex);
        topics.SelectedIndex = 0;
        Assert.False(prev.IsEnabled);
        topics.SelectedIndex = 4;
        ClickNews(news,"BtnNext");
        Assert.False(news.IsVisible);
    });

    [Fact]
    public Task WhatsNewTutorialLinksAndTourRunAfterClose() => OnCostPickerSta(() =>
    {
        string[] chapters = ["units","modstack","units","tabs","quickstart"];
        for (int i=0;i<5;i++)
        {
            string? chapter = null;
            bool closed = false;
            var news = new WhatsNewWindow("vTest",openManual: id => { Assert.True(closed); chapter = id; });
            news.Closed += (_, _) => closed = true;
            ShowWhatsNewFixture(news);
            ((ListBox)news.FindName("Topics")).SelectedIndex = i;
            ClickNews(news,"BtnManual");
            Assert.Equal(chapters[i],chapter);
            var center = new TutorialCenterWindow("vTest",initialChapterId: chapter);
            var selected = ((ListBox)center.FindName("LstChapters")).SelectedItem;
            Assert.Equal(chapter,Assert.IsType<TutorialCenterWindow.Chapter>(selected).Id);
            center.Close();
        }
        var events = new List<string>();
        var start = new WhatsNewWindow("vTest", () => events.Add("tour"),markSeen: () => events.Add("seen"));
        start.Closed += (_, _) => events.Add("closed");
        ShowWhatsNewFixture(start);
        ClickNews(start,"BtnTour");
        Assert.Equal(new[] { "seen","closed","tour" }, events);
        return Task.CompletedTask;
    });

    [Fact]
    public Task WhatsNewKeyboardNavigationUsesOnlyRoutedEvents() => OnCostPickerSta(() =>
    {
        var news = new WhatsNewWindow("vTest");
        ShowWhatsNewFixture(news);
        var topics = (ListBox)news.FindName("Topics");
        void Send(Key key)
        {
            // Synthetic event on this off-screen WPF element only. No OS input injection.
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(news), 0, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            news.RaiseEvent(args);
            Assert.True(args.Handled);
        }
        Send(Key.Left);
        Assert.Equal(0,topics.SelectedIndex);
        Send(Key.Right);
        Send(Key.Enter);
        Assert.Equal(2,topics.SelectedIndex);
        Send(Key.Left);
        Assert.Equal(1,topics.SelectedIndex);
        Send(Key.Escape);
        Assert.False(news.IsVisible);
        return Task.CompletedTask;
    });

    [Fact]
    public Task WhatsNewEntryPointsAndSeenCallbackRespectTheCheckbox() => OnCostPickerSta(async () =>
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var main = new MainWindow(_settings);
        await using var backend = (Backend)typeof(MainViewModel).GetField("_backend",flags)!.GetValue(main.DataContext)!;
        Assert.Equal("本次更新说明（新旧界面对照）…", ((MenuItem)main.FindName("MenuWhatsNew")).Header);
        Assert.Equal("✦ 更新说明（新旧对照）",((Button)main.FindName("BtnWelcomeWhatsNew")).Content);
        Assert.Equal("更新说明",((Button)main.FindName("BtnSettingsWhatsNew")).Content);
        Assert.False(_settings.PersistChanges);
        _settings.LastSeenWhatsNew = "previous";
        _settings.SkipUpdate = "untouched";
        WhatsNewWindow GetWindow() => (WhatsNewWindow)typeof(MainWindow).GetMethod("GetOrCreateWhatsNewWindow",flags)!.Invoke(main,null)!;
        WhatsNewWindow? previous = null;
        foreach (bool keep in new[] { false, true })
        {
            var window = GetWindow();
            Assert.NotSame(previous,window);
            previous = window;
            ShowWhatsNewFixture(window);
            Assert.Same(window,GetWindow());
            var checkbox = (CheckBox)window.FindName("ChkDontAutoShow");
            Assert.True(checkbox.IsChecked);
            checkbox.IsChecked = keep;
            Assert.Equal("previous", _settings.LastSeenWhatsNew);
            window.Close();
            Assert.Equal(keep ? WhatsNewWindow.ReleaseKey : "previous", _settings.LastSeenWhatsNew);
            Assert.Equal("untouched", _settings.SkipUpdate);
        }
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(_settings))!;
        Assert.Equal(WhatsNewWindow.ReleaseKey,restored.LastSeenWhatsNew);
        Assert.False(MainWindow.ShouldAutoShowWhatsNew(restored,[]));
        main.Close();
    });

    [Fact]
    public void WhatsNewAutomaticStartupIgnoresAutomationAndNonPersistentSettings()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>("{}")!;
        Assert.Equal("",settings.LastSeenWhatsNew);
        Assert.Equal("v2.0-redesign", WhatsNewWindow.ReleaseKey);
        Assert.True(MainWindow.ShouldAutoShowWhatsNew(settings,[]));
        Assert.False(MainWindow.ShouldAutoStartTour(settings,[]));
        settings.TourDone = true;
        settings.LastSeenWhatsNew = "earlier";
        Assert.True(MainWindow.ShouldAutoShowWhatsNew(settings,["WarbandStudio.exe"]));
        foreach (var option in new[]{"--ui-selftest","--open-pack","--export-to","--open-table","--library","--canvas-edit","--OPEN-PACK=file.pack"})
            Assert.False(MainWindow.ShouldAutoShowWhatsNew(settings,["WarbandStudio.exe",option,"argument"]));
        settings.LastSeenWhatsNew = WhatsNewWindow.ReleaseKey;
        Assert.False(MainWindow.ShouldAutoShowWhatsNew(settings,[]));
        Assert.False(MainWindow.ShouldAutoStartTour(settings,[]));
        settings.TourDone = false;
        Assert.True(MainWindow.ShouldAutoStartTour(settings,[]));
        Assert.False(MainWindow.ShouldAutoStartTour(settings,["--ui-selftest"]));
        Assert.False(MainWindow.ShouldAutoShowWhatsNew(new AppSettings { PersistChanges=false },[]));
    }
}
