using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;
using WarbandStudio.Ui.Services;
using WarbandStudio.Ui.ViewModels;
using WarbandStudio.Ui.Views;

namespace WarbandStudio.Ui.Tests;

public sealed partial class BackendSafetyTests
{
    [Fact]
    public async Task CatalogHandlesCaseVariantsInGameAndAddonLocalization()
    {
        var f = await ModFixture();
        var mod = MakePack("Case.pack", ("text/db/case.loc", M1Loc(
            ("LAND_UNITS_onscreen_name_land_u1","覆盖名称"), ("Case_Key","a"), ("case_key","b"))));
        ProjectStore.AddAddonMod(f.Info,f.Project,mod);
        foreach (var force in new[]{true,false})
        {
            await _backend.ConfigureProjectModsAsync(f.Project,f.Info,force);
            var catalog = _backend.GetUnitCatalog();
            Assert.Equal("覆盖名称", catalog.Units["u1"].DisplayName);
            Assert.Equal("b", catalog.Localization["CASE_KEY"]);
        }
    }

    [Fact]
    public void ArmoryCombinesFiltersAndSortsWithStableResults()
    {
        UnitCard[] cards = [
            new("b", null, null, "Zulu") { CasteGroup="monster", Tier=3, RecruitmentCost=500,
                SourceLayer=UnitSourceLayer.BaseAdded, IsRoR=true, SourcePackName="Radious.pack" },
            new("a", null, null, "Alpha", true) { CasteGroup="melee_inf", Tier=4,
                RecruitmentCost=800, SourceLayer=UnitSourceLayer.BaseModified },
            new("c", null, null, "Beta") { CasteGroup="missile_inf", Tier=2, RecruitmentCost=700 },
            new("d", null, null, "Lord") { IsCharacter=true, CasteGroup="character" }
        ];
        string Keys(ArmoryFilter f) => string.Concat(f.Apply(cards, out _).Select(c => c.Key));
        Assert.Equal("cba", Keys(new()));
        Assert.Equal("acb", Keys(new(Sort:ArmorySort.Caste)));
        Assert.Equal("bca", Keys(new(Sort:ArmorySort.Cost)));
        Assert.Equal("acb", Keys(new(Sort:ArmorySort.Name)));
        Assert.Equal("ba", Keys(new(Tiers:[3,4])));
        Assert.Equal("a", Keys(new(Source:UnitSourceLayer.BaseModified, InTree:true)));
        Assert.Equal("b", Keys(new("monster", [3,4], UnitSourceLayer.BaseAdded, false, true, Search:"RADIOUS")));
        Assert.Equal("", Keys(new("monster", [3,4], InTree:true)));
        Assert.Equal("d", Keys(new(ShowCharacters:true, Search:"lord")));
        Assert.Equal("cb", Keys(new(InTree:false)));
        Assert.Equal("b", Keys(new(Search:"Zulu")));
        Assert.Equal("a", Keys(new(Search:"a", InTree:true)));
        var many = Enumerable.Repeat(cards, 120).SelectMany(row => row).ToArray();
        var result = new ArmoryFilter("monster").Apply(many, out var counts);
        Assert.Equal(120, result.Length);
        Assert.Equal(360, counts[0]);
    }

