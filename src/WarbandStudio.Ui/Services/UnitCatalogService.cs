using System.IO;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;

namespace WarbandStudio.Ui.Services;

/// <summary>所有目录消费者共享同一顺序。按完整路径覆盖文件，再按真实组合键合并行。</summary>
public sealed class UnitCatalogService
{
    private static readonly HashSet<string> Predecoded = new(StringComparer.OrdinalIgnoreCase) {
        "unit_upgrade_group_ui_infos_tables","unit_upgrade_groups_tables","unit_to_unit_group_junctions_tables",
        "unit_upgrade_group_ui_links_tables","unit_upgrade_to_unit_groups_tables","unit_upgrade_group_ui_categories_tables",
        "unit_upgrade_to_tech_requirements_tables","unit_upgrade_to_building_level_requirements_tables",
        "effect_bonus_value_unit_upgrade_to_unit_group_junctions_tables","campaign_bonus_value_ids_unit_upgrade_to_unit_groups_tables",
        "resource_costs_tables","resource_cost_pooled_resource_junctions_tables","pooled_resource_factor_junctions_tables","pooled_resources_tables" };
    public int DbReadCount { get; private set; }
    private static readonly HashSet<string> Tables = new(StringComparer.OrdinalIgnoreCase) {
        "main_units_tables", "land_units_tables", "unit_variants_tables", "factions_tables", "frontend_factions_tables",
        "units_to_groupings_military_permissions_tables", "units_to_exclusive_faction_permissions_tables",
        "building_units_allowed_tables", "pooled_resources_tables", "cultures_subcultures_tables" };
    public static string Cell(Dictionary<string,string> row, string name) => row.GetValueOrDefault(name, "");
    public void Read(PackArchive pack, PackRole role, Schema schema, CatalogSnapshot data, bool vanilla = false)
    {
        data.Sources.Add(pack.FilePath);
        var stamp = new FileInfo(pack.FilePath); var signature = stamp.Length + ":" + stamp.LastWriteTimeUtc.Ticks;
        foreach (var entry in pack.VisibleEntries.OrderBy(e => e.Path, StringComparer.OrdinalIgnoreCase))
        {
            var table = entry.Path.StartsWith("db/",StringComparison.OrdinalIgnoreCase) ? PackSession.TableNameOf(entry.Path) : "";
            if (entry.Path.StartsWith("db/", StringComparison.OrdinalIgnoreCase) && (Tables.Contains(table)||Predecoded.Contains(table)))
            {
                var t = DbTable.Decode(pack.ReadDecoded(entry), table, schema); DbReadCount++;
                if(Predecoded.Contains(table))data.DecodedTables.Add(CatalogDecodedTable.From(pack.FilePath,entry.Path,t));
                if(!Tables.Contains(table))continue;
                var keys = table switch {
                    "unit_variants_tables" => new[] { "faction", "unit" },
                    "units_to_groupings_military_permissions_tables" => ["unit", "military_group"],
                    "units_to_exclusive_faction_permissions_tables" => ["key", "faction"],
                    _ => t.Columns.Where(c => c.Source?.IsKey == true).Select(c => c.Name).ToArray() };
                if (keys.Length == 0) keys = t.Columns.Take(1).Select(c => c.Name).ToArray();
                data.Files.Add(new(pack.FilePath, role, entry.Path, table, keys,
                    t.Rows.Select(row => t.Columns.Select((c,i) => (c.Name, Value: row[i].ToTsv()))
                        .ToDictionary(x => x.Name, x => x.Value, StringComparer.OrdinalIgnoreCase)).ToList()));
            }
            if (entry.Path.StartsWith("text/", StringComparison.OrdinalIgnoreCase) && entry.Path.EndsWith(".loc", StringComparison.OrdinalIgnoreCase))
                foreach (var kv in LocFile.Read(pack.ReadDecoded(entry)) ?? new Dictionary<string,string>())
                {
                    data.Localization[kv.Key] = kv.Value;
                    if (!vanilla) data.LocalizationSources[kv.Key] = pack.FilePath;
                }
            if (IsCardImage(entry.Path))
                data.IconSourceMap[entry.Path] = new(pack.FilePath, entry.Path, signature, role);
        }
    }

