using System.Collections.Concurrent;
using System.Text.Json;
using PKHeX.Core;

namespace PkGenerator.Engine;

public sealed record VaultBrowseEntry(string FileName, string FullPath, long SizeBytes, long LastWriteTicks,
    bool ParseError, ushort Species, byte Form, byte Gender, string SpeciesZh, string SpeciesEn, int Gen,
    string BallEn, string BallZh, string OriginEn, string OriginZh, byte OriginGen, string Language,
    bool IsShiny, bool HasEarthRibbon, int RibbonsCount, ushort MetLocation);

/// <summary>Metadata-only query index. Binary reads occur at startup/change/download, never per search.</summary>
public static class VaultBrowseIndex
{
    private static readonly object Gate = new();
    private static ConcurrentDictionary<string, VaultBrowseEntry> entries = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> pending = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string Root = MasterTemplateVault.StorageDirectory;
    private static readonly string CachePath = Path.Combine(Root, "vault_browse_index.json");
    private static readonly string CoreVersion = typeof(PKM).Assembly.GetName().Version!.ToString();
    private const int SchemaVersion = 1;
    private static readonly GameStrings Zh = GameInfo.GetStrings("zh-Hans");
    private static readonly Timer Updates = new(_ => FlushChanges(), null, Timeout.Infinite, Timeout.Infinite);
    private static readonly Timer Persist = new(_ => PersistCache(), null, Timeout.Infinite, Timeout.Infinite);
    private static FileSystemWatcher? watcher;
    private static volatile bool initialized;
    private static long parsedFiles, diskCacheHits, revisions;
    private static string? lastError;

