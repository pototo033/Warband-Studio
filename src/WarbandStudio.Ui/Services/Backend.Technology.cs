using System.IO;
using System.Text.Json;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;

namespace WarbandStudio.Ui.Services;

internal record TechNode(string Id,string Key,string Name,string Description,string Tree,int Tier,int Indent,int X,int Y);
internal record TechTree(List<TechNode> Nodes,List<(string Parent,string Child)> Links);
internal record TechUnit(string Key,string Name,string? ImagePath);
internal record TechSelection(Backend.ReadContext Context,string Route,TechTree Tree,HashSet<string> Selected,HashSet<string> Locked)
{
    public TechUnit[] Before { get; init; } = [];
    public TechUnit[] After { get; init; } = [];
}

public sealed partial class Backend
{
    internal TechTree LoadTechnologyTree()
    {
        using var db=PackArchive.Open(VanillaDbPackPath ?? throw new InvalidOperationException("请先设置游戏目录。"));
        var schema=GetSchema();
        IEnumerable<Dictionary<string,string>> Rows(string table)
        {
            foreach(var entry in TableFiles.EntriesFor(db,table))
            {
                var t=DbTable.Decode(db.ReadDecoded(entry),table,schema);
                foreach(var row in t.Rows)
                    yield return t.Columns.Select((c,i)=>(c.Name,Value:row[i].ToTsv())).ToDictionary(x=>x.Name,x=>x.Value);
            }
        }
        var sets=Rows("technology_node_sets_tables").ToDictionary(r=>r["key"],r=>
            (Loc.Text("factions_screen_name_"+r["faction_key"]) ?? Loc.Text("cultures_subcultures_name_"+r["subculture"])
            ?? Loc.Text("cultures_name_"+r["culture"]) ?? r["culture"])+" · "+r["key"]);
        var tabs=Rows("technology_ui_tabs_to_technology_nodes_junctions_tables").ToLookup(r=>r["node"],r=>r["tab"]);
        var nodes=new List<TechNode>();
        foreach(var r in Rows("technology_nodes_tables"))
        {
            var id=r["key"]; var key=r["technology_key"]; var set=r["technology_node_set"];
            if(key.Length==0) continue;
            int Number(string field)=>int.TryParse(r.GetValueOrDefault(field),out var n)?n:0;
            var name=Loc.Text("technologies_onscreen_name_"+key)??key;
            var desc=string.Join("\n",new[]{Loc.Text("technologies_short_description_"+key),Loc.Text("technologies_long_description_"+key)}
                .Where(s=>!string.IsNullOrWhiteSpace(s)).Distinct());
            foreach(var tab in tabs[id].DefaultIfEmpty(""))
                nodes.Add(new(id,key,name,desc,sets.GetValueOrDefault(set,set)+(tab==""?"":" / "+tab),
                    Number("tier"),Number("indent"),Number("pixel_offset_x"),Number("pixel_offset_y")));
        }
        if(nodes.Count==0) throw new InvalidDataException("原版科技树为空，请检查游戏目录和 db.pack。");
        return new(nodes,Rows("technology_node_links_tables").Where(r=>r["visible_in_ui"] is "true" or "1")
            .Select(r=>(r["parent_key"],r["child_key"])).ToList());
    }

