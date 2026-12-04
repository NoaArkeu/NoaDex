using System.Text.Json.Nodes;
using PKHeX.Core;
using PkGenerator.Engine;

var builder = WebApplication.CreateBuilder(args);

var vaultDir = Environment.GetEnvironmentVariable("VAULT_DIR")
    ?? (Directory.Exists("/app/master_vault") ? "/app/master_vault" : Path.Combine(AppContext.BaseDirectory, "master_vault"));
Directory.CreateDirectory(vaultDir);

var vault = new MasterTemplateVault(vaultDir);
var engine = new CollectorEngine(vault);

builder.Services.ConfigureHttpJsonOptions(opts =>
{
    opts.SerializerOptions.WriteIndented = true;
});

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "healthy",
    vaultDir,
    vaultCount = vault.Count(),
    time = DateTime.UtcNow
}));

app.MapGet("/api/vault", (string? q, int? gen, string? ball, int? shiny, int? limit, int? offset) =>
{
    var safeLimit = Math.Clamp(limit ?? 100, 1, 500);
    var safeOffset = Math.Max(offset ?? 0, 0);
    var query = (q ?? string.Empty).Trim();

    static int InferGen(int species) => species switch
    {
        <= 151 => 1,
        <= 251 => 2,
        <= 386 => 3,
        <= 493 => 4,
        <= 649 => 5,
        <= 721 => 6,
        <= 809 => 7,
        <= 905 => 8,
        _ => 9
    };

    var files = Directory.Exists(vaultDir)
        ? Directory.GetFiles(vaultDir, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                     && !f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
                     && !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToArray()
        : Array.Empty<string>();

    var allItems = new List<object>();
    foreach (var file in files)
    {
        var fileName = Path.GetFileName(file);
        var pkm = EntityFormat.GetFromFile(file);
        if (pkm == null)
        {
            if (string.IsNullOrEmpty(query) || fileName.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                allItems.Add(new
                {
                    fileName,
                    parseError = true,
                    species = 0,
                    speciesName = fileName,
                    gen = 0,
                    ball = "Unknown",
                    originGame = "Unknown",
                    isShiny = false,
                    ribbonsCount = 0,
                    metLocation = 0,
                    sizeBytes = new FileInfo(file).Length
                });
            }
            continue;
        }

        var speciesId = pkm.Species;
        var speciesName = GameInfo.Strings.Species[speciesId] ?? $"Species#{speciesId}";
        var itemGen = InferGen(speciesId);
        var ballName = ((Ball)pkm.Ball).ToString();
        var originGame = ((GameVersion)pkm.Version).ToString();
        var isShiny = pkm.IsShiny;
        var ribbonsCount = RibbonRules.GetRibbonCount(pkm);

        if (gen.HasValue && gen.Value > 0 && itemGen != gen.Value) continue;
        if (!string.IsNullOrWhiteSpace(ball) && !ballName.Contains(ball.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
        if (shiny.HasValue && ((shiny.Value == 1) != isShiny)) continue;
        if (!string.IsNullOrWhiteSpace(query))
        {
            var matched = speciesName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || speciesId.ToString().Equals(query, StringComparison.OrdinalIgnoreCase)
                || fileName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || originGame.Contains(query, StringComparison.OrdinalIgnoreCase)
                || ballName.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (!matched) continue;
        }

        allItems.Add(new
        {
            fileName,
            parseError = false,
            species = speciesId,
            speciesName,
            gen = itemGen,
            ball = ballName,
            originGame,
            isShiny,
            ribbonsCount,
            metLocation = pkm.MetLocation,
            sizeBytes = new FileInfo(file).Length
        });
    }

    var totalMatched = allItems.Count;
    var paged = allItems.Skip(safeOffset).Take(safeLimit).ToList();

    return Results.Ok(new
    {
        totalVaultFiles = files.Length,
        totalMatched,
        offset = safeOffset,
        limit = safeLimit,
        items = paged
    });
});

app.MapPost("/api/vault/regenerate", async (HttpRequest req) =>
{
    var bodyText = await new StreamReader(req.Body).ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(bodyText))
    {
        return Results.BadRequest(new { error = "请提供物种名/Showdown 文本或 JSON 参数" });
    }

    string showdownText = bodyText.Trim();
    bool? forceShiny = null;
    string? overrideBall = null;

    if (showdownText.StartsWith("{"))
    {
        var node = JsonNode.Parse(showdownText);
        showdownText = node?["showdown"]?.GetValue<string>()
            ?? node?["text"]?.GetValue<string>()
            ?? node?["species"]?.GetValue<string>()
            ?? string.Empty;
        if (node?["shiny"] is JsonValue shinyVal && shinyVal.TryGetValue<bool>(out var bShiny))
        {
            forceShiny = bShiny;
        }
        overrideBall = node?["ball"]?.GetValue<string>();
    }

    if (string.IsNullOrWhiteSpace(showdownText))
    {
        return Results.BadRequest(new { error = "缺少有效的物种名或 Showdown 配置" });
    }

    var lines = showdownText.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
    if (lines.Count == 1 && !lines[0].Contains('@') && !lines[0].Contains(':'))
    {
        lines.Add("Level: 100");
    }
    if (!string.IsNullOrWhiteSpace(overrideBall) && !lines.Any(l => l.StartsWith("Ball:", StringComparison.OrdinalIgnoreCase)))
    {
        lines.Add($"Ball: {overrideBall.Trim()}");
    }

    var result = engine.GenerateFromShowdown(string.Join("\n", lines), forceShiny);
    if (!result.Success || result.Entity == null)
    {
        return Results.Ok(new
        {
            success = false,
            error = result.Error ?? "生成失败",
            legality = result.LegalityReport
        });
    }

    var savedPath = vault.SaveOrUpdateMaster(result.Entity);
    return Results.Ok(new
    {
        success = true,
        fileName = Path.GetFileName(savedPath),
        vaultCount = vault.Count(),
        species = result.Entity.Species,
        speciesName = GameInfo.Strings.Species[result.Entity.Species],
        originGame = ((GameVersion)result.Entity.Version).ToString(),
        ball = ((Ball)result.Entity.Ball).ToString(),
        isShiny = result.Entity.IsShiny,
        ribbonsCount = RibbonRules.GetRibbonCount(result.Entity),
        isValid = result.IsValid,
        legality = result.LegalityReport
    });
});

app.MapGet("/api/selftest", () =>
{
    var sample = """
        Eevee @ Choice Scarf
        Ability: Adaptability
        Level: 100
        - Quick Attack
        - Tackle
        """;
    var res = engine.GenerateFromShowdown(sample, null);
    return Results.Ok(new
    {
        ok = res.Success && res.IsValid,
        species = res.Entity?.Species,
        version = res.Entity != null ? ((GameVersion)res.Entity.Version).ToString() : null,
        ball = res.Entity != null ? ((Ball)res.Entity.Ball).ToString() : null,
        ribbons = res.Entity != null ? RibbonRules.GetRibbonCount(res.Entity) : 0,
        error = res.Error,
        legality = res.LegalityReport
    });
});

app.MapPost("/api/generate", async (HttpRequest req) =>
{
    var body = await new StreamReader(req.Body).ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(body))
    {
        return Results.BadRequest(new { error = "Empty Showdown text" });
    }

    bool? forceShiny = null;
    var showdown = body;
    if (body.TrimStart().StartsWith("{"))
    {
        var node = JsonNode.Parse(body);
        showdown = node?["showdown"]?.GetValue<string>() ?? node?["text"]?.GetValue<string>() ?? string.Empty;
        if (node?["shiny"] is JsonValue sv && sv.TryGetValue<bool>(out var sb))
        {
            forceShiny = sb;
        }
    }

    var res = engine.GenerateFromShowdown(showdown, forceShiny);
    if (!res.Success || res.Entity == null)
    {
        return Results.Ok(new
        {
            success = false,
            error = res.Error ?? "Generation failed",
            legality = res.LegalityReport
        });
    }

    var savedFile = vault.SaveOrUpdateMaster(res.Entity);
    var bytes = res.Entity.DecryptedPartyData;
    return Results.Ok(new
    {
        success = true,
        fileName = Path.GetFileName(savedFile),
        species = res.Entity.Species,
        speciesName = GameInfo.Strings.Species[res.Entity.Species],
        originGame = ((GameVersion)res.Entity.Version).ToString(),
        ball = ((Ball)res.Entity.Ball).ToString(),
        isShiny = res.Entity.IsShiny,
        ribbonsCount = RibbonRules.GetRibbonCount(res.Entity),
        isValid = res.IsValid,
        legality = res.LegalityReport,
        base64 = Convert.ToBase64String(bytes)
    });
});

app.MapPost("/api/audit", () =>
{
    var cases = new (string Name, string Showdown, bool? Shiny)[]
    {
        ("Eevee CXD non-shiny", "Eevee @ Leftovers\nLevel: 100\n- Tackle\n- Quick Attack", false),
        ("Eevee CXD shiny", "Eevee @ Leftovers\nLevel: 100\n- Tackle\n- Quick Attack", true),
        ("Umbreon CXD evo", "Umbreon @ Leftovers\nLevel: 100\n- Foul Play\n- Wish", false),
        ("Sylveon CXD evo", "Sylveon @ Pixie Plate\nLevel: 100\n- Moonblast\n- Hyper Voice", false),
        ("Ursaluna CXD evo", "Ursaluna @ Flame Orb\nLevel: 100\n- Facade\n- Headlong Rush", false),
        ("Gengar Gen3 Luxury", "Gengar @ Gengarite\nLevel: 100\n- Shadow Ball\n- Sludge Bomb", false),
        ("Tyranitar ancient", "Tyranitar @ Assault Vest\nLevel: 100\n- Rock Slide\n- Knock Off", false),
        ("Dondozo Gen9", "Dondozo @ Leftovers\nLevel: 100\n- Wave Crash\n- Order Up", false),
        ("Tatsugiri Gen9", "Tatsugiri @ Eviolite\nLevel: 100\n- Muddy Water\n- Dragon Pulse", false)
    };

    var identitySet = new HashSet<string>();
    var duplicateIdentities = 0;
    var results = new List<object>();

    foreach (var (name, sd, shiny) in cases)
    {
        var r = engine.GenerateFromShowdown(sd, shiny);
        var idKey = r.Entity != null ? $"{r.Entity.Species}:{r.Entity.EncryptionConstant:X8}:{r.Entity.PID:X8}:{r.Entity.ID32}" : "NONE";
        if (r.Entity != null && !identitySet.Add(idKey))
        {
            duplicateIdentities++;
        }

        results.Add(new
        {
            @case = name,
            success = r.Success,
            isValid = r.IsValid,
            species = r.Entity?.Species,
            originGame = r.Entity != null ? ((GameVersion)resOrFallback(r.Entity)).ToString() : null,
            ball = r.Entity != null ? ((Ball)r.Entity.Ball).ToString() : null,
            isShiny = r.Entity?.IsShiny,
            ribbons = r.Entity != null ? RibbonRules.GetRibbonCount(r.Entity) : 0,
            error = r.Error
        });
    }

    var passed = results.Count(x => ((dynamic)x).success == true && ((dynamic)x).isValid == true);
    return Results.Ok(new
    {
        total = cases.Length,
        passed,
        failed = cases.Length - passed,
        duplicateIdentities,
        results
    });
});

static GameVersion resOrFallback(PKM pkm) => (GameVersion)pkm.Version;

app.Run("http://0.0.0.0:8080");
