using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;
using WarbandStudio.Rpfm;

namespace WarbandStudio.Ui.Services;

public sealed class ProjectModCache
{
    public const string CatalogFileName = "mod-catalog.v1.json";
    public static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    public static string[] GameSources(string? gameDir)
    {
        var data = Path.Combine(gameDir ?? "", "data");
        if (!Directory.Exists(data)) return [];
        return Directory.GetFiles(data,"*.pack").Where(p => Path.GetFileName(p).Equals("db.pack",StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(p).StartsWith("ui",StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(p).StartsWith("local_",StringComparison.OrdinalIgnoreCase))
            .OrderBy(p=>Path.GetFileName(p).StartsWith("local_cn",StringComparison.OrdinalIgnoreCase)?3:
                Path.GetFileName(p).StartsWith("local_zh",StringComparison.OrdinalIgnoreCase)?2:
                Path.GetFileName(p).StartsWith("local_en",StringComparison.OrdinalIgnoreCase)?1:0)
            .ThenBy(p=>p,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    public static string Fingerprint(string? game, IEnumerable<string> bases, IEnumerable<string> addons, IEnumerable<string> merged)
    {
        object Stamp(string path) { var f=new FileInfo(path);return new { Path=Path.GetFullPath(path),Exists=f.Exists,Length=f.Exists?f.Length:0,Ticks=f.Exists?f.LastWriteTimeUtc.Ticks:0 }; }
        var json=JsonSerializer.Serialize(new { FormatVersion=1, CatalogRevision=4, Schema=Stamp(RpfmCli.LocateSchema()!),Game=GameSources(game).Select(Stamp),
            Base=bases.Select(Stamp),Addon=addons.Select(Stamp),Merged=merged.ToArray() });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }
    public (CatalogSnapshot Snapshot,ModCacheStatus Status) Load(string projectDir,string? game,ProjectInfo info,Schema schema,bool force=false,Action<string>? log=null)
    {
        var sw=Stopwatch.StartNew();
        var bases=info.BaseMods.Select(p=>ProjectStore.FullPath(projectDir,p)).ToArray();
        var addons=info.AddonMods.Select(p=>ProjectStore.FullPath(projectDir,p)).ToArray();
        var fingerprint=Fingerprint(game,bases,addons,info.MergedAddonMods);
        var path=Path.Combine(ProjectStore.CacheDirOf(projectDir),CatalogFileName);
        if(!force && File.Exists(path))
            try
            {
                var cached=JsonSerializer.Deserialize<CatalogSnapshot>(File.ReadAllBytes(path),Json);
                if(cached is {FormatVersion:1} && cached.Fingerprint==fingerprint && cached.Vanilla is not null && cached.Units is not null && cached.Files is not null)
                {
                    log?.Invoke($"项目 MOD 缓存命中：{sw.Elapsed.TotalMilliseconds:F1} ms（基底 {bases.Length} 包 / 扩展 {addons.Length} 包）");
                    return (cached,new(true,false,0,sw.Elapsed.TotalMilliseconds,bases.Length,addons.Length,fingerprint));
                }
            }
            catch(Exception ex) when(ex is JsonException or IOException or NotSupportedException) { log?.Invoke("项目 MOD 缓存损坏，重新构建："+ex.Message); }
        var service=new UnitCatalogService();var vanilla=new CatalogSnapshot();
        var gamePaths=GameSources(game);
        foreach(var p in gamePaths) {using var pack=PackArchive.Open(p);service.Read(pack,PackRole.Editable,schema,vanilla,true);}
        var gameSet=gamePaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var v=service.Compile(vanilla,vanillaPacks:gameSet);
        // Compile 已复制图标和词条，直接在原始行上叠加 MOD，不再复制一遍整个原版目录。
        var data=vanilla;
        data.Fingerprint=fingerprint;
        foreach(var (paths,role) in new[]{(bases,PackRole.BaseMod),(addons,PackRole.AddonMod)})
            foreach(var p in paths)
            {
                if(!File.Exists(p)){log?.Invoke("项目 MOD 路径失效，保留记录并跳过："+p);continue;}
                try
                {
                    using var pack=PackArchive.Open(p);var delta=new CatalogSnapshot();service.Read(pack,role,schema,delta);
                    data.Sources.AddRange(delta.Sources);data.Files.AddRange(delta.Files);data.DecodedTables.AddRange(delta.DecodedTables);
                    foreach(var kv in delta.Localization)data.Localization[kv.Key]=kv.Value;
                    foreach(var kv in delta.LocalizationSources)data.LocalizationSources[kv.Key]=kv.Value;
                    foreach(var kv in delta.IconSourceMap)data.IconSourceMap[kv.Key]=kv.Value;
                }
                catch(Exception ex) when(ex is IOException or InvalidDataException or NotSupportedException){log?.Invoke("项目 MOD 读取失败，保留记录并跳过："+p+"；"+ex.Message);}
            }
        // 基准只参与兵种差异和派系判断。原版表、全部翻译已在 data 中，不再重复持久化。
        data.Vanilla=new CatalogSnapshot { Units=v.Units,Factions=v.Factions,IconCandidates=v.Candidates,IconSourceMap=v.Images };
        var full=v;
        if (bases.Length > 0 || addons.Length > 0)
        {
            full=service.Compile(data,vanillaPacks:gameSet,basePacks:bases.ToHashSet(StringComparer.OrdinalIgnoreCase));
            UnitCatalogService.MarkChanges(full,v);
        }
        data.Units=full.Units;data.Factions=full.Factions;data.IconCandidates=full.Candidates;
        foreach(var file in data.Files.Where(f=>f.Table=="main_units_tables"))data.ModTables[file.Pack+"|"+file.Path]=file.Rows.Select(r=>UnitCatalogService.Cell(r,"unit")).ToArray();
        foreach(var file in data.Files.Where(f=>f.Table=="pooled_resources_tables"))foreach(var row in file.Rows)data.PooledResources[UnitCatalogService.Cell(row,"key")]=UnitCatalogService.Cell(row,"display_name");
        Directory.CreateDirectory(ProjectStore.CacheDirOf(projectDir));
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(data,Json));File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}
        log?.Invoke($"项目 MOD 缓存构建：{sw.Elapsed.TotalMilliseconds:F1} ms（解表 {service.DbReadCount}，兵种 {data.Units.Count}）");
        return(data,new(false,true,service.DbReadCount,sw.Elapsed.TotalMilliseconds,bases.Length,addons.Length,fingerprint));
    }
}
