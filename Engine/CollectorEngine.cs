using System.Text.RegularExpressions;
using PKHeX.Core;
using PKHeX.Core.AutoMod;

namespace PkGenerator.Engine;

public record CollectorResult(
    PKM Pokemon,
    byte[] RawBytes,
    string FileName,
    string ContainerFormat,
    string OriginDescription,
    int RibbonAndMarkCount,
    int Score,
    List<string> Highlights
);

public static class CollectorEngine
{
    // 1. 起源回溯优先级：NGC竞技场/暗之旋风 -> G3绿宝石/火红 -> GBC水晶 -> G4心金/白金 -> 后续世代（含朱SL/紫VL双版本）
    private static readonly GameVersion[] OriginPriority =
    {
        GameVersion.CXD, // NGC 竞技场 / 暗之旋风（地球奖章 + G3全缎带）
        GameVersion.E,   // 绿宝石（G3全缎带天花板）
        GameVersion.FR,  // 火红（G3关都起源）
        GameVersion.C,   // GBC 水晶（Game Boy 经典标志）
        GameVersion.HG,  // 心金（G4柑果球 + 神奥/城都全缎带）
        GameVersion.Pt,  // 白金
        GameVersion.B2,  // 黑2
        GameVersion.X,   // X
        GameVersion.AS,  // 始源蓝宝石
        GameVersion.UM,  // 究极之月
        GameVersion.SW,  // 剑
        GameVersion.PLA, // 传说 阿尔宙斯
        GameVersion.SL,  // 朱（朱版限定悖谬种如振翼发、轰鸣月等）
        GameVersion.VL   // 紫（紫版限定悖谬种如铁包袱、铁臂膀等）
    };

    // 2. 球种稀有度阶梯（同稀有度内再按宝可梦色系/主题匹配）
    private static readonly Dictionary<Ball, int> BallRarityRank = new()
    {
        [Ball.Sport] = 100,   // 竞赛球
        [Ball.Safari] = 98,   // 狩猎球
        [Ball.Beast] = 95,    // 究极球
        [Ball.Dream] = 92,    // 梦境球
        [Ball.Moon] = 85,     // 月亮球
        [Ball.Love] = 85,     // 甜蜜球
        [Ball.Heavy] = 85,    // 沉重球
        [Ball.Friend] = 85,   // 友友球
        [Ball.Lure] = 85,     // 诱饵球
        [Ball.Level] = 85,    // 等级球
        [Ball.Fast] = 85,     // 速度球
        [Ball.Luxury] = 70,   // 豪华球（G3/CXD 最高颜值稀有球）
        [Ball.Premier] = 68,  // 纪念球（G3/CXD 经典白球）
        [Ball.Timer] = 55,    // 计时球
        [Ball.Dive] = 55,     // 潜水球
        [Ball.Nest] = 55,     // 巢穴球
        [Ball.Dusk] = 55,     // 黑暗球
        [Ball.Heal] = 50,     // 治愈球
        [Ball.Quick] = 50,    // 先机球
        [Ball.Poke] = 10      // 精灵球
    };

    // 3. 顶级稀有奖章/证章权重表（优先保住最稀有的）
    private static readonly Dictionary<string, int> RareRibbonWeights = new()
    {
        ["RibbonNational"] = 2500,        // SSS: 地球奖章（NGC竞技场专属）
        ["RibbonWorld"] = 1000,           // SS: 世界奖章
        ["RibbonLegend"] = 900,           // SS: 传奇缎带
        ["RibbonMasterRank"] = 500,       // S: 大师级奖章
        ["RibbonTowerMaster"] = 450,      // S: 对战塔大师
        ["RibbonContestStar"] = 450,      // S: 华丽大赛之星
        ["RibbonHisui"] = 400,            // A: 洗翠奖章
        ["RibbonMarkJumbo"] = 350,        // A: 大大之证（最大体型专属）
        ["RibbonMarkPartner"] = 200,      // A: 搭档之证
        ["RibbonMarkGourmand"] = 200,     // A: 美食家之证
        ["RibbonMarkItemfinder"] = 200    // A: 物拾之证
    };