    public static VaultBrowseEntry[] Snapshot()
    {
        EnsureInitialized();
        return entries.Values.OrderBy(x => x.FileName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static object Status()
    {
        EnsureInitialized();
        return new { entries = entries.Count, parsedFiles = Interlocked.Read(ref parsedFiles),
            diskCacheHits = Interlocked.Read(ref diskCacheHits), revision = Interlocked.Read(ref revisions),
            pendingChanges = pending.Count, coreVersion = CoreVersion, lastError };
    }

    public static void EnsureInitialized()
    {
        if (initialized) return;
        lock (Gate)
        {
            if (initialized) return;
            Directory.CreateDirectory(Root);
            watcher = new FileSystemWatcher(Root) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size };
            watcher.Changed += (_, e) => Queue(e.FullPath);
            watcher.Created += (_, e) => Queue(e.FullPath);
            watcher.Deleted += (_, e) => Queue(e.FullPath);
            watcher.Renamed += (_, e) => { Queue(e.OldFullPath); Queue(e.FullPath); };
            watcher.Error += (_, _) => ThreadPool.QueueUserWorkItem(_ => Refresh());
            watcher.EnableRaisingEvents = true;
            RebuildLocked();
            initialized = true;
        }
        if (!pending.IsEmpty) Updates.Change(150, Timeout.Infinite);
    }

    public static void Refresh()
    {
        EnsureInitialized();
        lock (Gate) RebuildLocked();
    }

    // Called after managed writes, so queries observe changes without waiting for the watcher.
    public static void Upsert(PKM pk, string fileName)
    {
        if (!initialized) return;
        lock (Gate)
        {
            string path = Path.Combine(Root, fileName);
            if (!File.Exists(path)) return;
            entries[fileName] = Describe(new FileInfo(path), pk);
            Interlocked.Increment(ref revisions);
            Persist.Change(500, Timeout.Infinite);
        }
    }

    public static void Remove(string fileName)
    {
        if (!initialized) return;
        lock (Gate)
        {
            entries.TryRemove(fileName, out _);
            Interlocked.Increment(ref revisions);
            Persist.Change(500, Timeout.Infinite);
        }
    }

    private static bool IsDataFile(string path) =>
        !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) &&
        !path.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) &&
        !path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);

    private static void Queue(string path)
    {
        if (!IsDataFile(path)) return;
        pending[path] = 0;
        Updates.Change(150, Timeout.Infinite);
    }

    private static void FlushChanges()
    {
        if (!initialized) return;
        lock (Gate)
        {
            foreach (var path in pending.Keys.ToArray())
            {
                if (!pending.TryRemove(path, out _)) continue;
                string name = Path.GetFileName(path);
                try
                {
                    if (!File.Exists(path)) entries.TryRemove(name, out _);
                    else entries[name] = Read(new FileInfo(path));
                }
                catch (IOException ex) { lastError = ex.Message; pending.TryAdd(path, 0); }
                catch (UnauthorizedAccessException ex) { lastError = ex.Message; pending.TryAdd(path, 0); }
            }
            Interlocked.Increment(ref revisions);
            Persist.Change(500, Timeout.Infinite);
        }
        if (!pending.IsEmpty) Updates.Change(500, Timeout.Infinite);
    }

    private static void RebuildLocked()
    {
        Dictionary<string, VaultBrowseEntry> previous = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(CachePath))
            {
                var saved = JsonSerializer.Deserialize<Cache>(File.ReadAllText(CachePath));
                if (saved?.CoreVersion == CoreVersion && saved.SchemaVersion == SchemaVersion && saved.Items != null)
                    previous = saved.Items.ToDictionary(x => x.FileName, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { lastError = ex.Message; }
        var rebuilt = new ConcurrentDictionary<string, VaultBrowseEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateFiles(Root, "*.*").Where(IsDataFile))
        {
            try
            {
                var fi = new FileInfo(path);
                if (previous.TryGetValue(fi.Name, out var item) && item.SizeBytes == fi.Length && item.LastWriteTicks == fi.LastWriteTimeUtc.Ticks)
                {
                    rebuilt[fi.Name] = item with { FullPath = path };
                    Interlocked.Increment(ref diskCacheHits);
                }
                else rebuilt[fi.Name] = Read(fi);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { lastError = ex.Message; }
        }
        entries = rebuilt;
        Interlocked.Increment(ref revisions);
        Persist.Change(500, Timeout.Infinite);
    }

    private static VaultBrowseEntry Read(FileInfo file)
    {
        Interlocked.Increment(ref parsedFiles);
        var context = file.Extension.ToLowerInvariant() switch
        {
            ".pk4" => EntityContext.Gen4, ".pk5" => EntityContext.Gen5, ".pk6" => EntityContext.Gen6,
            ".pk7" => EntityContext.Gen7, ".pb7" => EntityContext.Gen7b, ".pk8" => EntityContext.Gen8,
            ".pa8" => EntityContext.Gen8a, ".pk9" => EntityContext.Gen9, ".pa9" => EntityContext.Gen9a,
            _ => EntityContext.None
        };
        var bytes = File.ReadAllBytes(file.FullName);
        try { return Describe(file, EntityFormat.GetFromBytes(bytes, context)); }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            lastError = $"{file.Name}: {ex.Message}";
            return Describe(file, null);
        }
    }

    private static VaultBrowseEntry Describe(FileInfo file, PKM? pk)
    {
        if (pk == null || pk.Species == 0)
            return new(file.Name, file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, true, 0, 0, 2,
                file.Name, file.Name, 0, "Unknown", "未知球种", "Unknown", "未知起源", 0, "-", false, false, 0, 0);
        ushort sp = pk.Species;
        string en = sp < GameInfo.Strings.Species.Count ? GameInfo.Strings.Species[sp] : $"Species#{sp}";
        string zh = sp < Zh.Species.Count && !string.IsNullOrWhiteSpace(Zh.Species[sp]) ? Zh.Species[sp] : en;
        var ball = (Ball)pk.Ball;
        string ballZh = (int)ball > 0 && (int)ball < Zh.balllist.Length && !string.IsNullOrWhiteSpace(Zh.balllist[(int)ball])
            ? Zh.balllist[(int)ball] : ball.ToString();
        var ribbons = RibbonInfo.GetRibbonInfo(pk);
        int gen = sp switch { <= 151 => 1, <= 251 => 2, <= 386 => 3, <= 493 => 4, <= 649 => 5, <= 721 => 6, <= 809 => 7, <= 905 => 8, _ => 9 };
        return new(file.Name, file.FullName, file.Length, file.LastWriteTimeUtc.Ticks, false, sp, pk.Form, pk.Gender,
            zh, en, gen, ball.ToString(), ballZh, pk.Version.ToString(), OriginZh(pk.Version), pk.Generation,
            ((LanguageID)pk.Language).ToString(), pk.IsShiny, ribbons.Any(r => r.HasRibbon && r.Name == "RibbonNational"),
            ribbons.Count(r => r.HasRibbon), pk.MetLocation);
    }

    private static string OriginZh(GameVersion v) => v switch
    {
        GameVersion.CXD or GameVersion.XD or GameVersion.COLO => "NGC 暗之旋风/竞技场 (CXD)",
        GameVersion.C => "水晶 (C)", GameVersion.GD => "金 (GD)", GameVersion.SI => "银 (SI)",
        GameVersion.R => "红宝石 (R)", GameVersion.S => "蓝宝石 (S)",
        GameVersion.E => "绿宝石 (E)", GameVersion.FR => "火红 (FR)", GameVersion.LG => "叶绿 (LG)",
        GameVersion.D => "钻石 (D)", GameVersion.P => "珍珠 (P)", GameVersion.Pt => "白金 (Pt)",
        GameVersion.HG => "心金 (HG)", GameVersion.SS => "魂银 (SS)", GameVersion.B => "黑 (B)", GameVersion.W => "白 (W)",
        GameVersion.B2 => "黑2 (B2)", GameVersion.W2 => "白2 (W2)", GameVersion.X => "X", GameVersion.Y => "Y",
        GameVersion.OR => "终极红宝石 (OR)", GameVersion.AS => "始源蓝宝石 (AS)", GameVersion.SN => "太阳 (SN)",
        GameVersion.MN => "月亮 (MN)", GameVersion.US => "究极之日 (US)", GameVersion.UM => "究极之月 (UM)",
        GameVersion.SW => "剑 (SW)", GameVersion.SH => "盾 (SH)", GameVersion.PLA => "传说 阿尔宙斯 (PLA)",
        GameVersion.BD => "晶灿钻石 (BD)", GameVersion.SP => "明亮珍珠 (SP)", GameVersion.SL => "朱 (SL)",
        GameVersion.VL => "紫 (VL)", _ => v.ToString()
    };

    private static void PersistCache()
    {
        if (!initialized) return;
        lock (Gate)
        {
            try
            {
                string temp = CachePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(new Cache(SchemaVersion, CoreVersion, entries.Values.ToArray())));
                File.Move(temp, CachePath, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { lastError = ex.Message; }
        }
    }
    private sealed record Cache(int SchemaVersion, string CoreVersion, VaultBrowseEntry[] Items);
}
