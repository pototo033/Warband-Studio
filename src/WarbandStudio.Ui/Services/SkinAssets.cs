using System.IO;
using WarbandStudio.Pack;
using WarbandStudio.Packfile;

namespace WarbandStudio.Ui.Services;

/// <summary>
/// 画布要用的**游戏皮肤素材**（旧工坊那套背景 UI 用的就是这些）：
/// `ui/skins/default/warband_upgrades/background_images_&lt;页签&gt;.png`（页签背景）
/// 以及 UI 区那几个图（`unit_card_selected_hover.png` / `panel_title.png` / `icon_treasury.png`）。
/// 先在**打开的包**里找，再去游戏 data 各包里按路径找，抽到缓存目录，页面用 `skins.local` 取。
/// </summary>
public sealed class SkinAssets(PackArchive? pack, string? gameDir, Action<string>? log, string? packTag = null)
{
    /// <summary>
    /// 每个包一个子目录：**页签背景/按钮图按各自的包取**，不同 mod 的画布互不串（打开雪乃就用雪乃的图）。
    /// packTag 传包文件名（不含扩展名），为空则用公共目录。
    /// </summary>
    public string CacheDir { get; } = Path.Combine(
        DerivedCache.Root("skincache"),
        string.IsNullOrWhiteSpace(packTag) ? "common" : packTag!);