    internal static bool IsCardImage(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
        && (path.StartsWith("ui/units/icons/", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("ui/units/infopics/", StringComparison.OrdinalIgnoreCase));

    public UnitCatalogView Compile(CatalogSnapshot lower, CatalogSnapshot? current = null, WarbandEdits? edits = null,
        IReadOnlySet<string>? vanillaPacks = null, IReadOnlySet<string>? basePacks = null)
    {
        var files = lower.Files.Concat(current?.Files ?? []).ToArray();
        var winners = new Dictionary<string,CatalogFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files) winners[file.Path] = file;
        var merged = new Dictionary<string, Dictionary<string,(Dictionary<string,string> Row,CatalogFile File)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files.Where(f => ReferenceEquals(winners[f.Path], f)))
        {
            if (!merged.TryGetValue(file.Table, out var rows)) merged[file.Table] = rows = new(StringComparer.OrdinalIgnoreCase);
            foreach (var row in file.Rows) rows[string.Join('\u0001', file.Keys.Select(k => Cell(row,k)))] = (row,file);
        }
        IEnumerable<(Dictionary<string,string> Row,CatalogFile File)> Rows(string table) => merged.TryGetValue(table, out var rows) ? rows.Values : [];
        var names = new Dictionary<string,string>(lower.Localization, StringComparer.OrdinalIgnoreCase);
        var nameSources = new Dictionary<string,string>(lower.LocalizationSources, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in current?.Localization ?? []) { names[kv.Key]=kv.Value; nameSources[kv.Key]=current!.LocalizationSources[kv.Key]; }
        var images = new Dictionary<string,CatalogImage>(lower.IconSourceMap, StringComparer.OrdinalIgnoreCase);
        foreach (var kv in current?.IconSourceMap ?? []) images[kv.Key]=kv.Value;
        var land = Rows("land_units_tables").ToDictionary(x => Cell(x.Row,"key").Length>0 ? Cell(x.Row,"key") : Cell(x.Row,"land_unit"), x=>x, StringComparer.OrdinalIgnoreCase);
        var legendary = Rows("frontend_factions_tables").SelectMany(x=>new[]{Cell(x.Row,"faction"),Cell(x.Row,"faction_key")}).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var factions = Rows("factions_tables").Select(x=>new CatalogFaction(Cell(x.Row,"key"),Cell(x.Row,"subculture"),Cell(x.Row,"military_group"),
            names.GetValueOrDefault("factions_screen_name_"+Cell(x.Row,"key"),Cell(x.Row,"key")),legendary.Contains(Cell(x.Row,"key")),x.File.Pack)).ToList();
        var military = Rows("units_to_groupings_military_permissions_tables").Select(x=>(Unit:Cell(x.Row,"unit"),Group:Cell(x.Row,"military_group"))).ToHashSet();
        foreach(var item in edits?.RemoveUnitGroup ?? []) military.Remove((item.Unit,item.MilitaryGroup));
        foreach(var item in edits?.AddUnitGroup ?? []) military.Add((item.Unit,item.MilitaryGroup));
        var exclusive = Rows("units_to_exclusive_faction_permissions_tables").Where(x=>Truth(Cell(x.Row,"allowed")))
            .Select(x=>(Unit:Cell(x.Row,"key"),Faction:Cell(x.Row,"faction"))).ToHashSet();
        foreach(var item in edits?.RemoveExclusive ?? []) exclusive.Remove((item.Unit,item.Faction));
        foreach(var item in edits?.AddExclusive ?? []) exclusive.Add((item.Unit,item.Faction));
        var building = Rows("building_units_allowed_tables").Where(x=>Truth(Cell(x.Row,"enabled")))
            .Select(x=>(Unit:Cell(x.Row,"unit"),Faction:Cell(x.Row,"faction"))).ToHashSet();
        var cards = Rows("unit_variants_tables").Where(x=>Cell(x.Row,"unit_card").Length>0).GroupBy(x=>Cell(x.Row,"unit"),StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,g=>g.Reverse().Select(x=>IconResolver.Stem(Cell(x.Row,"unit_card"))).Distinct().ToArray(),StringComparer.OrdinalIgnoreCase);
        var order=lower.Sources.Concat(current?.Sources??[]).Distinct(StringComparer.OrdinalIgnoreCase).Select((p,i)=>(p,i)).ToDictionary(x=>x.p,x=>x.i,StringComparer.OrdinalIgnoreCase);
        var units = new Dictionary<string,UnitCatalogEntry>(StringComparer.OrdinalIgnoreCase);
        var definitions=files.Where(f=>f.Table=="main_units_tables"&&f.Role!=PackRole.Editable)
            .SelectMany(f=>f.Rows.Select(r=>(Unit:Cell(r,"unit"),f.Pack))).ToLookup(x=>x.Unit,x=>x.Pack,StringComparer.OrdinalIgnoreCase);
        var permissionSources=files.Where(f=>f.Table is "units_to_groupings_military_permissions_tables" or "units_to_exclusive_faction_permissions_tables" or "building_units_allowed_tables")
            .SelectMany(f=>f.Rows.Select(r=>(Unit:Cell(r,f.Table=="units_to_exclusive_faction_permissions_tables"?"key":"unit"),Pack:winners[f.Path].Pack)))
            .ToLookup(x=>x.Unit,x=>x.Pack,StringComparer.OrdinalIgnoreCase);
        var imagesByStem=images.Values.ToLookup(i=>Path.GetFileNameWithoutExtension(i.Inner),StringComparer.OrdinalIgnoreCase);
        var militaryByUnit=military.ToLookup(x=>x.Unit,x=>x.Group,StringComparer.OrdinalIgnoreCase);
        var variantSources=Rows("unit_variants_tables").ToLookup(x=>Cell(x.Row,"unit"),x=>x.File.Pack,StringComparer.OrdinalIgnoreCase);
        var candidates = new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (row,file) in Rows("main_units_tables"))
        {
            var key=Cell(row,"unit"); if(key.Length==0)continue;
            var lu=Cell(row,"land_unit"); var lr=land.GetValueOrDefault(lu).Row ?? new();
            var mg=militaryByUnit[key].ToArray();
            var fs=factions.Where(f=>mg.Contains(f.MilitaryGroup,StringComparer.OrdinalIgnoreCase)||exclusive.Contains((key,f.Key))||building.Contains((key,f.Key))).ToArray();
            var caste=Cell(row,"caste"); var category=Cell(lr,"category");var character=Cell(lr,"class")=="com";
            var (group,label)=Classify(caste,character);
            var locKey=Cell(lr,"onscreen_name");
            var display=names.GetValueOrDefault(locKey,names.GetValueOrDefault("land_units_onscreen_name_"+lu,names.GetValueOrDefault("land_units_onscreen_name_"+key,key)));
            var stems=cards.GetValueOrDefault(lu,[]).Concat(cards.GetValueOrDefault(key,[]))
                .Concat(new[]{IconResolver.Stem(Cell(lr,"icon")),lu,key});
            // 地区副本可能只有独立 land_unit。仅在完整后缀和共享描述同时指回原兵时借用其图。
            const string prefix="main_unit_short_text_";
            var description=Cell(lr,"short_description_text");
            if(description.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)
               && description.Length>prefix.Length && lu.EndsWith("_"+description[prefix.Length..],StringComparison.OrdinalIgnoreCase)
               && land.TryGetValue(description[prefix.Length..],out var parent)
               && Cell(parent.Row,"short_description_text")==description)
            {
                var original=description[prefix.Length..];
                stems=stems.Concat(cards.GetValueOrDefault(original,[])).Append(IconResolver.Stem(Cell(parent.Row,"icon"))).Append(original);
            }
            candidates[key]=stems.Where(x=>x.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var defined=definitions[key].Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var origin=file.Pack; var layer=file.Role==PackRole.BaseMod ? UnitSourceLayer.BaseAdded : file.Role==PackRole.AddonMod ? UnitSourceLayer.AddonAdded : UnitSourceLayer.CurrentPack;
            if(vanillaPacks?.Contains(origin)==true)layer=UnitSourceLayer.Vanilla;
            // 名称/同名 PNG 覆盖也属于改写，不能只看 main_units 定义来源。
            var provenance=new[]{nameSources.GetValueOrDefault(locKey),nameSources.GetValueOrDefault("land_units_onscreen_name_"+lu)}
                .Concat(candidates[key].SelectMany(c=>imagesByStem[c].Select(i=>i.Pack)))
                .OfType<string>().Where(p=>p.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            provenance.Add(file.Pack);
            provenance.UnionWith(variantSources[key]);provenance.UnionWith(variantSources[lu]);
            if(land.TryGetValue(lu,out var landSource))provenance.Add(landSource.File.Pack);
            provenance.UnionWith(permissionSources[key]);
            origin=provenance.OrderBy(p=>order.GetValueOrDefault(p,-1)).Last();
            if(current is not null && (current.Files.Any(f=>f.Pack==origin)||current.IconSourceMap.Values.Any(i=>i.Pack==origin)||current.LocalizationSources.Values.Contains(origin))) layer=UnitSourceLayer.CurrentPack;
            else if(basePacks?.Contains(origin)==true)layer=UnitSourceLayer.BaseAdded;
            else if(vanillaPacks?.Contains(origin)!=true)layer=UnitSourceLayer.AddonAdded;
            if(layer==UnitSourceLayer.AddonAdded && definitions[key].Any(p=>basePacks?.Contains(p)==true))layer=UnitSourceLayer.AddonModified;
            units[key]=new(key,lu,display,caste,group,label,category,Number(Cell(row,"tier")),Number(Cell(row,"recruitment_cost")),Number(Cell(row,"upkeep_cost")),Truth(Cell(row,"is_monstrous")),
                Truth(Cell(row,"restrict_xp_gain_in_campaign"))||key.Contains("_ror_",StringComparison.OrdinalIgnoreCase)||key.EndsWith("_ror",StringComparison.OrdinalIgnoreCase),character,
                layer,layer==UnitSourceLayer.Vanilla?"原版游戏":Path.GetFileName(origin),[],fs.Select(f=>f.Race).Distinct().ToArray(),fs.Select(f=>f.Key).ToArray(),mg,defined);
        }
        return new(units,factions,names,candidates,images);
    }
    public static void MarkChanges(UnitCatalogView view, UnitCatalogView vanilla)
    {
        var changedImages=view.Images.Values.Where(i=>!vanilla.Images.TryGetValue(i.Inner,out var old)||old.Pack!=i.Pack)
            .Select(i=>Path.GetFileNameWithoutExtension(i.Inner)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var (key,u) in view.Units.ToArray())
        {
            if(!vanilla.Units.TryGetValue(key,out var v))continue;
            var changed=new List<string>();
            bool Different(string[] a,string[] b)=>!a.Order(StringComparer.OrdinalIgnoreCase).SequenceEqual(b.Order(StringComparer.OrdinalIgnoreCase),StringComparer.OrdinalIgnoreCase);
            var cards=view.Candidates.GetValueOrDefault(key,[]);var vc=vanilla.Candidates.GetValueOrDefault(key,[]);
            if(Different(cards,vc)||cards.Any(changedImages.Contains))changed.Add("兵牌");
            if(u.DisplayName!=v.DisplayName||u.LandUnit!=v.LandUnit)changed.Add("名称");
            if(Different(u.Races,v.Races)||Different(u.Factions,v.Factions)||Different(u.MilitaryGroups,v.MilitaryGroups))changed.Add("归属");
            if(u.Caste!=v.Caste||u.Category!=v.Category||u.IsCharacter!=v.IsCharacter)changed.Add("兵类");if(u.Tier!=v.Tier)changed.Add("阶位");
            view.Units[key]=u with { OverriddenFields=changed.ToArray(), SourceLayer=u.SourceLayer switch { UnitSourceLayer.BaseAdded=>UnitSourceLayer.BaseModified,UnitSourceLayer.AddonAdded=>UnitSourceLayer.AddonModified,_=>u.SourceLayer } };
        }
    }
    private static bool Truth(string v)=>v.Equals("true",StringComparison.OrdinalIgnoreCase)||v=="1";
    private static int Number(string v)=>int.TryParse(v,out var n)?n:0;
    private static (string,string) Classify(string caste,bool character)=>character?("character","领主与英雄"):caste switch {
        "melee_infantry" => ("melee_inf","近战步兵"), "missile_infantry" => ("missile_inf","远程步兵"),
        "melee_cavalry"=> ("melee_cav","近战骑兵"),"missile_cavalry"=>("missile_cav","远程骑兵"),
        "chariot" or "warmachine"=>("chariot","战车与战争机器"),"monster" or "monstrous_infantry" or "monstrous_cavalry"=>("monster","怪兽与巨兽"),
        "artillery"=>("artillery","炮兵"),_=>("other","其他") };
}
