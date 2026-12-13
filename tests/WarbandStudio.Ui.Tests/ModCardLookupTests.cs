using System.IO;
using System.Text.Json.Nodes;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;
using WarbandStudio.Ui.Services;

namespace WarbandStudio.Ui.Tests;

public sealed partial class BackendSafetyTests
{
    [Fact]
    public async Task AddonCardPathsAndNumberedImagesSurviveWarmReopen()
    {
        var f = await ModFixture();
        var units = MakePack("units.pack",
            ("db/main_units_tables/new", Table("main_units_tables",
                new() { ["unit"]="renamed", ["land_unit"]="land_new" },
                new() { ["unit"]="support" }, new() { ["unit"]="backup" }, new() { ["unit"]="missing" })),
            ("db/unit_variants_tables/new", Table("unit_variants_tables",
                new() { ["unit"]="land_new", ["unit_card"]=@" custom\special.name.PNG " },
                new() { ["unit"]="support", ["unit_card"]="special_support" })),
            ("ui/units/icons/renamed.png", ArtBytes("placeholder")));
        var images = MakePack("images.pack",
            ("ui/units/icons/more/SPECIAL.NAME_2.png", ArtBytes("variant")),
            ("ui/units/icons/extra/special_support.png", ArtBytes("support")),
            ("ui/units/infopics/backup.png", ArtBytes("backup")));
        ProjectStore.AddAddonMod(f.Info,f.Project,units);
        ProjectStore.AddAddonMod(f.Info,f.Project,images);
        ProjectStore.Save(f.Project,f.Info);
        foreach(var warm in new[]{false,true})
        {
            await _backend.ConfigureProjectModsAsync(f.Project,ProjectStore.Load(f.Project));
            Assert.Equal(warm,_backend.ModCacheStatus!.CacheHit);
            var json = JsonNode.Parse(_backend.BuildModUnitLibraryJson(units))!;
            string? Read(string name) => _backend.LocalIconPath(json["icons"]![name]?.GetValue<string>()) is {} file ? File.ReadAllText(file) : null;
            Assert.Equal("variant",Read("renamed"));
            Assert.Equal("support",Read("support"));
            Assert.Equal("backup",Read("backup"));
            Assert.Null(Read("missing"));
        }
    }

    [Fact]
    public async Task RegionalCopiesOnlyBorrowCardsWithMatchingParentAndDescription()
    {
        var f=await ModFixture();
        var units=MakePack("regional.pack",
            ("db/main_units_tables/region",Table("main_units_tables",
                new(){["unit"]="area_guard",["land_unit"]="area_guard"},
                new(){["unit"]="other_guard",["land_unit"]="other_guard"},
                new(){["unit"]="guard_1"},new(){["unit"]="guard"})),
            ("db/land_units_tables/region",Table("land_units_tables",
                new(){["key"]="guard",["short_description_text"]="main_unit_short_text_guard"},
                new(){["key"]="area_guard",["short_description_text"]="main_unit_short_text_guard"},
                new(){["key"]="other_guard",["short_description_text"]="another_description"})),
            ("db/unit_variants_tables/region",Table("unit_variants_tables",
                new Dictionary<string,object>{["unit"]="guard",["unit_card"]="guard_art"})),
            ("ui/units/icons/guard_art.png",ArtBytes("guard")));
        ProjectStore.AddAddonMod(f.Info,f.Project,units);
        await _backend.ConfigureProjectModsAsync(f.Project,f.Info);
        Assert.Equal("guard",File.ReadAllText(_backend.ResolveCatalogIconPath("area_guard")!));
        Assert.Null(_backend.ResolveCatalogIconPath("other_guard"));
    }

