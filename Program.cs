using System.Text.Json.Nodes;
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

var exportDir = Environment.GetEnvironmentVariable("PK_EXPORT_DIR") ?? (Directory.Exists("exports") ? "exports" : null);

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

        bool hasExplicitShinyLine = lines.Any(l => l.StartsWith("Shiny:", StringComparison.OrdinalIgnoreCase));
        bool hasCherishBall = lines.Any(l => l.StartsWith("Ball:", StringComparison.OrdinalIgnoreCase) && l.Contains("Cherish", StringComparison.OrdinalIgnoreCase));
        if (!hasExplicitShinyLine && !hasCherishBall &&
            (req.DefaultShiny == true || string.Equals(honorMode, "ForceShiny", StringComparison.OrdinalIgnoreCase)))
        {
            lines.Add("Shiny: Yes");
        }

        var showdownText = string.Join("\n", lines);

        try
        {
            var result = CollectorEngine.GenerateBest(showdownText, forceContainer, honorMode, req.TargetTrainerName, req.TargetLanguage);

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
            Name = "测试用例2：沙奈朵（NGC暗黑净化CXD起源 + 地球奖章 + 全奖章PK8 + 现代月亮之力配招 + ♀ + 存入母版库）",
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
                          - Knock Off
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

    // 测试用例7：全勤跨世代 NGC 净化名单（42+ 枚奖章全贯 + 连续生成 PID/EC/TID 独立校验）
    try
    {
        var ngcSamples = new[] { "Snorlax", "Heracross", "Mamoswine", "Gallade", "Froslass", "Magnezone", "Dusknoir", "Golduck" };
        var ngcDetails = new List<string>();
        bool ngcPassed = true;

        foreach (var sp in ngcSamples)
        {
            var r1 = CollectorEngine.GenerateBest($"{sp}\nLevel: 100\nShiny: Yes", null, "HighestHonor");
            var r2 = CollectorEngine.GenerateBest($"{sp}\nLevel: 100\nShiny: Yes", null, "HighestHonor");
            bool v1 = new LegalityAnalysis(r1.Pokemon).Valid;
            bool v2 = new LegalityAnalysis(r2.Pokemon).Valid;
            bool uniq = r1.Pokemon.PID != r2.Pokemon.PID &&
                        r1.Pokemon.EncryptionConstant != r2.Pokemon.EncryptionConstant &&
                        r1.Pokemon.TID16 != r2.Pokemon.TID16;
            int minRibbons = r1.ContainerFormat == "PK9" ? 42 : 37;
            bool ok = v1 && v2 && uniq && r1.HasEarthRibbon && r2.HasEarthRibbon && r1.RibbonAndMarkCount >= minRibbons && r2.RibbonAndMarkCount >= minRibbons;
            if (!ok) ngcPassed = false;
            ngcDetails.Add($"{sp}:{r1.ContainerFormat}/{r1.RibbonAndMarkCount}R/Earth={r1.HasEarthRibbon}/Valid={v1}&{v2}/Uniq={uniq}");
        }

        if (!ngcPassed) allPassed = false;
        reports.Add(new
        {
            Name = "测试用例7：42枚奖章全贯NGC净化名单（卡比兽/赫拉克罗斯/象牙猪/艾路雷朵/雪妖女/自爆磁怪/黑夜魔灵/哥达鸭）",
            Passed = ngcPassed,
            Details = string.Join(" | ", ngcDetails)
        });
    }
    catch (Exception ex)
    {
        allPassed = false;
        reports.Add(new
        {
            Name = "测试用例7：42枚奖章全贯NGC净化名单",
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


// 自动化批量回归校验接口（校验绿勾、球种规则、NGC/远古起源、进化链回溯、32制510满值、独立PID/EC/TID）
app.MapPost("/api/audit", () =>
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var auditCases = new List<(string Group, string Name, string Set, string? ForceContainer, string HonorMode, string? ExpectedOrigin, bool? ExpectedEarth, bool? ExpectedShiny, Ball? ExpectedBall, Ball? ForbiddenBall, int? ExpectedEvSum, bool CheckUnique)>
    {
        // A. 伊布家族全进化链（非闪与闪光均走 XD CXD，绝不劫持为贵重球/ORAS孵蛋，且每次独立 TID/PID）
        ("Eevee-CXD", "Eevee (Non-Shiny)", "Eevee\nLevel: 100", null, "HighestHonor", "CXD", null, false, null, Ball.Cherish, null, true),
        ("Eevee-CXD", "Eevee (Shiny)", "Eevee\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", null, true, null, Ball.Cherish, null, true),
        ("Eevee-CXD", "Vaporeon (Shiny)", "Vaporeon\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", null, true, null, Ball.Cherish, null, true),
        ("Eevee-CXD", "Jolteon (Shiny)", "Jolteon\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", null, true, null, Ball.Cherish, null, false),
        ("Eevee-CXD", "Flareon (Shiny)", "Flareon\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", null, true, null, Ball.Cherish, null, false),
        ("Eevee-CXD", "Espeon (Shiny)", "Espeon\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", null, true, null, Ball.Cherish, null, true),
        ("Eevee-CXD", "Umbreon (Shiny)", "Umbreon\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", null, true, null, Ball.Cherish, null, true),
        ("Eevee-CXD", "Leafeon (Shiny)", "Leafeon\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", null, true, null, Ball.Cherish, null, true),
        ("Eevee-CXD", "Glaceon (Shiny)", "Glaceon\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", null, true, null, Ball.Cherish, null, true),
        ("Eevee-CXD", "Sylveon (Shiny)", "Sylveon\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", null, true, null, Ball.Cherish, null, true),

        // B. 跨世代 NGC 暗黑净化进化链（含 Gen4/8/9 新增进化型 -> 回溯 CXD 拿地球奖章 + 稀有球）
        ("NGC-Evo", "Ursaluna (Shadow Teddiursa)", "Ursaluna\nAbility: Guts\nLevel: 100\nShiny: Yes\nEVs: 252 HP / 252 Atk / 4 SpD\n- Facade", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, 510, true),
        ("NGC-Evo", "Kleavor (Shadow Scyther)", "Kleavor\nAbility: Sharpness\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, true),
        ("NGC-Evo", "Wyrdeer (Colo Stantler)", "Wyrdeer\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, true, null, Ball.Cherish, null, true),
        ("NGC-Evo", "Annihilape (Shadow Primeape)", "Annihilape\nAbility: Defiant\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Dudunsparce (Colo Dunsparce)", "Dudunsparce\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, true, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Togekiss (Shadow Togepi)", "Togekiss\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Electivire (Shadow Electabuzz)", "Electivire\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Magmortar (Shadow Magmar)", "Magmortar\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Rhyperior (Shadow Rhydon)", "Rhyperior\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Tangrowth (Shadow Tangela)", "Tangrowth\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Lickilicky (Shadow Lickitung)", "Lickilicky\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Honchkrow (Colo Murkrow)", "Honchkrow\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, true, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Mismagius (Colo Misdreavus)", "Mismagius\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, true, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Ambipom (Colo Aipom)", "Ambipom\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, true, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Yanmega (Colo Yanma)", "Yanmega\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, true, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Gliscor (Colo Gligar)", "Gliscor\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, true, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Probopass (Shadow Nosepass)", "Probopass\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Roserade (Shadow Roselia)", "Roserade\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Magnezone (Shadow Magneton)", "Magnezone\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, true),
        ("NGC-Evo", "Gallade (Shadow Ralts M)", "Gallade\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Froslass (Shadow Snorunt F)", "Froslass\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Mamoswine (Shadow Swinub)", "Mamoswine\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Dusknoir (Shadow Duskull)", "Dusknoir\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, null, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Weavile (Colo Sneasel)", "Weavile\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, true, null, Ball.Cherish, null, false),
        ("NGC-Evo", "Snorlax (Shadow Non-Shiny Req)", "Snorlax\nLevel: 100", null, "HighestHonor", "CXD", true, false, null, Ball.Cherish, null, true),
        ("NGC-Evo", "Tyranitar (Colo Pupitar)", "Tyranitar\nLevel: 100\nShiny: Yes", null, "HighestHonor", "CXD", true, true, null, Ball.Cherish, null, true),

        // C. 非 CXD 跨世代远古进化（奇麒麟 -> Gen3绿宝石, 仆斩将军 -> Gen5黑2）
        ("Ancient-Evo", "Farigiraf (Gen3 Girafarig)", "Farigiraf\nLevel: 100\nShiny: Yes", null, "HighestHonor", "E|FR|LG", null, true, null, Ball.Cherish, null, false),
        ("Ancient-Evo", "Kingambit (Gen5/6 Pawniard)", "Kingambit\nLevel: 100\nShiny: Yes", null, "HighestHonor", "B2|W2|X|Y|OR|AS", null, true, null, Ball.Cherish, null, false),

        // D. 球种约定、不劫持非闪、显式贵重球礼物与 32制/510满值校验
        ("Ball-Rules", "Rillaboom Non-Shiny (Not Cherish/Not Shiny)", "Rillaboom\nAbility: Grassy Surge\nLevel: 100\n- Fake Out", null, "HighestHonor", null, null, false, null, Ball.Cherish, null, false),
        ("Ball-Rules", "Incineroar Non-Shiny (Not Cherish/Not Shiny)", "Incineroar\nAbility: Intimidate\nLevel: 100\n- Fake Out", null, "HighestHonor", null, null, false, null, Ball.Cherish, null, false),
        ("Ball-Rules", "Incineroar Explicit Ball: Cherish (Wolfe WC9)", "Incineroar\nAbility: Intimidate\nLevel: 100\nBall: Cherish\n- Fake Out\n- Flare Blitz\n- Parting Shot\n- Knock Off", null, "HighestHonor", null, null, false, Ball.Cherish, null, null, false),
        ("Ball-Rules", "Rillaboom Explicit Ball: Cherish (Wei Chyr WC9)", "Rillaboom\nAbility: Grassy Surge\nLevel: 100\nBall: Cherish\n- Fake Out\n- Grassy Glide\n- Wood Hammer\n- High Horsepower", null, "HighestHonor", null, null, false, Ball.Cherish, null, null, false),
        ("Ball-Rules", "Gengar 32-pt + Gengarite (Not Poke, 510 EVs)", "Gengar @ Gengarite\nAbility: Cursed Body\nLevel: 100\nShiny: Yes\nTimid Nature\nEVs: 32 HP / 1 Def / 1 SpA / 24 SpD / 8 Spe\n- Shadow Ball\n- Sludge Bomb\n- Perish Song\n- Protect", null, "HighestHonor", null, null, true, null, Ball.Poke, 510, false),
        ("Ball-Rules", "Gengar Explicit Ball: Moon (HG/SS)", "Gengar\nLevel: 100\nShiny: Yes\nBall: Moon", null, "HighestHonor", "HG|SS", null, true, Ball.Moon, null, null, false),
        ("Ball-Rules", "Flutter Mane (PK9)", "Flutter Mane @ Booster Energy\nAbility: Protosynthesis\nLevel: 100\nShiny: Yes\nTera Type: Fairy\nTimid Nature\nEVs: 4 HP / 252 SpA / 252 Spe\n- Moonblast\n- Shadow Ball\n- Icy Wind\n- Protect", null, "HighestHonor", "SL|VL", null, true, null, Ball.Poke, 510, false)
    };

    int passed = 0;
    var failures = new List<object>();
    var groupStats = new Dictionary<string, int[]>();

    foreach (var tc in auditCases)
    {
        if (!groupStats.TryGetValue(tc.Group, out var gs)) { gs = new int[2]; groupStats[tc.Group] = gs; }
        gs[0]++;
        try
        {
            var r1 = CollectorEngine.GenerateBest(tc.Set, tc.ForceContainer, tc.HonorMode, "Noa", "ENG");
            var pk = r1.Pokemon;
            var la = new LegalityAnalysis(pk);
            var errs = new List<string>();

            if (!la.Valid) errs.Add($"Invalid: {la.Report().Replace("\n", "; ")}");
            if (tc.ExpectedOrigin != null && !tc.ExpectedOrigin.Split('|').Any(v => string.Equals(pk.Version.ToString(), v, StringComparison.OrdinalIgnoreCase)))
                errs.Add($"Origin expected {tc.ExpectedOrigin}, got {pk.Version}");
            if (tc.ExpectedEarth.HasValue && r1.HasEarthRibbon != tc.ExpectedEarth.Value)
                errs.Add($"Earth expected {tc.ExpectedEarth.Value}, got {r1.HasEarthRibbon}");
            if (tc.ExpectedShiny.HasValue && pk.IsShiny != tc.ExpectedShiny.Value)
                errs.Add($"Shiny expected {tc.ExpectedShiny.Value}, got {pk.IsShiny}");
            if (tc.ExpectedBall.HasValue && (Ball)pk.Ball != tc.ExpectedBall.Value)
                errs.Add($"Ball expected {tc.ExpectedBall.Value}, got {(Ball)pk.Ball}");
            if (tc.ForbiddenBall.HasValue && (Ball)pk.Ball == tc.ForbiddenBall.Value)
                errs.Add($"Forbidden ball {(Ball)pk.Ball} chosen");
            if (tc.ExpectedEvSum.HasValue && pk.EVTotal != tc.ExpectedEvSum.Value)
                errs.Add($"EVSum expected {tc.ExpectedEvSum.Value}, got {pk.EVTotal}");

            if (tc.CheckUnique)
            {
                var r2 = CollectorEngine.GenerateBest(tc.Set, tc.ForceContainer, tc.HonorMode, "Noa", "ENG");
                if (!new LegalityAnalysis(r2.Pokemon).Valid)
                    errs.Add("2nd generation Invalid");
                if (r1.Pokemon.PID == r2.Pokemon.PID || r1.Pokemon.EncryptionConstant == r2.Pokemon.EncryptionConstant || r1.Pokemon.TID16 == r2.Pokemon.TID16)
                    errs.Add($"Identity collision on repeat: R1({r1.Pokemon.PID:X8}/{r1.Pokemon.DisplayTID}) vs R2({r2.Pokemon.PID:X8}/{r2.Pokemon.DisplayTID})");
            }

            if (errs.Count == 0)
            {
                passed++;
                gs[1]++;
            }
            else
            {
                failures.Add(new
                {
                    tc.Group,
                    tc.Name,
                    Origin = pk.Version.ToString(),
                    Container = r1.ContainerFormat,
                    Ball = ((Ball)pk.Ball).ToString(),
                    Shiny = pk.IsShiny,
                    Ribbons = r1.RibbonAndMarkCount,
                    Earth = r1.HasEarthRibbon,
                    OT = pk.OriginalTrainerName,
                    Reasons = errs
                });
            }
        }
        catch (Exception ex)
        {
            failures.Add(new { tc.Group, tc.Name, Reasons = new[] { ex.Message } });
        }
    }

    sw.Stop();
    int total = auditCases.Count;
    return Results.Ok(new
    {
        Total = total,
        Passed = passed,
        Failed = total - passed,
        PassRate = $"{(passed * 100.0 / total):F1}%",
        ElapsedMs = sw.ElapsedMilliseconds,
        VaultTemplatesCount = MasterTemplateVault.Count,
        GroupSummary = groupStats.ToDictionary(kv => kv.Key, kv => $"{kv.Value[1]}/{kv.Value[0]}"),
        Failures = failures
    });
});


static GameStrings GetZhStrings() => GameInfo.GetStrings("zh-Hans") ?? GameInfo.Strings;

static string GetOriginZh(GameVersion ver) => ver switch
{
    GameVersion.CXD or GameVersion.XD or GameVersion.COLO => "NGC 暗之旋风/竞技场 (CXD)",
    GameVersion.E   => "绿宝石 (E)",
    GameVersion.FR  => "火红 (FR)",
    GameVersion.LG  => "叶绿 (LG)",
    GameVersion.R   => "红宝石 (R)",
    GameVersion.S   => "蓝宝石 (S)",
    GameVersion.C   => "水晶 (C)",
    GameVersion.GD  => "金 (GD)",
    GameVersion.SI  => "银 (SI)",
    GameVersion.HG  => "心金 (HG)",
    GameVersion.SS  => "魂银 (SS)",
    GameVersion.Pt  => "白金 (Pt)",
    GameVersion.D   => "钻石 (D)",
    GameVersion.P   => "珍珠 (P)",
    GameVersion.B   => "黑 (B)",
    GameVersion.W   => "白 (W)",
    GameVersion.B2  => "黑2 (B2)",
    GameVersion.W2  => "白2 (W2)",
    GameVersion.X   => "X",
    GameVersion.Y   => "Y",
    GameVersion.OR  => "终极红宝石 (OR)",
    GameVersion.AS  => "始源蓝宝石 (AS)",
    GameVersion.SN  => "太阳 (SN)",
    GameVersion.MN  => "月亮 (MN)",
    GameVersion.US  => "究极之日 (US)",
    GameVersion.UM  => "究极之月 (UM)",
    GameVersion.SW  => "剑 (SW)",
    GameVersion.SH  => "盾 (SH)",
    GameVersion.PLA => "传说 阿尔宙斯 (PLA)",
    GameVersion.BD  => "晶灿钻石 (BD)",
    GameVersion.SP  => "明亮珍珠 (SP)",
    GameVersion.SL  => "朱 (SL)",
    GameVersion.VL  => "紫 (VL)",
    _               => ver.ToString()
};

static string GetBallZh(Ball b, GameStrings zh)
{
    int idx = (int)b;
    if (idx > 0 && idx < zh.balllist.Length && !string.IsNullOrWhiteSpace(zh.balllist[idx]))
        return zh.balllist[idx];
    return b.ToString();
}

static string ResolveZhSpeciesName(string raw, GameStrings zh)
{
    string trimmed = raw.Trim();
    if (trimmed is "Nidoran♂" or "尼多朗") return "Nidoran-M";
    if (trimmed is "Nidoran♀" or "尼多兰") return "Nidoran-F";
    for (int i = 1; i < zh.Species.Count && i < GameInfo.Strings.Species.Count; i++)
    {
        if (string.Equals(zh.Species[i], trimmed, StringComparison.OrdinalIgnoreCase))
        {
            return i switch
            {
                32 => "Nidoran-M",
                29 => "Nidoran-F",
                _ => GameInfo.Strings.Species[i]
            };
        }
    }
    return trimmed;
}

static string ResolveZhBallName(string raw, GameStrings zh)
{
    string trimmed = raw.Trim();
    for (int i = 1; i < zh.balllist.Length; i++)
    {
        if (string.Equals(zh.balllist[i], trimmed, StringComparison.OrdinalIgnoreCase) ||
            zh.balllist[i].Replace("球", "").Equals(trimmed.Replace("球", ""), StringComparison.OrdinalIgnoreCase))
            return ((Ball)i).ToString();
    }
    return trimmed;
}

static int InferDexGen(int species) => species switch
{
    <= 151 => 1, <= 251 => 2, <= 386 => 3, <= 493 => 4,
    <= 649 => 5, <= 721 => 6, <= 809 => 7, <= 905 => 8, _ => 9
};

static (int TotalFiles, List<(string FileName, string FullPath, byte[] RawBytes, PKM? Pkm, string SpeciesZh, string SpeciesEn, int Gen, string BallEn, string BallZh, string OriginEn, string OriginZh, bool IsShiny, bool HasEarthRibbon, int RibbonsCount)> Items)
    ScanAndFilterVault(string? q, int? gen, string? ball, int? shiny, GameStrings zh)
{
    var query = (q ?? string.Empty).Trim();
    var vaultDir = MasterTemplateVault.StorageDirectory;
    var files = Directory.Exists(vaultDir)
        ? Directory.GetFiles(vaultDir, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                     && !f.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)
                     && !f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToArray()
        : Array.Empty<string>();

    var list = new List<(string, string, byte[], PKM?, string, string, int, string, string, string, string, bool, bool, int)>();
    foreach (var file in files)
    {
        var fileName = Path.GetFileName(file);
        var rawBytes = File.ReadAllBytes(file);
        PKM? pkm = null;
        try { pkm = EntityFormat.GetFromBytes(rawBytes); } catch { }
        if (pkm == null || pkm.Species == 0)
        {
            if (string.IsNullOrEmpty(query) || fileName.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                list.Add((fileName, file, rawBytes, null, fileName, fileName, 0, "Unknown", "未知球种", "Unknown", "未知起源", false, false, 0));
            }
            continue;
        }

        var speciesId = pkm.Species;
        var speciesNameEn = speciesId < GameInfo.Strings.Species.Count
            ? GameInfo.Strings.Species[speciesId]
            : $"Species#{speciesId}";
        var speciesNameZh = speciesId < zh.Species.Count && !string.IsNullOrWhiteSpace(zh.Species[speciesId])
            ? zh.Species[speciesId]
            : speciesNameEn;
        var itemGen = InferDexGen(speciesId);
        var ballEnum = (Ball)pkm.Ball;
        var ballNameEn = ballEnum.ToString();
        var ballNameZh = GetBallZh(ballEnum, zh);
        var originGameEn = pkm.Version.ToString();
        var originGameZh = GetOriginZh(pkm.Version);
        var isShiny = pkm.IsShiny;
        var ribbons = RibbonInfo.GetRibbonInfo(pkm);
        var ribbonsCount = ribbons.Count(r => r.HasRibbon);
        var hasEarthRibbon = ribbons.Any(r => r.HasRibbon && r.Name == "RibbonNational");

        if (gen.HasValue && gen.Value > 0 && itemGen != gen.Value) continue;
        if (!string.IsNullOrWhiteSpace(ball))
        {
            string bFilter = ball.Trim();
            if (!ballNameEn.Contains(bFilter, StringComparison.OrdinalIgnoreCase) &&
                !ballNameZh.Contains(bFilter, StringComparison.OrdinalIgnoreCase))
                continue;
        }
        if (shiny.HasValue && ((shiny.Value == 1) != isShiny)) continue;
        if (!string.IsNullOrWhiteSpace(query))
        {
            bool matched = speciesNameZh.Contains(query, StringComparison.OrdinalIgnoreCase)
                || speciesNameEn.Contains(query, StringComparison.OrdinalIgnoreCase)
                || speciesId.ToString().Equals(query, StringComparison.OrdinalIgnoreCase)
                || fileName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || originGameZh.Contains(query, StringComparison.OrdinalIgnoreCase)
                || originGameEn.Contains(query, StringComparison.OrdinalIgnoreCase)
                || ballNameZh.Contains(query, StringComparison.OrdinalIgnoreCase)
                || ballNameEn.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (!matched) continue;
        }

        list.Add((fileName, file, rawBytes, pkm, speciesNameZh, speciesNameEn, itemGen, ballNameEn, ballNameZh, originGameEn, originGameZh, isShiny, hasEarthRibbon, ribbonsCount));
    }

    return (files.Length, list);
}

// 母版库图鉴分页浏览（全中文展示 + 支持中英文检索与过滤）
app.MapGet("/api/vault", (string? q, int? gen, string? ball, int? shiny, int? limit, int? offset) =>
{
    var safeLimit = Math.Clamp(limit ?? 50, 1, 500);
    var safeOffset = Math.Max(offset ?? 0, 0);
    var zh = GetZhStrings();
    var (totalVaultFiles, filtered) = ScanAndFilterVault(q, gen, ball, shiny, zh);

    var paged = filtered.Skip(safeOffset).Take(safeLimit).Select(item => new
    {
        fileName = item.FileName,
        parseError = item.Pkm == null,
        species = item.Pkm?.Species ?? 0,
        speciesName = item.SpeciesZh,
        speciesNameEn = item.SpeciesEn,
        gen = item.Gen,
        originGen = item.Pkm != null ? (int)item.Pkm.Generation : 0,
        ball = item.BallEn,
        ballZh = item.BallZh,
        originGame = item.OriginEn,
        originGameZh = item.OriginZh,
        isShiny = item.IsShiny,
        hasEarthRibbon = item.HasEarthRibbon,
        ribbonsCount = item.RibbonsCount,
        metLocation = item.Pkm?.MetLocation ?? 0,
        sizeBytes = item.RawBytes.Length
    }).ToList();

    return Results.Ok(new
    {
        totalVaultFiles,
        totalMatched = filtered.Count,
        offset = safeOffset,
        limit = safeLimit,
        items = paged
    });
});

// 按物种 / 球种 / 闪光快捷重铸并覆盖持久化母版（支持中文物种名与中文球种名）
app.MapPost("/api/vault/regenerate", async (HttpRequest req) =>
{
    var bodyText = await new StreamReader(req.Body).ReadToEndAsync();
    if (string.IsNullOrWhiteSpace(bodyText))
        return Results.BadRequest(new { success = false, error = "请提供物种名/Showdown 文本或 JSON 参数" });

    var zh = GetZhStrings();
    string showdownText = bodyText.Trim();
    bool? forceShiny = null;
    string? overrideBall = null;
    string honorMode = "HighestHonor";
    string? forceContainer = null;

    if (showdownText.StartsWith("{"))
    {
        var node = JsonNode.Parse(showdownText);
        showdownText = node?["showdown"]?.GetValue<string>()
            ?? node?["text"]?.GetValue<string>()
            ?? node?["species"]?.GetValue<string>()
            ?? string.Empty;
        if (node?["shiny"] is JsonValue shinyVal && shinyVal.TryGetValue<bool>(out var bShiny))
            forceShiny = bShiny;
        overrideBall = node?["ball"]?.GetValue<string>();
        honorMode = node?["honorMode"]?.GetValue<string>() ?? "HighestHonor";
        forceContainer = node?["forceContainer"]?.GetValue<string>();
    }

    if (string.IsNullOrWhiteSpace(showdownText))
        return Results.BadRequest(new { success = false, error = "缺少有效的物种名或 Showdown 配置" });

    var lines = showdownText.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
    if (lines.Count > 0 && !lines[0].Contains('@') && !lines[0].Contains(':'))
    {
        lines[0] = ResolveZhSpeciesName(lines[0], zh);
    }

    if (!lines.Any(l => l.StartsWith("Level:", StringComparison.OrdinalIgnoreCase)))
        lines.Add("Level: 100");

    if (forceShiny == true && !lines.Any(l => l.StartsWith("Shiny:", StringComparison.OrdinalIgnoreCase)))
        lines.Add("Shiny: Yes");
    else if (forceShiny == false)
        lines.RemoveAll(l => l.StartsWith("Shiny:", StringComparison.OrdinalIgnoreCase));

    if (!string.IsNullOrWhiteSpace(overrideBall))
    {
        lines.RemoveAll(l => l.StartsWith("Ball:", StringComparison.OrdinalIgnoreCase));
        lines.Add($"Ball: {ResolveZhBallName(overrideBall, zh)}");
    }

    var finalSetText = string.Join("\n", lines);
    try
    {
        var parsed = new ShowdownSet(CollectorEngine.NormalizeChampionsFormat(finalSetText));
        if (parsed.Species != 0)
        {
            string normMode = string.Equals(honorMode, "ForceShiny", StringComparison.OrdinalIgnoreCase) ? "ForceShiny" : "HighestHonor";
            foreach (var cFmt in new[] { "PK8", "PK7", "PK9" })
            {
                MasterTemplateVault.Invalidate(parsed.Species, parsed.Form, cFmt, CollectorEngine.GetVaultHonorMode(normMode, true));
                MasterTemplateVault.Invalidate(parsed.Species, parsed.Form, cFmt, CollectorEngine.GetVaultHonorMode(normMode, false));
                if (parsed.Species == 774 && parsed.Form == 0)
                {
                    MasterTemplateVault.Invalidate(parsed.Species, 7, cFmt, CollectorEngine.GetVaultHonorMode(normMode, true));
                    MasterTemplateVault.Invalidate(parsed.Species, 7, cFmt, CollectorEngine.GetVaultHonorMode(normMode, false));
                }
            }
        }

        var result = CollectorEngine.GenerateBest(finalSetText, forceContainer, honorMode);
        var la = new LegalityAnalysis(result.Pokemon);
        string finalMode = string.Equals(honorMode, "ForceShiny", StringComparison.OrdinalIgnoreCase) ? "ForceShiny" : "HighestHonor";
        string saveVaultMode = CollectorEngine.GetVaultHonorMode(finalMode, result.Pokemon.IsShiny);

        MasterTemplateVault.SaveTemplate(
            pk: result.Pokemon,
            containerFormat: result.ContainerFormat,
            honorMode: saveVaultMode,
            hasEarthRibbon: result.HasEarthRibbon,
            ribbonCount: result.RibbonAndMarkCount,
            score: result.Score
        );

        var spId = result.Pokemon.Species;
        var spEn = spId < GameInfo.Strings.Species.Count ? GameInfo.Strings.Species[spId] : $"Species#{spId}";
        var spZh = spId < zh.Species.Count && !string.IsNullOrWhiteSpace(zh.Species[spId]) ? zh.Species[spId] : spEn;
        var ballEnum = (Ball)result.Pokemon.Ball;

        return Results.Ok(new
        {
            success = true,
            fileName = result.FileName,
            containerFormat = result.ContainerFormat,
            vaultCount = MasterTemplateVault.Count,
            species = spId,
            speciesName = spZh,
            speciesNameEn = spEn,
            originGame = result.Pokemon.Version.ToString(),
            originGameZh = GetOriginZh(result.Pokemon.Version),
            originGen = (int)result.Pokemon.Generation,
            ball = ballEnum.ToString(),
            ballZh = GetBallZh(ballEnum, zh),
            isShiny = result.Pokemon.IsShiny,
            hasEarthRibbon = result.HasEarthRibbon,
            ribbonsCount = result.RibbonAndMarkCount,
            isValid = la.Valid,
            legality = la.Valid ? "100% 绿勾合法" : la.Report()
        });
    }
    catch (Exception ex)
    {
        return Results.Ok(new { success = false, error = ex.Message });
    }
});

// 下载单个母版文件（原样二进制供 PKHeX 直接对比核查）
app.MapGet("/api/vault/file/{fileName}", (string fileName) =>
{
    var safeName = Path.GetFileName(fileName);
    if (string.IsNullOrWhiteSpace(safeName) || safeName != fileName)
        return Results.BadRequest(new { error = "非法文件名" });

    var fullPath = Path.Combine(MasterTemplateVault.StorageDirectory, safeName);
    if (!File.Exists(fullPath))
        return Results.NotFound(new { error = $"未找到母版文件: {safeName}" });

    var bytes = File.ReadAllBytes(fullPath);
    return Results.File(bytes, "application/octet-stream", safeName);
});

// 一键打包下载母版库（支持沿用当前筛选条件或全量导出 .zip）
app.MapGet("/api/vault/download-zip", async (string? q, int? gen, string? ball, int? shiny) =>
{
    var zh = GetZhStrings();
    var (_, filtered) = ScanAndFilterVault(q, gen, ball, shiny, zh);

    using var ms = new MemoryStream();
    int packed = 0;
    using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
    {
        foreach (var item in filtered)
        {
            if (item.Pkm == null) continue;
            string shinyTag = item.IsShiny ? "_闪光" : "_非闪";
            string entryName = $"{item.Pkm.Species:0000}_{item.SpeciesZh}_{item.OriginEn}_{item.BallZh}{shinyTag}_{item.FileName}";
            var entry = zip.CreateEntry(entryName);
            using var es = entry.Open();
            await es.WriteAsync(item.RawBytes);
            packed++;
        }
    }

    string zipName = $"MasterVault_{packed}pcs_{DateTime.Now:yyyyMMdd_HHmmss}.zip";
    return Results.File(ms.ToArray(), "application/zip", zipName);
});

app.MapGet("/api/health", () => Results.Ok(new { status = "healthy", vaultCount = MasterTemplateVault.Count, time = DateTime.UtcNow }));

// ============ 剑盾局域网传输（switch-lan-play）控制接口 ============
const string LanContainerName = "lan-play-client";
string LanImageName = Environment.GetEnvironmentVariable("LAN_IMAGE") ?? "lan-play-client:latest";

// 预设中继服务器（公共中继会不定期下线，可在网页里直接改自定义地址）
var lanPresets = new (string Addr, string Label)[]
{
    ("switch.carlzeng.com:11451", "CarlZeng 公共中继（当前可用，已验证）"),
    ("lan.pdmx.net:11451", "PDMX 中继（剑盾常用，可能已下线）"),
    ("play.lan-play.com:11451", "LAN-Play 官方中继（可能已下线）"),
    ("joinsg.net:11453", "Singapore 中继（可能已下线）"),
};

static async Task<(int ExitCode, string StdOut, string StdErr)> RunDockerAsync(string args, int timeoutMs = 20000)
{
    var psi = new System.Diagnostics.ProcessStartInfo
    {
        FileName = "docker",
        Arguments = args,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true
    };
    try
    {
        using var p = System.Diagnostics.Process.Start(psi);
        if (p == null) return (-1, "", "无法启动 docker 进程");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } return (-1, "", "docker 命令超时"); }
        return (p.ExitCode, await outTask, await errTask);
    }
    catch (Exception ex)
    {
        return (-1, "", ex.Message);
    }
}

static bool IsValidRelayAddr(string addr)
{
    // 允许 域名/IPv4[:端口]，禁止空白与 shell 元字符
    if (string.IsNullOrWhiteSpace(addr) || addr.Length > 253) return false;
    if (addr.Any(c => char.IsWhiteSpace(c) || "\"'`$&|;<>()\\".Contains(c))) return false;
    return System.Text.RegularExpressions.Regex.IsMatch(addr, @"^[A-Za-z0-9._\-]+(:\d{1,5})?$");
}

static bool IsValidNetIf(string? netIf)
{
    if (string.IsNullOrWhiteSpace(netIf)) return true;
    return System.Text.RegularExpressions.Regex.IsMatch(netIf.Trim(), @"^[A-Za-z0-9_.@\-]{1,32}$");
}

app.MapGet("/api/lan/presets", () => Results.Ok(lanPresets.Select(p => new { addr = p.Addr, label = p.Label })));

app.MapGet("/api/lan/status", async () =>
{
    bool exists = false, running = false;
    string serverAddr = "", netIf = "", startedAt = "", statusText = "";
    var logs = new List<string>();

    var (inspectCode, inspectOut, _) = await RunDockerAsync($"inspect {LanContainerName} --format \"{{{{.State.Running}}}}|{{{{.State.StartedAt}}}}|{{{{.State.Status}}}}\"");
    if (inspectCode == 0 && !string.IsNullOrWhiteSpace(inspectOut))
    {
        exists = true;
        var parts = inspectOut.Trim().Split('|');
        if (parts.Length >= 3)
        {
            running = parts[0].Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            startedAt = parts[1].Trim();
            statusText = parts[2].Trim();
        }
    }

    // 从容器环境变量里读回当前中继与网卡（逐行，避免 format 内换行转义）
    var (envCode, envOut, _) = await RunDockerAsync($"inspect {LanContainerName} --format \"{{{{range .Config.Env}}}}{{{{.}}}} {{{{end}}}}\"");
    if (envCode == 0 && !string.IsNullOrWhiteSpace(envOut))
    {
        foreach (var line in envOut.Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var l = line.Trim();
            if (l.StartsWith("RELAY_SERVER=")) serverAddr = l["RELAY_SERVER=".Length..].Trim('"');
            else if (l.StartsWith("NETIF=")) netIf = l["NETIF=".Length..].Trim('"');
        }
    }

    if (exists)
    {
        var (logCode, logOut, logErr) = await RunDockerAsync($"logs --tail 20 {LanContainerName}");
        var combined = string.IsNullOrWhiteSpace(logOut) ? logErr : logOut;
        if (logCode == 0 && !string.IsNullOrWhiteSpace(combined))
        {
            logs = combined.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                           .Select(l => l.TrimEnd('\r'))
                           .ToList();
        }
    }

    var (imgCode, _, _) = await RunDockerAsync($"image inspect {LanImageName} --format \"{{{{.Id}}}}\"");
    bool imageReady = imgCode == 0;

    return Results.Ok(new
    {
        exists,
        running,
        imageReady,
        serverAddr,
        netIf,
        startedAt,
        status = statusText,
        logs,
        presets = lanPresets.Select(p => new { addr = p.Addr, label = p.Label })
    });
});

app.MapPost("/api/lan/start", async (LanStartRequest req) =>
{
    string serverAddr = (req.ServerAddr ?? "").Trim();
    string netIf = (req.NetIf ?? "").Trim();

    if (!IsValidRelayAddr(serverAddr))
        return Results.BadRequest(new { success = false, message = "中继服务器地址格式非法，应形如 域名或IP:端口（如 lan.pdmx.net:11451）" });
    if (!IsValidNetIf(netIf))
        return Results.BadRequest(new { success = false, message = "网卡名称格式非法（仅允许字母数字与 _ . @ -）" });

    var (imgCode, _, _) = await RunDockerAsync($"image inspect {LanImageName} --format \"{{{{.Id}}}}\"");
    if (imgCode != 0)
        return Results.Json(new { success = false, message = $"传输镜像 {LanImageName} 尚未构建，请先执行 docker compose --profile lan build lan-play-client" }, statusCode: 503);

    // 重建容器（先移除旧实例，保证中继地址生效）
    await RunDockerAsync($"rm -f {LanContainerName}");

    // 通过临时 env-file 传参，避免命令行多级引号转义问题
    string envFile = Path.Combine(Path.GetTempPath(), $"lan-play-{Guid.NewGuid():N}.env");
    try
    {
        await File.WriteAllTextAsync(envFile, $"RELAY_SERVER={serverAddr}\nNETIF={netIf}\n");

        string runArgs = $"run -d --name {LanContainerName} --network host --cap-add NET_ADMIN --cap-add NET_RAW " +
                         $"--env-file {envFile} --restart unless-stopped {LanImageName}";
        var (runCode, runOut, runErr) = await RunDockerAsync(runArgs, 60000);
        if (runCode != 0)
            return Results.Json(new { success = false, message = "启动 LAN-Play 容器失败: " + (string.IsNullOrWhiteSpace(runErr) ? runOut : runErr).Trim() }, statusCode: 500);

        return Results.Ok(new { success = true, message = $"已连接中继 {serverAddr}", containerId = runOut.Trim() });
    }
    finally
    {
        try { File.Delete(envFile); } catch { }
    }
});

app.MapPost("/api/lan/stop", async () =>
{
    var (code, _, err) = await RunDockerAsync($"rm -f {LanContainerName}");
    if (code != 0)
        return Results.Json(new { success = false, message = "停止 LAN-Play 容器失败: " + err.Trim() }, statusCode: 500);
    return Results.Ok(new { success = true, message = "已断开 LAN-Play 传输" });
});

// ============ 剑盾局域网模式直连交换（swsh-lan 服务代理） ============
// swsh-lan 与 pkhex-web 共用网络命名空间，内部用 127.0.0.1:SWSH_SERVICE_PORT 通信。
// 所有地址/端口/目录都走环境变量带默认值，换机或改名不会失效。
// 容器不可用时所有接口都返回 200 + available=false，前端只显示提示，不报错。
var swshCfg = new SwshConfig();
string SwshServiceBase = "http://" + swshCfg.Host + ":" + swshCfg.Port;
var swshHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

// 探测结果缓存：避免每次 3 秒轮询都去扫网卡
var swshIpCacheLock = new object();
var swshIpCache = new SwshIpResult("", "", "none");
long swshIpCacheAt = 0;
const int SwshIpCacheMs = 5000;

// 导出目录：整队生成后的 .pk8 落在这里，队列条目就是这里的文件名
string SwshExportDir = swshCfg.ExportDir;

async Task<(bool Ok, JsonNode? Node, string Error)> SwshCallAsync(string method, string path, object? body = null)
{
    try
    {
        using var req = new HttpRequestMessage(new HttpMethod(method), SwshServiceBase + path);
        if (body != null)
        {
            string json = System.Text.Json.JsonSerializer.Serialize(body);
            req.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        }
        using var resp = await swshHttp.SendAsync(req);
        string text = await resp.Content.ReadAsStringAsync();
        var node = string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        if (!resp.IsSuccessStatusCode)
            return (false, node, $"swsh-lan 返回 {(int)resp.StatusCode}");
        return (true, node, "");
    }
    catch (Exception ex)
    {
        return (false, null, "无法连接 swsh-lan 服务（" + ex.Message + "）");
    }
}

// 带缓存地取探测结果
SwshIpResult GetSwshLanIpv4(bool force = false)
{
    lock (swshIpCacheLock)
    {
        long now = Environment.TickCount64;
        if (!force && swshIpCache.Ip.Length > 0 && now - swshIpCacheAt < SwshIpCacheMs)
            return swshIpCache;
        var result = SwshNetwork.DetectLanIpv4();
        swshIpCache = result;
        swshIpCacheAt = now;
        return result;
    }
}

// 返回可用导出目录：优先 PK_EXPORT_DIR，其次回退到 ./exports
string ResolveSwshExportDir()
{
    if (Directory.Exists(SwshExportDir)) return SwshExportDir;
    var fallback = Path.Combine(AppContext.BaseDirectory, "exports");
    return Directory.Exists(fallback) ? fallback : SwshExportDir;
}

// 自动探测本机局域网 IP（前端「自动获取本机 IP」按钮 / 状态接口都用它）
app.MapGet("/api/swsh/netinfo", (bool? refresh) =>
{
    var pick = GetSwshLanIpv4(refresh == true);
    return Results.Ok(new
    {
        success = true,
        ip = pick.Ip,
        iface = pick.Iface,
        source = pick.Source,
        candidates = SwshNetwork.ListCandidates(),
        service = new { host = swshCfg.Host, port = swshCfg.Port, baseUrl = SwshServiceBase },
    });
});

// 列出可交换的 .pk8（整队生成后会自动出现在这里）
app.MapGet("/api/swsh/files", () =>
{
    var dir = ResolveSwshExportDir();
    if (!Directory.Exists(dir))
        return Results.Ok(new { success = true, dir, files = Array.Empty<object>() });

    var files = new DirectoryInfo(dir)
        .GetFiles("*.pk8", SearchOption.TopDirectoryOnly)
        .OrderByDescending(f => f.LastWriteTimeUtc)
        .Take(300)
        .Select(f => new
        {
            name = f.Name,
            size = f.Length,
            mtime = f.LastWriteTimeUtc.ToString("O"),
        })
        .ToList();
    return Results.Ok(new { success = true, dir, files });
});

app.MapGet("/api/swsh/status", async () =>
{
    var pick = GetSwshLanIpv4();
    var (ok, node, err) = await SwshCallAsync("GET", "/status");
    if (!ok)
        return Results.Ok(new
        {
            success = true, available = false, error = err, running = false,
            detectedIp = pick.Ip, detectedIface = pick.Iface, detectedSource = pick.Source,
        });

    // 服务在跑但 IP 与实际网卡不一致（换 Wi-Fi / DHCP 续租后 IP 变了），主动标出来
    string activeIp = node?["ourIp"]?.ToString() ?? "";
    bool running = node?["running"]?.GetValue<bool>() == true;
    bool ipStale = running && pick.Ip.Length > 0 && activeIp.Length > 0 && activeIp != pick.Ip;

    return Results.Ok(new
    {
        success = true, available = true, data = node,
        detectedIp = pick.Ip, detectedIface = pick.Iface, detectedSource = pick.Source,
        ipStale,
        hint = ipStale ? $"服务当前监听 {activeIp}，但本机现在是 {pick.Ip}，建议点「自动获取本机 IP」后重启交换" : null,
    });
});

app.MapPost("/api/swsh/queue", async (SwshQueueRequest req) =>
{
    var names = (req.Files ?? new List<string>())
        .Where(SwshNetwork.IsSafePk8Name)
        .Distinct()
        .Take(24)
        .ToList();
    var (ok, node, err) = await SwshCallAsync("POST", "/queue", new { files = names, index = req.Index ?? 0 });
    if (!ok) return Results.Ok(new { success = false, available = false, message = err });
    return Results.Ok(new { success = true, available = true, data = node });
});

app.MapPost("/api/swsh/start", async (SwshStartRequest req) =>
{
    // IP 留空 = 自动探测；显式填了非私有地址则直接拒绝，避免把公网/回环写进会话
    string requestedIp = (req.OurIp ?? "").Trim();
    string usedIp;
    string ipSource;
    if (requestedIp.Length == 0)
    {
        var pick = GetSwshLanIpv4(force: true);
        if (pick.Ip.Length == 0)
            return Results.Ok(new
            {
                success = false, available = true,
                message = "没能自动探测到局域网 IP。请确认树莓派已连上路由器，或手动填写 192.168.x.x / 10.x.x.x",
            });
        usedIp = pick.Ip;
        ipSource = $"auto:{pick.Source}:{pick.Iface}";
    }
    else
    {
        if (!SwshNetwork.IsPrivateLanIpv4(requestedIp))
            return Results.Ok(new
            {
                success = false, available = true,
                message = $"「{requestedIp}」不是私有局域网地址（需 192.168.x.x / 10.x.x.x / 172.16-31.x.x）。留空即可自动探测。",
            });
        usedIp = requestedIp;
        ipSource = "manual";
    }

    var (ok, node, err) = await SwshCallAsync("POST", "/start", new
    {
        ourIp = usedIp,
        playerName = string.IsNullOrWhiteSpace(req.PlayerName) ? swshCfg.DefaultPlayer : req.PlayerName.Trim(),
        idleSeconds = req.IdleSeconds,
    });
    if (!ok) return Results.Ok(new { success = false, available = false, message = err });
    return Results.Ok(new { success = true, available = true, usedIp, ipSource, data = node });
});

app.MapPost("/api/swsh/stop", async () =>
{
    var (ok, node, err) = await SwshCallAsync("POST", "/stop");
    if (!ok) return Results.Ok(new { success = false, available = false, message = err });
    return Results.Ok(new { success = true, available = true, data = node });
});

app.MapPost("/api/swsh/next", async (SwshNextRequest? req) =>
{
    bool restart = req?.Restart ?? true;
    var (ok, node, err) = await SwshCallAsync("POST", "/next", new { restart });
    if (!ok) return Results.Ok(new { success = false, available = false, message = err });
    return Results.Ok(new { success = true, available = true, data = node });
});

string? ResolveSwshReceivedDir()
{
    var dir = ResolveSwshExportDir();
    var candidates = new[]
    {
        Path.Combine(dir, "received"),
        Path.Combine(AppContext.BaseDirectory, "data", "received"),
    };
    return candidates.FirstOrDefault(Directory.Exists);
}

// 列出所有收到的精灵（供第 4 栏“已收到精灵”展示框使用）
app.MapGet("/api/swsh/received/list", () =>
{
    var receivedDir = ResolveSwshReceivedDir();
    if (receivedDir == null)
        return Results.Ok(new { success = true, count = 0, items = Array.Empty<object>() });

    var zh = GetZhStrings();
    var files = Directory.GetFiles(receivedDir, "*.pk8", SearchOption.TopDirectoryOnly)
        .Select(f => new FileInfo(f))
        .OrderByDescending(f => f.LastWriteTimeUtc)
        .ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
        .Take(50)
        .ToList();

    var items = new List<object>();
    foreach (var fi in files)
    {
        try
        {
            var raw = File.ReadAllBytes(fi.FullName);
            var pk = EntityFormat.GetFromBytes(raw);
            if (pk == null || pk.Species == 0)
            {
                items.Add(new
                {
                    fileName = fi.Name,
                    parseError = true,
                    species = 0,
                    speciesName = fi.Name,
                    speciesNameEn = fi.Name,
                    level = 0,
                    isShiny = false,
                    gender = 2,
                    ball = "Unknown",
                    ballZh = "未知球种",
                    ot = "-",
                    tid = "-",
                    nature = "-",
                    sizeBytes = fi.Length,
                    receivedAt = fi.LastWriteTimeUtc.ToString("O")
                });
                continue;
            }

            var spId = pk.Species;
            var spEn = spId < GameInfo.Strings.Species.Count ? GameInfo.Strings.Species[spId] : $"Species#{spId}";
            var spZh = spId < zh.Species.Count && !string.IsNullOrWhiteSpace(zh.Species[spId]) ? zh.Species[spId] : spEn;
            var ballEnum = (Ball)pk.Ball;
            items.Add(new
            {
                fileName = fi.Name,
                parseError = false,
                species = (int)spId,
                speciesName = spZh,
                speciesNameEn = spEn,
                level = (int)pk.CurrentLevel,
                isShiny = pk.IsShiny,
                gender = (int)pk.Gender,
                ball = ballEnum.ToString(),
                ballZh = GetBallZh(ballEnum, zh),
                ot = pk.OriginalTrainerName,
                tid = pk.DisplayTID.ToString("D5"),
                nature = pk.StatAlignment.ToString(),
                sizeBytes = fi.Length,
                receivedAt = fi.LastWriteTimeUtc.ToString("O")
            });
        }
        catch
        {
            items.Add(new
            {
                fileName = fi.Name,
                parseError = true,
                species = 0,
                speciesName = fi.Name,
                speciesNameEn = fi.Name,
                level = 0,
                isShiny = false,
                gender = 2,
                ball = "Unknown",
                ballZh = "未知球种",
                ot = "-",
                tid = "-",
                nature = "-",
                sizeBytes = fi.Length,
                receivedAt = fi.LastWriteTimeUtc.ToString("O")
            });
        }
    }

    return Results.Ok(new { success = true, count = items.Count, items });
});

// 下载指定已收到的 .pk8 精灵
app.MapGet("/api/swsh/received/{fileName}", (string fileName) =>
{
    if (!SwshNetwork.IsSafePk8Name(fileName))
        return Results.BadRequest(new { error = "非法文件名" });
    var receivedDir = ResolveSwshReceivedDir();
    if (receivedDir == null)
        return Results.NotFound(new { error = "还没有收到精灵" });
    var path = Path.Combine(receivedDir, fileName);
    if (!File.Exists(path))
        return Results.NotFound(new { error = $"未找到文件: {fileName}" });
    var bytes = File.ReadAllBytes(path);
    return Results.File(bytes, "application/octet-stream", fileName);
});

// 下载最近收到的精灵（向后兼容原快捷按钮）
app.MapGet("/api/swsh/received", () =>
{
    var receivedDir = ResolveSwshReceivedDir();
    var latest = receivedDir == null
        ? null
        : Directory.GetFiles(receivedDir, "*.pk8", SearchOption.TopDirectoryOnly)
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();
    if (latest == null)
        return Results.NotFound(new { error = "还没有收到精灵（或收到文件尚未落盘）" });
    var bytes = File.ReadAllBytes(latest.FullName);
    return Results.File(bytes, "application/octet-stream", $"received_{latest.LastWriteTime:yyyyMMdd_HHmmss}.pk8");
});

// 监听地址优先取 ASPNETCORE_URLS（compose 里可配），否则回落到 8080
var listenUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
if (string.IsNullOrWhiteSpace(listenUrls)) listenUrls = "http://0.0.0.0:8080";
app.Run(listenUrls);

record GenerateRequest(string Text, string? ForceContainer = null, string? HonorMode = null, string? TargetTrainerName = null, string? TargetLanguage = null, bool? DefaultShiny = null);
record PrebuildRequest(ushort StartSpecies = 1, ushort EndSpecies = 1025, string? HonorMode = null);
record LanStartRequest(string? ServerAddr = null, string? NetIf = null);
record SwshQueueRequest(List<string>? Files = null, int? Index = null);
record SwshStartRequest(string? OurIp = null, string? PlayerName = null, int? IdleSeconds = null);
record SwshNextRequest(bool? Restart = null);
