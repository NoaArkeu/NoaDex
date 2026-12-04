using System.IO.Compression;
using System.Text.RegularExpressions;
using PKHeX.Core;
using PKHeX.Core.AutoMod;
using PkGenerator.Engine;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

APILegality.SetAllLegalRibbons = true;
APILegality.SetMatchingBalls = true;
APILegality.ForceSpecifiedBall = true;
APILegality.UseCompetitiveMarkings = true;
APILegality.AllowTrainerOverride = false;
APILegality.Timeout = 6;

var exportDir = Environment.GetEnvironmentVariable("PK_EXPORT_DIR");

// 后台全图鉴预生成任务状态
var prebuildLock = new object();
bool isPrebuilding = false;
int prebuildCurrent = 0;
int prebuildTotal = 0;
string prebuildStatusText = "空闲";

app.MapPost("/api/generate", async (HttpContext httpContext, GenerateRequest req) =>
{
    if (string.IsNullOrWhiteSpace(req.Text))
        return Results.BadRequest(new { error = "输入内容不能为空" });

    var blocks = Regex.Split(req.Text.Trim(), @"\r?\n\s*\r?\n")
                      .Where(b => !string.IsNullOrWhiteSpace(b))
                      .ToList();

    var results = new List<CollectorResult>();

    foreach (var rawBlock in blocks)
    {
        var lines = rawBlock.Split('\n').Select(l => l.Trim()).Where(l => !string.IsNullOrEmpty(l)).ToList();
        string? forceContainer = req.ForceContainer;
        string honorMode = string.IsNullOrWhiteSpace(req.HonorMode) ? "HighestHonor" : req.HonorMode;

        var gameLine = lines.FirstOrDefault(l => l.StartsWith("// Game:", StringComparison.OrdinalIgnoreCase));
        if (gameLine != null)
        {
            var val = gameLine.Split(':')[1].Trim().ToUpperInvariant();
            if (val != "AUTO") forceContainer = val;
            lines.Remove(gameLine);
        }

        var modeLine = lines.FirstOrDefault(l => l.StartsWith("// Mode:", StringComparison.OrdinalIgnoreCase));
        if (modeLine != null)
        {
            honorMode = modeLine.Split(':')[1].Trim();
            lines.Remove(modeLine);
        }

        var showdownText = string.Join("\n", lines);

        try
        {
            var result = CollectorEngine.GenerateBest(showdownText, forceContainer, honorMode);

            if (!string.IsNullOrWhiteSpace(exportDir) && Directory.Exists(exportDir))
            {
                await File.WriteAllBytesAsync(Path.Combine(exportDir, result.FileName), result.RawBytes);
            }

            results.Add(result);
        }
        catch (Exception ex)
        {
            return Results.BadRequest(new { error = $"生成失败：{ex.Message}" });
        }
    }

    var summaryList = results.Select(r =>
        $"{r.FileName} | {r.OriginDescription} | 综合评分:{r.Score} | {string.Join(" · ", r.Highlights)}"
    );
    httpContext.Response.Headers.Append("X-Pk-Summary", Uri.EscapeDataString(string.Join("\n", summaryList)));

    if (results.Count == 1)
    {
        var item = results[0];
        return Results.File(item.RawBytes, "application/octet-stream", item.FileName);
    }
    else
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var item in results)
            {
                var entry = zip.CreateEntry(item.FileName);
                using var entryStream = entry.Open();
                await entryStream.WriteAsync(item.RawBytes);
            }
        }
        return Results.File(ms.ToArray(), "application/zip", $"Collector_Batch_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
    }
});

// 查看全图鉴母版库状态与预构建进度
app.MapGet("/api/templates", () => Results.Ok(new
{
    VaultCount = MasterTemplateVault.Count,
    Prebuild = new
    {
        Running = isPrebuilding,
        Current = prebuildCurrent,
        Total = prebuildTotal,
        Status = prebuildStatusText
    },
    Templates = MasterTemplateVault.GetAll().Take(100)
}));

