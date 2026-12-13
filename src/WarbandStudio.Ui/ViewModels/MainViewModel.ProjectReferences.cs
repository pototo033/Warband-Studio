using System.IO;
using WarbandStudio.Pack;

namespace WarbandStudio.Ui.ViewModels;

public sealed partial class MainViewModel
{
    private int _projectReferencesSuspended;

    private void RememberProjectReference(string path, bool loaded)
    {
        if (_projectReferencesSuspended > 0 || _updatePreparing || _project is null || _projectDir.Length == 0) return;
        var previous = _project.ReferencePacks.ToList();
        var changed = loaded ? ProjectStore.AddReferencePack(_project, _projectDir, path)
            : ProjectStore.RemoveReferencePack(_project, _projectDir, path);
        if (!changed) return;
        try
        {
            ProjectStore.Save(_projectDir, _project);
            Services.FileLog.Write($"工程参考 mod：{(loaded ? "记住" : "取消记忆")} {path}；工程 {_projectDir}");
        }
        catch (Exception ex)
        {
            _project.ReferencePacks = previous;
            Status = "参考 mod 路径记录失败：" + ex.Message;
            Services.FileLog.Write("工程参考 mod 路径记录失败：" + path, ex);
        }
    }

    private async Task<string> RestoreProjectReferencesAsync()
    {
        if (_project is null) return "";
        await _backend.ConfigureProjectModsAsync(_projectDir,_project);
        Raise(nameof(ModCacheStatusText));
        var saved=_project.BaseMods.Concat(_project.AddonMods).Select(p=>ProjectStore.FullPath(_projectDir,p)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var failures=saved.Where(p=>!_backend.Packs.Any(s=>s.IsUnitPack && string.Equals(s.PackPath,p,StringComparison.OrdinalIgnoreCase))).ToArray();
        RefreshMods();
        if(saved.Length==0)return "";
        return $"；自动加载 {saved.Length-failures.Length} 个参考 mod"+(failures.Length==0?"":$"，{failures.Length} 个未加载（路径记录保留）："+string.Join("；",failures));
    }

    public async Task UnloadReferenceModAsync(ModItem mod)
    {
        if (IsBusy) return;
        var session = _backend.Packs.FirstOrDefault(pack => pack.IsUnitPack && string.Equals(pack.PackPath, mod.Key, StringComparison.OrdinalIgnoreCase));
        if (session is null) return;
        IsBusy = true;
        try
        {
            await _backend.CloseSessionAsync(session);
            _modRaceFilters.Remove(mod.Key);
            RefreshMods();
            RefreshPooledResources();
            RefreshLibrarySoon();
            PackOpened?.Invoke();
            Status = $"已卸载参考 mod：{session.DisplayName}" + (HasProject ? "，本工程下次不再自动加载" : "");
        }
        finally { IsBusy = false; }
    }
}
