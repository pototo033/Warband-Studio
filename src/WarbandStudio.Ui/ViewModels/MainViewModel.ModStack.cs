using System.IO;
using WarbandStudio.Pack;

namespace WarbandStudio.Ui.ViewModels;

/// <summary>M1 只提供强类型入口，M2 可直接绑定，保持现有界面与教程不变。</summary>
public sealed partial class MainViewModel
{
    public string ModCacheStatusText => _backend.ModCacheStatusText;
    public IReadOnlyList<string> BaseMods => _project?.BaseMods ?? [];
    public IReadOnlyList<string> AddonMods => _project?.AddonMods ?? [];
    public IReadOnlyList<string> MergedAddonMods => _project?.MergedAddonMods ?? [];
    public string ArmoryDockMode => _project?.ArmoryDockMode ?? "Bottom";
    private async Task<bool> ChangeModStackAsync(Action<ProjectInfo> edit,bool force=false,string[]? added=null)
    {
        if(_project is null || _projectDir.Length==0){Status="先打开工程";return false;}
        if(IsOpening) return false;
        IsOpening=true;
        try
        {
            Status="正在更新 MOD 栈与兵牌…";
            edit(_project);ProjectStore.Save(_projectDir,_project);
            await _backend.ConfigureProjectModsAsync(_projectDir,_project,force);
            Raise(nameof(BaseMods));Raise(nameof(AddonMods));Raise(nameof(MergedAddonMods));Raise(nameof(ArmoryDockMode));Raise(nameof(ModCacheStatusText));
            var select=added?.Select(p=>ProjectStore.FullPath(_projectDir,p)).FirstOrDefault(p=>_backend.ModUnitTables(p).Count>0);
            await RefreshModViewsAsync(select);
            Status=ModCacheStatusText;return true;
        }
        catch(Exception ex){Status="MOD 栈更新失败："+ex.Message;return false;}
        finally { IsOpening=false; }
    }
    public Task<bool> AddModsAsync(string[] paths, bool basis) => ChangeModStackAsync(project =>
    {
        foreach (var path in paths) ValidateModPath(path);
        foreach (var path in paths)
            if (basis) ProjectStore.AddBaseMod(project, _projectDir, path);
            else ProjectStore.AddAddonMod(project, _projectDir, path);
    },added:basis?null:paths);
    public Task<bool> AddBaseModAsync(string path) => AddModsAsync([path], true);
    public Task<bool> RemoveBaseModAsync(string path)=>ChangeModStackAsync(p=>ProjectStore.RemoveBaseMod(p,_projectDir,path));
    public Task<bool> MoveBaseModAsync(string path,int index)=>ChangeModStackAsync(p=>ProjectStore.MoveBaseMod(p,_projectDir,path,index));
    public Task<bool> AddAddonModAsync(string path) => AddModsAsync([path], false);
    public Task<bool> RemoveAddonModAsync(string path)=>ChangeModStackAsync(p=>ProjectStore.RemoveAddonMod(p,_projectDir,path));
    public Task<bool> MoveAddonModAsync(string path,int index)=>ChangeModStackAsync(p=>ProjectStore.MoveAddonMod(p,_projectDir,path,index));
    public Task<bool> SetAddonMergedAsync(string path,bool merged)=>ChangeModStackAsync(p=>ProjectStore.SetAddonMerged(p,_projectDir,path,merged));
    public Task<bool> RebuildModCacheAsync()=>ChangeModStackAsync(_=>{},true);
    // 切换视图只保存偏好，避免重开引用包和刷新画布。
    public Task<bool> SetArmoryDockModeAsync(string mode)
    {
        if (_project is null || mode is not ("Bottom" or "Right" or "Floating")) return Task.FromResult(false);
        var old = _project.ArmoryDockMode;
        try
        {
            _project.ArmoryDockMode = mode;
            ProjectStore.Save(_projectDir, _project);
            Raise(nameof(ArmoryDockMode));
            return Task.FromResult(true);
        }
        catch (Exception ex)
        {
            _project.ArmoryDockMode = old;
            Status = "停靠位置保存失败：" + ex.Message;
            return Task.FromResult(false);
        }
    }
    private void ValidateModPath(string path)
    {
        var full=ProjectStore.FullPath(_projectDir,path);
        if(_project!.Packs.Any(p=>ProjectStore.FullPath(_projectDir,p).Equals(full,StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("可编辑包不能同时作为基底或扩展 MOD。");
        using var check=WarbandStudio.Packfile.PackArchive.Open(full);
    }
    public async Task<bool> CreateWarbandAsync(string fileName, WarbandStart mode)
    {
        if (mode != WarbandStart.Template) return await CreateBlankWarbandPackAsync(fileName, mode == WarbandStart.VanillaUi);
        if (_project is null) { Status = "请先打开工程"; return false; }
        try
        {
            var dir = ProjectStore.PackDirOf(_projectDir, _project);
            if (string.IsNullOrWhiteSpace(fileName) || Path.GetFileName(fileName) != fileName
                || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new ArgumentException("Pack 文件名无效");
            if (!fileName.EndsWith(".pack", StringComparison.OrdinalIgnoreCase)) fileName += ".pack";
            if (File.Exists(Path.Combine(dir, fileName))) throw new IOException("同名文件已存在，请换一个名称");
            var path = _backend.BuildWuuTemplatePack(dir, fileName);
            if (path == null) throw new IOException("请检查内置 WUU / WUF 模板");
            return await ImportPackToProjectAsync(path);
        }
        catch (Exception ex) { Status = "创建模板战帮失败：" + ex.Message; return false; }
    }

    public async Task<bool> CreateBlankWarbandPackAsync(string? fileName=null,bool includeVanillaTwui=false)
    {
        if(_project is null){Status="先打开工程";return false;}
        try {var path=_backend.CreateBlankWarbandPack(ProjectStore.PackDirOf(_projectDir,_project),fileName,includeVanillaTwui);return await ImportPackToProjectAsync(path);}
        catch(Exception ex){Status="创建原版战帮失败："+ex.Message;return false;}
    }
}

public enum WarbandStart { Vanilla, VanillaUi, Template }
