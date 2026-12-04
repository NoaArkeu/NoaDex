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
    // 1. 起源回溯优先级：NGC竞技场/暗之旋风 -> G3绿宝石/火红 -> GBC水晶 -> G4心金/白金 -> 后续世代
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
        GameVersion.SL   // 紫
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

    public static CollectorResult GenerateBest(string rawShowdownText, string? forceContainer = null)
    {
        var baseSet = new ShowdownSet(rawShowdownText);
        if (baseSet.Species == 0)
            throw new ArgumentException("无法识别宝可梦物种名称，请检查格式。");

        // 第一步：防 HOME 追踪码三级容器路由（SWSH .pk8 -> USUM .pk7 -> SV .pk9）
        var (targetSav, containerFormat) = ResolveTargetSave(baseSet.Species, baseSet.Form, forceContainer);

        // 第二步：注入「能是 ♀ 就 ♀」与「智能攻防 0V 优化（特攻手 0 攻 5V / 物攻手 0 特攻）」
        string processedText = EnforceFemaleIfPossible(rawShowdownText, baseSet.Species, baseSet.Form);
        processedText = InjectSmartIVsIfNotSpecified(processedText, baseSet);

        var candidates = new List<CollectorResult>();

        // 第三步：遍历平行宇宙起源（从 CXD 竞技场到当代）生成候选个体并打分
        foreach (var originVer in OriginPriority)
        {
            if (targetSav.Generation == 7 && originVer.GetGeneration() > 7)
                continue;

            try
            {
                string candidateText = InjectOriginVersion(processedText, originVer);
                var set = new ShowdownSet(candidateText);

                var pk = targetSav.GetLegalFromSet(set, out _);
                if (pk.Species == 0) continue;

                // 4. 训练家信息设定：默认 OT="Noa"、女(1)、真实随机 TID/SID；但若为官方配信/NGC固定主角则保留原装合法 OT 与性别
                ApplyTrainerProfileSafely(pk, originVer);

                // 5. 球种优化：若用户未指定特定球，在当前起源合法的前提下挑选「最高稀有度 + 同级最配外观」的球
                if (baseSet.Ball == Ball.None)
                {
                    OptimizeRarestThemeMatchingBall(pk);
                }

                // 6. 体型拉满：能大个子就大个子 (Scale / Height / Weight = 255)
                MaximizeSizeScalars(pk);

                // 7. 华丽大赛状态（帅气/美丽/可爱/聪明/强壮/光泽）合法最大值 + 亲密度满 255 + 4招 PP 提升拉满
                MaximizeContestStatsFriendshipAndPP(pk);

                // 8. 刷满全合法奖章 + 允许跨世代持有的朱紫后天证章
                ApplyAllLegalRibbonsAndMarks(pk);

                // 9. 针对 PK8 跨世代精灵填充非零合法伪追踪码（确保 PKHeX 绿勾通过，进 HOME 自动分配真码）
                EnsureValidDummyTrackerIfNeeded(pk);

                // 10. 最终合法性复核（必须 100% 绿勾）
                var la = new LegalityAnalysis(pk);
                if (!la.Valid) continue;

                // 11. 计算收藏价值综合得分
                var scored = ScoreCandidate(pk, originVer, containerFormat);
                candidates.Add(scored);
            }
            catch
            {
                // 当前起源与条件冲突（如 CXD 锁闪、或物种在该世代未登场），静默跳过尝试下一顺位
            }
        }

        // 兜底：若所有指定起源均受限（如现代锁闪配信幻兽/神兽），让 ALM 自由选择官方合法配信/原生起源
        if (candidates.Count == 0)
        {
            var fallbackSet = new ShowdownSet(processedText);
            var pk = targetSav.GetLegalFromSet(fallbackSet, out _);

            ApplyTrainerProfileSafely(pk, pk.Version);
            if (baseSet.Ball == Ball.None) OptimizeRarestThemeMatchingBall(pk);
            MaximizeSizeScalars(pk);
            MaximizeContestStatsFriendshipAndPP(pk);
            ApplyAllLegalRibbonsAndMarks(pk);
            EnsureValidDummyTrackerIfNeeded(pk);

            var la = new LegalityAnalysis(pk);
            if (!la.Valid)
                throw new InvalidOperationException($"无法生成完全合法的个体，冲突原因：\n{la.Report()}");

            candidates.Add(ScoreCandidate(pk, pk.Version, containerFormat));
        }

        return candidates.OrderByDescending(c => c.Score).First();
    }

    /// <summary>
    /// 防 HOME 追踪码三级容器路由：
    /// 1. 剑盾签证内 -> SWSH (.pk8)
    /// 2. 剑盾没有但 G1-G7 存在 -> USUM (.pk7) 走银行传 HOME 生成真追踪码
    /// 3. 洗翠/帕底亚新增 -> SV (.pk9)
    /// </summary>
    private static (SaveFile sav, string format) ResolveTargetSave(ushort species, byte form, string? forceContainer)
    {
        if (!string.IsNullOrWhiteSpace(forceContainer))
        {
            return forceContainer.ToUpperInvariant() switch
            {
                "PK8" or "SWSH" => (CreateNoaSave(GameVersion.SW), "PK8"),
                "PK7" or "USUM" => (CreateNoaSave(GameVersion.UM), "PK7"),
                "PK9" or "SV"   => (CreateNoaSave(GameVersion.SL), "PK9"),
                _               => ResolveTargetSave(species, form, null)
            };
        }

        if (PersonalTable.SWSH.IsPresentInGame(species, form))
            return (CreateNoaSave(GameVersion.SW), "PK8");

        if (PersonalTable.USUM.IsPresentInGame(species, form))
            return (CreateNoaSave(GameVersion.UM), "PK7");

        return (CreateNoaSave(GameVersion.SL), "PK9");
    }

    private static SaveFile CreateNoaSave(GameVersion ver)
    {
        var sav = SaveUtil.GetBlankSAV(ver, "Noa");
        sav.Gender = 1; // 女训练家
        sav.TID16 = (ushort)Random.Shared.Next(1000, 65000);
        sav.SID16 = (ushort)Random.Shared.Next(1000, 65000);
        return sav;
    }

    /// <summary>
    /// 训练家设定：常规捕获/孵化使用 Noa（女）与非规律真实随机 TID/SID；
    /// 若检测为官方配信礼物（FatefulEncounter）或 NGC 强制男主角等固定主人约束，自动保留官方合法主人信息。
    /// </summary>
    private static void ApplyTrainerProfileSafely(PKM pk, GameVersion originVer)
    {
        var laBefore = new LegalityAnalysis(pk);
        // 官方配信礼物通常带有 FatefulEncounter 标志，其 OT/TID/SID/性别由官方配信卡片严格锁定，绝不覆盖
        if (pk.FatefulEncounter && laBefore.Valid)
            return;

        string origOT = pk.OriginalTrainerName;
        byte origGender = pk.OriginalTrainerGender;
        ushort origTid = pk.TID16;
        ushort origSid = pk.SID16;

        // 尝试写入自定义主人 Noa (女) 与自然随机 ID（避免 12345 / 00000 等规律魔法数字）
        pk.OriginalTrainerName = "Noa";
        pk.OriginalTrainerGender = 1; // 1 = 女

        ushort randomTid, randomSid;
        do
        {
            randomTid = (ushort)Random.Shared.Next(1024, 65000);
        } while (IsSuspiciousId(randomTid));

        do
        {
            randomSid = (ushort)Random.Shared.Next(1024, 65000);
        } while (IsSuspiciousId(randomSid));

        pk.TID16 = randomTid;
        pk.SID16 = randomSid;

        // 若是闪光，重新计算合法闪光 XOR 对应的 SID，防止修改 ID 后闪光失效或 PID 报错
        if (pk.IsShiny)
        {
            pk.PID = EntityPID.GetRandomPID(Random.Shared, pk.Species, pk.Gender, pk.Version, pk.Nature, pk.Form, pk.PID);
            if (!pk.IsShiny)
            {
                // 保持 PID 不变，微调 SID 使其合法闪光
                uint pidXor = (pk.PID >> 16) ^ (pk.PID & 0xFFFF) ^ pk.TID16;
                pk.SID16 = (ushort)(pidXor ^ 1);
            }
        }

        // 校验修改主人后是否仍然 100% 合法（例如 NGC 竞技场主角强制为男性，或特定固定相遇锁定 OT）
        var laAfter = new LegalityAnalysis(pk);
        if (!laAfter.Valid)
        {
            // 先尝试仅保留性别为男（适配 NGC 竞技场/暗之旋风主角强制男性但可自定义名字 Noa 的情况）
            pk.OriginalTrainerGender = 0;
            if (!new LegalityAnalysis(pk).Valid)
            {
                // 若连名字都锁定（如游戏内 NPC 交换或固定事件），完整还原官方合法主人信息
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
    /// - 特攻手（特攻努力值 > 物攻努力值，或减物攻性格如内敛/胆小/温和/冷静）-> 自动 0 攻 5V (IVs: 0 Atk)
    /// - 物攻手（物攻努力值 > 特攻努力值，或减特攻性格如固执/爽朗/淘气/慎重）-> 自动 0 特攻 5V (IVs: 0 SpA)
    /// - 双刀/未明确倾向 -> 保持 6V
    /// </summary>
    private static string InjectSmartIVsIfNotSpecified(string showdownText, ShowdownSet set)
    {
        if (Regex.IsMatch(showdownText, @"^IVs:", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            return showdownText;

        // 常见减物攻性格（特攻向）：Modest(内敛), Timid(胆小), Bold(大胆), Calm(温和)
        var specialNatures = new HashSet<Nature> { Nature.Modest, Nature.Timid, Nature.Bold, Nature.Calm };
        // 常见减特攻性格（物攻向）：Adamant(固执), Jolly(爽朗), Impish(淘气), Careful(慎重)
        var physicalNatures = new HashSet<Nature> { Nature.Adamant, Nature.Jolly, Nature.Impish, Nature.Careful };

        bool isSpecialAttacker = set.EV_SPA > set.EV_ATK || (set.EV_SPA == set.EV_ATK && specialNatures.Contains(set.Nature));
        bool isPhysicalAttacker = set.EV_ATK > set.EV_SPA || (set.EV_ATK == set.EV_SPA && physicalNatures.Contains(set.Nature));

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
    /// 球种能稀有就稀有；在最高合法稀有度梯队内（如速度球/月亮球/甜蜜球/友友球/沉重球/诱饵球/等级球等），
    /// 优先挑选与宝可梦外观色系或主题最契合的球种。
    /// </summary>
    private static void OptimizeRarestThemeMatchingBall(PKM pk)
    {
        // 获取物种颜色，构建同稀有度梯队的主题偏好序列
        var pi = PersonalTable.SV.GetFormEntry(pk.Species, pk.Form);
        var preferredOrder = GetThemeOrderedBalls(pi.Color);

        // 先让 ALM 按自身颜色库挑一颗合法球作为保底基准
        BallApplicator.ApplyBallLegalByColor(pk);
        Ball bestBall = (Ball)pk.Ball;
        int bestRank = BallRarityRank.GetValueOrDefault(bestBall, 10);

        // 按「稀有度梯队从高到低 -> 同梯队内按主题色系契合度优先」逐一验证合法性
        var sortedCandidates = preferredOrder
            .OrderByDescending(b => BallRarityRank.GetValueOrDefault(b, 10))
            .ToList();

        foreach (var candidateBall in sortedCandidates)
        {
            int rank = BallRarityRank.GetValueOrDefault(candidateBall, 10);
            if (rank < bestRank) break;
            if (rank == bestRank && candidateBall == bestBall) break;

            byte originalBall = pk.Ball;
            pk.Ball = (byte)candidateBall;
            if (new LegalityAnalysis(pk).Valid)
            {
                bestBall = candidateBall;
                bestRank = rank;
                break;
            }
            pk.Ball = originalBall;
        }
    }

    private static List<Ball> GetThemeOrderedBalls(byte colorId)
    {
        // PKHeX PersonalInfo.Color:
        // 0=Red, 1=Blue, 2=Yellow, 3=Green, 4=Black, 5=Brown, 6=Purple, 7=Gray, 8=White, 9=Pink
        var apriballsByColor = colorId switch
        {
            0 => new[] { Ball.Level, Ball.Fast, Ball.Love },          // 红：等级球/速度球/甜蜜球
            1 => new[] { Ball.Lure, Ball.Moon, Ball.Heavy },          // 蓝：诱饵球/月亮球/沉重球
            2 => new[] { Ball.Fast, Ball.Level, Ball.Moon },          // 黄：速度球/等级球
            3 => new[] { Ball.Friend, Ball.Safari, Ball.Lure },       // 绿：友友球/狩猎球
            4 => new[] { Ball.Moon, Ball.Heavy, Ball.Luxury },        // 黑：月亮球/沉重球/豪华球
            5 => new[] { Ball.Level, Ball.Heavy, Ball.Friend },       // 棕：等级球/沉重球
            6 => new[] { Ball.Dream, Ball.Moon, Ball.Love },          // 紫：梦境球/月亮球
            7 => new[] { Ball.Heavy, Ball.Moon, Ball.Premier },       // 灰：沉重球/月亮球
            8 => new[] { Ball.Premier, Ball.Moon, Ball.Love },        // 白：纪念球/月亮球
            9 => new[] { Ball.Love, Ball.Dream, Ball.Heal },          // 粉：甜蜜球/梦境球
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

    /// <summary>
    /// 能大个子就大个子（锁定最大尺寸 255）
    /// </summary>
    private static void MaximizeSizeScalars(PKM pk)
    {
        if (pk is IScaledSize size)
        {
            size.HeightScalar = 255;
            size.WeightScalar = 255;
        }
        if (pk is IScaledSize3 size3)
        {
            size3.Scale = 255;
        }
    }

    /// <summary>
    /// 合法条件下最大化华丽大赛五维（帅气/美丽/可爱/聪明/强壮）与光泽度、亲密度拉满 255、4 个招式 PP 全部拉满
    /// </summary>
    private static void MaximizeContestStatsFriendshipAndPP(PKM pk)
    {
        // 1. 亲密度拉满 255
        pk.CurrentFriendship = 255;

        // 2. 4 个招式 PP 提升拉满（最大 3 次 PP Up）并回满当前 PP
        pk.Move1_PPUps = pk.Move1 != 0 ? 3 : 0;
        pk.Move2_PPUps = pk.Move2 != 0 ? 3 : 0;
        pk.Move3_PPUps = pk.Move3 != 0 ? 3 : 0;
        pk.Move4_PPUps = pk.Move4 != 0 ? 3 : 0;
        pk.HealPP();

        // 3. 华丽大赛五维与光泽度（Sheen）：在 100% 合法前提下推至最大值
        if (pk is IContestStatsMutable contest)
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
                // 若 G3/G4 起源存在能量方块总和上限限制，安全还原为合法基线并至少保证美丽度达标（适配丑丑鱼进化等）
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

    /// <summary>
    /// 打满全世代合法奖章 + 允许跨世代持有的朱紫后天证章
    /// </summary>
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

    /// <summary>
    /// 若是从前代传进剑盾 (.pk8) 的精灵，填充非零伪追踪码以满足跨世代结构合法校验
    /// </summary>
    private static void EnsureValidDummyTrackerIfNeeded(PKM pk)
    {
        if (pk is IHomeTrack homeTrack && pk.Generation < 8 && homeTrack.Tracker == 0)
        {
            homeTrack.Tracker = (ulong)Random.Shared.NextInt64(100_000_000_000, 999_999_999_999);
            if (!new LegalityAnalysis(pk).Valid)
                homeTrack.Tracker = 0;
        }
    }

    private static string InjectOriginVersion(string showdownText, GameVersion originVer)
    {
        if (Regex.IsMatch(showdownText, @"^Version:", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            return showdownText;

        var lines = showdownText.Split('\n').ToList();
        lines.Insert(1, $"Version: {originVer}");
        return string.Join("\n", lines);
    }

    private static CollectorResult ScoreCandidate(PKM pk, GameVersion originVer, string containerFormat)
    {
        int score = 0;
        var highlights = new List<string>();

        if (originVer == GameVersion.CXD)
        {
            score += 3000;
            highlights.Add("NGC竞技场/暗之旋风起源");
        }
        else
        {
            score += (10 - pk.Generation) * 120;
            highlights.Add($"Gen{pk.Generation} ({originVer}) 起源");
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
        if (pk is IScaledSize { HeightScalar: 255 })
        {
            score += 200;
            highlights.Add("最大体型(255)");
        }

        string otGenderTag = pk.OriginalTrainerGender == 1 ? "♀" : "♂";
        highlights.Add($"OT:{pk.OriginalTrainerName}({otGenderTag}) ID:{pk.DisplayTID:D5}");

        var speciesName = GameInfo.Strings.Species[pk.Species];
        var shinyTag = pk.IsShiny ? "_Shiny" : "";
        var fileName = $"{pk.Species:0000}_{speciesName}_Gen{pk.Generation}_{activeRibbons.Count}Ribbons{shinyTag}.{pk.Extension}";

        return new CollectorResult(
            Pokemon: pk,
            RawBytes: pk.DecryptedPartyData,
            FileName: fileName,
            ContainerFormat: containerFormat,
            OriginDescription: $"{originVer} (Gen{pk.Generation}) -> 导出为 {containerFormat}",
            RibbonAndMarkCount: activeRibbons.Count,
            Score: score,
            Highlights: highlights
        );
    }
}
