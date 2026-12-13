using WarbandStudio.Ui.Services;
using System.Text.Json;

namespace WarbandStudio.Ui.ViewModels;

/// <summary>
/// 右栏的种族/派系节点：种族为父节点，下面是**传奇派系**（新战役可选的那些），共享军事组与非传奇单位并入种族。
/// 名字用 loc 里的中文名，真实 key 放 <see cref="Tip"/>（鼠标悬浮显示）。
/// </summary>
public sealed class FactionNode
{
    /// <summary>
    /// 取数据用的 key：派系 = 派系 key；种族节点 = "race:亚文化"；「全部兵」= 空。
    /// </summary>
    public string Key { get; init; } = "";

    /// <summary>显示名（中文；loc 查不到时调用方填 key）。</summary>
    public string Display { get; init; } = "";

    /// <summary>悬浮提示（真实 key + 说明）。</summary>
    public string Tip { get; init; } = "";

    public string Race { get; init; } = "";

    public int UnitCount { get; set; }

    /// <summary>「全部兵」那一条</summary>
    public bool IsAll { get; init; }

    /// <summary>真派系（有 key、能点出具体兵表）</summary>
    public bool IsFaction => !IsAll
        && !Key.StartsWith("race:", StringComparison.Ordinal)
        && !Key.StartsWith("generic:", StringComparison.Ordinal);

    /// <summary>小标签（"派"= 派系专属编辑入口）。</summary>
    public string Badge { get; init; } = "";

    public string Label => IsAll
        ? $"全部兵（{UnitCount}）"
        : IsFaction && Badge.Length > 0 ? $"{Display}（{UnitCount}）·{Badge}"
        : $"{Display}（{UnitCount}）";

    public List<FactionNode> Children { get; } = [];

    public override string ToString() => Label;      // 无头验证（UIAutomation）读这个
}

/// <summary>兵种库里的一张牌：Url 给画布用（http://icons.local/…），Icon 给 WPF 用（本地文件路径）。</summary>
public sealed class UnitCard(string key, string? url, string? iconFile, string? name = null, bool inTree = false) : ObservableObject
{
    public string Key { get; } = key;
    public string? Url { get; } = url;
    public string? Icon { get; } = iconFile;

    /// <summary>中文名（loc 里没有就退回 key）</summary>
    public string Name { get; } = string.IsNullOrWhiteSpace(name) ? key : name!;

    public string CasteGroup { get; init; } = "other";
    public string CasteLabel { get; init; } = "其他";
    public int Tier { get; init; }
    public int RecruitmentCost { get; init; }
    public int UpkeepCost { get; init; }
    public bool IsRoR { get; init; }
    public bool IsCharacter { get; init; }
    public bool IsMonstrous { get; init; }
    public UnitSourceLayer SourceLayer { get; init; }
    public string SourcePackName { get; init; } = "";
    public string[] OverriddenFields { get; init; } = [];
    public string TierBadge => Tier > 0 ? $"T{Tier}" : "";
    public string SourceBadge => SourceLayer switch {
        UnitSourceLayer.BaseModified or UnitSourceLayer.AddonModified => "改",
        UnitSourceLayer.BaseAdded => "新", UnitSourceLayer.AddonAdded => "扩",
        UnitSourceLayer.CurrentPack => "本", _ => "" };
    public string SourceBadgeKind => SourceBadge switch {
        "改" => "Gold", "新" => "Blue", "扩" => "Purple", "本" => "Green", _ => "" };
    public string RichToolTip => $"{Name}\n{Key}\n{CasteLabel}  {TierBadge}  招募 {RecruitmentCost}  维护 {UpkeepCost}\n来源 {SourcePackName}"
        + (OverriddenFields.Length == 0 ? "" : $"\n◆ 相对原版已改写：{string.Join("、", OverriddenFields)}");

    internal static UnitCard FromLibrary(JsonElement root, string key, string? url, string? icon, string? name, bool inTree)
    {
        if (!root.TryGetProperty("unitMeta", out var all) || !all.TryGetProperty(key, out var m))
            return new(key, url, icon, name, inTree);
        string Text(string field) => m.GetProperty(field).GetString() ?? "";
        return new(key, url, icon, name, inTree) {
            CasteGroup = Text("casteGroup"), CasteLabel = Text("casteLabel"),
            Tier = m.GetProperty("tier").GetInt32(), RecruitmentCost = m.GetProperty("cost").GetInt32(),
            UpkeepCost = m.GetProperty("upkeep").GetInt32(), IsCharacter = m.GetProperty("isCharacter").GetBoolean(),
            IsRoR = m.GetProperty("isRoR").GetBoolean(), IsMonstrous = m.GetProperty("isMonstrous").GetBoolean(),
            SourceLayer = Enum.Parse<UnitSourceLayer>(Text("sourceLayer")), SourcePackName = Text("sourcePack"),
            OverriddenFields = m.GetProperty("overriddenFields").Deserialize<string[]>() ?? []
        };
    }

    private bool _inTree = inTree;
    public bool InTree { get => _inTree; internal set => Set(ref _inTree, value); }

    public override string ToString() => Name;      // 无头验证读这个
}

/// <summary>
/// 「UI 素材库」里的一条（**本地素材**）：<see cref="File"/> 是本地文件路径（WPF 直接当图用），
/// <see cref="Kind"/> = bg/btn/other（界面按它分组），<see cref="PackPath"/> = 写进包时用的位置。
/// </summary>
public sealed class UiAssetItem(string kind, string name, string file, string url, string packPath, long size, string previewFile = "")
{
    public string Kind { get; } = kind;
    public string Name { get; } = name;
    public string File { get; } = file;
    public string Url { get; } = url;
    public string PackPath { get; } = packPath;
    public long Size { get; } = size;
    /// <summary>预览用**缓存里的副本**（不绑素材库原文件：WPF 的 Image 会把原文件锁住 → 删不掉/改不了名）。</summary>
    public string PreviewFile { get; } = previewFile.Length > 0 ? previewFile : file;
    public string Usage => SizeText;
    public string GroupLabel => Services.Backend.UiKindLabel(Kind);
    public string SizeText => Size >= 1024 ? $"{Size / 1024.0:0.#} KB" : $"{Size} B";
    public string Tip => $"{Name}\n{GroupLabel}　{SizeText}\n写进包时：{PackPath}\n右键：「添加到当前包」/「复制写进包时的路径」/「从素材库移除」";
    public override string ToString() => Name;      // 无头验证读这个
}
