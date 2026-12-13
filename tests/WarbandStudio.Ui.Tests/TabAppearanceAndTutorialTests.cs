using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;
using WarbandStudio.Ui.Services;
using WarbandStudio.Ui.ViewModels;
using WarbandStudio.Ui.Views;

namespace WarbandStudio.Ui.Tests;

public sealed partial class BackendSafetyTests
{
    private string PngFile(byte value = 0)
    {
        var path = LocalArt("");
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        File.WriteAllBytes(path, [..bytes, value]);
        return path;
    }

    private static byte[] ReadArtBytes(string path, string inner)
    {
        using var archive = PackArchive.Open(path);
        return archive.ReadDecoded(archive.Find(inner)!);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DirectArtRoundTripsBothSlotsWithoutMovingSource(bool keep)
    {
        var path = await ArtFixture();
        var bg = PngFile(1);
        var btn = PngFile(2);
        var bytes = File.ReadAllBytes(bg);
        var icon = File.ReadAllBytes(btn);
        Assert.True(_backend.Edits.KeepArtBackup);
        if (!keep) _backend.SetKeepArtBackup(false);
        var result = _backend.SetTabArtDirect("EMP", bg, btn);
        Assert.Equal(2, result.Changed);
        File.Delete(bg);
        File.Delete(btn);
        Assert.Empty(_backend.Edits.TabRenames);
        Assert.Equal(new[] { EmpBg, EmpBtn }, _backend.Edits.FileReplacements.Select(x => x.Target));
        Assert.Empty(_backend.Edits.RemoveFiles);
        void Check()
        {
            var info = _backend.GetTabArtInfo("EMP");
            Assert.Equal(Backend.ArtState.Pending, info.Background.State);
            Assert.Equal(bytes, File.ReadAllBytes(info.Background.PreviewFile!));
            Assert.Equal(icon, File.ReadAllBytes(info.Button.PreviewFile!));
        }
        Check();
        Assert.True(_backend.Undo());
        PreviewIs("old");
        PreviewIs("old-button", button:true);
        Assert.True(_backend.Redo());
        Check();
        await _backend.SaveInPlaceAsync();
        await _backend.ClosePackAsync();
        await _backend.OpenPackAsync(path);
        Assert.Equal(bytes, ReadArtBytes(path, EmpBg));
        Assert.Equal(icon, ReadArtBytes(path, EmpBtn));
        Assert.Equal(Backend.ArtState.InPack, _backend.GetTabArtInfo("EMP").Background.State);
        using var saved = PackArchive.Open(path);
        foreach (var name in new[] {EmpBg, EmpBtn})
            Assert.Equal(keep, saved.Find(name.Replace(".png","_1.png")) != null);
        Assert.DoesNotContain(saved.VisibleEntries, x => x.Path.Contains("@fp"));
    }

    [Fact]
    public async Task ArtSwitchSurvivesHistoryRecoveryAndLegacyDefaults()
    {
        var path = await ArtFixture();
        _backend.SetKeepArtBackup(false);
        Assert.True(_backend.Undo());
        Assert.True(_backend.Edits.KeepArtBackup);
        Assert.True(_backend.Redo());
        Assert.False(_backend.Edits.KeepArtBackup);
        _backend.SetTabArtDirect("EMP", PngFile(), null);
        UpdateRecovery.Save(RecoveryRoot, RecoveryInstall, RecoveryState());
        var loaded = UpdateRecovery.LoadPending(RecoveryRoot, RecoveryInstall)!;
        var pack = Assert.Single(loaded.Session.Packs, p => p.OriginalPath == path);
        Assert.False(pack.Edits.KeepArtBackup);
        Assert.False(pack.Undo.Last().KeepArtBackup);
        Assert.True(JsonSerializer.Deserialize<WarbandEdits>("{}", UpdateRecovery.Json)!.KeepArtBackup);
    }

    [Fact]
    public async Task DirectArtRejectsInvalidSecondSourceAtomically()
    {
        await ArtFixture();
        var depth = _backend.UndoDepth;
        Assert.Throws<InvalidDataException>(() => _backend.SetTabArtDirect("EMP", PngFile(), LocalArt("not PNG")));
        Assert.Equal(0, _backend.EditCount);
        Assert.Equal(depth, _backend.UndoDepth);
        PreviewIs("old");
    }

    [Fact]
    public async Task LegacyArtNormalizesOnlyOnRequestAndSavesTheFinalImage()
    {
        var path = await ArtFixture(true);
        var file = PngFile();
        _backend.SetTabArtDirect("SKV2", file, null);
        var info = _backend.GetTabArtInfo("SKV2");
        Assert.True(info.NeedsCanonicalize);
        Assert.EndsWith("skvg.png", Assert.Single(_backend.Edits.FileReplacements).Target);
        Assert.Empty(_backend.Edits.TabRenames);
        Assert.True(_backend.CanonicalizeTabArtNames("SKV2"));
        Assert.Equal(("SKV2","SKV2"), Assert.Single(_backend.Edits.TabRenames));
        Assert.False(_backend.GetTabArtInfo("SKV2").NeedsCanonicalize);
        Assert.True(_backend.Undo());
        Assert.True(_backend.GetTabArtInfo("SKV2").NeedsCanonicalize);
        Assert.True(_backend.Redo());
        var final = PngFile(7);
        _backend.SetTabArtDirect("SKV2", final, null);
        await _backend.SaveInPlaceAsync();
        Assert.Equal(File.ReadAllBytes(final), ReadArtBytes(path, info.Background.Standard));
        Assert.False(_backend.GetTabArtInfo("SKV2").NeedsCanonicalize);
    }

    [Fact]
    public async Task SharedArtIsProtectedFromNormalizationOrOverwrite()
    {
        var xml = ArtTwui(("EMP","emp"),("BRT","brt")).Replace("background_images_brt.png","background_images_emp.png");
        await _backend.OpenPackAsync(MakePack("shared.pack",(ArtXml,ArtBytes(xml)),(EmpBg,ArtBytes("base"))));
        var item = Assert.Single(_backend.PackArtFiles());
        Assert.Equal(2, item.Owners.Length);
        Assert.Throws<InvalidOperationException>(() => _backend.CanonicalizeTabArtNames("BRT"));
        Assert.Throws<InvalidOperationException>(() => _backend.SetTabArtDirect("EMP",PngFile(),null));
        Assert.Equal(0, _backend.EditCount);
        Assert.Empty(_backend.FindUnusedTabArtFiles());
    }

    [Fact]
    public async Task CleanupCombinesPendingAndHistoricalArtWithoutDeletingLiveSlots()
    {
        var path = await ArtFixture();
        _backend.SetTabArtDirect("EMP",PngFile(),null);
        await _backend.SaveInPlaceAsync();
        var other = _backend.AddUiAssetToPack(new Backend.UiAsset("bg","sample",PngFile(2),"","",0));
        var unused = _backend.FindUnusedTabArtFiles();
        Assert.Contains(other, unused);
        Assert.Contains(ArtDir+"background_images_emp_1.png",unused);
        Assert.Contains(ArtDir+"background_images_unused.png",unused);
        Assert.Equal(3, unused.Length);
        _backend.SetTabArtDirect("EMP",other,null);
        var depth = _backend.UndoDepth;
        Assert.Equal(3, _backend.CleanupUnusedTabArtFiles([..unused,EmpBg,EmpBtn]));
        Assert.Equal(depth+1,_backend.UndoDepth);
        Assert.Empty(_backend.FindUnusedTabArtFiles());
        Assert.True(_backend.Undo());
        Assert.Equal(unused,_backend.FindUnusedTabArtFiles());
        Assert.True(_backend.Redo());
        _backend.SetKeepArtBackup(false);
        await _backend.SaveInPlaceAsync();
        using var saved = PackArchive.Open(path);
        Assert.All(unused, x => Assert.Null(saved.Find(x)));
        Assert.NotNull(saved.Find(EmpBg));
        Assert.NotNull(saved.Find(EmpBtn));
    }

    [Fact]
    public async Task ProjectedTableEditAndAutosaveKeepTheBackupChoice()
    {
        var path = await ArtFixture();
        _backend.SetKeepArtBackup(false);
        _backend.SetTabArtDirect("EMP", PngFile(), null);
        _backend.RenameGroup("G","G_RENAMED");
        Assert.False(_backend.Edits.KeepArtBackup);
        _backend.SetTabArtDirect("EMP", null, PngFile(1));
        await _backend.SaveInPlaceAsync();
        Assert.False(_backend.Edits.KeepArtBackup);
        using var pack = PackArchive.Open(path);
        Assert.DoesNotContain(pack.VisibleEntries, e => e.Path.EndsWith("_1.png"));
    }

    [Fact]
    public async Task LegacyDirectSavePreservesActualNamesAndNoIntermediateFiles()
    {
        var path = await ArtFixture(true);
        var file = PngFile();
        var before = _backend.GetTabArtInfo("SKV2");
        _backend.SetKeepArtBackup(false);
        _backend.SetTabArtDirect("SKV2", file, null);
        await _backend.SaveInPlaceAsync();
        var after = _backend.GetTabArtInfo("SKV2");
        Assert.Equal(before.Background.Inner,after.Background.Inner);
        Assert.True(after.NeedsCanonicalize);
        Assert.Equal(File.ReadAllBytes(file),ReadArtBytes(path,before.Background.Inner));
        Assert.Equal("new",SavedArt(path,before.Background.Standard));
    }

    [Fact]
    public async Task RenamedAndNewTabsKeepTheirVirtualArtDuringCleanup()
    {
        var path = await ArtFixture();
        _backend.Edit(() => { _backend.RenameTab("EMP","GRAND"); return true; });
        _backend.Edit(() => { _backend.NewTab("NEW", "BRT", PngFile(3)); return true; });
        var image = PngFile(4);
        _backend.SetTabArtDirect("GRAND", image, null);
        var newArt = _backend.GetTabArtInfo("NEW");
        _backend.SetTabArtDirect("BRT", newArt.Background.Inner, null);
        Assert.Equal(Backend.ArtState.Pending, newArt.Background.State);
        var unused = Assert.Single(_backend.FindUnusedTabArtFiles());
        Assert.EndsWith("unused.png",unused);
        Assert.Equal(1,_backend.CleanupUnusedTabArtFiles([unused, EmpBg, newArt.Background.Inner]));
        var canvas = ArtCanvas();
        Assert.NotNull(canvas["pageBg"]!["GRAND"]);
        Assert.Null(canvas["pageBg"]!["EMP"]);
        await _backend.SaveInPlaceAsync();
        Assert.Equal(File.ReadAllBytes(image),ReadArtBytes(path,ArtDir+"background_images_grand.png"));
        Assert.Equal(ReadArtBytes(path,newArt.Background.Inner),ReadArtBytes(path,ArtDir+"background_images_brt.png"));
    }

    [Fact]
    public Task BlankPackArtConfirmationAndExtractionAreOneUndoStep() => OnCostPickerSta(async () =>
    {
        var f = await ModFixture();
        var fixture = AiFixture();
        await using var lifetime = fixture.Session;
        var vm = fixture.Vm;
        var backend = fixture.Backend;
        Assert.True(await vm.OpenProjectAsync(f.Project));
        Assert.True(await vm.CreateWarbandAsync("image_blank", WarbandStart.Vanilla));
        var file = PngFile();
        Assert.Contains("KHORNE",vm.AppearanceTabs());
        Assert.Equal(Backend.ArtState.Vanilla,vm.GetTabArtInfo("KHORNE").Background.State);
        vm.Confirm = _ => false;
        Assert.False(vm.ApplyTabArt("KHORNE", file, true));
        Assert.False(backend.HasWarbandUi);
        Assert.Equal(0,backend.EditCount);
        vm.Confirm = _ => true;
        Assert.True(vm.ApplyTabArt("KHORNE", file, true),vm.Status);
        Assert.True(backend.HasWarbandUi);
        Assert.True(backend.Undo());
        Assert.False(backend.HasWarbandUi);
        Assert.True(backend.Redo());
        await backend.SaveInPlaceAsync();
        Assert.Equal(File.ReadAllBytes(file), ReadArtBytes(vm.CurrentPackPath!,ArtDir+"background_images_khorne.png"));
        Assert.NotEmpty(ReadArtBytes(vm.CurrentPackPath!,ArtXml));
    });

    [Fact]
    public Task NativeAppearanceControlUsesLibraryAndPackCardsWithoutFileLocks() => OnCostPickerSta(async () =>
    {
        var fixture = AiFixture();
        await using var lifetime = fixture.Session;
        var vm = fixture.Vm;
        var path = await ArtFixture();
        await fixture.Backend.OpenPackAsync(path);
        var panel = new TabAppearanceControl { DataContext = vm };
        var host = new Window { Content=panel, Width=248, Height=720, ShowInTaskbar=false, ShowActivated=false, Left=-10000, Top=-10000 };
        host.Show();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        string? requested = null;
        panel.PageRequested += k => requested = k;
        panel.FollowCanvas("BRT");
        Assert.Null(requested);
        Assert.Equal("BRT",panel.Category);
        ((ComboBox)panel.FindName("Target")).SelectedValue = "EMP";
        Assert.Equal("EMP",requested);
        var file = PngFile();
        var asset = new UiAssetItem("bg","sample",file,"",EmpBg,0);
        vm.UiAssets.Add(asset);
        Assert.True(panel.BackgroundActive);
        Assert.True(((Border)panel.FindName("BgSlot")).AllowDrop);
        Assert.True(((Border)panel.FindName("BtnSlot")).AllowDrop);
        Assert.True(((CheckBox)panel.FindName("Collect")).IsChecked);
        Assert.True(panel.Apply(asset),vm.Status);
        File.Delete(file);
        var bg = Assert.IsType<BitmapImage>(((Image)panel.FindName("BgImage")).Source);
        Assert.True(bg.IsFrozen);
        Assert.Equal(BitmapCacheOption.OnLoad,bg.CacheOption);
        var item = Assert.Single(((ListBox)panel.FindName("PackList")).Items.Cast<Backend.PackArt>(),x => x.Inner==EmpBg);
        panel.Activate(false);
        Assert.True(panel.Apply(item), vm.Status);
        Assert.NotNull(((Image)panel.FindName("BtnImage")).Source);
        var backup = (CheckBox)panel.FindName("Backup");
        Assert.True(backup.IsChecked);
        backup.IsChecked=false;
        Assert.False(fixture.Backend.Edits.KeepArtBackup);
        vm.ApplyCanvasEdit("""{"type":"undo"}""");
        Assert.True(backup.IsChecked);
        vm.ApplyCanvasEdit("""{"type":"redo"}""");
        Assert.False(backup.IsChecked);
        host.Close();
    });

    [Fact]
    public Task ArmoryObservesModListWithoutASelectionChange() => OnCostPickerSta(async () =>
    {
        var fixture = AiFixture();
        await using var lifetime = fixture.Session;
        var armory = new UnitArmoryControl();
        armory.Attach(fixture.Vm);
        var list = (ComboBox)armory.FindName("Packages");
        var mod = new MainViewModel.ModItem("new", "New");
        fixture.Vm.Mods.Add(mod);
        Assert.Contains(mod,list.Items.Cast<object>());
        fixture.Vm.Mods.Clear();
        Assert.Empty(list.Items);
        armory.DataContext = null;
        fixture.Vm.Mods.Add(mod);
        Assert.Empty(list.Items);
    });

    [Fact]
    public Task TourAndHelpUseExistingControlsAndSearchableChapters() => OnCostPickerSta(async () =>
    {
        var main = new MainWindow(_settings);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        await using var backend = (Backend)typeof(MainViewModel).GetField("_backend",flags)!.GetValue(main.DataContext)!;
        var steps = (List<TourWindow.Step>)typeof(MainWindow).GetMethod("TourSteps",flags)!.Invoke(main,null)!;
        Assert.Equal(new[] {"MainToolbar","TreeFiles","ModStackTab","LeftAssetTab","ContextBar","CenterWorkspace",
            "BottomArmoryHost","CostTab","LeftTabs","BtnHelpCenter"},steps.Select(s=>s.Target).Where(t=>t.Length>0));
        foreach (var step in steps.Where(s => s.Target.Length > 0))
        {
            step.BeforeShow?.Invoke();
            Assert.NotNull(main.FindName(step.Target));
        }
        foreach (var key in new[]{"文件树","种族","兵种库","成本工坊"})
            Assert.Contains(steps,s=>s.Title.Contains(key));
        var center = new TutorialCenterWindow("vTest");
        Assert.Contains("vTest",((TextBlock)center.FindName("TxtVersionTag")).Text);
        var list = (ListBox)center.FindName("LstChapters");
        foreach (var query in new[] {"基底 MOD","军械库","页签外观","原版起步","缓存"})
        {
            ((TextBox)center.FindName("TxtSearch")).Text=query;
            Assert.NotEmpty(list.Items);
        }
        center.Close();
        main.Close();
    });
}