    // 合法但名称以 "ite" 结尾的常规对战道具白名单（防止与 Mega 进化石混淆）
    private static readonly HashSet<string> ValidIteItems = new(StringComparer.OrdinalIgnoreCase)
    {
        "Eviolite", "Magnet", "White Herb", "Never-Melt Ice", "Miracle Seed"
    };

    public static CollectorResult GenerateBest(string rawShowdownText, string? forceContainer = null)
    {
        // 预处理：自动兼容《宝可梦 冠军》32 制努力值点数与专属 Mega 进化石替换
        string normalizedText = NormalizeChampionsFormat(rawShowdownText);

        var baseSet = new ShowdownSet(normalizedText);
        if (baseSet.Species == 0)
            throw new ArgumentException("无法识别宝可梦物种名称，请检查格式。");

        bool hasExplicitBall = Regex.IsMatch(normalizedText, @"^Ball:", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        bool hasExplicitIVs = Regex.IsMatch(normalizedText, @"^IVs:", RegexOptions.Multiline | RegexOptions.IgnoreCase);

        // 第一步：防 HOME 追踪码三级容器路由（SWSH .pk8 -> USUM .pk7 -> SV .pk9）
        var containerPlans = ResolveTargetSaves(baseSet.Species, baseSet.Form, forceContainer);

        // 第二步：注入「能是 ♀ 就 ♀」与「智能攻防 0V 优化（特攻手 0 攻 5V / 物攻手 0 特攻）」
        string femaleText = EnforceFemaleIfPossible(normalizedText, baseSet.Species, baseSet.Form);
        string smartIvText = InjectSmartIVsIfNotSpecified(femaleText, baseSet);

        var candidates = new List<CollectorResult>();

        foreach (var (targetSav, containerFormat) in containerPlans)
        {
            // 第三步：遍历平行宇宙起源（从 CXD 竞技场到当代）生成候选个体并打分
            foreach (var originVer in OriginPriority)
            {
                byte originGen = GetVersionGeneration(originVer);
                if (originGen > targetSav.Generation)
                    continue;

                var originSav = CreateNoaSave(originVer);

                // 毫秒级预筛：若该物种在当前起源世代尚未登场，直接跳过避免无效检索
                if (!originSav.Personal.IsPresentInGame(baseSet.Species, baseSet.Form))
                    continue;

                // Gen 3/4 闪光存在严格 PID-IV 乱数种子关联：若未手动指定 IVs，闪光个体在 G3/G4 不强锁 0V 以防超时
                IEnumerable<string> textVariants;
                if (!hasExplicitIVs && smartIvText != femaleText)
                {
                    textVariants = (originGen <= 4 && baseSet.Shiny)
                        ? new[] { femaleText }
                        : new[] { smartIvText, femaleText };
                }
                else
                {
                    textVariants = new[] { smartIvText };
                }

                foreach (var variantText in textVariants)
                {
                    var candidate = TryBuildCandidateForOrigin(variantText, originSav, targetSav, containerFormat, hasExplicitBall);
                    if (candidate != null)
                    {
                        candidates.Add(candidate);
                        break;
                    }
                }

                // 已经拿到 CXD 竞技场天花板起源，或已找到前 2 顺位高分古董起源时提前结束，大幅提速
                if (candidates.Any(c => c.Pokemon.Version == GameVersion.CXD) || candidates.Count >= 2)
                    break;
            }

            // 如果在更早世代容器（如 PK8）已找到合法个体，无需再降级到更高世代容器（如 PK9）
            if (candidates.Count > 0)
                break;
        }

        // 兜底：若所有指定起源均受限（如现代锁闪配信幻兽/神兽），直接用最终目标存档让 ALM 匹配官方合法配信/原生起源
        if (candidates.Count == 0)
        {
            var (lastSav, lastFormat) = containerPlans.Last();
            var fallback = TryBuildCandidateForOrigin(femaleText, lastSav, lastSav, lastFormat, hasExplicitBall);
            if (fallback != null)
            {
                candidates.Add(fallback);
            }
            else
            {
                var fallbackSet = new ShowdownSet(femaleText);
                var legalRes = lastSav.GetLegalFromSet(fallbackSet);
                var la = new LegalityAnalysis(legalRes.Created);
                throw new InvalidOperationException($"无法生成完全合法的个体（状态：{legalRes.Status}），冲突原因：\n{la.Report()}");
            }
        }

        return candidates.OrderByDescending(c => c.Score).First();
    }

    private static CollectorResult? TryBuildCandidateForOrigin(
        string showdownText,
        SaveFile originSav,
        SaveFile targetSav,
        string containerFormat,
        bool hasExplicitBall)
    {
        try
        {
            var set = new ShowdownSet(showdownText);

            var legalRes = originSav.GetLegalFromSet(set);
            if (legalRes.Status != LegalizationResult.Regenerated)
                return null;

            var pk = legalRes.Created;
            if (pk.Species == 0)
                return null;

            // 在原生世代格式中（尚未跨世代传输前）安全核验训练家信息，确保原世代垃圾字节与 PID 关联完全合规
            ApplyTrainerProfileSafely(pk);

            // 跨世代向上传输到目标防追踪码容器（如 PK3 CXD -> PK8 SWSH 或 PK7 USUM）
            if (pk.GetType() != targetSav.BlankPKM.GetType())
            {
                var converted = EntityConverter.ConvertToType(pk, targetSav.BlankPKM.GetType(), out _);
                if (converted == null)
                    return null;
                pk = converted;
            }

            // 5. 球种优化：若用户未指定特定球，在当前起源合法的前提下挑选「最高稀有度 + 同级最配外观」的球（带合法性回退保护）
            if (!hasExplicitBall)
            {
                OptimizeRarestThemeMatchingBall(pk);
            }

            // 6. 体型拉满：能大个子就大个子 (Scale / Height / Weight = 255)，若野生种子强校验尺寸则自动保留合法原尺寸
            MaximizeSizeScalarsSafely(pk);

            // 7. 华丽大赛状态（帅气/美丽/可爱/聪明/强壮/光泽）合法最大值 + 亲密度满 255 + 4招 PP 提升拉满
            MaximizeContestStatsFriendshipAndPP(pk);

            // 8. 刷满全合法奖章 + 允许跨世代持有的朱紫后天证章
            ApplyAllLegalRibbonsAndMarks(pk);

            // 9. 针对 PK8 跨世代精灵填充非零合法伪追踪码（确保 PKHeX 绿勾通过，进 HOME 自动分配真码）
            EnsureValidDummyTrackerIfNeeded(pk);

            // 10. 最终合法性复核（必须 100% 绿勾）
            var la = new LegalityAnalysis(pk);
            if (!la.Valid)
                return null;

            // 11. 计算收藏价值综合得分
            return ScoreCandidate(pk, pk.Version, containerFormat);
        }
        catch
        {
            return null;
        }
    }

    private static byte GetVersionGeneration(GameVersion ver) => ver switch
    {
        GameVersion.CXD or GameVersion.E or GameVersion.FR or GameVersion.LG or GameVersion.R or GameVersion.S => 3,
        GameVersion.C or GameVersion.GD or GameVersion.SI => 2,
        GameVersion.HG or GameVersion.SS or GameVersion.Pt or GameVersion.D or GameVersion.P => 4,
        GameVersion.B2 or GameVersion.W2 or GameVersion.B or GameVersion.W => 5,
        GameVersion.X or GameVersion.Y or GameVersion.AS or GameVersion.OR => 6,
        GameVersion.UM or GameVersion.US or GameVersion.SN or GameVersion.MN => 7,
        GameVersion.SW or GameVersion.SH or GameVersion.PLA or GameVersion.BD or GameVersion.SP => 8,
        GameVersion.SL or GameVersion.VL => 9,
        _ => 9
    };

    /// <summary>
    /// 兼容《宝可梦 冠军（Pokémon Champions）》机制：
    /// 1. 自动识别 32 制点数（P=0 -> 0 EV; P>=1 -> 8P-4 EV）并规范化至总和 <= 510；
    /// 2. 自动将正作非法的 Mega 进化石（如 Gengarite / Tatsugirinite / 耿鬼进化石）替换为合法对战道具。
    /// </summary>
    public static string NormalizeChampionsFormat(string rawText)
    {
        var lines = rawText.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines.Count == 0) return rawText;

        string firstLine = lines[0].Trim();
        if (firstLine.Contains('@'))
        {
            var parts = firstLine.Split('@', 2);
            string speciesPart = parts[0].Trim();
            string itemPart = parts[1].Trim();

            bool isMegaStone =
                itemPart.Contains("进化石", StringComparison.OrdinalIgnoreCase) ||
                itemPart.Contains("Mega", StringComparison.OrdinalIgnoreCase) ||
                (Regex.IsMatch(itemPart, @"ite(\s+[XY])?$", RegexOptions.IgnoreCase) && !ValidIteItems.Contains(itemPart));

            if (isMegaStone)
            {
                string replacement = itemPart.Contains("Gengar", StringComparison.OrdinalIgnoreCase) || itemPart.Contains("耿鬼")
                    ? "Black Sludge"
                    : "Leftovers";
                lines[0] = $"{speciesPart} @ {replacement}";
            }
        }

        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            bool explicitChampionsTag =
                trimmed.StartsWith("Champions EVs:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("32-EVs:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("SP:", StringComparison.OrdinalIgnoreCase);

            if (explicitChampionsTag || trimmed.StartsWith("EVs:", StringComparison.OrdinalIgnoreCase))
            {
                int colonIdx = trimmed.IndexOf(':');
                string payload = trimmed[(colonIdx + 1)..].Trim();
                var statMatches = Regex.Matches(payload, @"(\d+)\s*(HP|Atk|Def|SpA|SpD|Spe)", RegexOptions.IgnoreCase);
                if (statMatches.Count == 0) continue;

                var stats = new List<(string Stat, int Val)>();
                foreach (Match m in statMatches)
                {
                    stats.Add((NormalizeStatName(m.Groups[2].Value), int.Parse(m.Groups[1].Value)));
                }

                int sum = stats.Sum(s => s.Val);
                int max = stats.Max(s => s.Val);
                bool hasNonMultipleOf4 = stats.Any(s => s.Val % 4 != 0);

                bool is32Scale = explicitChampionsTag || (max <= 32 && sum <= 66 && (hasNonMultipleOf4 || max >= 8));

                if (is32Scale)
                {
                    var converted = stats
                        .Select(s => (s.Stat, Ev: s.Val <= 0 ? 0 : Math.Min(252, 8 * s.Val - 4)))
                        .Where(s => s.Ev > 0)
                        .ToList();

                    while (converted.Sum(x => x.Ev) > 510)
                    {
                        int minIdx = converted
                            .Select((x, idx) => (x.Ev, idx))
                            .Where(x => x.Ev >= 4)
                            .OrderBy(x => x.Ev)
                            .First().idx;
                        converted[minIdx] = (converted[minIdx].Stat, converted[minIdx].Ev - 4);
                    }

                    converted = converted.Where(x => x.Ev > 0).ToList();
                    if (converted.Count > 0)
                    {
                        lines[i] = "EVs: " + string.Join(" / ", converted.Select(c => $"{c.Ev} {c.Stat}"));
                    }
                }
            }
        }

        return string.Join("\n", lines);
    }

