using WarbandStudio.Pack;
using WarbandStudio.Packfile;
using System.IO;

namespace WarbandStudio.Ui.Services;

public enum UnitSourceLayer { Vanilla, BaseModified, BaseAdded, AddonModified, AddonAdded, CurrentPack }
public sealed record UnitCatalogEntry(string Key, string LandUnit, string DisplayName, string Caste,
    string CasteGroup, string CasteLabel, string Category, int Tier, int RecruitmentCost, int UpkeepCost,
    bool IsMonstrous, bool IsRoR, bool IsCharacter, UnitSourceLayer SourceLayer, string SourcePackName,
    string[] OverriddenFields, string[] Races, string[] Factions, string[] MilitaryGroups, string[] DefinedInPacks);
public sealed record CatalogFile(string Pack, PackRole Role, string Path, string Table, string[] Keys,
    List<Dictionary<string, string>> Rows);
public sealed record CatalogImage(string Pack, string Inner, string Stamp, PackRole Role);
public sealed record CatalogFaction(string Key, string Race, string MilitaryGroup, string Name, bool Legendary, string SourcePack="");
public sealed class CatalogSnapshot
{
    public int FormatVersion { get; set; } = 1;
    public string Fingerprint { get; set; } = "";
    public List<CatalogFile> Files { get; set; } = [];
    public Dictionary<string, string> Localization { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> LocalizationSources { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, CatalogImage> IconSourceMap { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, UnitCatalogEntry> Units { get; set; } = new();
    public List<CatalogFaction> Factions { get; set; } = [];
    public Dictionary<string, string[]> IconCandidates { get; set; } = new();
    public Dictionary<string, string[]> ModTables { get; set; } = new();
    public Dictionary<string, string> PooledResources { get; set; } = new();
    public CatalogSnapshot? Vanilla { get; set; }
    public List<string> Sources { get; set; } = [];
    public List<CatalogDecodedTable> DecodedTables { get; set; } = [];
}
// 预解码原版战帮/成本表，命中缓存后直接恢复类型化单元格，不再解析源包 DB。
public sealed record CatalogCell(DbValueKind Kind,bool Bool,long Int,double Float,string? Str,byte[]? Raw,bool Present,string? RawStr)
{
    public static CatalogCell From(DbValue v)=>new(v.Kind,v.Bool,v.Int,v.Float,v.Str,v.Raw,v.Present,v.RawStr);
    public DbValue Value()=>new(Kind,Bool,Int,Float,Str,Raw,Present,RawStr);
}
public sealed record CatalogDecodedTable(string Pack,string Path,string Name,int Version,int DefinitionVersion,string Guid,bool Mysterious,
    string[] Columns,CatalogCell[][] Rows,CatalogCell[][] RawRows)
{
    public static CatalogDecodedTable From(string pack,string path,DbTable t)=>new(pack,path,t.TableName,t.Version,t.Definition.Version,t.Guid,t.MysteriousByte,
        t.Columns.Select(c=>c.Name).ToArray(),t.Rows.Select(r=>r.Select(CatalogCell.From).ToArray()).ToArray(),t.RawRows.Select(r=>r.Select(CatalogCell.From).ToArray()).ToArray());
    public DbTable Restore(Schema schema)
    {
        var def=schema.GetDefinition(Name,DefinitionVersion)??throw new InvalidDataException("缓存表定义失效："+Name);
        var cols=Schema.ProcessedColumns(def).ToDictionary(c=>c.Name);
        return new DbTable {TableName=Name,Version=Version,Guid=Guid,MysteriousByte=Mysterious,Definition=def,
            Columns=Columns.Select(n=>cols[n]).ToList(),Rows=Rows.Select(r=>r.Select(c=>c.Value()).ToArray()).ToList(),RawRows=RawRows.Select(r=>r.Select(c=>c.Value()).ToArray()).ToList()};
    }
}
public sealed record ModCacheStatus(bool CacheHit, bool CacheBuilt, int DbReadCount, double ElapsedMilliseconds,
    int BaseCount, int AddonCount, string Fingerprint);
public sealed record UnitCatalogView(Dictionary<string, UnitCatalogEntry> Units, List<CatalogFaction> Factions,
    Dictionary<string, string> Localization, Dictionary<string, string[]> Candidates, Dictionary<string, CatalogImage> Images)
{
    // 先查兵牌，再查备用立绘。同路径已在叠加时覆盖，子目录内按稳定顺序取图。
    private ILookup<string, CatalogImage>? _imageIndex;
    public IEnumerable<CatalogImage> IconMatches(string stem)
    {
        _imageIndex ??= Images.Values.OrderBy(i => i.Inner, StringComparer.OrdinalIgnoreCase)
            .ToLookup(i => Path.GetFileNameWithoutExtension(i.Inner), StringComparer.OrdinalIgnoreCase);
        for (var k = 0; k <= 4; k++)
        {
            var candidate = k == 0 ? stem : stem + "_" + k;
            if (k != 0 && Units.ContainsKey(candidate)) continue;
            foreach (var image in _imageIndex[candidate]) yield return image;
        }
    }
}
