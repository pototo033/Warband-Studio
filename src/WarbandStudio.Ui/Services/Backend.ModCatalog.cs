using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;

namespace WarbandStudio.Ui.Services;

public sealed partial class Backend
{
    private string? _catalogProjectDir;
    private ProjectInfo? _catalogProject;
    private CatalogSnapshot? _catalogSnapshot;
    private UnitCatalogView? _catalogView;
    private string _catalogViewKey="";
    private string _cachedCostStamp="";
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string,string> _catalogIconPaths=new();
    internal bool UseCanvasIconHost { get; set; }
    internal string? RegisteredIconPath(string url) => _catalogIconPaths.TryGetValue(url, out var path) ? path : null;
    public ModCacheStatus? ModCacheStatus { get; private set; }
    public string ModCacheStatusText => ModCacheStatus is { } s ? $"MOD 缓存{(s.CacheHit?"命中":"构建")}：{s.ElapsedMilliseconds:F1} ms / 解表 {s.DbReadCount}" : "尚未建立 MOD 缓存";

    public Task ConfigureProjectModsAsync(string? directory,ProjectInfo? project,bool force=false)
    {
        return Task.Run(() =>
        {
        lock(StateSync)
        {
            _catalogIconPaths.Clear();
            _catalogProjectDir=directory;_catalogProject=project;_catalogView=null;_catalogSnapshot=null;_catalogViewKey="";_nativeWarband=null;
            if(directory is not null && project is not null)
            {
                var loaded=new ProjectModCache().Load(directory,settings.GameDir,project,GetSchema(),force,line=>Log?.Invoke(line));
                _catalogSnapshot=loaded.Snapshot;ModCacheStatus=loaded.Status;
                foreach(var session in _packs.Where(s=>s.IsUnitPack).ToArray()){session.CloseAsync().GetAwaiter().GetResult();_packs.Remove(session);}
                var writable=project.Packs.Select(p=>ProjectStore.FullPath(directory,p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach(var (list,role) in new[]{(project.BaseMods,PackRole.BaseMod),(project.AddonMods,PackRole.AddonMod)})
                    foreach(var path in list.Select(p=>ProjectStore.FullPath(directory,p)).Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists))
                    {
                        if(writable.Contains(path)||!_catalogSnapshot.Sources.Contains(path,StringComparer.OrdinalIgnoreCase)||_packs.Any(s=>string.Equals(s.PackPath,path,StringComparison.OrdinalIgnoreCase)))continue;
                        var reference=new PackSession(null);reference.OpenReference(path,role);_packs.Add(reference);
                    }
            }
            else ModCacheStatus=null;
            RefreshSourceScope();
        }
        });
    }
    public Task RebuildProjectModCacheAsync()=>ConfigureProjectModsAsync(_catalogProjectDir,_catalogProject,true);
    private DbTable? CachedCostTable(string name,string[]? keys,bool modOnly)
    {
        _ = GetUnitCatalog();
        var stamp=_catalogSnapshot!.Fingerprint+"|"+_rev+"|"+_pack?.PackPath;
        if(_cachedCostStamp!=stamp){_costTables.Clear();_cachedCostStamp=stamp;}
        var key=name+"|"+modOnly+"|"+string.Join(',',keys??[]);
        if(_costTables.TryGetValue(key,out var hit))return hit;
        var vanilla=ProjectModCache.GameSources(settings.GameDir).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var winners=new Dictionary<string,(int Order,DbTable Table)>(StringComparer.OrdinalIgnoreCase);var order=0;
        foreach(var source in _catalogSnapshot.Sources)
        {
            foreach(var file in _catalogSnapshot.DecodedTables.Where(t=>t.Pack==source&&t.Name==name))
                winners[file.Path]=(++order,file.Restore(GetSchema()));
        }
        if(modOnly)foreach(var file in _catalogSnapshot.DecodedTables.Where(t=>t.Name==name&&vanilla.Contains(t.Pack)))
            if(winners.TryGetValue(file.Path,out var value)&&!_catalogSnapshot.DecodedTables.Any(t=>t.Path==file.Path&&t.Name==name&&!vanilla.Contains(t.Pack)))winners.Remove(file.Path);
        if(_pack?.Archive is { } current)foreach(var entry in TableFiles.EntriesFor(current,name))winners[entry.Path]=(++order,DbTable.Decode(current.ReadDecoded(entry),name,GetSchema()));
        DbTable? result=null;
        foreach(var item in winners.Values.OrderBy(v=>v.Order))result=keys is null?TableFiles.Merge(result,item.Table):TableFiles.MergeComposite(result,item.Table,keys);
        return _costTables[key]=result;
    }

    public UnitCatalogView GetUnitCatalog(bool checkSources = true)
    {
        lock(StateSync)
        {
            if(_catalogSnapshot is null)throw new InvalidOperationException("请先打开工程以建立统一兵种目录。");
            var fingerprint=checkSources ? ProjectModCache.Fingerprint(settings.GameDir,_catalogProject!.BaseMods.Select(p=>ProjectStore.FullPath(_catalogProjectDir!,p)),
                _catalogProject.AddonMods.Select(p=>ProjectStore.FullPath(_catalogProjectDir!,p)),_catalogProject.MergedAddonMods) : _catalogSnapshot.Fingerprint;
            if(fingerprint!=_catalogSnapshot.Fingerprint)
            {var result=new ProjectModCache().Load(_catalogProjectDir!,settings.GameDir,_catalogProject!,GetSchema(),log:line=>Log?.Invoke(line));_catalogSnapshot=result.Snapshot;ModCacheStatus=result.Status;_catalogView=null;_nativeWarband=null;RefreshSourceScope();}
            var key=(_pack?.PackPath??"")+"|"+_rev+"|"+_catalogSnapshot.Fingerprint;
            if(_catalogView is not null && key==_catalogViewKey)return _catalogView;
            if(_pack?.Archive is not { } pack)
            {
                _catalogViewKey=key;
                return _catalogView=new(new(_catalogSnapshot.Units,StringComparer.OrdinalIgnoreCase),_catalogSnapshot.Factions,new(_catalogSnapshot.Localization,StringComparer.OrdinalIgnoreCase),_catalogSnapshot.IconCandidates,_catalogSnapshot.IconSourceMap);
            }
            var current=new CatalogSnapshot();var service=new UnitCatalogService();service.Read(pack,PackRole.Editable,GetSchema(),current);
            foreach(var target in Edits.FileReplacements.Select(f=>f.Target).Where(UnitCatalogService.IsCardImage))
                if (EffectiveArt(target) is { } data)
                    current.IconSourceMap[target]=new(pack.FilePath,target,"edit:"+Convert.ToHexString(SHA256.HashData(data)),PackRole.Editable);
                else current.IconSourceMap.Remove(target);
            if(current.Files.Count==0 && current.Localization.Count==0 && current.IconSourceMap.Count==0
                && Edits.AddUnitGroup.Count+Edits.RemoveUnitGroup.Count+Edits.AddExclusive.Count+Edits.RemoveExclusive.Count==0)
            { _catalogViewKey=key;return _catalogView=new(new(_catalogSnapshot.Units,StringComparer.OrdinalIgnoreCase),_catalogSnapshot.Factions,new(_catalogSnapshot.Localization,StringComparer.OrdinalIgnoreCase),_catalogSnapshot.IconCandidates,_catalogSnapshot.IconSourceMap); }
            var game=ProjectModCache.GameSources(settings.GameDir).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var bases=_catalogProject!.BaseMods.Select(p=>ProjectStore.FullPath(_catalogProjectDir!,p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var view=service.Compile(_catalogSnapshot,current,Edits,game,bases);
            var vanilla=_catalogSnapshot.Vanilla!;
            UnitCatalogService.MarkChanges(view,new(vanilla.Units,vanilla.Factions,vanilla.Localization,vanilla.IconCandidates,vanilla.IconSourceMap));
            _catalogViewKey=key;return _catalogView=view;
        }
    }
    private bool InRegularCatalog(UnitCatalogEntry unit)
    {
        if(_catalogSnapshot!.Vanilla!.Units.ContainsKey(unit.Key))return true;
        var included=_catalogProject!.BaseMods.Concat(_catalogProject.MergedAddonMods).Select(p=>ProjectStore.FullPath(_catalogProjectDir!,p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return unit.DefinedInPacks.Any(included.Contains)||unit.SourceLayer==UnitSourceLayer.CurrentPack;
    }
    private FactionLibrary CatalogFactions(bool includeReferences)
    {
        var catalog=GetUnitCatalog();var units=catalog.Units.Values.Where(u=>includeReferences||InRegularCatalog(u)).ToArray();
        var byFaction=units.SelectMany(u=>u.Factions.Select(f=>(Faction:f,Unit:u.Key)))
            .ToLookup(x=>x.Faction,x=>x.Unit,StringComparer.OrdinalIgnoreCase);
        var factions=catalog.Factions.Where(f=>includeReferences||IsRegularFaction(f)).Select(f=>new FactionUnits(f.Key,NormRace(f.Race),f.Name,f.Legendary,byFaction[f.Key].Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList())).ToList();
        return new(factions,units.Select(u=>u.Key).Order(StringComparer.OrdinalIgnoreCase).ToList(),units.Where(u=>u.Races.Length==0).Select(u=>u.Key).ToList(),units.ToDictionary(u=>u.Key,u=>u.LandUnit,StringComparer.OrdinalIgnoreCase));
    }
    private bool IsRegularFaction(CatalogFaction faction)
    {
        if(_catalogSnapshot!.Vanilla!.Factions.Any(f=>f.Key.Equals(faction.Key,StringComparison.OrdinalIgnoreCase)))return true;
        var included=_catalogProject!.BaseMods.Concat(_catalogProject.MergedAddonMods).Select(p=>ProjectStore.FullPath(_catalogProjectDir!,p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return faction.SourcePack==_pack?.PackPath || _catalogSnapshot.Files.Any(f=>f.Table=="factions_tables"&&included.Contains(f.Pack)&&f.Rows.Any(r=>UnitCatalogService.Cell(r,"key")==faction.Key));
    }
    public string? ResolveCatalogIconPath(string unit, bool checkSources = true)
    {
        lock(StateSync)
        {
            var catalog=GetUnitCatalog(checkSources);
            foreach(var candidate in catalog.Candidates.GetValueOrDefault(unit,[]))
            foreach(var match in catalog.IconMatches(candidate))
            try
            {
                var hash=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(match.Pack+"|"+match.Inner+"|"+match.Stamp)));
                var path=Path.Combine(ProjectStore.CacheDirOf(_catalogProjectDir!),"icons",hash+".png");
                if(!File.Exists(path))
                {
                    if(match.Stamp.StartsWith("edit:",StringComparison.Ordinal) && _pack?.PackPath==match.Pack)
                        SkinCacheFile.Write(path,EffectiveArt(match.Inner)??throw new FileNotFoundException(match.Inner));
                    else if (Icons.ReadGameBytes(match.Pack,match.Inner) is { } bytes) SkinCacheFile.Write(path,bytes);
                    else continue;
                }
                return path;
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            {
                Log?.Invoke($"兵牌读取失败 {unit} · {Path.GetFileName(match.Pack)} / {match.Inner} · {ex.Message}");
            }
            return null;
        }
    }
    private string? CatalogIconUrl(string key)
    {
        var path=ResolveCatalogIconPath(key,false);if(path is null)return null;
        // 窗口仅传递当前工程已登记的图标地址。独立 MCP 调用仍得到完整的 data URI。
        var url=UseCanvasIconHost ? "http://catalog.local/"+Path.GetFileName(path)
            : "data:image/png;base64,"+Convert.ToBase64String(File.ReadAllBytes(path));
        _catalogIconPaths[url]=path;
        return url;
    }
    // 单包模式不创建工程目录。复用同一分类器，缓存本次会话的目录。
    private (string Key, UnitCatalogView View)? _standalone;
    private UnitCatalogView StandaloneCatalog()
    {
        var game = ProjectModCache.GameSources(settings.GameDir);
        var refs = _packs.Where(s => s.IsUnitPack && s.Archive != null).ToArray();
        var key = string.Join("|", game.Concat(refs.Select(s => s.PackPath)).Append(_pack?.PackPath)
            .Where(File.Exists).Select(p => p + ":" + File.GetLastWriteTimeUtc(p!).Ticks)) + "|" + _rev;
        if (_standalone is { } hit && hit.Key == key) return hit.View;
        var service = new UnitCatalogService();
        var lower = new CatalogSnapshot();
        foreach (var path in game)
        {
            using var pack = PackArchive.Open(path);
            service.Read(pack, PackRole.Editable, GetSchema(), lower, true);
        }
        var vanilla = game.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var original = service.Compile(lower, vanillaPacks: vanilla);
        foreach (var session in refs) service.Read(session.Archive!, PackRole.AddonMod, GetSchema(), lower);
        var current = new CatalogSnapshot();
        if (_pack?.Archive is { } open) service.Read(open, PackRole.Editable, GetSchema(), current);
        var view = service.Compile(lower, current, _pack == null ? null : Edits, vanilla);
        UnitCatalogService.MarkChanges(view, original);
        _standalone = (key, view);
        return view;
    }

    private JsonObject CatalogMetadata(IEnumerable<string> units)
    {
        var meta=new JsonObject();var catalog=_catalogSnapshot is null ? StandaloneCatalog() : GetUnitCatalog(false);
        foreach(var key in units)if(catalog.Units.TryGetValue(key,out var u))meta[key]=new JsonObject {
            ["caste"]=u.Caste,["casteGroup"]=u.CasteGroup,["casteLabel"]=u.CasteLabel,["category"]=u.Category,["tier"]=u.Tier,
            ["cost"]=u.RecruitmentCost,["upkeep"]=u.UpkeepCost,["isMonstrous"]=u.IsMonstrous,["isRoR"]=u.IsRoR,["isCharacter"]=u.IsCharacter,
            ["sourceLayer"]=u.SourceLayer.ToString(),["sourcePack"]=u.SourcePackName,["overriddenFields"]=ToJsonArray(u.OverriddenFields) };
        return meta;
    }
}
