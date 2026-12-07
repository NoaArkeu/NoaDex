using System.Security.Cryptography;
using System.Text.Json;
using PKHeX.Core;

namespace PkGenerator.Engine;

/// <summary>Stratified random, read-only audit of real files; never generates or fixes samples.</summary>
public sealed class VaultSampler(string webRoot)
{
    private sealed record Candidate(string Group, string Path, string Container, ushort Species, byte Form,
        bool Shiny, byte? Gender = null, int? Decoration = null, string? Hash = null,
        int? Origin = null, int? Ribbons = null, bool? Earth = null, DateTime? CreatedAt = null);

    public object Sample(int count, int? requestedSeed)
    {
        int seed = requestedSeed ?? RandomNumberGenerator.GetInt32(int.MaxValue);
        var random = new Random(seed);
        var metas = MasterTemplateVault.GetAll();
        var master = metas.Select(m => new Candidate("母版", Path.Combine(MasterTemplateVault.StorageDirectory, m.FileName),
            m.ContainerFormat, m.Species, m.Form, m.IsShiny, Origin: (int)m.OriginVersion,
            Ribbons: m.RibbonCount, Earth: m.HasEarthRibbon, CreatedAt: m.CreatedAt)).ToArray();
        var oldNames = metas.Where(m => m.OriginGeneration <= 6).Select(m => m.FileName).ToHashSet(StringComparer.Ordinal);
        var old = master.Where(c => oldNames.Contains(Path.GetFileName(c.Path))).ToArray();
        var modern = master.Except(old).ToArray();
        var forms = ReadManifest("library/form-index.json");
        var cherish = ReadManifest("library/cherish/cherish-index.json");
        var groups = new (string Name, Candidate[] Pool)[] {
            ("旧世代母版", old), ("新世代母版", modern),
            ("近期预构建/入库", master.OrderByDescending(c => c.CreatedAt).Take(32).ToArray()),
            ("地区/公母/糖饰", forms.Where(c => c.Form > 0 || c.Decoration > 0).ToArray()),
            ("特殊原生格式", forms.Where(c => c.Container is not ("PK7" or "PK8" or "PK9")).ToArray()),
            ("贵重球", cherish)
        };
        var selected = new List<Candidate>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < groups.Length; i++)
        {
            int take = count / groups.Length + (i < count % groups.Length ? 1 : 0);
            var group = groups[i];
            var pool = group.Pool.OrderBy(_ => random.Next()).ToList();
            if (i == 0)
            {
                var earth = pool.FirstOrDefault(c => c.Earth == true);
                if (earth != null) { pool.Remove(earth); pool.Insert(0, earth); }
            }
            if (i == 3)
            {
                var gender = pool.FirstOrDefault(c => c.Species is 678 or 876 or 902 or 916);
                var sweet = pool.FirstOrDefault(c => c.Species == 869 && c.Decoration > 0);
                if (sweet != null) { pool.Remove(sweet); pool.Insert(0, sweet); }
                if (gender != null) { pool.Remove(gender); pool.Insert(0, gender); }
            }
            if (i == 4)
            {
                var native = pool.FirstOrDefault(c => c.Form > 0 && c.Container is "PK4" or "PK6" or "PB7");
                if (native != null) { pool.Remove(native); pool.Insert(0, native); }
            }
            // Guarantee that the newest real cache write is represented, then choose the rest randomly.
            if (i == 2 && group.Pool.Length > 0) { pool.Remove(group.Pool[0]); pool.Insert(0, group.Pool[0]); }
            foreach (var candidate in pool)
            {
                if (take == 0) break;
                if (!paths.Add(candidate.Path)) continue;
                selected.Add(candidate with { Group = group.Name });
                take--;
            }
        }
        var results = selected.Select(Check).ToArray();
        return new { seed, requested = count, total = results.Length, passed = results.Count(r => r.Passed),
            failed = results.Count(r => !r.Passed), coreVersion = typeof(PKM).Assembly.GetName().Version!.ToString(),
            items = results };
    }

    private Candidate[] ReadManifest(string relative)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(webRoot, relative)));
        return doc.RootElement.GetProperty("items").EnumerateArray().Select(x => new Candidate("专题",
            SafeWebPath(x.GetProperty("url").GetString()!), x.GetProperty("container").GetString()!,
            x.GetProperty("species").GetUInt16(), x.GetProperty("form").GetByte(), x.GetProperty("isShiny").GetBoolean(),
            x.GetProperty("gender").GetByte(), x.TryGetProperty("decoration", out var d) && d.GetInt32() >= 0 ? d.GetInt32() : null,
            x.GetProperty("sha256").GetString())).ToArray();
    }

    private string SafeWebPath(string url)
    {
        string full = Path.GetFullPath(Path.Combine(webRoot, Uri.UnescapeDataString(url.TrimStart('/'))));
        if (!full.StartsWith(Path.GetFullPath(webRoot) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("抽测来源路径越界");
        return full;
    }

    private sealed record SampleResult(string Source, string FileName, ushort Species, string NameZh, byte Form,
        byte Gender, string Container, string Origin, byte OriginGeneration, string Language, string Ball, bool IsShiny,
        int Ribbons, bool Earth, bool IsValid, bool MetadataMatches, bool Passed, string[] Summary, string Report);

    private static SampleResult Check(Candidate source)
    {
        try
        {
            var bytes = File.ReadAllBytes(source.Path);
            var pk = EntityFormat.GetFromBytes(bytes, Context(source.Container)) ?? throw new InvalidDataException("无法解析文件");
            var legality = new LegalityAnalysis(pk);
            var ribbons = RibbonInfo.GetRibbonInfo(pk).Where(r => r.HasRibbon).ToArray();
            bool earth = ribbons.Any(r => r.Name == "RibbonNational");
            var errors = new List<string>();
            if (pk.Species != source.Species) errors.Add("物种与索引不符");
            if (pk.Form != source.Form) errors.Add("形态与索引不符");
            if (pk.IsShiny != source.Shiny) errors.Add("闪光状态与索引不符");
            if (pk.GetType().Name != source.Container) errors.Add("实际容器与索引不符");
            if (source.Gender.HasValue && pk.Gender != source.Gender) errors.Add("性别与索引不符");
            if (source.Decoration.HasValue && (pk is not IFormArgument arg || arg.FormArgument != source.Decoration)) errors.Add("糖饰与索引不符");
            if (source.Hash != null && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(source.Hash, StringComparison.OrdinalIgnoreCase)) errors.Add("文件SHA256与发布索引不符");
            if (source.Origin.HasValue && (int)pk.Version != source.Origin) errors.Add("起源与母版记录不符");
            if (source.Ribbons.HasValue && ribbons.Length != source.Ribbons) errors.Add("奖章数量与母版记录不符");
            if (source.Earth.HasValue && earth != source.Earth) errors.Add("地球奖章与母版记录不符");
            if (source.Group == "贵重球" && pk.Ball != (byte)PKHeX.Core.Ball.Cherish) errors.Add("贵重球条目球种不符");
            var zh = GameInfo.GetStrings("zh-Hans");
            return new(source.Group, Path.GetFileName(source.Path), pk.Species, zh.Species[pk.Species], pk.Form, pk.Gender,
                pk.GetType().Name, pk.Version.ToString(), pk.Generation, ((LanguageID)pk.Language).ToString(), ((PKHeX.Core.Ball)pk.Ball).ToString(),
                pk.IsShiny, ribbons.Length, earth, legality.Valid, errors.Count == 0, legality.Valid && errors.Count == 0,
                errors.Concat(LegalityFeedback.Reasons(legality)).Take(3).ToArray(), legality.Valid ? "合法" : legality.Report());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or InvalidOperationException or IndexOutOfRangeException)
        {
            return new(source.Group, Path.GetFileName(source.Path), source.Species, "读取失败", source.Form, source.Gender ?? 2,
                source.Container, "-", 0, "-", "-", source.Shiny, 0, false, false, false, false,
                LegalityFeedback.Shorten(ex.Message), ex.Message);
        }
    }

    internal static EntityContext Context(string c) => c switch {
        "PK4" => EntityContext.Gen4, "PK5" => EntityContext.Gen5, "PK6" => EntityContext.Gen6, "PK7" => EntityContext.Gen7,
        "PB7" => EntityContext.Gen7b, "PK8" => EntityContext.Gen8, "PA8" => EntityContext.Gen8a, "PK9" => EntityContext.Gen9,
        "PA9" => EntityContext.Gen9a, _ => EntityContext.None
    };
}
