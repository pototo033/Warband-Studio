using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;
using WarbandStudio.Ui.Services;

namespace WarbandStudio.Ui.Tests;

public sealed partial class BackendSafetyTests
{
    private const string ArtDir = "ui/skins/default/warband_upgrades/";
    private const string ArtXml = "ui/campaign ui/warband_upgrades.twui.xml";
    private const string EmpBg = ArtDir + "background_images_emp.png";
    private const string EmpBtn = ArtDir + "button_upgrade_emp.png";
    private static byte[] ArtBytes(string text) => Encoding.UTF8.GetBytes(text);
    private static string ArtTwui(params (string Tab, string Art)[] tabs) =>
        "<root><hierarchy>" + string.Concat(tabs.Select(t => $"<holder_tab_{t.Tab}><button_toggle_tab_{t.Art}/></holder_tab_{t.Tab}>")) +
        "</hierarchy><warband_upgrades id=\"warband_upgrades\" this=\"root\"><components>" +
        string.Concat(tabs.Select(t => $"""
            <holder_tab_{t.Tab} id="holder_tab_{t.Tab}" this="h{t.Tab}"><userproperties><property name="God" value="{t.Tab}"/></userproperties></holder_tab_{t.Tab}>
            <button_toggle_tab_{t.Art} id="button_toggle_tab_{t.Art}" this="b{t.Art}"><component_image_uniqueguid name="{ArtDir}button_upgrade_{t.Art}.png"/></button_toggle_tab_{t.Art}>
            <component_image this="mask{t.Art}" imagepath="ui/mask.png"/>
            <component_image this="bg{t.Art}" imagepath="{ArtDir}background_images_{t.Art}.png"/>
            <{t.Art} name="{t.Art}"><image componentimage="mask{t.Art}"/><image componentimage="bg{t.Art}"/></{t.Art}>
            """)) + "</components></warband_upgrades></root>";

