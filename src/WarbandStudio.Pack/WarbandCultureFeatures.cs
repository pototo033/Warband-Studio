using WarbandStudio.Packfile;

namespace WarbandStudio.Pack;

/// <summary>零模板战帮按树中单位的真实归属接通文化功能，不按页签缩写猜文化。</summary>
public static class WarbandCultureFeatures
{
    private const string Table = "ui_features_to_cultures_tables";
    private const string Prefix = "db/" + Table + "/";
    public const string GeneratedPath = Prefix + "studio_warbands_cultures";
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
        { "wh2_main_rogue", "wh3_main_pro_ksl_kislev" };

    public static bool IsHighRisk(string culture, string feature) =>
        feature.Equals("WARBANDS", StringComparison.OrdinalIgnoreCase) && Excluded.Contains(culture);

    internal static void Apply(PackArchive authored,PackArchive vanilla,Schema schema,IEnumerable<string>? references,
        Dictionary<string,byte[]> output,List<string> notes, bool firstTree, HashSet<string> removed)
    {
        // 只修复工坊生成的旧表。作者的同类记录和本次显式表编辑保持原样。
        if (removed.Contains(GeneratedPath) || output.ContainsKey(GeneratedPath)) return;
        var managed = authored.Find(GeneratedPath);
        if (managed is not null)
        {
            var previous = DbTable.Decode(authored.ReadDecoded(managed), Table, schema);
            var ci = previous.Columns.FindIndex(c => c.Name == "culture");
            var fi = previous.Columns.FindIndex(c => c.Name == "ui_feature");
            if (ci < 0 || fi < 0) return;
            var count = previous.Rows.Count;
            for (var i = count - 1; i >= 0; --i)
            {
                if (!IsHighRisk(previous.Rows[i][ci].ToTsv(), previous.Rows[i][fi].ToTsv())) continue;
                previous.Rows.RemoveAt(i);
                previous.RawRows.RemoveAt(i);
            }
            if (previous.Rows.Count != count)
            {
                notes.Add($"清理工坊旧表中流寇和序章的战帮授权 {count - previous.Rows.Count} 条。");
                if (previous.Rows.Count == 0) removed.Add(GeneratedPath);
                else output[GeneratedPath] = DbEncoder.Encode(previous);
            }
        }
        // 已有 MOD 只清理上面两条工坊误写的记录，不再根据共享兵种扩大授权。
        if (!firstTree || authored.VisibleEntries.Any(e => e.Path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))) return;
        var opened=new List<PackArchive>();
        try
        {
            foreach(var path in (references??[]).Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists))
                if(!path.Equals(authored.FilePath,StringComparison.OrdinalIgnoreCase)&&!path.Equals(vanilla.FilePath,StringComparison.OrdinalIgnoreCase))opened.Add(DuplicateUpgradeArchive.OpenView(path));
            var sources=new[]{vanilla}.Concat(opened).Append(authored).ToArray();
            DbTable? M(string table)=>sources.Aggregate((DbTable?)null,(t,p)=>TableFiles.Merge(t,TableFiles.ReadMerged(p,table,schema)));
            string V(DbTable t,DbValue[] row,params string[] names){var at=t.Columns.FindIndex(c=>names.Contains(c.Name));return at>=0?row[at].ToTsv():"";}
            var junction=TableFiles.ReadMerged(authored,"unit_to_unit_group_junctions_tables",schema);
            if(junction is null)return;
            var units=junction.Rows.Select(r=>V(junction,r,"unit")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(units.Count==0)return;
            var groups=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var exclusive=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var source in sources)
            {
                var permission=TableFiles.ReadComposite(source,"units_to_groupings_military_permissions_tables",["unit","military_group"],schema);
                if(permission is not null)foreach(var r in permission.Rows)if(units.Contains(V(permission,r,"unit")))groups.Add(V(permission,r,"military_group"));
                var ep=TableFiles.ReadComposite(source,"units_to_exclusive_faction_permissions_tables",["key","faction"],schema);
                if(ep is not null)foreach(var r in ep.Rows)if(units.Contains(V(ep,r,"key")) && V(ep,r,"allowed") is "true" or "1")exclusive.Add(V(ep,r,"faction"));
                var buildings=TableFiles.ReadMerged(source,"building_units_allowed_tables",schema);
                if(buildings is not null)foreach(var r in buildings.Rows)if(units.Contains(V(buildings,r,"unit"))&&V(buildings,r,"enabled") is "true" or "1")exclusive.Add(V(buildings,r,"faction"));
            }
            var sub=M("cultures_subcultures_tables");var cultures=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            if(sub is not null)foreach(var row in sub.Rows)cultures[V(sub,row,"subculture","key")]=V(sub,row,"culture");
            var factions=M("factions_tables");if(factions is null)return;
            var wanted=factions.Rows.Where(r=>groups.Contains(V(factions,r,"military_group"))||exclusive.Contains(V(factions,r,"key")))
                .Select(r=>V(factions,r,"culture") is {Length:>0} culture?culture:cultures.GetValueOrDefault(V(factions,r,"subculture"),""))
                .Where(s=>s.Length>0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            wanted.ExceptWith(Excluded);
            const string table=Table;
            var def=schema.DefinitionsFor(table).OrderByDescending(d=>d.Version).FirstOrDefault();if(def is null)return;
            var cultureField=def.Fields.FirstOrDefault(f=>f.Name.Contains("culture"));var featureField=def.Fields.FirstOrDefault(f=>f.Name.Contains("feature"));
            if(cultureField is null||featureField is null)return;
            foreach(var source in sources)
            {
                var rows=TableFiles.ReadComposite(source,table,[cultureField.Name,featureField.Name],schema);
                if(rows is not null)foreach(var row in rows.Rows)if(V(rows,row,featureField.Name)=="WARBANDS")wanted.Remove(V(rows,row,cultureField.Name));
            }
            if(wanted.Count==0)return;
            const string outputPath=GeneratedPath;
            var t=new DbTable {
                TableName=table,Version=def.Version,Definition=def,Guid=Guid.NewGuid().ToString(),Columns=Schema.ProcessedColumns(def),Rows=[],RawRows=[] };
            removed.Remove(outputPath);
            foreach(var culture in wanted.Order(StringComparer.OrdinalIgnoreCase))t.RawRows.Add(t.Definition.Fields.Select(f=>DbValue.OfStr(f.Name==cultureField.Name?culture:f.Name==featureField.Name?"WARBANDS":"")).ToArray());
            output[outputPath]=DbEncoder.Encode(t);notes.Add($"零模板战帮：补齐 {wanted.Count} 个文化的 WARBANDS："+string.Join("、",wanted));
        }
        finally{foreach(var p in opened)p.Dispose();}
    }
}