    /// <summary>站点里的子目录名（skins.local 映射到 skincache 根，各包在子目录里 —— url 必须带上它）。</summary>
    private readonly string _tag = string.IsNullOrWhiteSpace(packTag) ? "common" : packTag!;
    private string Url(string cacheName)
    {
        // 内容指纹不依赖文件时间粒度，同名图片内容变化时 WebView2 必须重新取图。
        // 不带的话同名 URL 会用浏览器缓存 —— 表现就是"换图应用了、画布/游戏里却还是旧图"。
        var v = "";
        try
        {
            var f = Path.Combine(CacheDir, cacheName);
            if (File.Exists(f)) v = "?v=" + (_fingerprints.TryGetValue(cacheName, out var hash) ? hash
                : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))));
        }
        catch { }
        return "http://skins.local/" + Uri.EscapeDataString(_tag) + "/" + Uri.EscapeDataString(cacheName) + v;
    }

    /// <summary>UI 区固定要的几个：名字 → 缓存文件名。</summary>
    private static readonly (string Name, string Inner)[] Fixed =
    [
        ("cardHover", "ui/skins/default/unit_card_selected_hover.png"),
        ("panelTitle", "ui/skins/default/panel_title.png"),
        ("treasury", "ui/skins/default/icon_treasury.png"),
        ("dilemmaFrame", "ui/skins/default/warband_upgrades/ability_frame_battle.png"),
    ];

    /// <summary>
    /// 现在挂在哪个包上。**保存写回原包会把旧 Archive 关掉重开一个新的** ——
    /// 外面（Backend.Skins）靠这个判断"缓存里这份 SkinAssets 是不是指向已经关掉的包"，
    /// 不然换图预览会报 "Cannot access a closed file"、当前图显示成空的（实测用户 02:50 那串报错）。
    /// </summary>
    public PackArchive? Pack => pack;

    private readonly Dictionary<string, string> _urls = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _fingerprints = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _pendingNames = new(StringComparer.OrdinalIgnoreCase);

    private void Write(string name, byte[] bytes)
    {
        SkinCacheFile.Write(Path.Combine(CacheDir, name), bytes);
        _fingerprints[name] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    public string StageBytes(byte[] bytes, string cacheName)
    {
        lock (_gate)
        {
            var key = "local:bytes:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            if (!_keys.TryGetValue(cacheName, out var old) || old != key || !File.Exists(Path.Combine(CacheDir, cacheName)))
                Write(cacheName, bytes);
            _keys[cacheName] = key;
            return Url(cacheName);
        }
    }

    /// <summary>声明式同步当前编辑；被撤销的槽位恢复底本，保留仍在编辑的其他槽位。</summary>
    public void SynchronizeStaged(IReadOnlyDictionary<string, byte[]> images)
    {
        lock (_gate)
        {
            foreach (var name in _pendingNames.Where(n => !images.ContainsKey(n)).ToArray()) DropCache(name);
            _pendingNames.Clear();
            foreach (var (name, bytes) in images) { StageBytes(bytes, name); _pendingNames.Add(name); }
        }
    }
    /// <summary>每个缓存文件是"从哪来的"（`pack:&lt;包内路径&gt;` / `local:&lt;本地文件&gt;`）。
    /// 缓存目录是**跨会话**的：老版本只看"文件在不在"就复用 → 上一版抽的图会一直顶在上面
    /// （换了图/存过包之后画布还是旧图，看着就像"换图没生效"）。现在同一进程里第一次用**必重抽**，
    /// 之后按来源比对；`local:` 的（本会话换图/新建页签暂存的）优先，别被包里的旧图顶掉。</summary>
    private readonly Dictionary<string, string> _keys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>把素材抽到缓存，返回"名字 → http://skins.local/xxx.png"。
    /// 页签的图**按各自 twui 里实际引用的文件名**给（改名后会带 _N、老遗留可能不是 key）。</summary>
    public Dictionary<string, string> Prepare(IEnumerable<(string Cat, string BgName, string BtnName)> pages)
    {
        lock (_gate)
        {
        Directory.CreateDirectory(CacheDir);
        _urls.Clear(); // 页签或暂存槽位被撤销后，不能继续暴露上一帧 URL。
        var list = pages.ToArray();
        PrepareExternal(Fixed.Select(x => x.Inner).Concat(list.SelectMany(x => new[] { x.BgName, x.BtnName })
            .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => TwuiTabs.SkinDir + x)));
        foreach (var (name, inner) in Fixed)
            if (Extract(inner, $"{name}.png") is { } u) _urls[name] = u;

        foreach (var (cat, bgFile, btnFile) in list)
        {
            if (string.IsNullOrWhiteSpace(cat)) continue;
            if (!string.IsNullOrWhiteSpace(bgFile) &&
                Extract($"ui/skins/default/warband_upgrades/{bgFile}", bgFile) is { } u2) _urls["bg:" + cat] = u2;
            // 页签按钮图也给页面（换图对话框要显示"当前按钮"长什么样）
            if (!string.IsNullOrWhiteSpace(btnFile) &&
                Extract($"ui/skins/default/warband_upgrades/{btnFile}", btnFile) is { } u3) _urls["btn:" + cat] = u3;
        }
        return new(_urls, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>按包内路径抽一张图到缓存，返回页面用的 url（素材库缩略图）。</summary>
    public string? ExtractForPage(string inner, string cacheName) => Extract(inner, cacheName);

    /// <summary>换图预览（来源是**包内文件**）：把来源图抽成**目标页签的缓存名**，
    /// 来源键记成 `local:pack:&lt;目标路径&gt;` —— ① 之后 Prepare 请求目标文件时会**直接复用**这份预览缓存
    /// （记成 `pack:&lt;来源&gt;` 的话会被判定不匹配、又拿包里还没导出的旧图把它顶掉 ——
    /// 用户实测："换图后画布背景没变化 / 保持当前还是旧内容"）；
    /// ② 撤销/放弃编辑时 `DropStaged` 能按 `local:` 前缀把这份暂存清掉。</summary>
    public string? StageFromPack(string srcInner, string targetInner, string cacheName)
        => Extract(srcInner, cacheName, "local:pack:" + targetInner);

    /// <summary>把**本地素材文件**（素材库里的那份）拷进缓存，返回页面用的 url（画布/预览都用它）。</summary>
    public string? StageLocalFile(string localPath, string cacheName)
    {
        lock (_gate)
        {
        try
        {
            if (!File.Exists(localPath)) return null;
            Directory.CreateDirectory(CacheDir);
            var target = Path.Combine(CacheDir, cacheName);
            var key = LocalKey(localPath);
            if (_keys.TryGetValue(cacheName, out var existing) && existing == key && File.Exists(target)) return Url(cacheName);
            Write(cacheName, File.ReadAllBytes(localPath));
            _keys[cacheName] = key;
            return Url(cacheName);
        }
        catch (Exception ex) { log?.Invoke($"素材 {cacheName} 抽到缓存失败：{ex.Message}"); return null; }
        }
    }

    private static string LocalKey(string path) => "local:" + path + "|" + new FileInfo(path).Length + "|" + File.GetLastWriteTimeUtc(path).Ticks;

    /// <summary>某页签的背景图 url（没有就 null）。</summary>
    public string? Background(string? category)
    { lock (_gate) return category is not null && _urls.TryGetValue("bg:" + category, out var u) ? u : null; }

    /// <summary>某页签的按钮图 url（没有就 null）。</summary>
    public string? Button(string? category)
    { lock (_gate) return category is not null && _urls.TryGetValue("btn:" + category, out var u) ? u : null; }

    /// <summary>清掉缓存里的某个文件（换图 / 重建页签时别让旧图顶上来）。</summary>
    public void DropCache(string cacheName)
    {
        lock (_gate)
        {
        try
        {
            var f = Path.Combine(CacheDir, cacheName);
            if (File.Exists(f)) File.Delete(f);
        }
        catch { /* 删不掉就用旧的，不致命 */ }
        _keys.Remove(cacheName);
        _fingerprints.Remove(cacheName);
        }
    }

    /// <summary>撤掉本会话"暂存"的页签图（换图/新建页签预览）。撤销/放弃编辑后调一次：
    /// 不然画布还挂着已经撤掉的那张图，看着像"撤销没生效"。素材库缩略图（uilib_/art_）不动。</summary>
    public void DropStaged()
    {
        lock (_gate)
        {
        foreach (var name in _keys.Where(kv => kv.Value.StartsWith("local:", StringComparison.OrdinalIgnoreCase)
                                             && (kv.Key.StartsWith("background_images_", StringComparison.OrdinalIgnoreCase)
                                              || kv.Key.StartsWith("button_upgrade_", StringComparison.OrdinalIgnoreCase)))
                                  .Select(kv => kv.Key).ToList())
            DropCache(name);
        }
    }

    private string? Extract(string inner, string cacheName, string? keyAs = null)
    {
        lock (_gate)
        {
        var target = Path.Combine(CacheDir, cacheName);
        var key = "pack:" + inner;
        if (keyAs is null && _keys.TryGetValue(cacheName, out var have) && File.Exists(target))
        {
            // 本会话换图/新建页签暂存的那张 → 画布要看它（包里的还没写进去）
            if (have.StartsWith("local:", StringComparison.OrdinalIgnoreCase)) return Url(cacheName);
            if (have.Equals(key, StringComparison.OrdinalIgnoreCase)) return Url(cacheName);
        }

        var e = pack?.Find(inner) ?? pack?.VisibleEntries.FirstOrDefault(x =>
            string.Equals(x.Path.Replace('/', '\\'), inner.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase));
        if (e is not null && pack is not null)
        {
            try
            {
                Write(cacheName, pack.ReadDecoded(e));
                _keys[cacheName] = keyAs ?? key;   // 换图预览暂存记 "local:pack:<目标>"（见 StageFromPack）
                return Url(cacheName);
            }
            catch (Exception ex) { log?.Invoke($"皮肤素材 {inner} 抽出失败：{ex.Message}"); }
        }
        PrepareExternal([inner]);
        if (_external.TryGetValue(inner, out var bytes))
        {
            Write(cacheName, bytes);
            _keys[cacheName] = keyAs ?? key;
            return Url(cacheName);
        }
        // 无来源的旧文件不能证明解析成功；暂存预览已由上方 local: 分支保留。
        log?.Invoke($"页签图片缺失：{inner}；当前包、声明依赖和原版UI均未找到，未使用旧缓存。");
        return null;
        }
    }

    private readonly Dictionary<string, byte[]> _external = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _searched = new(StringComparer.OrdinalIgnoreCase);
    private void PrepareExternal(IEnumerable<string> requested)
    {
        var missing = requested.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(p => pack?.Find(p) is null && !_searched.Contains(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (missing.Count == 0) return;
        var data = string.IsNullOrWhiteSpace(gameDir) ? null : Path.Combine(gameDir, "data");
        var sources = new List<string>();
        if (pack is not null)
            sources.AddRange(ReferencePackSources.Resolve(pack.FilePath, data is null ? null : Path.Combine(data, "db.pack"), []));
        // 仅声明依赖和固定原版UI来源；不扫描其他玩家MOD，不按图名猜其他页签。
        if (data is not null) sources.AddRange(new[] { "ui3.pack", "ui2.pack", "ui.pack" }.Select(n => Path.Combine(data, n)));
        foreach (var path in sources.Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists))
        {
            try
            {
                using var source = PackArchive.Open(path);
                foreach (var inner in missing.ToArray())
                    if (source.Find(inner) is { } entry)
                    {
                        _external[inner] = source.ReadDecoded(entry);
                        missing.Remove(inner);
                        log?.Invoke($"页签图片来源：{inner} ← {path}");
                    }
            }
            catch (Exception ex) { log?.Invoke($"页签图片来源读取失败：{path}：{ex.Message}"); }
            if (missing.Count == 0) break;
        }
        foreach (var inner in requested) _searched.Add(inner);
    }
}