// 启动后台全图鉴（1~1025）最高荣誉母版一键预生成（支持按范围分批或全量挂机）
app.MapPost("/api/templates/prebuild", (PrebuildRequest? req) =>
{
    ushort start = req?.StartSpecies ?? 1;
    ushort end = req?.EndSpecies ?? 1025;
    string mode = string.IsNullOrWhiteSpace(req?.HonorMode) ? "HighestHonor" : req.HonorMode;

    lock (prebuildLock)
    {
        if (isPrebuilding)
            return Results.Conflict(new { error = "后台全图鉴母版预生成任务已在运行中", prebuildCurrent, prebuildTotal, prebuildStatusText });

        isPrebuilding = true;
        prebuildCurrent = 0;
        prebuildTotal = Math.Max(0, end - start + 1);
        prebuildStatusText = $"正在初始化 #{start} ~ #{end} ({mode})...";
    }

    _ = Task.Run(() =>
    {
        try
        {
            for (ushort sp = start; sp <= end; sp++)
            {
                var (ok, msg, _) = CollectorEngine.PrebuildSpeciesTemplate(sp, 0, mode);
                lock (prebuildLock)
                {
                    prebuildCurrent = sp - start + 1;
                    string name = sp < GameInfo.Strings.Species.Count ? GameInfo.Strings.Species[sp] : $"#{sp}";
                    prebuildStatusText = $"[{prebuildCurrent}/{prebuildTotal}] #{sp:0000} {name}: {(ok ? msg : "跳过(" + msg + ")")}";
                }
            }
            lock (prebuildLock)
            {
                prebuildStatusText = $"完成！母版库当前共 {MasterTemplateVault.Count} 个物种母版";
            }
        }
        finally
        {
            lock (prebuildLock)
            {
                isPrebuilding = false;
            }
        }
    });

    return Results.Accepted("/api/templates", new { Started = true, StartSpecies = start, EndSpecies = end, HonorMode = mode });
});