    private static string NormalizeStatName(string raw) => raw.ToUpperInvariant() switch
    {
        "HP" => "HP",
        "ATK" => "Atk",
        "DEF" => "Def",
        "SPA" => "SpA",
        "SPD" => "SpD",
        "SPE" => "Spe",
        _ => raw
    };

    /// <summary>
    /// 防 HOME 追踪码三级容器路由（带配招世代自动升级）：
    /// 1. 剑盾签证内 -> 优先 SWSH (.pk8)；若所选招式为朱紫新增技能（如班基拉斯拍落），自动平滑升级至 SV (.pk9)
    /// 2. 剑盾没有但 G1-G7 存在 -> 优先 USUM (.pk7) 走银行传 HOME 生成真追踪码
    /// 3. 洗翠/帕底亚新增 -> SV (.pk9)
    /// </summary>
    private static List<(SaveFile sav, string format)> ResolveTargetSaves(ushort species, byte form, string? forceContainer)
    {
        if (!string.IsNullOrWhiteSpace(forceContainer))
        {
            return forceContainer.ToUpperInvariant() switch
            {
                "PK8" or "SWSH" => new() { (CreateNoaSave(GameVersion.SW), "PK8") },
                "PK7" or "USUM" => new() { (CreateNoaSave(GameVersion.UM), "PK7") },
                "PK9" or "SV"   => new() { (CreateNoaSave(GameVersion.SL), "PK9") },
                _               => ResolveTargetSaves(species, form, null)
            };
        }

        var plans = new List<(SaveFile sav, string format)>();

        if (PersonalTable.SWSH.IsPresentInGame(species, form))
            plans.Add((CreateNoaSave(GameVersion.SW), "PK8"));
        else if (PersonalTable.USUM.IsPresentInGame(species, form))
            plans.Add((CreateNoaSave(GameVersion.UM), "PK7"));

        if (PersonalTable.SV.IsPresentInGame(species, form))
            plans.Add((CreateNoaSave(GameVersion.SL), "PK9"));

        if (plans.Count == 0)
            plans.Add((CreateNoaSave(GameVersion.SL), "PK9"));

        return plans;
    }

