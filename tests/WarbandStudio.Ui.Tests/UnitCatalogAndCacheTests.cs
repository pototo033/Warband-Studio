using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;
using WarbandStudio.Ui.Services;

namespace WarbandStudio.Ui.Tests;

public sealed partial class BackendSafetyTests
{
    private const string EmpireRace="wh_main_sc_emp_empire";
    private static byte[] M1Loc(params (string Key,string Value)[] entries)
    {
        using var ms=new MemoryStream();using var w=new BinaryWriter(ms,Encoding.Unicode,true);
        w.Write((ushort)0xfeff);w.Write(Encoding.ASCII.GetBytes("LOC"));w.Write((byte)0);w.Write(1);w.Write(entries.Length);
        foreach(var (key,value) in entries){w.Write((ushort)key.Length);w.Write(Encoding.Unicode.GetBytes(key));w.Write((ushort)value.Length);w.Write(Encoding.Unicode.GetBytes(value));w.Write((byte)0);}return ms.ToArray();
    }
    private async Task<(string Project,ProjectInfo Info,string Part1,string Part2,string Cn,string Addon)> ModFixture()
    {
        await NativeFixture();await _backend.ClosePackAsync();
        var db=Path.Combine(_settings.GameDir,"data","db.pack");var bytes=new Dictionary<string,byte[]>();
        using(var old=PackArchive.Open(db))foreach(var f in old.VisibleEntries)bytes[f.Path]=old.ReadDecoded(f);
        bytes["db/main_units_tables/data__"]=Table("main_units_tables",new Dictionary<string,object>{["unit"]="u1",["land_unit"]="land_u1",["caste"]="melee_infantry",["tier"]=1,["recruitment_cost"]=300,["upkeep_cost"]=80},new Dictionary<string,object>{["unit"]="u2"},new Dictionary<string,object>{["unit"]="u3"},new Dictionary<string,object>{["unit"]="u4"});
        bytes["db/land_units_tables/data__"]=Table("land_units_tables",new Dictionary<string,object>{["key"]="land_u1",["land_unit"]="land_u1",["class"]="inf",["category"]="inf_melee"});
        bytes["db/unit_variants_tables/data__"]=Table("unit_variants_tables",new Dictionary<string,object>{["unit"]="u1",["unit_card"]="base_card"});
        bytes["db/factions_tables/data__"]=Table("factions_tables",new Dictionary<string,object>{["key"]="emp_fac",["subculture"]=EmpireRace,["military_group"]="mil_emp"});
        bytes["db/frontend_factions_tables/data__"]=Table("frontend_factions_tables",new Dictionary<string,object>{["faction"]="emp_fac",["key"]="emp_fac"});
        bytes["db/units_to_groupings_military_permissions_tables/data__"]=Table("units_to_groupings_military_permissions_tables",new Dictionary<string,object>{["unit"]="u1",["military_group"]="mil_emp"});
        bytes["db/cultures_subcultures_tables/m1"]=Table("cultures_subcultures_tables",new Dictionary<string,object>{["key"]=EmpireRace,["subculture"]=EmpireRace,["culture"]="wh_main_emp_empire"});
        bytes["db/cultures_tables/m1"]=Table("cultures_tables",new Dictionary<string,object>{["key"]="wh_main_emp_empire",["culture"]="wh_main_emp_empire"});
        bytes["db/ui_features_tables/m1"]=Table("ui_features_tables",new Dictionary<string,object>{["key"]="WARBANDS",["ui_feature"]="WARBANDS"});
        bytes["db/unit_castes_tables/m1"]=Table("unit_castes_tables",new Dictionary<string,object>{["caste"]="melee_infantry"},new Dictionary<string,object>{["caste"]="missile_infantry"},new Dictionary<string,object>{["caste"]="melee_cavalry"});
        PackWriter.WriteNew(db,bytes.Select(kv=>(kv.Key,kv.Value)));
        PackWriter.WriteNew(Path.Combine(_settings.GameDir,"data","local_cn.pack"),[("text/db/base.loc",M1Loc(("land_units_onscreen_name_land_u1","原版剑士")))]);
        PackWriter.WriteNew(Path.Combine(_settings.GameDir,"data","ui3.pack"),[("ui/units/icons/base_card.png",ArtBytes("vanilla-icon")),(ArtXml,ArtBytes(ArtTwui(("KHORNE","khorne"),("UNDIVIDED","undivided")))),(ArtDir+"background_images_khorne.png",ArtBytes("vanilla-bg")),(ArtDir+"button_upgrade_khorne.png",ArtBytes("vanilla-button"))]);
        var part1=MakePack("Radious_Part1.pack",
            ("db/main_units_tables/rad",Table("main_units_tables",new Dictionary<string,object>{["unit"]="u1",["land_unit"]="land_u1",["caste"]="missile_infantry",["tier"]=4},new Dictionary<string,object>{["unit"]="rad_emp_guard",["land_unit"]="land_rad",["caste"]="melee_cavalry",["tier"]=3,["recruitment_cost"]=900,["upkeep_cost"]=220})),
            ("db/land_units_tables/rad",Table("land_units_tables",new Dictionary<string,object>{["key"]="land_rad",["land_unit"]="land_rad",["class"]="cav"})),
            ("db/factions_tables/rad",Table("factions_tables",new Dictionary<string,object>{["key"]="rad_fac",["subculture"]=EmpireRace,["military_group"]="mil_emp"})),
            ("db/frontend_factions_tables/rad",Table("frontend_factions_tables",new Dictionary<string,object>{["faction"]="rad_fac",["key"]="rad_fac"})),
            ("db/units_to_groupings_military_permissions_tables/rad",Table("units_to_groupings_military_permissions_tables",new Dictionary<string,object>{["unit"]="rad_emp_guard",["military_group"]="mil_emp"})));
        var part2=MakePack("Radious_Part2.pack",("ui/units/icons/base_card.png",ArtBytes("radious-icon")));
        var cn=MakePack("Radious_CN.pack",("text/db/rad.loc",M1Loc(("land_units_onscreen_name_land_u1","大修剑士"),("land_units_onscreen_name_land_rad","大修近卫"))));
        var addon=MakePack("Extra_Addon.pack",("db/main_units_tables/addon",Table("main_units_tables",new Dictionary<string,object>{["unit"]="addon_unit",["caste"]="monster",["is_monstrous"]=true,["tier"]=5})),
            ("db/units_to_groupings_military_permissions_tables/addon",Table("units_to_groupings_military_permissions_tables",new Dictionary<string,object>{["unit"]="addon_unit",["military_group"]="mil_emp"})),
            ("db/factions_tables/addon",Table("factions_tables",new Dictionary<string,object>{["key"]="addon_fac",["subculture"]=EmpireRace,["military_group"]="mil_emp"})));
        var project=Path.Combine(_root,"mod_project");var info=ProjectStore.Ensure(project);
        foreach(var p in new[]{part1,part2,cn})ProjectStore.AddBaseMod(info,project,p);
        ProjectStore.AddAddonMod(info,project,addon);ProjectStore.Save(project,info);
        await _backend.ConfigureProjectModsAsync(project,info);await _backend.OpenPackAsync(_pack);
        return(project,info,part1,part2,cn,addon);
    }
    [Fact]
    public async Task FourLayerCatalogMergesBaseVolumesLocalizationsIconsAndAddonVisibility()
    {
        var fixture=await ModFixture();var json=JsonNode.Parse(_backend.BuildUnitLibraryJson("race:"+EmpireRace))!;
        Assert.Contains("rad_emp_guard",json["units"]!.AsArray().Select(n=>n!.GetValue<string>()));
        Assert.DoesNotContain("addon_unit",json["units"]!.AsArray().Select(n=>n!.GetValue<string>()));
        var meta=json["unitMeta"]!;Assert.Equal("BaseAdded",meta["rad_emp_guard"]!["sourceLayer"]!.GetValue<string>());
        Assert.Equal("melee_cav",meta["rad_emp_guard"]!["casteGroup"]!.GetValue<string>());Assert.Equal(900,meta["rad_emp_guard"]!["cost"]!.GetValue<int>());
        Assert.Equal("BaseModified",meta["u1"]!["sourceLayer"]!.GetValue<string>());Assert.Equal(4,meta["u1"]!["tier"]!.GetValue<int>());
        Assert.Equal("大修剑士",json["names"]!["u1"]!.GetValue<string>());Assert.Equal("radious-icon",File.ReadAllText(_backend.LocalIconPath(json["icons"]!["u1"]!.GetValue<string>())!));
        foreach(var field in new[]{"兵牌","名称","阶位","兵类"})Assert.Contains(field,meta["u1"]!["overriddenFields"]!.AsArray().Select(n=>n!.GetValue<string>()));
        Assert.Contains("addon_unit",_backend.BuildModUnitLibraryJson(fixture.Addon));
        Assert.DoesNotContain("addon_fac",_backend.BuildFactionJson());
        var factions=JsonNode.Parse(_backend.BuildFactionJson())!["races"]!.AsArray();Assert.Contains(factions.SelectMany(r=>r!["factions"]!.AsArray()),f=>f!["key"]!.GetValue<string>()=="rad_fac"&&f["legendary"]!.GetValue<bool>());
        ProjectStore.SetAddonMerged(fixture.Info,fixture.Project,fixture.Addon,true);await _backend.ConfigureProjectModsAsync(fixture.Project,fixture.Info);
        Assert.Contains("addon_unit",_backend.BuildUnitLibraryJson("race:"+EmpireRace));
        Assert.Contains("addon_fac",_backend.BuildFactionJson());
        var second=MakePack("Override_Addon.pack",("db/main_units_tables/high",Table("main_units_tables",new Dictionary<string,object>{["unit"]="u1",["tier"]=5,["land_unit"]="land_u1"})),("text/db/high.loc",M1Loc(("land_units_onscreen_name_land_u1","扩展剑士"))));
        ProjectStore.AddAddonMod(fixture.Info,fixture.Project,second);await _backend.ConfigureProjectModsAsync(fixture.Project,fixture.Info);
        Assert.Equal("扩展剑士",_backend.GetUnitCatalog().Units["u1"].DisplayName);Assert.Equal(UnitSourceLayer.AddonModified,_backend.GetUnitCatalog().Units["u1"].SourceLayer);
        _backend.Edits.TableReplacements["db/main_units_tables/current"]=Table("main_units_tables",new Dictionary<string,object>{["unit"]="u1",["tier"]=2});_backend.InvalidateCanvas();
        Assert.Equal(2,_backend.GetUnitCatalog().Units["u1"].Tier);Assert.Equal(UnitSourceLayer.CurrentPack,_backend.GetUnitCatalog().Units["u1"].SourceLayer);
        Assert.Equal(0,_backend.EnsureUnitPermissions("rad_emp_guard",EmpireRace,"emp_fac"));Assert.Empty(_backend.Edits.AddUnitGroup);
    }
    [Fact]
    public async Task ProjectCacheHitsWithoutDecodingModsAndInvalidatesOnlyLowerSources()
    {
        var f=await ModFixture();var before=_backend.BuildUnitLibraryJson("race:"+EmpireRace);Assert.True(_backend.ModCacheStatus!.CacheBuilt);Assert.True(_backend.ModCacheStatus.DbReadCount>0);
        var cache=Path.Combine(ProjectStore.CacheDirOf(f.Project),ProjectModCache.CatalogFileName);var original=File.ReadAllBytes(cache);
        await _backend.ConfigureProjectModsAsync(f.Project,f.Info);Assert.True(_backend.ModCacheStatus!.CacheHit);Assert.Equal(0,_backend.ModCacheStatus.DbReadCount);
        Assert.Equal(before,_backend.BuildUnitLibraryJson("race:"+EmpireRace));
        _backend.Edit(()=>{_backend.SetGroupPos("NA",123,456);return true;});await _backend.SaveInPlaceAsync();
        Assert.Equal(original,File.ReadAllBytes(cache));await _backend.ConfigureProjectModsAsync(f.Project,f.Info);Assert.True(_backend.ModCacheStatus!.CacheHit);
        File.SetLastWriteTimeUtc(f.Part2,File.GetLastWriteTimeUtc(f.Part2).AddSeconds(5));await _backend.ConfigureProjectModsAsync(f.Project,f.Info);Assert.True(_backend.ModCacheStatus!.CacheBuilt);
        ProjectStore.MoveBaseMod(f.Info,f.Project,f.Part2,0);await _backend.ConfigureProjectModsAsync(f.Project,f.Info);Assert.True(_backend.ModCacheStatus!.CacheBuilt);
        File.WriteAllText(cache,"broken");await _backend.ConfigureProjectModsAsync(f.Project,f.Info);Assert.True(_backend.ModCacheStatus!.CacheBuilt);
        var wrongFormat=JsonNode.Parse(File.ReadAllText(cache))!;wrongFormat["FormatVersion"]=99;File.WriteAllText(cache,wrongFormat.ToJsonString());
        await _backend.ConfigureProjectModsAsync(f.Project,f.Info);Assert.True(_backend.ModCacheStatus!.CacheBuilt);
        await _backend.RebuildProjectModCacheAsync();Assert.True(_backend.ModCacheStatus!.CacheBuilt);
        using var saved=PackArchive.Open(_pack);Assert.DoesNotContain(saved.VisibleEntries,e=>e.Path.Contains(".cache"));
        foreach(var file in Directory.GetFiles(_settings.BackupDir,"*.pack",SearchOption.AllDirectories))using(PackArchive.Open(file)){}
        Assert.Empty(Directory.GetFiles(f.Project,"*.tmp",SearchOption.AllDirectories));
        Assert.StartsWith(Path.Combine(f.Project,".cache","icons"),_backend.ResolveCatalogIconPath("u1"));
    }
    [Fact]
    public async Task WarmProjectBrowseDoesNotOpenLowerPacksEvenForNativeCanvasAndCosts()
    {
        var f=await ModFixture();_backend.BuildUnitLibraryJson("race:"+EmpireRace);_backend.BuildWarbandJson();
        await _backend.ConfigureProjectModsAsync(f.Project,f.Info);Assert.True(_backend.ModCacheStatus!.CacheHit);
        var handles=new List<FileStream>();
        try
        {
            foreach(var path in ProjectModCache.GameSources(_settings.GameDir).Concat(new[]{f.Part1,f.Part2,f.Cn,f.Addon}))
                handles.Add(new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.None));
            Assert.Contains("rad_emp_guard",_backend.BuildUnitLibraryJson("race:"+EmpireRace));
            Assert.Contains("rad_fac",_backend.BuildFactionJson());
            Assert.Contains("KHORNE",_backend.BuildWarbandJson());_backend.CostList();_backend.PooledResources();
            Assert.Equal(0,_backend.ModCacheStatus.DbReadCount);
        }
        finally{foreach(var handle in handles)handle.Dispose();}
    }

    [Fact]
    public async Task VolumeOrderAndVariantOnlyOverridesHaveCorrectProvenance()
    {
        var f=await ModFixture();
        var low=MakePack("Base_Late.pack",("db/main_units_tables/late",Table("main_units_tables",new Dictionary<string,object>{["unit"]="u1",["tier"]=2,["land_unit"]="land_u1"})),
            ("db/unit_variants_tables/late",Table("unit_variants_tables",new Dictionary<string,object>{["unit"]="u1",["unit_card"]="alternate"})),("ui/units/icons/alternate.png",ArtBytes("alternate")));
        ProjectStore.AddBaseMod(f.Info,f.Project,low);await _backend.ConfigureProjectModsAsync(f.Project,f.Info);
        var u=_backend.GetUnitCatalog().Units["u1"];Assert.Equal(2,u.Tier);Assert.Equal(UnitSourceLayer.BaseModified,u.SourceLayer);Assert.Equal("Base_Late.pack",u.SourcePackName);
        ProjectStore.MoveBaseMod(f.Info,f.Project,low,0);await _backend.ConfigureProjectModsAsync(f.Project,f.Info);Assert.Equal(4,_backend.GetUnitCatalog().Units["u1"].Tier);
        var variants=MakePack("Variants_Only.pack",("db/unit_variants_tables/high",Table("unit_variants_tables",new Dictionary<string,object>{["unit"]="u1",["unit_card"]="variant_high"})));
        ProjectStore.AddAddonMod(f.Info,f.Project,variants);await _backend.ConfigureProjectModsAsync(f.Project,f.Info);
        u=_backend.GetUnitCatalog().Units["u1"];Assert.Equal(UnitSourceLayer.AddonModified,u.SourceLayer);Assert.Equal("Variants_Only.pack",u.SourcePackName);Assert.Contains("兵牌",u.OverriddenFields);
    }

    [Fact]
    public async Task ViewModelStackCommandsRestoreRolesAndKeepAllReferenceFilesReadOnly()
    {
        var f=await ModFixture();var original=new[]{f.Part1,f.Part2,f.Cn,f.Addon}.ToDictionary(p=>p,File.ReadAllBytes);
        var fixture=AiFixture();await using var lifetime=fixture.Session;
        Assert.True(await fixture.Vm.NewProjectAsync(Path.Combine(_root,"vm_stack")));
        Assert.True(await fixture.Vm.AddBaseModAsync(f.Part1));Assert.True(await fixture.Vm.AddBaseModAsync(f.Part2));
        Assert.Null(fixture.Backend.Pack);Assert.Contains("rad_emp_guard",fixture.Backend.BuildUnitLibraryJson("race:"+EmpireRace));
        Assert.True(await fixture.Vm.MoveBaseModAsync(f.Part2,0));Assert.EndsWith("Radious_Part2.pack",fixture.Vm.BaseMods[0]);
        Assert.True(await fixture.Vm.AddAddonModAsync(f.Addon));Assert.True(await fixture.Vm.SetAddonMergedAsync(f.Addon,true));
        Assert.True(await fixture.Vm.SetArmoryDockModeAsync("Right"));Assert.Equal("Right",fixture.Vm.ArmoryDockMode);
        Assert.True(await fixture.Vm.CreateBlankWarbandPackAsync("vm_blank.pack"));
        await fixture.Backend.SaveInPlaceAsync();
        var history=Directory.GetFiles(ProjectStore.HistoryDirOf(Path.Combine(_root,"vm_stack")),"*.pack");Assert.NotEmpty(history);
        foreach(var backup in history){using var pack=PackArchive.Open(backup);Assert.DoesNotContain(pack.VisibleEntries,e=>e.Path.Contains(".cache"));}
        var reference=fixture.Backend.Packs.First(s=>s.Role==PackRole.BaseMod);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>fixture.Backend.SaveInPlaceAsync(reference));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>fixture.Backend.OpenPackAsync(reference.PackPath!));
        Assert.True(await fixture.Vm.OpenProjectAsync(Path.Combine(_root,"vm_stack")));
        Assert.True(fixture.Backend.ModCacheStatus!.CacheHit);Assert.Equal(0,fixture.Backend.ModCacheStatus.DbReadCount);
        Assert.Equal(2,fixture.Backend.Packs.Count(s=>s.Role==PackRole.BaseMod));Assert.Single(fixture.Backend.Packs, s=>s.Role==PackRole.AddonMod);
        Assert.True(await fixture.Vm.RemoveBaseModAsync(f.Part2));Assert.True(await fixture.Vm.RemoveAddonModAsync(f.Addon));
        Assert.Empty(fixture.Vm.MergedAddonMods);Assert.True(await fixture.Vm.RebuildModCacheAsync());
        foreach(var (path,bytes) in original)Assert.Equal(bytes,File.ReadAllBytes(path));
    }

    [Fact]
    public async Task CacheWarmLoadBenchmarkAndPrivateIconCachesStayIsolated()
    {
        var f=await ModFixture();
        var bulk=MakePack("Bulk_5000.pack",("db/main_units_tables/bulk",Table("main_units_tables",Enumerable.Range(0,5000)
            .Select(i=>new Dictionary<string,object>{["unit"]="bulk_"+i,["caste"]="melee_infantry",["tier"]=(i%5)+1}).ToArray())));
        ProjectStore.AddBaseMod(f.Info,f.Project,bulk);
        var cold=new ProjectModCache().Load(f.Project,_settings.GameDir,f.Info,_schema,true);
        var timings=new List<double>();
        for(var i=0;i<5;i++)
        {
            var warm=new ProjectModCache().Load(f.Project,_settings.GameDir,f.Info,_schema);
            Assert.True(warm.Status.CacheHit);Assert.Equal(0,warm.Status.DbReadCount);Assert.Equal(cold.Snapshot.Units.Count,warm.Snapshot.Units.Count);
            timings.Add(warm.Status.ElapsedMilliseconds);
        }
        var metricsDir=Environment.GetEnvironmentVariable("WARBAND_M1_METRICS_DIR");
        if(metricsDir is not null){Directory.CreateDirectory(metricsDir);File.WriteAllText(Path.Combine(metricsDir,"catalog-cache-measurement.json"),System.Text.Json.JsonSerializer.Serialize(new {
            Units=cold.Snapshot.Units.Count,ColdMilliseconds=cold.Status.ElapsedMilliseconds,WarmMilliseconds=timings,Median=timings.Order().ElementAt(2),CacheBytes=new FileInfo(Path.Combine(ProjectStore.CacheDirOf(f.Project),ProjectModCache.CatalogFileName)).Length,DbReadCountOnHit=0 }));}
        var red=_backend.ResolveCatalogIconPath("u1")!;
        var other=Path.Combine(_root,"other_project");var info=ProjectStore.Ensure(other);
        await _backend.ConfigureProjectModsAsync(other,info);var original=_backend.ResolveCatalogIconPath("u1")!;
        Assert.NotEqual(red,original);Assert.Equal("radious-icon",File.ReadAllText(red));Assert.Equal("vanilla-icon",File.ReadAllText(original));
    }

    [Fact]
    public async Task SamePathEmptyOverridesAndCharactersRorAndPendingIconsUseRealFields()
    {
        var f=await ModFixture();
        _backend.Edits.TableReplacements["db/main_units_tables/current"]=Table("main_units_tables",
            new Dictionary<string,object>{["unit"]="special_ror",["land_unit"]="commander",["restrict_xp_gain_in_campaign"]=true,["is_monstrous"]=true,["tier"]=5});
        _backend.Edits.TableReplacements["db/land_units_tables/current"]=Table("land_units_tables",new Dictionary<string,object>{["key"]="commander",["land_unit"]="commander",["class"]="com"});
        _backend.Edits.TableReplacements["db/units_to_groupings_military_permissions_tables/data__"]=Table("units_to_groupings_military_permissions_tables");
        var local=LocalArt("pending-card");_backend.Edits.FileReplacements.Add(("ui/units/icons/base_card.png",local));_backend.InvalidateCanvas();
        var entry=_backend.GetUnitCatalog().Units["special_ror"];Assert.True(entry.IsRoR);Assert.True(entry.IsCharacter);Assert.True(entry.IsMonstrous);Assert.Equal("character",entry.CasteGroup);
        Assert.DoesNotContain("mil_emp",_backend.GetUnitCatalog().Units["u1"].MilitaryGroups);
        Assert.Equal("pending-card",File.ReadAllText(_backend.ResolveCatalogIconPath("u1")!));
    }

    [Fact]
    public async Task ExistingTreeDoesNotAcquireCulturesAndOnlyManagedUnsafeRowsAreCleaned()
    {
        await ModFixture();
        const string table = "ui_features_to_cultures_tables";
        const string managed = "db/" + table + "/studio_warbands_cultures";
        const string author = "db/" + table + "/author";
        var vanilla = Path.Combine(_settings.GameDir, "data", "db.pack");
        Dictionary<string,object> Feature(string key) => new() { ["culture"]=key, ["ui_feature"]="WARBANDS" };
        var risky = new[]{Feature("wh2_main_rogue"),Feature("wh3_main_pro_ksl_kislev")};
        var original = Table(table,risky);
        foreach (var scenario in new[]{"existing","template","cleanup","mixed"})
        {
            var entries = new List<(string,byte[])> {
                ("db/unit_upgrade_groups_tables/author",Table("unit_upgrade_groups_tables",new Dictionary<string,object>{{"unit_group","test"}})),
                ("db/unit_to_unit_group_junctions_tables/author",Table("unit_to_unit_group_junctions_tables",
                    new Dictionary<string,object>{{"unit","u1"},{"unit_group","test"}}))
            };
            if(scenario!="existing") entries.Add((author,original));
            if(scenario=="cleanup") entries.Add((managed,original));
            if(scenario=="mixed") entries.Add((managed,Table(table,[..risky, Feature("wh_main_emp_empire")])));
            var input=MakePack(scenario+".pack",entries.ToArray());
            for (int pass=0;pass<2;pass++)
            {
                var dest=Path.Combine(_root,scenario+pass+".pack");
                WarbandExporter.Export(input,vanilla,dest,_schema,validateStaged:_=>new([]));
                using var pack=PackArchive.Open(dest);
                Assert.Null(pack.Find("db/" + table + "/studio_gods"));
                if(scenario!="existing") Assert.Equal(original,pack.ReadDecoded(pack.Find(author)!));
                if(scenario=="mixed")
                {
                    var result=DbTable.Decode(pack.ReadDecoded(pack.Find(managed)!),table,_schema);
                    Assert.Equal("wh_main_emp_empire",Assert.Single(result.Rows)[0].ToTsv());
                }
                else Assert.Null(pack.Find(managed));
                input=dest;
            }
        }
    }

    [Theory]
    [InlineData("wh2_main_rogue", "WARBANDS", true)]
    [InlineData("wh3_main_pro_ksl_kislev", "WARBANDS", true)]
    [InlineData("wh3_main_ksl_kislev", "WARBANDS", false)]
    [InlineData("wh2_main_rogue", "OTHER", false)]
    public async Task SpecialCultureCellRequiresConfirmation(string culture, string feature, bool risky)
    {
        await ModFixture();
        const string name = "ui_features_to_cultures_tables";
        const string path = "db/" + name + "/author";
        var input = MakePack("warning.pack",
            (path, Table(name, new Dictionary<string,object>{{"culture","wh_main_emp_empire"},{"ui_feature",feature}})),
            ("db/unit_upgrade_groups_tables/author", Table("unit_upgrade_groups_tables",new Dictionary<string,object>{{"unit_group","test"}})));
        await _backend.OpenPackAsync(input);
        var expected = _backend.ReadTable(path).Rows.Single().Select(v => v.ToTsv()).ToArray();
        void Apply(bool confirm) => _backend.EditTableCell(input,path,0,"culture",expected,culture,confirm);
        if (risky)
        {
            Assert.Contains("高风险", Assert.ThrowsAny<InvalidOperationException>(() => Apply(false)).Message);
            Assert.True(_backend.Edits.IsEmpty);
        }
        Apply(risky);
        Assert.Contains(culture, _backend.ReadTable(path).Rows.Single().Select(v => v.ToTsv()));
    }

    [Fact]
    public async Task BlankWarbandSkipsRogueAndPrologueEvenWithSharedMilitaryGroup()
    {
        var f=await ModFixture();
        Dictionary<string,object> Faction(string key) => new(){{"key",key},{"subculture",key},{"military_group","mil_emp"}};
        Dictionary<string,object> Sub(string key) => new(){{"key",key},{"subculture",key},{"culture",key}};
        const string rogue="wh2_main_rogue", prologue="wh3_main_pro_ksl_kislev";
        var reference=MakePack("shared.pack",
            ("db/factions_tables/shared",Table("factions_tables",Faction(rogue),Faction(prologue))),
            ("db/cultures_subcultures_tables/shared",Table("cultures_subcultures_tables",Sub(rogue),Sub(prologue))));
        var blank=_backend.CreateBlankWarbandPack(f.Project,"first.pack");
        var edits=new WarbandEdits();
        edits.TableReplacements["db/unit_upgrade_groups_tables/new"]=Table("unit_upgrade_groups_tables",new Dictionary<string,object>{{"unit_group","test"}});
        edits.TableReplacements["db/unit_to_unit_group_junctions_tables/new"]=Table("unit_to_unit_group_junctions_tables",
            new Dictionary<string,object>{{"unit","u1"},{"unit_group","test"}});
        var dest=Path.Combine(_root,"result.pack");
        WarbandExporter.Export(blank,Path.Combine(_settings.GameDir,"data","db.pack"),dest,_schema,edits,_=>new([]),[reference]);
        using var pack=PackArchive.Open(dest);
        var result=DbTable.Decode(pack.ReadDecoded(pack.Find("db/ui_features_to_cultures_tables/studio_warbands_cultures")!), "ui_features_to_cultures_tables",_schema);
        Assert.Equal("wh_main_emp_empire",Assert.Single(result.Rows)[0].ToTsv());
    }

    [Fact]
    public async Task BlankPacksUseOnlyLocalVanillaUiAndExposeNativeWarbands()
    {
        var f=await ModFixture();
        var before=ProjectModCache.GameSources(_settings.GameDir).ToDictionary(p=>p,File.ReadAllBytes);
        var blank=_backend.CreateBlankWarbandPack(f.Project,"blank.pack");using(var pack=PackArchive.Open(blank))Assert.Empty(pack.VisibleEntries);
        await _backend.OpenPackAsync(blank);Assert.Contains("KHORNE",_backend.BuildWarbandJson());Assert.Contains("UNDIVIDED",_backend.BuildWarbandJson());
        Assert.True(_backend.EnsureVanillaTwuiInCurrentPack());Assert.False(_backend.EnsureVanillaTwuiInCurrentPack());
        Assert.Equal(ArtBytes(ArtTwui(("KHORNE","khorne"),("UNDIVIDED","undivided"))),_backend.Edits.TableReplacements[ArtXml]);
        _backend.Edit(()=>{_backend.NewTab("EMP","KHORNE");_backend.AddUnitToGroup("studio_tab_emp","u1",0,0,false,"EMP");return true;});await _backend.SaveInPlaceAsync();
        using(var pack=PackArchive.Open(blank)){Assert.NotNull(pack.Find(ArtXml));Assert.NotNull(pack.Find("db/ui_features_to_cultures_tables/studio_warbands_cultures"));Assert.Equal("vanilla-bg",Encoding.UTF8.GetString(pack.ReadDecoded(ArtDir+"background_images_emp.png")));}
        var included=_backend.CreateBlankWarbandPack(f.Project,"blank_ui.pack",true);using(var pack=PackArchive.Open(included))Assert.Single(pack.VisibleEntries);
        Assert.Throws<IOException>(()=>_backend.CreateBlankWarbandPack(f.Project,"blank_ui.pack",true));
        foreach(var (path,bytes) in before)Assert.Equal(bytes,File.ReadAllBytes(path));
        File.Delete(Path.Combine(_settings.GameDir,"data","ui3.pack"));
        Assert.Throws<FileNotFoundException>(()=>_backend.CreateBlankWarbandPack(f.Project,"missing.pack",true));
        Assert.False(File.Exists(Path.Combine(f.Project,"missing.pack")));
    }
}