// 内置端到端全自动烟雾测试接口：实测 6 大核心场景（含母版库入库、母版二次秒出 + XDRNG/LCRNG 随机 PID/EC/TID/SID 重铸）
app.MapGet("/api/selftest", () =>
{
    var testCases = new[]
    {
        new
        {
            Name = "测试用例1：班基拉斯首次建库（NGC竞技场CXD出生 + 地球奖章 + 现代拍落配招 + 存入母版库）",
            HonorMode = "HighestHonor",
            Set = """
                  Tyranitar @ Assault Vest
                  Ability: Sand Stream
                  Level: 100
                  Shiny: Yes
                  Adamant Nature
                  EVs: 252 HP / 252 Atk / 4 SpD
                  - Rock Slide
                  - Knock Off
                  - Low Kick
                  - Protect
                  """
        },
        new
        {
            Name = "测试用例2：沙奈朵（Gen3起源 + 35奖章 + 现代月亮之力配招 + ♀ + 存入母版库）",
            HonorMode = "HighestHonor",
            Set = """
                  Gardevoir @ Choice Specs
                  Ability: Trace
                  Level: 100
                  Shiny: Yes
                  Timid Nature
                  EVs: 4 HP / 252 SpA / 252 Spe
                  - Moonblast
                  - Psychic
                  - Shadow Ball
                  - Trick
                  """
        },
        new
        {
            Name = "测试用例3：闪光君主蛇（剑盾无签证 -> 自动路由PK7究极日月 + Gen5起源 + ♀）",
            HonorMode = "HighestHonor",
            Set = """
                  Serperior @ Leftovers
                  Ability: Contrary
                  Level: 100
                  Shiny: Yes
                  Timid Nature
                  EVs: 4 HP / 252 SpA / 252 Spe
                  - Leaf Storm
                  - Dragon Pulse
                  - Glare
                  - Substitute
                  """
        },
        new
        {
            Name = "测试用例4：闪光振翼发（朱版限定悖谬种 -> 原生PK9 + 0攻5V + 朱紫证章）",
            HonorMode = "HighestHonor",
            Set = """
                  Flutter Mane @ Booster Energy
                  Ability: Protosynthesis
                  Level: 100
                  Shiny: Yes
                  Tera Type: Fairy
                  Timid Nature
                  EVs: 4 HP / 252 SpA / 252 Spe
                  - Moonblast
                  - Shadow Ball
                  - Icy Wind
                  - Protect
                  """
        },
        new
        {
            Name = "测试用例5：《宝可梦 冠军》32制点数+Mega石换算（耿鬼 @ Gengarite -> Gen3 35奖章 PK8）",
            HonorMode = "HighestHonor",
            Set = """
                  Gengar @ Gengarite
                  Ability: Cursed Body
                  Level: 100
                  Shiny: Yes
                  Timid Nature
                  EVs: 32 HP / 1 Def / 1 SpA / 24 SpD / 8 Spe
                  - Shadow Ball
                  - Sludge Bomb
                  - Perish Song
                  - Protect
                  """
        }
    };

    var reports = new List<object>();
    bool allPassed = true;

    foreach (var tc in testCases)
    {
        try
        {
            var res = CollectorEngine.GenerateBest(tc.Set, null, tc.HonorMode);
            var la = new LegalityAnalysis(res.Pokemon);
            bool valid = la.Valid;
            if (!valid) allPassed = false;

            reports.Add(new
            {
                tc.Name,
                Passed = valid,
                res.FileName,
                res.ContainerFormat,
                res.OriginDescription,
                res.RibbonAndMarkCount,
                res.HasEarthRibbon,
                res.FromMasterVault,
                res.Score,
                PID = $"{res.Pokemon.PID:X8}",
                EC = $"{res.Pokemon.EncryptionConstant:X8}",
                TID = res.Pokemon.DisplayTID,
                Highlights = string.Join(" | ", res.Highlights),
                LegalityReport = valid ? "100% Green Check (合法)" : la.Report()
            });
        }
        catch (Exception ex)
        {
            allPassed = false;
            reports.Add(new
            {
                tc.Name,
                Passed = false,
                Error = ex.Message
            });
        }
    }

    // 测试用例6：基于已入库的班基拉斯母版，连续秒出 2 只新配招班基拉斯，验证均命中母版库、保住地球奖章且 PID/EC/TID 全独立
    try
    {
        string tyraSetA = """
                          Tyranitar @ Choice Band
                          Ability: Sand Stream
                          Level: 100
                          Shiny: Yes
                          Jolly Nature
                          EVs: 252 Atk / 4 SpD / 252 Spe
                          - Stone Edge
                          - Crunch
                          - Earthquake
                          - Ice Punch
                          """;
        string tyraSetB = """
                          Tyranitar @ Leftovers
                          Ability: Sand Stream
                          Level: 100
                          Shiny: Yes
                          Careful Nature
                          EVs: 252 HP / 4 Def / 252 SpD
                          - Rock Slide
                          - Knock Off
                          - Stealth Rock
                          - Thunder Wave
                          """;

        var copy1 = CollectorEngine.GenerateBest(tyraSetA, null, "HighestHonor");
        var copy2 = CollectorEngine.GenerateBest(tyraSetB, null, "HighestHonor");

        bool uniqueIdentity =
            copy1.Pokemon.PID != copy2.Pokemon.PID &&
            copy1.Pokemon.EncryptionConstant != copy2.Pokemon.EncryptionConstant &&
            copy1.Pokemon.TID16 != copy2.Pokemon.TID16;

        bool bothFromVault = copy1.FromMasterVault && copy2.FromMasterVault;
        bool bothLegal = new LegalityAnalysis(copy1.Pokemon).Valid && new LegalityAnalysis(copy2.Pokemon).Valid;
        bool passed = uniqueIdentity && bothLegal && bothFromVault && copy1.HasEarthRibbon && copy2.HasEarthRibbon;
        if (!passed) allPassed = false;

        reports.Add(new
        {
            Name = "测试用例6：母版库秒出 + XDRNG随机PID/EC/TID重铸防克隆校验（连续生成2只不同配招地球奖章班基拉斯）",
            Passed = passed,
            Copy1 = $"Vault:{copy1.FromMasterVault} PID:{copy1.Pokemon.PID:X8} EC:{copy1.Pokemon.EncryptionConstant:X8} TID:{copy1.Pokemon.DisplayTID:D5} Earth:{copy1.HasEarthRibbon}",
            Copy2 = $"Vault:{copy2.FromMasterVault} PID:{copy2.Pokemon.PID:X8} EC:{copy2.Pokemon.EncryptionConstant:X8} TID:{copy2.Pokemon.DisplayTID:D5} Earth:{copy2.HasEarthRibbon}",
            BothFromVault = bothFromVault,
            UniqueIdentity = uniqueIdentity,
            BothLegal = bothLegal
        });
    }
    catch (Exception ex)
    {
        allPassed = false;
        reports.Add(new
        {
            Name = "测试用例6：母版库秒出 + XDRNG随机PID/EC/TID重铸防克隆校验",
            Passed = false,
            Error = ex.Message
        });
    }

    return Results.Ok(new
    {
        AllPassed = allPassed,
        VaultTemplatesCount = MasterTemplateVault.Count,
        TestedAt = DateTime.UtcNow,
        Results = reports
    });
});

app.MapGet("/api/health", () => Results.Ok(new { status = "healthy", vaultCount = MasterTemplateVault.Count, time = DateTime.UtcNow }));

app.Run("http://0.0.0.0:8080");

record GenerateRequest(string Text, string? ForceContainer = null, string? HonorMode = null);
record PrebuildRequest(ushort StartSpecies = 1, ushort EndSpecies = 1025, string? HonorMode = null);
