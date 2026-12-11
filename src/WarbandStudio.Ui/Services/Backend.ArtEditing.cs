using System.IO;
using System.Security.Cryptography;
using WarbandStudio.Pack;

namespace WarbandStudio.Ui.Services;

public sealed partial class Backend
{
    // 独立于素材库和可重建预览，内容寻址快照可供撤销、工程恢复和保存继续读取。
    private static string PreserveArt(byte[] bytes)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WarbandStudio", "pending-art", Convert.ToHexString(SHA256.HashData(bytes)) + ".png");
        SkinCacheFile.Write(path, bytes);
        return path;
    }

    private string? PreserveLocalArt(string? source) => !string.IsNullOrWhiteSpace(source) && File.Exists(source)
        ? PreserveArt(File.ReadAllBytes(source)) : source;

    private byte[]? EffectiveArt(string path)
    {
        if (_pack?.PackPath is not { } packPath) return null;
        using var original = DuplicateUpgradeArchive.OpenView(packPath, Edits.TableReplacements);
        return new PendingFileSources(original, Edits.FileReplacements).Read(path);
    }

    private void SynchronizePendingArt(SkinAssets skins)
    {
        if (_pack?.PackPath is not { } path) return;
        var images = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        if (Edits.NewTabs.Count == 0 && Edits.FileReplacements.Count == 0)
        { skins.SynchronizeStaged(images); return; }
        using var original = DuplicateUpgradeArchive.OpenView(path, Edits.TableReplacements);
        var resolver = new PendingFileSources(original, Edits.FileReplacements);
        foreach (var (key, donor, bg, btn) in Edits.NewTabs)
            foreach (var (prefix, selected) in new[] { ("background_images_", bg), ("button_upgrade_", btn) })
            {
                var target = TwuiTabs.SkinDir + TwuiTabs.ConventionName(prefix, key);
                var useDonor = string.IsNullOrWhiteSpace(donor) ? WarbandNewTab.PickDonor(original) ?? "" : donor;
                var source = string.IsNullOrWhiteSpace(selected) ? ArtInnerOf(prefix, useDonor) : selected;
                if (resolver.Read(source) is { } bytes) images[Path.GetFileName(target)] = bytes;
            }
        foreach (var target in Edits.FileReplacements.Select(x => x.Target).Distinct(StringComparer.OrdinalIgnoreCase))
            if (target.StartsWith(TwuiTabs.SkinDir, StringComparison.OrdinalIgnoreCase))
            {
                var bytes = resolver.Read(target) ?? throw new InvalidDataException("换图来源不存在：" + target);
                images[Path.GetFileName(target)] = bytes;
                images["art_" + Path.GetFileName(target)] = bytes;
            }
        skins.SynchronizeStaged(images);
    }
}