    private async Task<string> ArtFixture(bool legacy = false)
    {
        var tabs = legacy ? new[] { ("SKV2", "skvg"), ("BRT", "brt") } : new[] { ("EMP", "emp"), ("BRT", "brt") };
        var files = tabs.SelectMany(t => new[] {
            (ArtDir + $"background_images_{t.Item2}.png", ArtBytes(t.Item2 == "brt" ? "other" : "old")),
            (ArtDir + $"button_upgrade_{t.Item2}.png", ArtBytes("old-button")) }).ToList();
        files.Add((ArtXml, ArtBytes(ArtTwui(tabs))));
        files.Add((ArtDir + "background_images_unused.png", ArtBytes("new")));
        if (legacy) files.Add((ArtDir + "background_images_skv2.png", ArtBytes("new")));
        files.Add(($"db/{TabFileNaming.Cats}/author", Table(TabFileNaming.Cats, tabs.Select(t => new Dictionary<string, object> { ["category"] = t.Item1 }).ToArray())));
        files.Add(($"db/{TabFileNaming.Groups}/author", Table(TabFileNaming.Groups, new() { ["unit_group"] = "G" }, new() { ["unit_group"] = "H" })));
        files.Add(($"db/{TabFileNaming.Infos}/author", Table(TabFileNaming.Infos,
            new() { ["unit_upgrade_group"] = "G", ["category"] = tabs[0].Item1 }, new() { ["unit_upgrade_group"] = "H", ["category"] = "BRT" })));
        var path = MakePack("art_" + Guid.NewGuid().ToString("N") + ".pack", files.ToArray());
        await _backend.OpenPackAsync(path);
        return path;
    }
    private string LocalArt(string text)
    {
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".png"); File.WriteAllText(path, text); return path;
    }
    private void ChangeArt(string? bg, string? btn = null, string tab = "EMP") =>
        _backend.Edit(() => { _backend.SetTabArt(tab, bg, btn); return true; });
    private static string CachedArt(string url)
    {
        var uri = new Uri(url);
        var parts = uri.AbsolutePath.TrimStart('/').Split('/').Select(Uri.UnescapeDataString).ToArray();
        return File.ReadAllText(Path.Combine(DerivedCache.Root("skincache"), Path.Combine(parts)));
    }
    private JsonNode ArtCanvas() => JsonNode.Parse(_backend.BuildWarbandJson())!;
    private void PreviewIs(string text, string tab = "EMP", bool button = false)
    {
        var json = ArtCanvas();
        Assert.Equal(text, CachedArt(json[button ? "pageBtn" : "pageBg"]![tab]!.GetValue<string>()));
    }
    private static string SavedArt(string path, string inner)
    { using var pack = PackArchive.Open(path); return Encoding.UTF8.GetString(pack.ReadDecoded(inner)); }

    [Fact]
    public async Task UnusedPackArtMovesWithoutLosingSourceAndThumbnailMatchesPreview()
    {
        var path = await ArtFixture();
        ChangeArt(ArtDir + "background_images_unused.png"); PreviewIs("new");
        var tile = ArtCanvas()["artLibrary"]!.AsArray().Single(x => x!["file"]!.GetValue<string>() == EmpBg)!;
        Assert.Equal("new", CachedArt(tile["url"]!.GetValue<string>()));
        await _backend.SaveInPlaceAsync();
        Assert.Equal("new", SavedArt(path, EmpBg)); Assert.Equal("old", SavedArt(path, ArtDir + "background_images_emp_1.png"));
        using (var pack = PackArchive.Open(path)) Assert.Null(pack.Find(ArtDir + "background_images_unused.png"));
        await _backend.ClosePackAsync(); await _backend.OpenPackAsync(path); PreviewIs("new");
    }

    [Fact]
    public async Task ArtUsedByAnotherTabCopiesAndKeepsTheOtherPage()
    {
        var path = await ArtFixture(); ChangeArt(ArtDir + "background_images_brt.png");
        await _backend.SaveInPlaceAsync(); Assert.Equal("other", SavedArt(path, EmpBg));
        Assert.Equal("other", SavedArt(path, ArtDir + "background_images_brt.png"));
        Assert.Equal("old", SavedArt(path, ArtDir + "background_images_emp_1.png"));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AddedLibraryArtCanMoveBeforeOrAfterSavingAndSurvivesDeletingLocalLibrary(bool saveFirst)
    {
        var path = await ArtFixture(); var local = LocalArt("new");
        var inner = _backend.AddUiAssetToPack(new Backend.UiAsset("bg", "sample", local, "", "", 0));
        File.Delete(local);
        Assert.Contains(ArtCanvas()["artLibrary"]!.AsArray(), x => x!["file"]!.GetValue<string>() == inner);
        if (saveFirst) await _backend.SaveInPlaceAsync();
        ChangeArt(inner); PreviewIs("new"); await _backend.SaveInPlaceAsync();
        Assert.Equal("new", SavedArt(path, EmpBg));
        using var pack = PackArchive.Open(path); Assert.Null(pack.Find(inner));
    }

    [Fact]
    public async Task PendingLibraryArtCanBeDeletedByItsVirtualPackPath()
    {
        var path = await ArtFixture();
        var inner = _backend.AddUiAssetToPack(new Backend.UiAsset("bg", "sample", LocalArt("new"), "", "", 0));
        _backend.RemovePackFile(inner); Assert.DoesNotContain(_backend.Edits.FileReplacements, x => x.Target == inner);
        await _backend.SaveInPlaceAsync(); using var pack = PackArchive.Open(path); Assert.Null(pack.Find(inner));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ChangingOneSlotKeepsTheOtherPendingSlot(bool buttonFirst)
    {
        var path = await ArtFixture(); var bg = LocalArt("new"); var btn = LocalArt("button-new");
        if (buttonFirst) { ChangeArt(null, btn); ChangeArt(bg); }
        else { ChangeArt(bg); ChangeArt(null, btn); }
        PreviewIs("new"); PreviewIs("button-new", button: true);
        await _backend.SaveInPlaceAsync(); Assert.Equal("new", SavedArt(path, EmpBg)); Assert.Equal("button-new", SavedArt(path, EmpBtn));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RepeatedChangesHaveOneFinalIntentAndReturningToBaseCancelsReplacement(bool returnToBase)
    {
        var path = await ArtFixture(); ChangeArt(ArtDir + "background_images_unused.png");
        ChangeArt(LocalArt(returnToBase ? "old" : "third")); PreviewIs(returnToBase ? "old" : "third");
        Assert.Equal(returnToBase ? 0 : 1, _backend.Edits.FileReplacements.Count(x => x.Target == EmpBg));
        await _backend.SaveInPlaceAsync(); Assert.Equal(returnToBase ? "old" : "third", SavedArt(path, EmpBg));
        using var pack = PackArchive.Open(path);
        Assert.NotNull(pack.Find(ArtDir + "background_images_unused.png"));
        Assert.Null(pack.Find(ArtDir + "background_images_emp_2.png"));
        if (!returnToBase) Assert.Equal("old", SavedArt(path, ArtDir + "background_images_emp_1.png"));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ArtUndoRedoRestoresBothPreviewAndSavedBytes(bool local)
    {
        var path = await ArtFixture(); var source = local ? LocalArt("new") : ArtDir + "background_images_unused.png";
        ChangeArt(source); if (local) File.Delete(source);
        PreviewIs("new"); Assert.True(_backend.Undo()); PreviewIs("old"); Assert.True(_backend.Redo()); PreviewIs("new");
        await _backend.SaveInPlaceAsync(); Assert.Equal("new", SavedArt(path, EmpBg));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task LegacyTabCanonicalizesImageNamesWithoutParkingTheMovedSourceAgain(bool useCanonicalSource)
    {
        var path = await ArtFixture(true); Assert.Equal(ArtDir + "background_images_skvg.png", _backend.TabArtPathOf("SKV2", true));
        ChangeArt(ArtDir + (useCanonicalSource ? "background_images_skv2.png" : "background_images_unused.png"), tab: "SKV2"); PreviewIs("new", "SKV2");
        await _backend.SaveInPlaceAsync(); Assert.Equal("new", SavedArt(path, ArtDir + "background_images_skv2.png"));
        using var pack = PackArchive.Open(path);
        if (useCanonicalSource) Assert.Null(pack.Find(ArtDir + "background_images_skv2_1.png"));
        Assert.Equal("old", SavedArt(path, ArtDir + "background_images_skvg.png"));
        Assert.Equal("background_images_skv2.png", TwuiTabs.Parse(SavedArt(path, ArtXml))["SKV2"].BgFile);
    }

    [Theory]
    [InlineData("cell")] [InlineData("rename")] [InlineData("delete")]
    public async Task ProjectedTableOperationsKeepPendingArt(string operation)
    {
        var path = await ArtFixture(); ChangeArt(ArtDir + "background_images_unused.png");
        if (operation == "rename") _backend.RenameGroup("G", "G_NEW");
        else if (operation == "delete") _backend.DeleteTab("BRT");
        else
        {
            var inner = $"db/{TabFileNaming.Infos}/author"; var table = _backend.ReadTable(inner);
            _backend.EditTableCell(path, inner, 0, "x", table.Rows[0].Select(v => v.ToTsv()).ToArray(), "123");
        }
        PreviewIs("new"); await _backend.SaveInPlaceAsync(); Assert.Equal("new", SavedArt(path, EmpBg)); PreviewIs("new");
    }

    [Fact]
    public async Task PackFileRenameKeepsLatestBytesAndRemovesOldPath()
    {
        var path = await ArtFixture(); var source = ArtDir + "background_images_unused.png";
        _backend.RenamePackFile(source, "renamed.png"); await _backend.SaveInPlaceAsync();
        Assert.Equal("new", SavedArt(path, ArtDir + "renamed.png"));
        using var pack = PackArchive.Open(path); Assert.Null(pack.Find(source));
    }

    [Fact]
    public async Task InheritedNativeArtSavesIntoModWithoutModifyingVanilla()
    {
        var path = await NativeFixture(); var db = Path.Combine(_settings.GameDir, "data", "db.pack"); var original = File.ReadAllBytes(db);
        ChangeArt(LocalArt("native-new"), tab: "KHORNE"); PreviewIs("native-new", "KHORNE");
        await _backend.SaveInPlaceAsync(); Assert.Equal("native-new", SavedArt(path, ArtDir + "background_images_khorne.png"));
        Assert.Equal(original, File.ReadAllBytes(db)); PreviewIs("native-new", "KHORNE");
    }

    [Fact]
    public async Task LegacyQueuedChainReadsHiddenPackSourceBeforeApplyingFinalDeletions()
    {
        var path = await ArtFixture(); var source = ArtDir + "background_images_unused.png"; var intermediate = ArtDir + "background_images_temp.png";
        _backend.Edit(() => {
            _backend.Edits.FileReplacements.Add((EmpBg, intermediate));
            _backend.Edits.FileReplacements.Add((intermediate, source));
            _backend.Edits.RemoveFiles.Add(source); _backend.Edits.RemoveFiles.Add(intermediate);
            _backend.InvalidateCanvas(); return true;
        });
        PreviewIs("new"); await _backend.SaveInPlaceAsync(); Assert.Equal("new", SavedArt(path, EmpBg));
        using var pack = PackArchive.Open(path); Assert.Null(pack.Find(source)); Assert.Null(pack.Find(intermediate));
    }

    [Fact]
    public async Task NewTabArtRestagesAfterArchiveChangesAndKeepsLaterReplacement()
    {
        var path = await ArtFixture();
        _backend.Edit(() => { _backend.NewTab("NEW", "EMP", LocalArt("first-new")); return true; });
        PreviewIs("first-new", "NEW");
        _backend.Edits.TableReplacements["payload"] = ArtBytes("force-view-change"); _backend.InvalidateCanvas();
        PreviewIs("first-new", "NEW");
        ChangeArt(LocalArt("later-new"), tab: "NEW"); PreviewIs("later-new", "NEW");
        await _backend.SaveInPlaceAsync(); Assert.Equal("later-new", SavedArt(path, ArtDir + "background_images_new.png"));
    }

    [Fact]
    public async Task PackWithoutTwuiCanChangeConventionalArt()
    {
        var path = MakePack("no_twui.pack",
            ($"db/{TabFileNaming.Groups}/author", Table(TabFileNaming.Groups, new Dictionary<string, object> { ["unit_group"] = "G" })),
            ($"db/{TabFileNaming.Infos}/author", Table(TabFileNaming.Infos, new Dictionary<string, object> { ["unit_upgrade_group"] = "G", ["category"] = "EMP" })));
        await _backend.OpenPackAsync(path); ChangeArt(LocalArt("no-twui-new")); PreviewIs("no-twui-new");
        await _backend.SaveInPlaceAsync(); Assert.Equal("no-twui-new", SavedArt(path, EmpBg));
        await _backend.ClosePackAsync(); await _backend.OpenPackAsync(path); PreviewIs("no-twui-new");
    }

    [Fact]
    public void ExplicitPackRestagingReplacesAnExistingLocalPreview()
    {
        using var pack = PackArchive.Open(MakePack("restage.pack", ("a.png", ArtBytes("first")), ("b.png", ArtBytes("second"))));
        var skin = new SkinAssets(pack, null, null, "test_" + Guid.NewGuid().ToString("N"));
        var first = skin.StageFromPack("a.png", EmpBg, "background_images_emp.png");
        var second = skin.StageFromPack("b.png", EmpBg, "background_images_emp.png");
        Assert.NotEqual(first, second);
        skin.Prepare([("EMP", "background_images_emp.png", "")]);
        Assert.Equal("second", File.ReadAllText(Path.Combine(skin.CacheDir, "background_images_emp.png")));
    }

    [Fact]
    public void StagedArtUndoToMissingSlotDoesNotExposeTheDeletedPreviewUrl()
    {
        var skin = new SkinAssets(null, null, null, "test_" + Guid.NewGuid().ToString("N"));
        skin.SynchronizeStaged(new Dictionary<string, byte[]> { ["background_images_test.png"] = ArtBytes("new") });
        skin.Prepare([("TEST", "background_images_test.png", "")]); Assert.NotNull(skin.Background("TEST"));
        skin.SynchronizeStaged(new Dictionary<string, byte[]>());
        skin.Prepare([("TEST", "background_images_test.png", "")]); Assert.Null(skin.Background("TEST"));
    }

    [Fact]
    public void SkinVersionChangesEvenWhenFileTimestampDoesNotAndConcurrentDropsAreSafe()
    {
        var skin = new SkinAssets(null, null, null, "test_" + Guid.NewGuid().ToString("N"));
        var url1 = skin.StageBytes(ArtBytes("old"), "background_images_test.png");
        var target = Path.Combine(skin.CacheDir, "background_images_test.png"); var time = File.GetLastWriteTimeUtc(target);
        var url2 = skin.StageBytes(ArtBytes("new"), "background_images_test.png"); File.SetLastWriteTimeUtc(target, time);
        Assert.NotEqual(url1, url2);
        Parallel.For(0, 24, i => { skin.StageBytes(ArtBytes(i.ToString()), "background_images_test.png"); skin.DropStaged(); skin.DropCache("background_images_test.png"); });
        skin.StageBytes(ArtBytes("final"), "background_images_test.png"); Assert.Equal("final", File.ReadAllText(target));
    }

    [Fact]
    public async Task MissingSourceBlocksSaveInsteadOfDeletingSourceSilently()
    {
        var path = await ArtFixture(); var original = File.ReadAllBytes(path);
        _backend.Edits.FileReplacements.Add((EmpBg, Path.Combine(_root, "missing.png")));
        await Assert.ThrowsAsync<InvalidDataException>(() => _backend.SaveInPlaceAsync());
        Assert.Equal(original, File.ReadAllBytes(path));
    }
}