    [Fact]
    public Task ArmoryBindsMultiVolumeMetadataAddonTablesAndRaceScope() => OnCostPickerSta(async () =>
    {
        var f = await ModFixture();
        var fixture = AiFixture();
        await using var lifetime = fixture.Session;
        var vm = fixture.Vm;
        Assert.True(await vm.OpenProjectAsync(f.Project), vm.Status);
        Assert.True(await vm.CreateBlankWarbandPackAsync("army.pack"), vm.Status);
        await vm.LoadFactionsAsync();
        string? scope = null;
        vm.FilterRequested += (race, _) => scope = race;
        vm.SelectedFaction = vm.Factions.Single(n => n.Race == EmpireRace);
        Assert.Equal(EmpireRace, scope);
        await vm.LoadLibraryAsync(vm.SelectedFaction.Key);
        var changed = vm.Library.Single(c => c.Key == "u1");
        Assert.Equal("改", changed.SourceBadge);
        Assert.Equal("T4", changed.TierBadge);
        Assert.Equal("远程步兵", changed.CasteLabel);
        Assert.Contains("兵牌", changed.RichToolTip);
        Assert.Contains("阶位", changed.RichToolTip);
        Assert.Equal("新", Assert.Single(new ArmoryFilter(Search:"大修近卫").Apply(vm.Library,out _)).SourceBadge);
        Assert.DoesNotContain(vm.Library, c => c.Key == "addon_unit");
        var extra = MakePack("Second_Addon.pack",
            ("db/main_units_tables/a",Table("main_units_tables",new Dictionary<string,object>{["unit"]="no_race"})),
            ("db/main_units_tables/b",Table("main_units_tables",new Dictionary<string,object>{["unit"]="also_none"})));
        Assert.True(await vm.AddAddonModAsync(extra));
        var pack = vm.Mods.Single(p => p.Key == extra);
        async Task WaitCards(int count)
        {
            for(int i = 0; i < 150 && vm.ModLibrary.Count != count; ++i) await Task.Delay(20);
            Assert.Equal(count, vm.ModLibrary.Count);
        }
        vm.SelectedMod = pack;
        await WaitCards(2);
        vm.SelectedMod = pack.Children.Single(t => t.Name == "a");
        await WaitCards(1);
        Assert.Equal("no_race", vm.ModLibrary.Single().Key);
        var filtered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.PropertyChanged += (_,e) => { if (e.PropertyName == nameof(vm.ModLibraryTitle) && vm.ModLibrary.Count == 0) filtered.TrySetResult(); };
        vm.SetModRaceFilter(pack, true);
        await filtered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(vm.ModLibrary);
        vm.SelectedMod = vm.Mods.Single(p => p.Key == f.Addon);
        await WaitCards(1);
        Assert.Equal("扩", vm.ModLibrary.Single().SourceBadge);
        Assert.True(await vm.SetAddonMergedAsync(f.Addon,true));
        await vm.LoadLibraryAsync(vm.SelectedFaction.Key);
        Assert.Contains(vm.Library, c => c.Key == "addon_unit");
    });

    [Fact]
    public Task WizardCreatesThreeModesAndConfirmsOnlyBeforeFirstUiExtraction() => OnCostPickerSta(async () =>
    {
        var f = await ModFixture();
        var fixture = AiFixture();
        await using var lifetime = fixture.Session;
        var vm = fixture.Vm;
        // 换图用的最小 TWUI 不含显示规则。补齐游戏三个回调，验证名单确实能导出。
        var xml = ArtTwui(("KHORNE","khorne"),("UNDIVIDED","undivided"))
            .Replace("<userproperties>", """<callback_with_context callback_id="ContextVisibilitySetter" context_function_id="HasUpgrades"/><userproperties>""")
            .Replace("<components>", """
                <components>
                <authority_holder><khorne_authority/></authority_holder>
                <state_uniqueguids><state_uniqueguid name="khorne" uniqueguid="ref"/></state_uniqueguids>
                <callback_with_context context_object_id="CcoCampaignUnit" context_function_id="FirstValidUpgradeCategoryForUnit(this)"/>
                <callback_with_context context_function_id="UnitGroupUpgradesTree(this).Filter(Category == God)"/>
                """);
        var uiPath = Path.Combine(_settings.GameDir,"data","ui3.pack");
        List<(string,byte[])> files;
        using (var source = PackArchive.Open(uiPath))
            files = source.VisibleEntries.Select(e => (e.Path, e.Path == ArtXml ? ArtBytes(xml) : source.ReadDecoded(e))).ToList();
        PackWriter.WriteNew(uiPath, files);
        Assert.True(await vm.OpenProjectAsync(f.Project));
        Assert.True(await vm.CreateWarbandAsync("blank", WarbandStart.Vanilla), vm.Status);
        string path = vm.CurrentPackPath!;
        using (var empty = PackArchive.Open(path)) Assert.Empty(empty.VisibleEntries);
        Assert.Contains("KHORNE", vm.BuildCanvasJson());
        const string add = """{"type":"newTab","key":"EMP","donor":"KHORNE"}""";
        var prompts = new List<string>();
        vm.Confirm = message => { prompts.Add(message); return false; };
        vm.ApplyCanvasEdit(add);
        vm.ApplyCanvasEdit("""{"type":"setTabAllowedFactions","category":"KHORNE","factions":["emp_fac"]}""");
        Assert.Equal(2, prompts.Count);
        Assert.All(prompts, p => Assert.Contains("warband_upgrades.twui.xml",p));
        Assert.False(fixture.Backend.HasWarbandUi);
        Assert.Equal(0, fixture.Backend.EditCount);
        vm.Confirm = message => { prompts.Add(message); return true; };
        vm.ApplyCanvasEdit(add);
        Assert.True(fixture.Backend.HasWarbandUi,vm.Status);
        Assert.Contains("EMP",vm.BuildCanvasJson());
        vm.ApplyCanvasEdit("""{"type":"setTabAllowedFactions","category":"EMP","factions":["emp_fac"]}""");
        Assert.Equal(3,prompts.Count);
        await fixture.Backend.SaveInPlaceAsync();
        using (var saved = PackArchive.Open(path)) Assert.Contains("emp_fac",System.Text.Encoding.UTF8.GetString(saved.ReadDecoded(ArtXml)));
        Assert.True(await vm.CreateWarbandAsync("with_ui", WarbandStart.VanillaUi), vm.Status);
        using (var ui = PackArchive.Open(vm.CurrentPackPath!))
        {
            Assert.Single(ui.VisibleEntries);
            Assert.Equal(ArtBytes(xml),ui.ReadDecoded(ArtXml));
        }
        Assert.True(await vm.CreateWarbandAsync("template", WarbandStart.Template),vm.Status);
        using var template = PackArchive.Open(vm.CurrentPackPath!);
        Assert.EndsWith("template.pack",vm.CurrentPackPath);
        Assert.NotNull(template.Find(ArtXml));
        Assert.Contains(template.VisibleEntries, e => e.Path.StartsWith("db/unit_upgrade_groups_tables/"));
    });

