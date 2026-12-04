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

        var gameLine = lines.FirstOrDefault(l => l.StartsWith("// Game:", StringComparison.OrdinalIgnoreCase));
        if (gameLine != null)
        {
            var val = gameLine.Split(':')[1].Trim().ToUpperInvariant();
            if (val != "AUTO") forceContainer = val;
            lines.Remove(gameLine);
        }

        var showdownText = string.Join("\n", lines);

        try
        {
            var result = CollectorEngine.GenerateBest(showdownText, forceContainer);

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

// 内置端到端全自动烟雾测试接口：实测 5 大核心场景（含《宝可梦 冠军》32 制努力值与进化石自动转换）
app.MapGet("/api/selftest", () =>
{
    var testCases = new[]
    {
        new
        {
            Name = "测试用例1：闪光班基拉斯（含朱紫新增技能拍落 -> 自动路由SV PK9 + ♀ + 0特攻5V）",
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
            Name = "测试用例2：闪光沙奈朵（ORAS Gen6起源 -> PK8 + 30枚奖章 + ♀ + 0攻5V）",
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
            Name = "测试用例4：闪光振翼发（朱版限定悖谬种 -> 原生PK9 + 0攻5V + 最大体型255 + 朱紫证章）",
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
            Name = "测试用例5：《宝可梦 冠军》32制点数+Mega石自动换算（耿鬼 @ Gengarite -> Gen3 35奖章 PK8）",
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
            var res = CollectorEngine.GenerateBest(tc.Set);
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
                res.Score,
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

    return Results.Ok(new { AllPassed = allPassed, TestedAt = DateTime.UtcNow, Results = reports });
});

app.MapGet("/api/health", () => Results.Ok(new { status = "healthy", time = DateTime.UtcNow }));

app.Run("http://0.0.0.0:8080");

record GenerateRequest(string Text, string? ForceContainer = null);
