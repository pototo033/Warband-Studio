using System.IO;
using System.Text.Json;
using WarbandStudio.Pack;
using WarbandStudio.Ui.Services;
using WarbandStudio.Ui.ViewModels;

namespace WarbandStudio.Ui.Tests;

public sealed partial class BackendSafetyTests
{
    [Fact]
    public async Task ClosedDocumentsStayClosedAcrossProjectSwitchesAndNewSessions()
    {
        var project = Path.Combine(_root, "documents");
        var other = Path.Combine(_root, "other");
        var second = MakePack("second.pack");
        var first = AiFixture();
        await using (first.Session)
        {
            Assert.True(await first.Vm.NewProjectAsync(project));
            Assert.True(await first.Vm.ImportPackToProjectAsync(_pack));
            Assert.True(await first.Vm.ImportPackToProjectAsync(second));
            Assert.Equal(2, ProjectStore.Load(project).OpenPacks!.Count);
            var close = first.Vm.CenterTabs.OfType<CanvasTab>().First(tab => Path.GetFileName(tab.PackPath) == "second.pack");
            await first.Vm.CloseTabAsync(close);
            Assert.Single(ProjectStore.Load(project).OpenPacks!);
            Assert.Equal(2, ProjectStore.Load(project).Packs.Count);
            File.Copy(second, Path.Combine(project, "packs", "unrecognized_export.pack"));
            Assert.True(await first.Vm.NewProjectAsync(other));
            Assert.True(await first.Vm.OpenProjectAsync(project));
            Assert.Single(first.Backend.Packs.Where(pack => !pack.IsUnitPack));
        }
        var next = AiFixture(); await using var lifetime = next.Session;
        Assert.True(await next.Vm.OpenProjectAsync(project));
        Assert.Single(next.Backend.Packs.Where(pack => !pack.IsUnitPack));
        await next.Vm.CloseTabAsync(Assert.Single(next.Vm.CenterTabs.OfType<CanvasTab>()));
        Assert.Empty(ProjectStore.Load(project).OpenPacks!);
        Assert.True(await next.Vm.OpenProjectAsync(project));
        Assert.Empty(next.Backend.Packs.Where(pack => !pack.IsUnitPack));
        Assert.True(next.Vm.IsWelcomeVisible);
    }

    [Fact]
    public async Task DeletingOneOccurrenceKeepsMembershipAndWarmImageIndexes()
    {
        var path = MakePack("duplicate_members.pack",
            ($"db/{TabFileNaming.Groups}/author", Table(TabFileNaming.Groups, new() { ["unit_group"] = "A" }, new() { ["unit_group"] = "B" })),
            ($"db/{TabFileNaming.Infos}/author", Table(TabFileNaming.Infos, new() { ["unit_upgrade_group"] = "A", ["category"] = "EMP" }, new() { ["unit_upgrade_group"] = "B", ["category"] = "EMP" })),
            ($"db/{TabFileNaming.Junc}/author", Table(TabFileNaming.Junc, new() { ["unit"] = "u1", ["unit_group"] = "A" }, new() { ["unit"] = "u1", ["unit_group"] = "B" })));
        await _backend.OpenPackAsync(path);
        _backend.BuildWarbandJson();
        var logs = new List<string>(); _backend.Log += logs.Add;
        _backend.Edit(() => { _backend.RemoveUnitFromGroup("A", "u1"); return true; });
        Assert.Contains("u1", _backend.CanvasUnits());
        _backend.BuildWarbandJson();
        Assert.DoesNotContain(logs, line => line.Contains("卡图候选"));
        _backend.Edit(() => { _backend.RemoveGroup("B"); return true; });
        Assert.DoesNotContain("u1", _backend.CanvasUnits());
        Assert.True(_backend.Undo()); Assert.Contains("u1", _backend.CanvasUnits());
        Assert.True(_backend.Redo()); Assert.DoesNotContain("u1", _backend.CanvasUnits());
    }