    private static SaveFile CreateNoaSave(GameVersion ver)
    {
        var sav = BlankSaveFile.Get(ver, "Noa", LanguageID.English);
        sav.Gender = (byte)(ver == GameVersion.CXD ? 0 : 1); // NGC 竞技场/暗之旋风主角固定为男性，其余版本为女训练家

        ushort randomTid, randomSid;
        do { randomTid = (ushort)Random.Shared.Next(1024, 65000); } while (IsSuspiciousId(randomTid));
        do { randomSid = (ushort)Random.Shared.Next(1024, 65000); } while (IsSuspiciousId(randomSid));

        sav.TID16 = randomTid;
        sav.SID16 = randomSid;
        return sav;
    }

    /// <summary>
    /// 训练家设定：常规捕获/孵化使用 Noa（女）与非规律真实随机 TID/SID；
    /// 若检测为官方配信礼物（FatefulEncounter）或已完成合法化，保留原装合法主人信息不破坏 PID 关联。
    /// </summary>
    private static void ApplyTrainerProfileSafely(PKM pk)
    {
        var laBefore = new LegalityAnalysis(pk);
        if (pk.FatefulEncounter && laBefore.Valid)
            return;

        if (pk.OriginalTrainerName == "Noa" && !IsSuspiciousId(pk.DisplayTID) && laBefore.Valid)
            return;

        string origOT = pk.OriginalTrainerName;
        byte origGender = pk.OriginalTrainerGender;
        ushort origTid = pk.TID16;
        ushort origSid = pk.SID16;

        pk.OriginalTrainerName = "Noa";
        pk.OriginalTrainerGender = (byte)(pk.Version == GameVersion.CXD ? 0 : 1);

        ushort randomTid, randomSid;
        do { randomTid = (ushort)Random.Shared.Next(1024, 65000); } while (IsSuspiciousId(randomTid));
        do { randomSid = (ushort)Random.Shared.Next(1024, 65000); } while (IsSuspiciousId(randomSid));

        pk.TID16 = randomTid;
        pk.SID16 = randomSid;

        if (pk.IsShiny)
        {
            uint pidXor = (pk.PID >> 16) ^ (pk.PID & 0xFFFF) ^ pk.TID16;
            pk.SID16 = (ushort)(pidXor ^ 1);
        }

        var laAfter = new LegalityAnalysis(pk);
        if (!laAfter.Valid)
        {
            pk.OriginalTrainerGender = 0;
            if (!new LegalityAnalysis(pk).Valid)
            {
                pk.OriginalTrainerName = origOT;
                pk.OriginalTrainerGender = origGender;
                pk.TID16 = origTid;
                pk.SID16 = origSid;
            }
        }
    }

