using System.Globalization;
using RailReader.Core.Services;

namespace RailReader2.Services;

/// <summary>
/// Finds an installed layout model whose file is a known-superseded build (Core 0.101.0's
/// <c>LayoutModelDescriptor.SupersededSha256s</c> — e.g. the first V4 INT8, which quantized the
/// page-geometry head). Re-downloads keep the same local file name, so an existing install would
/// otherwise keep the old file for ever. The 60 MB hash is computed off the UI thread and cached by
/// file size + mtime (<c>ConfigDir/model_hash_cache.txt</c>, one tab-separated line per file), so a
/// start costs one <c>stat</c> once the file has been hashed.
/// </summary>
public static class SupersededModelCheck
{
    private static string CachePath => Path.Combine(AppConfig.ConfigDir, "model_hash_cache.txt");

    /// <summary>True when the file installed for <paramref name="desc"/> in <c>ConfigDir/models</c>
    /// hashes to one of its superseded builds. False when it isn't installed there (a bundled or
    /// read-only copy can't be replaced anyway), is current, or can't be read.</summary>
    public static async Task<bool> IsInstalledSupersededAsync(LayoutModelDescriptor desc, CancellationToken ct = default)
    {
        var superseded = desc.SupersededSha256s;
        if (superseded is null || superseded.Count == 0) return false;
        try
        {
            var path = LayoutModelDownloader.TargetPath(desc);
            var info = new FileInfo(path);
            if (!info.Exists) return false;

            var hash = TryReadCache(desc.FileName, info) ?? await HashAndCacheAsync(desc.FileName, info, ct);
            return superseded.Any(s => string.Equals(s, hash, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? TryReadCache(string fileName, FileInfo info)
    {
        try
        {
            if (!File.Exists(CachePath)) return null;
            foreach (var line in File.ReadLines(CachePath))
            {
                var p = line.Split('\t');
                if (p.Length == 4 && p[0] == fileName
                    && long.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var size) && size == info.Length
                    && long.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) && ticks == info.LastWriteTimeUtc.Ticks)
                    return p[3];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a cache miss is only a re-hash */ }
        return null;
    }

    private static async Task<string> HashAndCacheAsync(string fileName, FileInfo info, CancellationToken ct)
    {
        string hash;
        await using (var fs = new FileStream(info.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
        {
            var bytes = await System.Security.Cryptography.SHA256.HashDataAsync(fs, ct);
            hash = Convert.ToHexString(bytes).ToLowerInvariant();
        }
        try
        {
            var kept = File.Exists(CachePath)
                ? File.ReadLines(CachePath).Where(l => !l.StartsWith(fileName + "\t", StringComparison.Ordinal)).ToList()
                : [];
            kept.Add(string.Join('\t', fileName, info.Length.ToString(CultureInfo.InvariantCulture),
                info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture), hash));
            File.WriteAllLines(CachePath, kept);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* cache is an optimisation */ }
        return hash;
    }
}