    [Fact]
    public async Task SharedSkinExtractionDoesNotRewriteUnchangedFilesAndSeesChangedSources()
    {
        var source = Path.Combine(_root, "skin.png"); File.WriteAllBytes(source, [1, 2, 3]);
        var skin = new SkinAssets(null, null, _ => { }, "test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var results = await Task.WhenAll(Enumerable.Range(0, 24).Select(_ => Task.Run(() => skin.StageLocalFile(source, "asset.png"))));
            Assert.All(results, url => Assert.NotNull(url));
            var target = Path.Combine(skin.CacheDir, "asset.png");
            var stamp = File.GetLastWriteTimeUtc(target);
            Assert.NotNull(skin.StageLocalFile(source, "asset.png"));
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(target));
            File.WriteAllBytes(source, [4, 5, 6, 7]);
            Assert.NotNull(skin.StageLocalFile(source, "asset.png"));
            Assert.Equal(new byte[] { 4, 5, 6, 7 }, File.ReadAllBytes(target));
            Assert.Empty(Directory.GetFiles(skin.CacheDir, "*.tmp"));
        }
        finally { if (Directory.Exists(skin.CacheDir)) Directory.Delete(skin.CacheDir, true); }
    }

    [Fact]
    public async Task BatchDeletionIsOneUndoStepAndRetainsUnchangedTreeNodes()
    {
        var fixture = AiFixture(); await using var lifetime = fixture.Session;
        Assert.True(await fixture.Vm.NewProjectAsync(Path.Combine(_root, "batch_project")));
        var source = MakePack("batch.pack",
            ($"db/{TabFileNaming.Groups}/author", Table(TabFileNaming.Groups, new() { ["unit_group"] = "A" }, new() { ["unit_group"] = "B" })),
            ($"db/{TabFileNaming.Infos}/author", Table(TabFileNaming.Infos, new() { ["unit_upgrade_group"] = "A", ["category"] = "EMP" }, new() { ["unit_upgrade_group"] = "B", ["category"] = "EMP" })),
            ($"db/{TabFileNaming.Junc}/author", Table(TabFileNaming.Junc, new() { ["unit"] = "u1", ["unit_group"] = "A" }, new() { ["unit"] = "u2", ["unit_group"] = "B" })));
        Assert.True(await fixture.Vm.ImportPackToProjectAsync(source));
        var tree = Assert.Single(fixture.Vm.TreeRoots);
        var data = JsonDocument.Parse(fixture.Backend.BuildWarbandJson());
        var groups = data.RootElement.GetProperty("groups").EnumerateArray().Select(group => group.GetProperty("unit_group").GetString()!).ToArray();
        var opened = 0; var canvas = 0;
        fixture.Vm.PackOpened += () => opened++;
        fixture.Vm.CanvasChanged += () => canvas++;
        fixture.Vm.ApplyCanvasEdit(JsonSerializer.Serialize(new { type = "removeGroups", groups }));
        Assert.Equal(0, opened); Assert.Equal(1, canvas);
        Assert.Same(tree, Assert.Single(fixture.Vm.TreeRoots));
        Assert.Equal(1, fixture.Backend.UndoDepth);
        Assert.Empty(JsonDocument.Parse(fixture.Backend.BuildWarbandJson()).RootElement.GetProperty("groups").EnumerateArray());
        Assert.True(fixture.Backend.Undo());
        Assert.Equal(groups.Length, JsonDocument.Parse(fixture.Backend.BuildWarbandJson()).RootElement.GetProperty("groups").GetArrayLength());
        var pack = fixture.Backend.Pack!.PackPath!;
        var closed = await AiCall(fixture.Session, "studio_close_pack", new { pack });
        Assert.True(closed.GetProperty("ok").GetBoolean(), closed.ToString());
        Assert.Empty(ProjectStore.Load(fixture.Vm.ProjectDir).OpenPacks!);
    }
}