    private static bool IsSuspiciousId(ushort id)
    {
        return id is 12345 or 54321 or 11111 or 22222 or 33333 or 44444 or 55555 or 0 or 65535;
    }

    private static bool IsSuspiciousId(uint displayTid)
    {
        return displayTid is 12345 or 54321 or 11111 or 22222 or 33333 or 44444 or 55555 or 0;
    }

    /// <summary>
    /// 能是 ♀ 就 ♀（双性物种强制加 (F)，纯雄或无性别自动跳过）
    /// </summary>
    private static string EnforceFemaleIfPossible(string showdownText, ushort species, byte form)
    {
        var pi = PersonalTable.SV.GetFormEntry(species, form);
        if (pi.Genderless || pi.OnlyMale)
            return showdownText;

        var lines = showdownText.Split('\n').ToList();
        var firstLine = lines[0].Trim();

        if (!Regex.IsMatch(firstLine, @"\((M|F)\)", RegexOptions.IgnoreCase))
        {
            if (firstLine.Contains('@'))
            {
                var parts = firstLine.Split('@', 2);
                lines[0] = $"{parts[0].Trim()} (F) @ {parts[1].Trim()}";
            }
            else
            {
                lines[0] = $"{firstLine} (F)";
            }
        }
        return string.Join("\n", lines);
    }

