using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using PKHeX.Core;

namespace PkGenerator.Engine;

public sealed record PrebuildProgress(bool Running, int Current, int Total, string Status,
    int Existing = 0, int Created = 0, int Unavailable = 0, int Failed = 0, string[]? Errors = null);
public sealed record FormBuildTask(FormDefinition Variant, bool Shiny);
public sealed record FormDefinition(string Key, ushort Species, byte Form, int Decoration, string Name,
    string NameZh, string FormName, string FormNameZh, string ShowdownName, bool ShowdownParses,
    string[] Containers);

/// <summary>Variant-driven, missing-only prebuild. Native formats and decorations stay out of incompatible cache keys.</summary>
public sealed class FormPrebuilder(string webRoot)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
    private readonly object gate = new();
    private PrebuildProgress progress = new(false, 0, 0, "空闲");
    private readonly string persistentRoot = Path.Combine(Environment.GetEnvironmentVariable("PK_DATA_DIR") ?? "data", "form_vault");
    private sealed record CatalogForm(FormDefinition[] Items);
    private sealed record Exclusion(ushort Species, byte Form, string? Key);
    private sealed record Source(string Key, ushort Species, byte Form, int Decoration, byte Gender, bool IsShiny,
        string Container, string FileName, string Url, string Sha256, int Score);
    private sealed record CatalogIndex(string Version, Source[] Items, Exclusion[] Excluded);
    private sealed record BuildCatalog(FormDefinition[] Forms, Source[] Sources, string Version);

    public PrebuildProgress State { get { lock (gate) return progress; } }

    public FormBuildTask[] Plan(ushort start, ushort end, string mode)
        => Plan(LoadCatalog(), start, end, mode);

    public bool TryStart(ushort start, ushort end, string mode, out FormBuildTask[] plan)
    {
        var catalog = LoadCatalog();
        plan = Plan(catalog, start, end, mode);
        lock (gate)
        {
            if (progress.Running) return false;
            progress = new(true, 0, plan.Length, $"准备检查 {plan.Select(t => t.Variant.Key).Distinct().Count()} 个形态／公母／糖饰变体…");
        }
        var tasks = plan;
        _ = Task.Run(() => Run(catalog, tasks, mode));
        return true;
    }

    private static FormBuildTask[] Plan(BuildCatalog catalog, ushort start, ushort end, string mode)
        => catalog.Forms.Where(v => v.Species >= start && v.Species <= end)
            .SelectMany(v => mode == "ForceShiny" ? new[] { new FormBuildTask(v, true) }
                : new[] { new FormBuildTask(v, true), new FormBuildTask(v, false) }).ToArray();

    private BuildCatalog LoadCatalog()
    {
        var roster = JsonSerializer.Deserialize<CatalogForm>(File.ReadAllText(Path.Combine(webRoot, "library", "form-roster.json")), Json)
            ?? throw new InvalidDataException("形态清单为空");
        var index = JsonSerializer.Deserialize<CatalogIndex>(File.ReadAllText(Path.Combine(webRoot, "library", "form-index.json")), Json)
            ?? throw new InvalidDataException("形态来源索引为空");
        if (index.Version != typeof(PKM).Assembly.GetName().Version!.ToString())
            throw new InvalidDataException("形态索引与当前 PKHeX 版本不一致，请先更新并复验形态库");
        var excluded = index.Excluded ?? [];
        var forms = roster.Items.Where(v => !excluded.Any(e => e.Key != null ? e.Key == v.Key : e.Species == v.Species && e.Form == v.Form))
            .DistinctBy(v => v.Key).OrderBy(v => v.Species).ThenBy(v => v.Form).ThenBy(v => v.Decoration).ToArray();
        return new(forms, index.Items, index.Version);
    }

    private void Run(BuildCatalog catalog, FormBuildTask[] tasks, string mode)
    {
        var errors = new List<string>();
        int current = 0, existing = 0, created = 0, unavailable = 0, failed = 0;
        try
        {
            // Single metadata snapshot for all tasks; no full-directory query per variant.
            var known = MasterTemplateVault.GetAll()
                .Where(m => File.Exists(Path.Combine(MasterTemplateVault.StorageDirectory, m.FileName)))
                .Select(m => (m.Species, m.Form, m.ContainerFormat, m.IsShiny, Mode: m.HonorMode.ToUpperInvariant())).ToHashSet();
            foreach (var task in tasks)
            {
                var v = task.Variant;
                string label = $"#{v.Species:0000} {v.NameZh} {v.FormNameZh}" + (v.Decoration >= 0 ? $" 糖饰{v.Decoration}" : "") + (task.Shiny ? " · 闪光" : " · 非闪");
                try
                {
                    var sources = catalog.Sources.Where(s => s.Key == v.Key && s.IsShiny == task.Shiny).ToArray();
                    if (sources.Length == 0)
                    {
                        if (v.Decoration < 0 && known.Any(k => k.Species == v.Species && k.Form == v.Form && k.IsShiny == task.Shiny))
                            existing++;
                        else if (task.Shiny) unavailable++; // No approved shiny source; never invent or silently substitute.
                        else if (v.ShowdownParses && v.Decoration < 0)
                        {
                            var result = CollectorEngine.GenerateBest(v.ShowdownName + "\nLevel: 100\nShiny: No", null, mode);
                            if (result.Pokemon.Species != v.Species || result.Pokemon.Form != v.Form || result.Pokemon.IsShiny)
                                throw new InvalidDataException("生成结果与请求形态／闪光状态不符");
                            created++;
                        }
                        else throw new InvalidDataException("缺少此原生／特殊形态的已验证来源，请更新形态数据库");
                    }
                    else
                    {
                        bool changed = false;
                        foreach (var source in sources)
                        {
                            bool normalCache = source.Container is "PK7" or "PK8" or "PK9" && v.Decoration <= 0;
                            var key = (v.Species, v.Form, source.Container, task.Shiny, CollectorEngine.GetVaultHonorMode(mode, task.Shiny).ToUpperInvariant());
                            if (normalCache && known.Contains(key)) continue;
                            // Read source only when a cache entry or native/decorated durable copy is missing.
                            string durable = SafeChild(persistentRoot, source.FileName);
                            if (!normalCache && File.Exists(durable) && Hash(File.ReadAllBytes(durable)) == source.Sha256) continue;
                            byte[] bytes = SourceBytes(source);
                            var pk = EntityFormat.GetFromBytes(bytes, Context(source.Container))
                                ?? throw new InvalidDataException("无法解析形态来源");
                            if (pk.Species != v.Species || pk.Form != v.Form || pk.Gender != source.Gender || pk.IsShiny != task.Shiny ||
                                pk.GetType().Name != source.Container || v.Decoration >= 0 && (pk is not IFormArgument arg || arg.FormArgument != v.Decoration))
                                throw new InvalidDataException("来源的实际形态／性别／糖饰／闪光与索引不符");
                            var legality = new LegalityAnalysis(pk);
                            HomeTrackerPolicy.EnsureZeroTracker(pk);
                            if (!legality.Valid) throw new LegalityFailureException("形态来源不合法", legality);
                            if (normalCache)
                            {
                                string cacheMode = CollectorEngine.GetVaultHonorMode(mode, task.Shiny);
                                var ribbons = RibbonInfo.GetRibbonInfo(pk);
                                MasterTemplateVault.SaveTemplate(pk, source.Container, cacheMode,
                                    ribbons.Any(r => r.HasRibbon && r.Name == "RibbonNational"), ribbons.Count(r => r.HasRibbon), source.Score);
                                if (!MasterTemplateVault.TryLoadTemplate(v.Species, v.Form, source.Container, cacheMode, out _, out _))
                                    throw new IOException("母版写入后无法重新读取");
                                known.Add(key);
                            }
                            else
                            {
                                Directory.CreateDirectory(persistentRoot);
                                File.WriteAllBytes(durable + ".tmp", bytes);
                                File.Move(durable + ".tmp", durable, true);
                            }
                            changed = true;
                        }
                        if (changed) created++; else existing++;
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    if (errors.Count < 50) errors.Add(label + ": " + string.Join("；", ex is LegalityFailureException invalid
                        ? invalid.Reasons : LegalityFeedback.Shorten(ex.GetBaseException().Message)));
                }
                current++;
                lock (gate) progress = new(true, current, tasks.Length, $"[{current}/{tasks.Length}] {label}", existing, created, unavailable, failed, errors.ToArray());
            }
        }
        catch (Exception ex)
        {
            failed++;
            errors.Add(ex.GetBaseException().Message);
        }
        finally
        {
            lock (gate) progress = new(false, current, tasks.Length,
                $"形态检查结束：已有{existing}，补齐{created}，无已验证来源{unavailable}，失败{failed}", existing, created, unavailable, failed, errors.ToArray());
            try
            {
                Directory.CreateDirectory(persistentRoot);
                File.WriteAllText(Path.Combine(persistentRoot, "last-prebuild.json"), JsonSerializer.Serialize(progress, Json));
            }
            catch (IOException) { }
        }
    }

    private byte[] SourceBytes(Source source)
    {
        string relative = Uri.UnescapeDataString(source.Url.TrimStart('/')).Replace('/', Path.DirectorySeparatorChar);
        string full = Path.GetFullPath(Path.Combine(webRoot, relative));
        string root = Path.GetFullPath(webRoot) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException("来源路径越界");
        byte[] bytes;
        if (File.Exists(full)) bytes = File.ReadAllBytes(full);
        else
        {
            // The archive is a redundant source, not a second generation implementation.
            using var zip = ZipFile.OpenRead(Path.Combine(webRoot, "library", "form-library.zip"));
            var entry = zip.GetEntry("files/" + source.FileName) ?? throw new FileNotFoundException("形态文件及备份包均缺失");
            using var stream = entry.Open();
            using var ms = new MemoryStream();
            stream.CopyTo(ms); bytes = ms.ToArray();
            if (Hash(bytes) == source.Sha256)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllBytes(full, bytes);
            }
        }
        if (Hash(bytes) != source.Sha256) throw new InvalidDataException("形态来源校验值不符，未采用");
        return bytes;
    }

    private static string SafeChild(string root, string name)
    {
        if (Path.GetFileName(name) != name || string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("非法形态文件名");
        return Path.Combine(root, name);
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static EntityContext Context(string c) => c switch
    {
        "PK4" => EntityContext.Gen4, "PK6" => EntityContext.Gen6, "PK7" => EntityContext.Gen7,
        "PB7" => EntityContext.Gen7b, "PK8" => EntityContext.Gen8, "PA8" => EntityContext.Gen8a,
        "PK9" => EntityContext.Gen9, "PA9" => EntityContext.Gen9a, _ => EntityContext.None
    };
}
