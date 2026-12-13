using WarbandStudio.Packfile;
using WarbandStudio.Rpfm;

namespace WarbandStudio.Pack;

/// <summary>
/// 一次编辑会话打开的 pack。
/// **读**走原生格式层（<see cref="PackArchive"/>：毫秒级、内存里、不起进程）；
/// **写**暂时还走随包的 rpfm_cli（原生写回是下一步 M6）。
/// </summary>
public enum PackRole { Editable, BaseMod, AddonMod }

public sealed class PackSession(RpfmCli? cli)
{
    private readonly RpfmCli? _cli = cli;
    private PackArchive? _archive;
    private List<RFileInfo> _files = [];

    public string? PackPath { get; private set; }
    public string? ProjectDirectory { get; set; }
    public string? ProjectKey { get; set; }

    /// <summary>文件树里这棵树的根名（默认文件名；原版那棵叫「原版战帮升级」）。</summary>
    public string DisplayName { get; set; } = "";
    /// <summary>
    /// "兵种包"（加载为兵种 mod）：只当**参考包**用 —— 它的 main_units / land_units / unit_variants / loc
    /// 会被并进图标与中文名的候选链、并出现在「mod 兵种」页；但它不当"当前包"（不占画布、不进战帮树、可读不可写）。
    /// </summary>
    public PackRole Role { get; set; } = PackRole.Editable;
    public bool IsUnitPack { get => Role != PackRole.Editable; set => Role = value ? (Role == PackRole.Editable ? PackRole.AddonMod : Role) : PackRole.Editable; }
    private bool _lazyReference;
    public void OpenReference(string path, PackRole role)
    { PackPath = Path.GetFullPath(path); Role = role; _lazyReference = true; Info = new ContainerInfo { FilePath = PackPath, FileName = Path.GetFileName(path) }; DisplayName = Info.FileName; }

    /// <summary>
    /// 战帮相关的表（用户给的清单 + 教程里的 Effect 连接表）。
    /// 用于战帮内容处理；文件树显示全部 DB，不受此清单限制。
    /// </summary>
    public static readonly string[] WarbandTables =
    [
        // 兵组与升级路线
        "unit_upgrade_groups_tables",
        "unit_to_unit_group_junctions_tables",
        "unit_upgrade_to_unit_groups_tables",
        "unit_upgrade_to_building_level_requirements_tables",
        "unit_upgrade_to_tech_requirements_tables",
        // 界面：分类 / 位置 / 连接线
        "unit_upgrade_group_ui_categories_tables",
        "unit_upgrade_group_ui_infos_tables",
        "unit_upgrade_group_ui_links_tables",
        // 成本与派系接入
        "resource_costs_tables",
        "resource_cost_pooled_resource_junctions_tables",
        "campaign_features_tables",
        "ui_features_to_cultures_tables",
        "units_to_groupings_military_permissions_tables",
        "units_to_exclusive_faction_permissions_tables",
        // Effect 影响升级路线
        "effect_bonus_value_unit_upgrade_to_unit_group_junctions_tables",
        "campaign_bonus_value_ids_unit_upgrade_to_unit_groups_tables",
        // 注意：main_units / land_units / unit_variants / factions 不在这里 —— 它们归"右下兵种库"实时读取
    ];

    /// <summary>显示全部 DB 文件，以及战帮/战役 UI 文件；不再按文件名前缀过滤。</summary>
    public static bool IsWarbandFile(string innerPath)
    {
        var p = innerPath.Replace('\\', '/');
        if (p.StartsWith("db/", StringComparison.OrdinalIgnoreCase))
        {
            // 作者文件和 zzzz_studio_* 都是实际数据，不能再按旧的 studio_ 前缀隐藏。
            return p.Split('/').Length >= 3;
        }
        if (p.StartsWith("ui/", StringComparison.OrdinalIgnoreCase))
            return p.Contains("warband_upgrades", StringComparison.OrdinalIgnoreCase)
                || p.Contains("campaign ui/", StringComparison.OrdinalIgnoreCase);
        return false;
    }
    public ContainerInfo? Info { get; private set; }
    public IReadOnlyList<RFileInfo> Files => _files;
    public bool IsOpen => _archive is not null || _lazyReference;
    public IReadOnlyList<string> CompatibilityRecoveryNotes { get; private set; } = [];

    /// <summary>原生打开的包（读表用）。</summary>
    public PackArchive? Archive => _archive ?? (_lazyReference && PackPath is not null ? _archive = DuplicateUpgradeArchive.OpenView(PackPath) : null);
    private Dictionary<string, byte[]>? _pendingTables;
    private HashSet<string>? _pendingRemovals;
    public bool SetPendingTables(IReadOnlyDictionary<string, byte[]> tables, IEnumerable<string>? removed = null)
    {
        if (PackPath is null) return false;
        var removals = new HashSet<string>(removed ?? [], StringComparer.OrdinalIgnoreCase);
        // 编辑集可在同一字典内换表；比较上次条目的字节对象，不能只比较字典本身。
        if (_pendingTables is not null && _pendingTables.Count == tables.Count &&
            tables.All(p => _pendingTables.TryGetValue(p.Key, out var bytes) && ReferenceEquals(bytes, p.Value)) &&
            _pendingRemovals?.SetEquals(removals) == true) return false;
        var view = DuplicateUpgradeArchive.OpenView(PackPath, tables, removals);
        _archive?.Dispose();
        _archive = view;
        _pendingTables = new(tables, StringComparer.OrdinalIgnoreCase);
        _pendingRemovals = removals;
        _files = view.VisibleEntries.Where(e => IsWarbandFile(e.Path)).Select(e => new RFileInfo
        {
            Path = e.Path, ContainerName = Info!.FileName, FileType = GuessFileType(e.Path),
        }).ToList();
        return true;
    }