    internal TechSelection ReadTechnology(string route)
    {
        var path=_pack?.PackPath??throw new InvalidOperationException("请先打开战帮包。");
        RequireEditablePack(path);
        using var json=JsonDocument.Parse(BuildWarbandJson());
        var root=json.RootElement;
        var upgrade=root.GetProperty("routeList").EnumerateArray().FirstOrDefault(r=>r.GetProperty("k").GetString()==route);
        if(string.IsNullOrEmpty(route)||upgrade.ValueKind!=JsonValueKind.Object)
            throw new InvalidOperationException("升级路线已变化，请重新选择。");
        var tree=LoadTechnologyTree();
        var selected=new HashSet<string>(); var locked=new HashSet<string>();
        var schema=GetSchema();
        using var view=DuplicateUpgradeArchive.OpenView(path,Edits.TableReplacements,Edits.RemoveFiles);
        void Collect(PackArchive pack,HashSet<string> keys,bool inherited)
        {
            foreach(var entry in TableFiles.EntriesFor(pack,CopyTech))
            {
                if(inherited && view.Find(entry.Path)!=null) continue;
                var t=DbTable.Decode(pack.ReadDecoded(entry),CopyTech,schema);
                foreach(var row in t.RawRows)
                    if(PageCell(t,row,"unit_upgrade")==route) keys.Add(PageCell(t,row,"technology"));
            }
        }
        Collect(view,selected,false);
        foreach(var source in PermissionReferencePacks(path).Prepend(VanillaDbPackPath!).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            using var pack=PackArchive.Open(source);
            Collect(pack,locked,true);
        }
        // Use the same projected route as the canvas, including any pending direction swap.
        TechUnit[] Side(string end)
        {
            var groupKey=upgrade.GetProperty(end).GetString()!;
            var group=root.GetProperty("groups").EnumerateArray()
                .FirstOrDefault(g=>g.GetProperty("unit_group").GetString()==groupKey);
            if(group.ValueKind!=JsonValueKind.Object || group.GetProperty("units").GetArrayLength()==0)
                return [new(groupKey,groupKey,null)];
            return group.GetProperty("units").EnumerateArray().Select(unit=>
            {
                var key=unit.GetString()!;
                string? Lookup(string field)=>root.TryGetProperty(field,out var map) && map.TryGetProperty(key,out var value)
                    ? value.GetString():null;
                return new TechUnit(key,Lookup("names")??key,LocalIconPath(Lookup("icons")));
            }).ToArray();
        }
        return new(CaptureReadContext(),route,tree,selected,locked){Before=Side("b"),After=Side("t")};
    }

    internal bool SetTechnology(TechSelection state,HashSet<string> wanted)=>Edit(()=>
    {
        if(!IsCurrent(state.Context)) throw new InvalidOperationException("当前包已变化，请重新选择升级。");
        if(state.Selected.SetEquals(wanted)) return false;
        var add=wanted.Except(state.Selected).ToHashSet();
        if(add.Overlaps(state.Locked)||add.Except(state.Tree.Nodes.Select(n=>n.Key)).Any())
            throw new InvalidDataException("不能添加重复或未知科技。");
        var schema=GetSchema();
        using var view=DuplicateUpgradeArchive.OpenView(_pack!.PackPath!,Edits.TableReplacements,Edits.RemoveFiles);
        const string target="db/"+CopyTech+"/studio_tech_requirements";
        DbTable? owned=null;
        foreach(var entry in TableFiles.EntriesFor(view,CopyTech))
        {
            var t=DbTable.Decode(view.ReadDecoded(entry),CopyTech,schema);
            var removed=t.RawRows.RemoveAll(row=>PageCell(t,row,"unit_upgrade")==state.Route&&!wanted.Contains(PageCell(t,row,"technology")));
            if(entry.Path.Equals(target,StringComparison.OrdinalIgnoreCase)) owned=t;
            if(removed>0) Edits.TableReplacements[entry.Path]=PageBytes(t,t.RawRows);
        }
        if(add.Count>0)
        {
            var def=owned?.Definition??schema.DefinitionsFor(CopyTech).MaxBy(d=>d.Version)!;
            owned??=new DbTable{TableName=CopyTech,Version=def.Version,Guid=Guid.NewGuid().ToString(),
                Definition=def,Columns=Schema.ProcessedColumns(def),Rows=[],RawRows=[]};
            foreach(var key in add.Order())
                owned.RawRows.Add(def.Fields.Select(f=>DbValue.OfStr(f.Name switch {
                    "unit_upgrade"=>state.Route,"technology"=>key,_=>throw new InvalidDataException("未知科技限制字段 "+f.Name)})).ToArray());
            Edits.RemoveFiles.RemoveAll(p=>p.Equals(target,StringComparison.OrdinalIgnoreCase));
            Edits.TableReplacements[target]=PageBytes(owned,owned.RawRows);
        }
        return true;
    });
}
