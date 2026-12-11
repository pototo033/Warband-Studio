using WarbandStudio.Packfile;

namespace WarbandStudio.Pack;

/// <summary>读取替换来源时保留未删除底本；删除名单仅决定最终输出，不截断移动/链式复制。</summary>
public sealed class PendingFileSources(PackArchive source, IEnumerable<(string Target, string Source)> replacements,
    IReadOnlyDictionary<string, byte[]>? buffers = null, PackArchive? fallback = null)
{
    private readonly Dictionary<string, string> _pending = replacements
        .GroupBy(x => Normalize(x.Target), StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.Last().Source, StringComparer.OrdinalIgnoreCase);
    public static string Normalize(string path) => path.Replace('\\', '/');
    public byte[]? Read(string path) => Read(path, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    private byte[]? Read(string path, HashSet<string> visiting)
    {
        var key = Normalize(path);
        if (!visiting.Add(key)) throw new InvalidDataException("文件替换来源循环：" + path);
        try
        {
            if (_pending.TryGetValue(key, out var next) && !Normalize(next).Equals(key, StringComparison.OrdinalIgnoreCase))
                return Read(next, visiting);
            if (buffers is not null)
                foreach (var (name, bytes) in buffers)
                    if (Normalize(name).Equals(key, StringComparison.OrdinalIgnoreCase)) return bytes;
            if (source.Find(key) is { } entry) return source.ReadDecoded(entry);
            if (fallback?.Find(key) is { } vanilla) return fallback.ReadDecoded(vanilla);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        finally { visiting.Remove(key); }
    }
}
