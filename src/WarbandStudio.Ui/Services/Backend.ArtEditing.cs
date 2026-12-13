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

    public enum ArtState { Missing, Vanilla, InPack, Pending }
    public sealed record ArtSlot(string Inner, string Standard, string? PreviewFile, ArtState State)
    {
        public string Name => Path.GetFileName(Inner);
        public bool Legacy => !Inner.Equals(Standard, StringComparison.OrdinalIgnoreCase);
        public string Badge => State switch { ArtState.Pending => "待保存", ArtState.InPack => "本包", ArtState.Vanilla => "原版", _ => "缺失" };
    }
    public sealed record TabArtInfo(string Category, ArtSlot Background, ArtSlot Button, bool Scheduled)
    {
        public bool NeedsCanonicalize => !Scheduled && (Background.Legacy || Button.Legacy);
    }
    public sealed record TabArtApplyResult(string Category, int Changed);
    public sealed record PackArt(string Inner, string[] Owners, bool Background, bool Protected, Func<string?> Preview)
    {
        public string Name => Path.GetFileName(Inner);
        public string? PreviewFile => Preview();
        public string Usage => Owners.Length > 0 ? "在用: " + string.Join("、", Owners) : Protected ? "界面引用" : "闲置";
    }

    private static readonly StringComparer ArtComparer = StringComparer.OrdinalIgnoreCase;
    private static bool SkinPng(string path) => path.StartsWith(TwuiTabs.SkinDir, StringComparison.OrdinalIgnoreCase)
        && path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
    private bool RemovedArt(string path) => Edits.RemoveFiles.Any(x => ArtComparer.Equals(PendingFileSources.Normalize(x), path));
    private bool PendingArt(string path) => Edits.FileReplacements.Any(x => ArtComparer.Equals(PendingFileSources.Normalize(x.Target), path));

    public string TabArtLabel(string key)
    {
        var name = Loc.Text("unit_upgrade_group_ui_categories_onscreen_name_" + PackSideKey(key))
            ?? Loc.Text("unit_upgrade_group_ui_categories_name_" + PackSideKey(key));
        return string.IsNullOrWhiteSpace(name) ? key : $"{key} · {name}";
    }

    private string CurrentArtCategory(string key)
    {
        foreach (var (oldKey, newKey) in Edits.TabRenames)
            if (ArtComparer.Equals(oldKey, key)) key = newKey;
        return key;
    }

    public string[] AppearanceTabs()
    {
        lock (StateSync)
            return _pack?.Archive == null || _pack.IsUnitPack ? [] : AppearanceTabs(TabKeys());
    }

    private string[] AppearanceTabs(IEnumerable<string> source)
    {
        var keys = source.Concat(Edits.OpenedTabs).Concat(Edits.NewTabs.Select(x => x.Key))
            .Where(x => !string.IsNullOrWhiteSpace(x)).Select(CurrentArtCategory).Distinct(ArtComparer).ToArray();
        return keys.Length == 0 && !HasWarbandUi ? TabArtMap().Keys.ToArray() : keys;
    }

    private void CheckArtTab(string category)
    {
        if (!AppearanceTabs().Contains(category, ArtComparer)) throw new InvalidOperationException("找不到目标页签，请重新选择。");
        if (!HasWarbandUi) throw new InvalidOperationException("请先确认提取原版 TWUI。");
    }

    public TabArtInfo GetTabArtInfo(string category)
    {
        lock (StateSync)
        {
            if (_pack?.Archive is not { } pack) throw new InvalidOperationException("请先打开一个战帮 Pack");
            var skins = Skins(pack, _pack.PackPath);
            var scheduled = Edits.TabRenames.Any(x => ArtComparer.Equals(x.New, category));
            ArtSlot Slot(bool bg)
            {
                var path = TabArtPathOf(category, bg);
                var standard = TwuiTabs.SkinDir + TwuiTabs.ConventionName(bg ? "background_images_" : "button_upgrade_", category);
                var name = Path.GetFileName(path);
                var file = !RemovedArt(path) && skins.ExtractForPage(path, name) != null ? Path.Combine(skins.CacheDir, name) : null;
                var state = file == null ? ArtState.Missing :
                    PendingArt(path) || Edits.NewTabs.Any(x => ArtComparer.Equals(x.Key, category)) ||
                    Edits.TableReplacements.ContainsKey(path) || scheduled && !ArtComparer.Equals(path, standard) ? ArtState.Pending :
                    pack.Find(path) != null ? ArtState.InPack : ArtState.Vanilla;
                return new(path, standard, file, state);
            }
            return new(category, Slot(true), Slot(false), scheduled);
        }
    }

    // Keep the original TWUI targets until export. The amender moves the final bytes
    // after applying replacements, even if the user changes a slot again after rename.
    private Dictionary<string, List<string>> ArtOwners()
    {
        var map = new Dictionary<string, List<string>>(ArtComparer);
        foreach (var key in AppearanceTabs())
            foreach (var bg in new[] { true, false })
            {
                var path = TabArtPathOf(key, bg);
                if (!map.TryGetValue(path, out var owners)) map[path] = owners = [];
                if (!owners.Contains(key, ArtComparer)) owners.Add(key);
            }
        return map;
    }

    public PackArt[] PackArtFiles()
    {
        lock (StateSync)
        {
            if (_pack?.Archive is not { } pack || _pack.IsUnitPack) return [];
            var owners = ArtOwners();
            var skins = Skins(pack, _pack.PackPath);
            var xml = PendingFileSources.Normalize(TwuiText() ?? "");
            var files = pack.VisibleEntries.Select(e => e.Path).Concat(Edits.FileReplacements.Select(x => x.Target))
                .Concat(Edits.NewTabs.SelectMany(t => new[] { TabArtPathOf(t.Key,true), TabArtPathOf(t.Key,false) }))
                .Select(PendingFileSources.Normalize).Where(x => SkinPng(x) && !RemovedArt(x)).Distinct(ArtComparer).Order(ArtComparer);
            return files.Select(path =>
            {
                var name = Path.GetFileName(path);
                var users = owners.GetValueOrDefault(path) ?? [];
                // Non-tab framework images and dependent replacements must also survive cleanup.
                var reserved = users.Count > 0 || xml.Contains(path, StringComparison.OrdinalIgnoreCase)
                    || Edits.FileReplacements.Any(x => ArtComparer.Equals(x.Source, path) && !ArtComparer.Equals(x.Target, path));
                bool bg = users.Count > 0 ? users.Any(k => ArtComparer.Equals(TabArtPathOf(k,true), path))
                    : name.StartsWith("background_images_", StringComparison.OrdinalIgnoreCase);
                return new PackArt(path, users.ToArray(), bg, reserved, () =>
                    skins.ExtractForPage(path, name) == null ? null : Path.Combine(skins.CacheDir, name));
            }).ToArray();
        }
    }

    public string[] FindUnusedTabArtFiles() => PackArtFiles().Where(x => !x.Protected).Select(x => x.Inner).ToArray();
    public int CleanupUnusedTabArtFiles(IEnumerable<string> paths) => Edit(() =>
    {
        var unused = FindUnusedTabArtFiles().Intersect(paths, ArtComparer).ToArray();
        foreach (var path in unused)
        {
            Edits.FileReplacements.RemoveAll(x => ArtComparer.Equals(PendingFileSources.Normalize(x.Target), path));
            Edits.TableReplacements.Remove(path);
            if (_pack?.Archive?.Find(path) != null) Edits.RemoveFiles.Add(path);
        }
        return unused.Length;
    });

    public bool SetKeepArtBackup(bool value) => Edit(() => Edits.KeepArtBackup = value);

    public bool CanonicalizeTabArtNames(string category) => Edit(() =>
    {
        CheckArtTab(category);
        var info = GetTabArtInfo(category);
        if (!info.NeedsCanonicalize) return false;
        var owners = ArtOwners();
        foreach (var slot in new[] { info.Background, info.Button }.Where(s => s.Legacy))
        {
            if (owners[slot.Inner].Count > 1 || owners.ContainsKey(slot.Standard))
                throw new InvalidOperationException($"{slot.Name} 或规范名与其他页签共用，已取消规范图名。");
            if (slot.State is ArtState.Missing or ArtState.Vanilla)
                throw new InvalidOperationException($"{slot.Name} 不在本包内，请先换图再规范图名。");
        }
        Edits.TabRenames.Add((category, category));
        return true;
    });

    public TabArtApplyResult SetTabArtDirect(string category, string? bgSource, string? btnSource, bool canonicalizeNames = false)
        => Edit(() =>
    {
        CheckArtTab(category);
        var owners = ArtOwners();
        var writes = new List<(string Path, byte[] Bytes)>();
        foreach (var (bg, source) in new[] { (true, bgSource), (false, btnSource) })
        {
            if (source == null) continue;
            var path = TabArtPathOf(category, bg);
            var inner = PendingFileSources.Normalize(source);
            byte[]? bytes = File.Exists(source) ? File.ReadAllBytes(source) :
                SkinPng(inner) && !RemovedArt(inner) ? EffectiveArt(inner) : null;
            if (bytes == null && SkinPng(inner) && !RemovedArt(inner) && Edits.NewTabs.Count > 0)
            {
                var file = PackArtFiles().FirstOrDefault(x => ArtComparer.Equals(x.Inner,inner))?.PreviewFile;
                if (file != null) bytes = File.ReadAllBytes(file);
            }
            if (bytes == null || bytes.Length <= 8 || !bytes.AsSpan(0,8).SequenceEqual(new byte[] { 137,80,78,71,13,10,26,10 }))
                throw new InvalidDataException($"无法读取有效 PNG，请检查文件内容和路径：{Path.GetFileName(source)}");
            if (!RemovedArt(path) && EffectiveArt(path) is { } old && old.AsSpan().SequenceEqual(bytes)) continue;
            if (owners[path].Count > 1) throw new InvalidOperationException($"该图由 {string.Join("、",owners[path])} 共用，已停止以保护其他页签。");
            writes.Add((path, bytes));
        }
        foreach (var (path, bytes) in writes)
        {
            Edits.RemoveFiles.RemoveAll(x => ArtComparer.Equals(PendingFileSources.Normalize(x),path));
            Edits.FileReplacements.RemoveAll(x => ArtComparer.Equals(PendingFileSources.Normalize(x.Target),path));
            if (EffectiveArt(path) is not { } original || !original.AsSpan().SequenceEqual(bytes))
                Edits.FileReplacements.Add((path, PreserveArt(bytes)));
        }
        if (writes.Count > 0) { InvalidateCanvas(); RestagePendingArt(); }
        if (canonicalizeNames) CanonicalizeTabArtNames(category);
        return new TabArtApplyResult(category, writes.Count);
    });
}