    [Fact]
    public Task DockingMovesOneControlAndRestoresProjectPreference() => OnCostPickerSta(async () =>
    {
        var app = Application.Current;
        var window = new MainWindow(_settings);
        var vm = (MainViewModel)window.DataContext;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        await using var backend = (Backend)typeof(MainViewModel).GetField("_backend",flags)!.GetValue(vm)!;
        try
        {
            var dir = Path.Combine(_root, "dock");
            Assert.True(await vm.NewProjectAsync(dir));
            var bottom = (ContentControl)window.FindName("BottomArmoryHost");
            var right = (ContentControl)window.FindName("RightArmoryHost");
            var control = Assert.IsType<UnitArmoryControl>(bottom.Content);
            var query = (TextBox)control.FindName("Query");
            query.Text = "guard";
            void Dock(string mode) => typeof(MainWindow).GetMethod("DockArmory",flags,null,[typeof(string)],null)!.Invoke(window,[mode]);
            void Check(ContentControl host, string mode)
            {
                Assert.Same(control, host.Content);
                Assert.Same(host, control.Parent);
                Assert.Equal(mode, ProjectStore.Load(dir).ArmoryDockMode);
                Assert.Equal("guard", query.Text);
            }
            Check(bottom,"Bottom");
            foreach(var height in new[]{"Expand","Collapse","Standard"}) Dock(height);
            Dock("Right");
            Assert.Null(bottom.Content);
            Check(right,"Right");
            await vm.CloseProjectAsync();
            Assert.Same(control,bottom.Content);
            Assert.True(await vm.OpenProjectAsync(dir));
            Check(right,"Right");
            Dock("Floating");
            var floating = Assert.Single(app.Windows.OfType<ArmoryWindow>());
            Assert.Null(right.Content);
            Check((ContentControl)floating.FindName("Host"),"Floating");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(control.IsVisible);
            floating.Close();
            Check(bottom,"Bottom");
            Assert.Same(window.FindName("CostTab"), ((TabControl)window.FindName("RightTabs")).SelectedItem);
            var wizard = new NewWarbandPackDialog("EMP");
            Assert.Equal("EMP_warband.pack",wizard.FileName);
            Assert.Equal(WarbandStart.Vanilla,wizard.Mode);
            wizard.Close();
        }
        finally { window.Close(); }
    });
}
