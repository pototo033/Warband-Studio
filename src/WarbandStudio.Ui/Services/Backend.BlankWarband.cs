using System.IO;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;

namespace WarbandStudio.Ui.Services;

public sealed partial class Backend
{
    private const string VanillaTwuiPath="ui/campaign ui/warband_upgrades.twui.xml";
    private byte[] ReadVanillaTwui()
    {
        foreach(var name in new[]{"ui3.pack","ui2.pack","ui.pack"})
        {
            var path=Path.Combine(settings.GameDir??"","data",name);if(!File.Exists(path))continue;
            using var source=PackArchive.Open(path);
            if(source.Find(VanillaTwuiPath) is { } entry)return source.ReadDecoded(entry);
        }
        throw new FileNotFoundException("未在本机游戏 data/ui3.pack、ui2.pack 或 ui.pack 中找到纯净原版 warband_upgrades.twui.xml，请确认游戏目录与文件完整性。");
    }
    public string CreateBlankWarbandPack(string destDir,string? fileName=null,bool includeVanillaTwui=false)
    {
        Directory.CreateDirectory(destDir);
        var name=string.IsNullOrWhiteSpace(fileName)?(string.IsNullOrWhiteSpace(ProjectKey)?"新建原版战帮":ProjectKey+"_warband")+".pack":fileName;
        if(Path.GetFileName(name)!=name || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)throw new ArgumentException("请输入有效的 Pack 文件名。");
        if(!name.EndsWith(".pack",StringComparison.OrdinalIgnoreCase))name+=".pack";
        var path=Path.Combine(destDir,name);if(File.Exists(path))throw new IOException("目标 Pack 已存在，未覆盖："+path);
        var entries=new List<(string,byte[])>();if(includeVanillaTwui)entries.Add((VanillaTwuiPath,ReadVanillaTwui()));
        // CreateNew 占位确保不覆盖；写入仅针对本次新文件，失败清理占位。
        using(var claim=new FileStream(path,FileMode.CreateNew,FileAccess.Write)){}
        try{PackWriter.WriteNew(path,entries);}catch{File.Delete(path);throw;}
        return path;
    }
    public bool HasWarbandUi => _pack?.Archive?.VisibleEntries.Any(e =>
        e.Path.EndsWith("warband_upgrades.twui.xml", StringComparison.OrdinalIgnoreCase)) == true;
    public bool EnsureVanillaTwuiInCurrentPack()
    {
        lock(StateSync)
        {
            if(_pack?.Archive is not { } pack || _pack.IsUnitPack)throw new InvalidOperationException("请先打开可编辑战帮 Pack。");
            if(pack.VisibleEntries.Any(e=>e.Path.EndsWith("warband_upgrades.twui.xml",StringComparison.OrdinalIgnoreCase)))return false;
            var bytes=ReadVanillaTwui();Edits.TableReplacements[VanillaTwuiPath]=bytes;InvalidateCanvas();
            Log?.Invoke("已从本机游戏提取纯净原版 TWUI 到当前待保存编辑，未使用 WUU 模板。");return true;
        }
    }
    private void EnsureVanillaDonorArt(string donor)
    {
        var pack=_pack?.Archive;if(pack is null)return;
        var key=string.IsNullOrWhiteSpace(donor)?WarbandNewTab.PickDonor(pack):donor;if(key is null)return;
        var changed=false;
        foreach(var prefix in new[]{"background_images_","button_upgrade_"})
        {
            var inner=ArtInnerOf(prefix,key);if(pack.Find(inner) is not null)continue;
            foreach(var name in new[]{"ui3.pack","ui2.pack","ui.pack"})
            {
                var path=Path.Combine(settings.GameDir??"","data",name);if(!File.Exists(path))continue;
                using var source=PackArchive.Open(path);
                if(source.Find(inner) is not { } entry)continue;
                Edits.TableReplacements[inner]=source.ReadDecoded(entry);changed=true;break;
            }
        }
        if(changed)InvalidateCanvas();
    }
}