    [Fact]
    public void StandaloneReferenceReadsVariantsWithoutLandTableAndFallsBackToInfopics()
    {
        var file=MakePack("standalone.pack",
            ("db/main_units_tables/new",Table("main_units_tables",
                new(){["unit"]="solo",["land_unit"]="land_solo"},new(){["unit"]="backup"})),
            ("db/unit_variants_tables/new",Table("unit_variants_tables",
                new Dictionary<string,object>{["unit"]="land_solo",["unit_card"]="solo_card"})));
        using var units=PackArchive.Open(file);
        using var art=PackArchive.Open(MakePack("standalone_art.pack",
            ("ui/units/icons/solo_card_1.png",ArtBytes("numbered")),
            ("ui/units/infopics/backup.png",ArtBytes("portrait"))));
        var resolver=new IconResolver(new AppSettings{GameDir=_root},()=>_schema,null);
        resolver.SetExtraPacks([art]);
        resolver.Prepare(units);
        Assert.Equal("numbered",File.ReadAllText(_backend.LocalIconPath(resolver.Url("solo"))!));
        Assert.Equal("portrait",File.ReadAllText(_backend.LocalIconPath(resolver.Url("backup"))!));
    }

    [Fact]
    public Task AddingArtVolumeRefreshesOpenCanvasAndSelectedMod() => OnCostPickerSta(async () =>
    {
        var f=await ModFixture();
        var fixture=AiFixture();
        await using var lifetime=fixture.Session;
        var vm=fixture.Vm;
        var resolve=vm.EnableCanvasIconHost();
        Assert.True(await vm.OpenProjectAsync(f.Project),vm.Status);
        Assert.True(await vm.CreateBlankWarbandPackAsync("card_test.pack"),vm.Status);
        var refreshed=0;
        vm.PrepareOpeningCanvasAsync=async () => { await vm.ReadCanvasAsync(); refreshed++; };
        var units=MakePack("db_only.pack",("db/main_units_tables/cards",Table("main_units_tables",
            new Dictionary<string,object>{["unit"]="fresh_unit"})));
        var bytes=File.ReadAllBytes(PngFile(2));
        var images=MakePack("art_only.pack",("ui/units/icons/fresh_unit.png",bytes));
        Assert.True(await vm.LoadUnitModAsync(units),vm.Status);
        for(int i=0;i<150 && !vm.ModLibrary.Any(c=>c.Key=="fresh_unit");i++) await Task.Delay(20);
        Assert.True(string.IsNullOrEmpty(vm.ModLibrary.Single(c=>c.Key=="fresh_unit").Icon));
        Assert.True(await vm.LoadUnitModAsync(images),vm.Status);
        Assert.Equal(units,vm.SelectedMod?.Key);
        for(int i=0;i<150 && !vm.ModLibrary.Any(c=>c.Key=="fresh_unit" && File.Exists(c.Icon));i++) await Task.Delay(20);
        var card=vm.ModLibrary.Single(c=>c.Key=="fresh_unit");
        Assert.Equal(bytes,File.ReadAllBytes(card.Icon!));
        Assert.Equal(card.Icon,resolve("http://catalog.local/"+Path.GetFileName(card.Icon)));
        Assert.Equal(2,refreshed);
    });

    [Fact]
    public async Task ProbeInstalledModCardCoverage()
    {
        if (Environment.GetEnvironmentVariable("STUDIO_CARD_MODS") is not {Length:>0} paths) return;
        var project=Path.Combine(_root,"cards");
        var info=ProjectStore.Ensure(project);
        var mods=paths.Split(';',StringSplitOptions.RemoveEmptyEntries);
        foreach(var file in mods) ProjectStore.AddAddonMod(info,project,file);
        _settings.GameDir=Environment.GetEnvironmentVariable("STUDIO_PROFILE_GAME")!;
        await _backend.ConfigureProjectModsAsync(project,info);
        var view=_backend.GetUnitCatalog();
        foreach(var file in mods)
        {
            var lib=JsonNode.Parse(_backend.BuildModUnitLibraryJson(file))!;
            var units=lib["units"]!.AsArray().Select(n=>n!.GetValue<string>()).ToArray();
            var misses=units.Where(u=>lib["icons"]![u]==null).ToArray();
            Console.WriteLine($"CARD {Path.GetFileName(file)} {units.Length-misses.Length}/{units.Length} missing: {string.Join(" ",misses.Take(6).Select(u=>string.Join("/",view.Candidates[u])))}");
            Assert.All(lib["icons"]!.AsObject(),kv=>Assert.True(File.Exists(_backend.LocalIconPath(kv.Value!.GetValue<string>()))));
        }
        Assert.NotEmpty(view.Units);
    }
}