    /// <summary>打开一个 .pack：原生读一遍索引（加密包/老格式会抛出不支持）。</summary>
    public Task OpenAsync(string packPath, CancellationToken ct = default)
    {
        Close();
        var recoveryNotes = new List<string>();
        var archive = DuplicateUpgradeArchive.OpenView(packPath, recoveryNotes: recoveryNotes);
        CompatibilityRecoveryNotes = recoveryNotes;
        _archive = archive;
        PackPath = packPath;
        Info = new ContainerInfo { FileName = Path.GetFileName(packPath), FilePath = packPath };
        if (DisplayName.Length == 0) DisplayName = Path.GetFileName(packPath);
        _files = archive.VisibleEntries
            .Where(e => IsWarbandFile(e.Path))
            .Select(e => new RFileInfo
            {
                Path = e.Path,
                ContainerName = Info.FileName,
                Timestamp = e.Timestamp == 0 ? null : e.Timestamp,
                FileType = GuessFileType(e.Path),
            })
            .ToList();
        return Task.CompletedTask;
    }

    public Task CloseAsync(CancellationToken ct = default)
    {
        Close();
        return Task.CompletedTask;
    }

    private void Close()
    {
        _lazyReference = false;
        _pendingTables = null;
        _pendingRemovals = null;
        CompatibilityRecoveryNotes = [];
        _archive?.Dispose();
        _archive = null;
        PackPath = null;
        Info = null;
        _files = [];
    }

    /// <summary>原生解一张 DB 表（包内路径形如 db/xxx_tables/data__）。</summary>
    public DbTable ReadTable(string innerPath, Schema schema)
    {
        var archive = _archive ?? throw new InvalidOperationException("还没打开 pack。");
        var entry = archive.Find(innerPath) ?? throw new FileNotFoundException("包里没有：" + innerPath);
        var bytes = archive.ReadDecoded(entry);
        return DbTable.Decode(bytes, TableNameOf(innerPath), schema);
    }

    /// <summary>从包内路径取表名：db/&lt;表名&gt;/…</summary>
    public static string TableNameOf(string innerPath)
    {
        var parts = innerPath.Replace('\\', '/').Split('/');
        return parts.Length > 1 ? parts[1] : throw new InvalidDataException("看不出这是哪张表：" + innerPath);
    }

    /// <summary>是不是一张 DB 表（决定能不能用表视图打开）。</summary>
    public static bool IsDbTable(string innerPath)
    {
        var p = innerPath.Replace('\\', '/');
        return p.StartsWith("db/", StringComparison.OrdinalIgnoreCase)
               && (p.EndsWith("/data__", StringComparison.OrdinalIgnoreCase) || !p.Contains('.'));
    }

    /// <summary>把磁盘上的目录/文件加回包（写回仍走 rpfm_cli：TSV 按 schema 编译成二进制表）。</summary>
    public async Task AddAsync(string sourcePath, string destInPack, CancellationToken ct = default)
    {
        var pack = PackPath ?? throw new InvalidOperationException("还没打开 pack。");
        if (_cli is null) throw new InvalidOperationException("写回需要 rpfm_cli 引擎，但它没就绪。");
        var r = await _cli.AddAsync(pack, sourcePath, destInPack, tsvToBinary: true, ct);
        if (!r.Ok) throw new RpfmException("写回失败：" + r.All);
    }

    /// <summary>用 rpfm_cli 把一个包内目录导出到磁盘（写回流程的中间步骤用）。</summary>
    public async Task ExtractAsync(string inPackFolder, string destDir, CancellationToken ct = default)
    {
        var pack = PackPath ?? throw new InvalidOperationException("还没打开 pack。");
        if (_cli is null) throw new InvalidOperationException("导出需要 rpfm_cli 引擎，但它没就绪。");
        var r = await _cli.ExtractFolderAsync(pack, inPackFolder, destDir, asTsv: true, ct);
        if (!r.Ok) throw new RpfmException("导出失败：" + r.All);
    }

    /// <summary>按路径猜文件类型（给文件树的角标；和 rpfm_cli 的列表语义一致）。</summary>
    public static string GuessFileType(string path) => RpfmCli.GuessFileType(path);

    /// <summary>战帮相关的路径关键词（文件树默认只展开这些，其余折叠）。</summary>
    public static readonly string[] WarbandKeywords =
    [
        "unit_upgrade", "unit_to_unit", "units_to_groupings", "campaign_features",
        "ui_features_to_cultures", "resource_cost", "warband", "main_units", "land_units",
    ];

    public static bool IsWarbandRelated(string path) =>
        WarbandKeywords.Any(k => path.Contains(k, StringComparison.OrdinalIgnoreCase));
}