    /// <summary>
    /// 智能攻防 0V 判定（若用户未手动写 IVs 行）：
    /// - 特攻手 -> 自动 0 攻 5V (IVs: 0 Atk)
    /// - 物攻手 -> 自动 0 特攻 5V (IVs: 0 SpA)
    /// 注：ShowdownSet.EVs 数组顺序为 [HP, ATK, DEF, SPE, SPA, SPD]
    /// </summary>
    private static string InjectSmartIVsIfNotSpecified(string showdownText, ShowdownSet set)
    {
        if (Regex.IsMatch(showdownText, @"^IVs:", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            return showdownText;

        var specialNatures = new HashSet<Nature> { Nature.Modest, Nature.Timid, Nature.Bold, Nature.Calm };
        var physicalNatures = new HashSet<Nature> { Nature.Adamant, Nature.Jolly, Nature.Impish, Nature.Careful };

        int evAtk = set.EVs.Length > 1 ? set.EVs[1] : 0;
        int evSpA = set.EVs.Length > 4 ? set.EVs[4] : 0;

        bool isSpecialAttacker = evSpA > evAtk || (evSpA == evAtk && specialNatures.Contains(set.Nature));
        bool isPhysicalAttacker = evAtk > evSpA || (evAtk == evSpA && physicalNatures.Contains(set.Nature));

        string? ivLine = null;
        if (isSpecialAttacker && !isPhysicalAttacker)
            ivLine = "IVs: 0 Atk";
        else if (isPhysicalAttacker && !isSpecialAttacker)
            ivLine = "IVs: 0 SpA";

        if (ivLine == null) return showdownText;

        var lines = showdownText.Split('\n').ToList();
        lines.Add(ivLine);
        return string.Join("\n", lines);
    }

    /// <summary>
    /// 球种能稀有就稀有；在最高合法稀有度梯队内，优先挑选与宝可梦外观色系最契合的球种（含完整合法性回退）。
    /// </summary>
    private static void OptimizeRarestThemeMatchingBall(PKM pk)
    {
        byte safeOriginalBall = pk.Ball;
        var pi = PersonalTable.SV.GetFormEntry(pk.Species, pk.Form);
        var preferredOrder = GetThemeOrderedBalls(pi.Color);

        BallApplicator.ApplyBallLegalByColor(pk);
        if (!new LegalityAnalysis(pk).Valid)
            pk.Ball = safeOriginalBall;

        Ball bestBall = (Ball)pk.Ball;
        int bestRank = BallRarityRank.GetValueOrDefault(bestBall, 10);

        var sortedCandidates = preferredOrder
            .OrderByDescending(b => BallRarityRank.GetValueOrDefault(b, 10))
            .ToList();

        foreach (var candidateBall in sortedCandidates)
        {
            int rank = BallRarityRank.GetValueOrDefault(candidateBall, 10);
            if (rank < bestRank) break;
            if (rank == bestRank && candidateBall == bestBall) break;

            byte prevBall = pk.Ball;
            pk.Ball = (byte)candidateBall;
            if (new LegalityAnalysis(pk).Valid)
            {
                bestBall = candidateBall;
                bestRank = rank;
                break;
            }
            pk.Ball = prevBall;
        }
    }

    private static List<Ball> GetThemeOrderedBalls(int colorId)
    {
        var apriballsByColor = colorId switch
        {
            0 => new[] { Ball.Level, Ball.Fast, Ball.Love },          // 红
            1 => new[] { Ball.Lure, Ball.Moon, Ball.Heavy },          // 蓝
            2 => new[] { Ball.Fast, Ball.Level, Ball.Moon },          // 黄
            3 => new[] { Ball.Friend, Ball.Safari, Ball.Lure },       // 绿
            4 => new[] { Ball.Moon, Ball.Heavy, Ball.Luxury },        // 黑
            5 => new[] { Ball.Level, Ball.Heavy, Ball.Friend },       // 棕
            6 => new[] { Ball.Dream, Ball.Moon, Ball.Love },          // 紫
            7 => new[] { Ball.Heavy, Ball.Moon, Ball.Premier },       // 灰
            8 => new[] { Ball.Premier, Ball.Moon, Ball.Love },        // 白
            9 => new[] { Ball.Love, Ball.Dream, Ball.Heal },          // 粉
            _ => new[] { Ball.Moon, Ball.Love, Ball.Fast }
        };

        var result = new List<Ball> { Ball.Sport, Ball.Safari, Ball.Beast, Ball.Dream };
        result.AddRange(apriballsByColor);
        foreach (var b in BallRarityRank.Keys)
        {
            if (!result.Contains(b))
                result.Add(b);
        }
        return result;
    }

    private static void MaximizeSizeScalarsSafely(PKM pk)
    {
        if (pk is IScaledSize size)
        {
            byte origH = size.HeightScalar;
            byte origW = size.WeightScalar;
            size.HeightScalar = 255;
            size.WeightScalar = 255;
            if (!new LegalityAnalysis(pk).Valid)
            {
                size.HeightScalar = origH;
                size.WeightScalar = origW;
            }
        }
        if (pk is IScaledSize3 size3)
        {
            byte origS = size3.Scale;
            size3.Scale = 255;
            if (!new LegalityAnalysis(pk).Valid)
            {
                size3.Scale = origS;
            }
        }
    }

    private static void MaximizeContestStatsFriendshipAndPP(PKM pk)
    {
        pk.CurrentFriendship = 255;

        pk.Move1_PPUps = pk.Move1 != 0 ? 3 : 0;
        pk.Move2_PPUps = pk.Move2 != 0 ? 3 : 0;
        pk.Move3_PPUps = pk.Move3 != 0 ? 3 : 0;
        pk.Move4_PPUps = pk.Move4 != 0 ? 3 : 0;
        pk.HealPP();

        if (pk is IContestStats contest)
        {
            byte origCool = contest.ContestCool;
            byte origBeauty = contest.ContestBeauty;
            byte origCute = contest.ContestCute;
            byte origSmart = contest.ContestSmart;
            byte origTough = contest.ContestTough;
            byte origSheen = contest.ContestSheen;

            contest.ContestCool = 255;
            contest.ContestBeauty = 255;
            contest.ContestCute = 255;
            contest.ContestSmart = 255;
            contest.ContestTough = 255;
            contest.ContestSheen = 255;

            if (!new LegalityAnalysis(pk).Valid)
            {
                contest.ContestCool = origCool;
                contest.ContestBeauty = origBeauty;
                contest.ContestCute = origCute;
                contest.ContestSmart = origSmart;
                contest.ContestTough = origTough;
                contest.ContestSheen = origSheen;

                contest.ContestBeauty = 170;
                if (!new LegalityAnalysis(pk).Valid)
                    contest.ContestBeauty = origBeauty;
            }
        }
    }

    private static void ApplyAllLegalRibbonsAndMarks(PKM pk)
    {
        RibbonApplicator.SetAllValidRibbons(pk);

        if (pk is IRibbonSetMark9 mark9)
        {
            TryEnableMark(() => mark9.RibbonMarkJumbo = true, () => mark9.RibbonMarkJumbo = false, pk);
            TryEnableMark(() => mark9.RibbonMarkPartner = true, () => mark9.RibbonMarkPartner = false, pk);
            TryEnableMark(() => mark9.RibbonMarkGourmand = true, () => mark9.RibbonMarkGourmand = false, pk);
            TryEnableMark(() => mark9.RibbonMarkItemfinder = true, () => mark9.RibbonMarkItemfinder = false, pk);
        }
    }

    private static void TryEnableMark(Action enable, Action revert, PKM pk)
    {
        enable();
        if (!new LegalityAnalysis(pk).Valid)
            revert();
    }

    private static void EnsureValidDummyTrackerIfNeeded(PKM pk)
    {
        if (pk is IHomeTrack homeTrack && pk.Generation < 8 && homeTrack.Tracker == 0)
        {
            homeTrack.Tracker = (ulong)Random.Shared.NextInt64(100_000_000_000, 999_999_999_999);
            if (!new LegalityAnalysis(pk).Valid)
                homeTrack.Tracker = 0;
        }
    }

    private static CollectorResult ScoreCandidate(PKM pk, GameVersion actualOriginVer, string containerFormat)
    {
        int score = 0;
        var highlights = new List<string>();

        if (actualOriginVer == GameVersion.CXD)
        {
            score += 3000;
            highlights.Add("NGC竞技场/暗之旋风起源");
        }
        else
        {
            score += (10 - pk.Generation) * 120;
            highlights.Add($"Gen{pk.Generation} ({actualOriginVer}) 起源");
        }

        var activeRibbons = RibbonInfo.GetRibbonInfo(pk).Where(r => r.HasRibbon).ToList();
        foreach (var r in activeRibbons)
        {
            if (RareRibbonWeights.TryGetValue(r.Name, out int rareBonus))
            {
                score += rareBonus;
                if (rareBonus >= 400) highlights.Add(r.Name.Replace("Ribbon", ""));
            }
            else
            {
                score += 25;
            }
        }
        highlights.Add($"共{activeRibbons.Count}枚合法奖章/证章");

        var ball = (Ball)pk.Ball;
        score += BallRarityRank.GetValueOrDefault(ball, 10) * 5;
        highlights.Add($"{ball}球");

        if (pk.Gender == 1)
        {
            score += 300;
            highlights.Add("♀雌性");
        }
        if (pk is IScaledSize { HeightScalar: 255 } || pk is IScaledSize3 { Scale: 255 })
        {
            score += 200;
            highlights.Add("最大体型(255)");
        }

        string otGenderTag = pk.OriginalTrainerGender == 1 ? "♀" : "♂";
        highlights.Add($"OT:{pk.OriginalTrainerName}({otGenderTag}) ID:{pk.DisplayTID:D5}");

        var speciesName = GameInfo.Strings.Species[pk.Species];
        var shinyTag = pk.IsShiny ? "_Shiny" : "";
        var fileName = $"{pk.Species:0000}_{speciesName}_Gen{pk.Generation}_{activeRibbons.Count}Ribbons{shinyTag}.{pk.Extension}";

        pk.ForcePartyData();
        byte[] rawBytes = new byte[pk.SIZE_PARTY];
        pk.WriteDecryptedDataParty(rawBytes);

        return new CollectorResult(
            Pokemon: pk,
            RawBytes: rawBytes,
            FileName: fileName,
            ContainerFormat: containerFormat,
            OriginDescription: $"{actualOriginVer} (Gen{pk.Generation}) -> 导出为 {containerFormat}",
            RibbonAndMarkCount: activeRibbons.Count,
            Score: score,
            Highlights: highlights
        );
    }
}
