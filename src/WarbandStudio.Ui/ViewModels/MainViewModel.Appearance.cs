using System.IO;
using WarbandStudio.Ui.Services;

namespace WarbandStudio.Ui.ViewModels;

public sealed partial class MainViewModel
{
    public event Action? AppearanceChanged;

    public bool KeepArtBackup
    {
        get => _backend.Edits.KeepArtBackup;
        set
        {
            if (value == KeepArtBackup || !CanChangeArt) return;
            _backend.SetKeepArtBackup(value);
            Raise();
        }
    }

    private bool CanChangeArt => !_updatePreparing && !IsBusy && _backend.Pack is { IsOpen:true, IsUnitPack:false };
    public string[] AppearanceTabs() => _backend.AppearanceTabs();
    public string AppearanceLabel(string category) => _backend.TabArtLabel(category);
    public Backend.TabArtInfo GetTabArtInfo(string category) => _backend.GetTabArtInfo(category);
    public Backend.PackArt[] PackArtFiles() => _backend.PackArtFiles();

    private bool EnsureEditableWarbandUi()
    {
        if (_backend.HasWarbandUi || Confirm?.Invoke("当前战帮尚无 UI 文件，是否从本机游戏提取纯净原版 warband_upgrades.twui.xml 到本包？（不依赖 WUU）") == true) return true;
        Status = "已取消提取，未修改战帮。";
        return false;
    }

    private bool EditAppearance(Func<string> action, bool needsUi = false)
    {
        if (!CanChangeArt || needsUi && !EnsureEditableWarbandUi()) return false;
        try
        {
            var message = _backend.Edit(() =>
            {
                if (needsUi) _backend.EnsureVanillaTwuiInCurrentPack();
                return action();
            });
            RebuildTree();
            CanvasChanged?.Invoke();
            AppearanceChanged?.Invoke();
            Status = message;
            AutoSaveSoon();
            return true;
        }
        catch (Exception ex)
        {
            Status = "页签外观操作失败：" + ex.Message;
            FileLog.Write(Status, ex);
            return false;
        }
    }

    public bool ApplyTabArt(string category, string source, bool background, bool collect = false)
    {
        var ok = EditAppearance(() =>
        {
            var result = _backend.SetTabArtDirect(category, background ? source : null, background ? null : source);
            return result.Changed == 0 ? "图像内容未变" : $"已更新 {category} 的{(background ? "背景" : "按钮")}，保存后写入 Pack。";
        }, true);
        if (ok && collect && File.Exists(source))
        {
            try { ImportUiAssets([source], background ? "bg" : "btn"); }
            catch (Exception ex) { Status = "换图已暂存，收入素材库失败：" + ex.Message; }
        }
        return ok;
    }

    public bool NormalizeArt(string category) => EditAppearance(() =>
        _backend.CanonicalizeTabArtNames(category) ? $"已安排在保存时规范 {category} 的图名。" : "无需规范图名。", true);

    public bool CleanArt(string[] files) => files.Length > 0 &&
        Confirm?.Invoke($"清理以下 {files.Length} 张闲置图？保存前可用 Ctrl+Z 撤销。\n\n" + string.Join("\n", files.Select(Path.GetFileName))) == true &&
        EditAppearance(() => $"已清理 {_backend.CleanupUnusedTabArtFiles(files)} 张闲置图。");

    public bool DeleteArt(Backend.PackArt item) =>
        Confirm?.Invoke($"从包中删除 {item.Name}？\n{item.Usage}" + (item.Protected ? "\n警告：这会导致正在使用的图片缺失！" : "")) == true &&
        EditAppearance(() => _backend.RemovePackFile(item.Inner));
}
