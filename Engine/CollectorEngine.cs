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
    bool HasEarthRibbon,
    bool FromMasterVault,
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

    // 3. 顶级稀有奖章/证章权重表（最高荣誉版：地球奖章权重最高）
    private static readonly Dictionary<string, int> RareRibbonWeights = new()
    {
        ["RibbonNational"] = 5000,        // SSS+: 地球奖章（NGC竞技场专属，最高荣誉）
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

    /// <summary>
    /// 全图鉴母版库 + 独立 PID/ID 重铸 + 现代配招一体化入口：
    /// 1. 优先命中全图鉴持久化母版库（MasterTemplateVault），克隆母版后立即调用 IdentityReroller 重铸全新 PID/EC/TID/SID；
    /// 2. 注入现代 4 招、TR 招式记录、努力值、性格薄荷、王冠特训与太晶属性；
    /// 3. 若该物种尚未入库，执行两阶段古董出生检索（CXD 地球奖章优先），验收绿勾后自动写入母版库供后续秒出。
    /// </summary>
    public static CollectorResult GenerateBest(
        string rawShowdownText,
        string? forceContainer = null,
        string honorMode = "HighestHonor")
    {
        string normalizedHonorMode = string.Equals(honorMode, "ForceShiny", StringComparison.OrdinalIgnoreCase)
            ? "ForceShiny"
            : "HighestHonor";

        string normalizedText = NormalizeChampionsFormat(rawShowdownText);

        var baseSet = new ShowdownSet(normalizedText);
        if (baseSet.Species == 0)
            throw new ArgumentException("无法识别宝可梦物种名称，请检查格式。");

        bool hasExplicitGender = Regex.IsMatch(normalizedText.Split('\n')[0], @"\((M|F)\)", RegexOptions.IgnoreCase);
        var ballMatch = Regex.Match(normalizedText, @"^Ball:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        string? explicitBallLine = ballMatch.Success ? $"Ball: {ballMatch.Groups[1].Value.Trim()}" : null;
        bool hasExplicitBall = explicitBallLine != null;

        // 第一步：防 HOME 追踪码三级容器路由（SWSH .pk8 -> USUM .pk7 -> SV .pk9）
        var containerPlans = ResolveTargetSaves(baseSet.Species, baseSet.Form, forceContainer);

        // 第二步：注入「能是 ♀ 就 ♀」与「智能攻防 0V 判定（特攻手 0 攻 / 物攻手 0 特攻）」
        string femaleText = EnforceFemaleIfPossible(normalizedText, baseSet.Species, baseSet.Form);
        string smartIvText = InjectSmartIVsIfNotSpecified(femaleText, baseSet);
        var desiredCompetitiveSet = new ShowdownSet(smartIvText);

        foreach (var (targetSav, containerFormat) in containerPlans)
        {
            // 【极速通道 <5ms】：命中全图鉴母版库 -> 克隆母版 -> 重铸全新 PID/EC/TID/SID -> 写入现代配招 -> 绿勾验收
            if (!hasExplicitBall &&
                MasterTemplateVault.TryLoadTemplate(baseSet.Species, baseSet.Form, containerFormat, normalizedHonorMode, out var templatePk, out var meta) &&
                templatePk != null && meta != null)
            {
                uint templatePid = templatePk.PID;
                ushort templateTid = templatePk.TID16;

                // 若用户在强闪模式下请求了闪光而母版非闪，先修正闪光状态再重铸
                if (normalizedHonorMode == "ForceShiny" && desiredCompetitiveSet.Shiny && !templatePk.IsShiny)
                {
                    templatePk.SetShiny();
                }

                // 强制刷新全新的 PID / EC / TID16 / SID16 / HOME追踪码（绝不与母版或前一只相同）
                bool rerolled = IdentityReroller.RerollUniqueIdentity(templatePk, templatePid, templateTid);

                // 若用户显式指定了性别且母版允许切换性别
                if (hasExplicitGender && desiredCompetitiveSet.Gender is 0 or 1 && templatePk.Gender != desiredCompetitiveSet.Gender)
                {
                    templatePk.Gender = desiredCompetitiveSet.Gender;
                }

                // 注入现代 4 招、TR 标记、EVs、性格薄荷、王冠特训、道具与太晶
                ApplyModernCompetitiveBuild(templatePk, desiredCompetitiveSet);

                if (rerolled && new LegalityAnalysis(templatePk).Valid)
                {
                    return ScoreCandidate(templatePk, templatePk.Version, containerFormat, fromMasterVault: true);
                }
            }

            // 【首次建库通道】：该物种母版尚未构建（或当前包含特殊前代教学招），执行完整平行宇宙起源搜索
            var candidates = new List<CollectorResult>();

            foreach (var originVer in OriginPriority)
            {
                byte originGen = GetVersionGeneration(originVer);
                if (originGen > targetSav.Generation)
                    continue;

                var probeSav = CreateFreshNoaSave(originVer);
                if (!probeSav.Personal.IsPresentInGame(baseSet.Species, baseSet.Form))
                    continue;

                var shinyAttempts = BuildShinyAttempts(originVer, desiredCompetitiveSet.Shiny, normalizedHonorMode);

                foreach (bool tryShiny in shinyAttempts)
                {
                    var candidate = TryGenerateTwoStage(
                        fullDesiredSet: desiredCompetitiveSet,
                        explicitBallLine: explicitBallLine,
                        hasExplicitBall: hasExplicitBall,
                        originVer: originVer,
                        targetSav: targetSav,
                        containerFormat: containerFormat,
                        tryShiny: tryShiny,
                        allowGenderRelaxation: !hasExplicitGender && normalizedHonorMode == "HighestHonor" && originVer == GameVersion.CXD
                    );

                    if (candidate != null)
                    {
                        candidates.Add(candidate);
                        break;
                    }
                }

                if (normalizedHonorMode == "HighestHonor" && candidates.Any(c => c.HasEarthRibbon))
                    break;

                if (candidates.Count >= 2)
                    break;
            }

            if (candidates.Count > 0)
            {
                var bestForContainer = candidates.OrderByDescending(c => c.Score).First();

                // 自动将本次赢得最高荣誉的个体保存为该物种的持久化母版（后续所有同类请求全部走 <5ms 极速重铸通道）
                if (!hasExplicitBall)
                {
                    MasterTemplateVault.SaveTemplate(
                        pk: bestForContainer.Pokemon,
                        containerFormat: containerFormat,
                        honorMode: normalizedHonorMode,
                        hasEarthRibbon: bestForContainer.HasEarthRibbon,
                        ribbonCount: bestForContainer.RibbonAndMarkCount,
                        score: bestForContainer.Score
                    );
                }

                return bestForContainer;
            }
        }

        // 兜底：现代锁闪配信或特殊限定形态
        var (lastSav, lastFormat) = containerPlans.Last();
        var fallback = TryGenerateTwoStage(
            fullDesiredSet: desiredCompetitiveSet,
            explicitBallLine: explicitBallLine,
            hasExplicitBall: hasExplicitBall,
            originVer: lastSav.Version,
            targetSav: lastSav,
            containerFormat: lastFormat,
            tryShiny: desiredCompetitiveSet.Shiny,
            allowGenderRelaxation: false
        );

        if (fallback != null)
        {
            if (!hasExplicitBall)
            {
                MasterTemplateVault.SaveTemplate(
                    pk: fallback.Pokemon,
                    containerFormat: lastFormat,
                    honorMode: normalizedHonorMode,
                    hasEarthRibbon: fallback.HasEarthRibbon,
                    ribbonCount: fallback.RibbonAndMarkCount,
                    score: fallback.Score
                );
            }
            return fallback;
        }

        var rawLegalRes = lastSav.GetLegalFromSet(desiredCompetitiveSet);
        var la = new LegalityAnalysis(rawLegalRes.Created);
        throw new InvalidOperationException($"无法生成完全合法的个体（状态：{rawLegalRes.Status}），冲突原因：\n{la.Report()}");
    }

    /// <summary>
    /// 后台预构建指定物种（或全图鉴）的最高荣誉母版并存入 MasterTemplateVault。
    /// </summary>
    public static (bool Success, string Message, MasterTemplateMeta? Meta) PrebuildSpeciesTemplate(
        ushort species,
        byte form = 0,
        string honorMode = "HighestHonor")
    {
        try
        {
            string speciesName = species < GameInfo.Strings.Species.Count
                ? GameInfo.Strings.Species[species]
                : throw new ArgumentException($"无效的全国图鉴编号: {species}");

            var (targetSav, containerFormat) = ResolveTargetSaves(species, form, null).First();
            if (MasterTemplateVault.TryLoadTemplate(species, form, containerFormat, honorMode, out _, out var existingMeta) && existingMeta != null)
            {
                return (true, "已存在母版，跳过", existingMeta);
            }

            string showdown = $"{speciesName}\nLevel: 100\nShiny: Yes";
            var res = GenerateBest(showdown, containerFormat, honorMode);
            MasterTemplateVault.TryLoadTemplate(species, form, containerFormat, honorMode, out _, out var savedMeta);
            return (true, $"已构建 {res.OriginDescription} ({res.RibbonAndMarkCount} 奖章)", savedMeta);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, null);
        }
    }

    private static IEnumerable<bool> BuildShinyAttempts(GameVersion originVer, bool requestedShiny, string honorMode)
    {
        if (!requestedShiny)
            return new[] { false };

        if (honorMode == "ForceShiny")
            return new[] { true };

        if (originVer == GameVersion.CXD)
            return new[] { true, false };

        return new[] { true };
    }

    private static CollectorResult? TryGenerateTwoStage(
        ShowdownSet fullDesiredSet,
        string? explicitBallLine,
        bool hasExplicitBall,
        GameVersion originVer,
        SaveFile targetSav,
        string containerFormat,
        bool tryShiny,
        bool allowGenderRelaxation)
    {
        var res = ExecuteBirthAndModernize(
            fullDesiredSet: fullDesiredSet,
            explicitBallLine: explicitBallLine,
            hasExplicitBall: hasExplicitBall,
            originSav: CreateFreshNoaSave(originVer),
            targetSav: targetSav,
            containerFormat: containerFormat,
            tryShiny: tryShiny,
            includeMovesInOriginBirth: false,
            relaxGenderToAny: false
        );
        if (res != null) return res;

        if (allowGenderRelaxation && fullDesiredSet.Gender is 0 or 1)
        {
            var relaxedRes = ExecuteBirthAndModernize(
                fullDesiredSet: fullDesiredSet,
                explicitBallLine: explicitBallLine,
                hasExplicitBall: hasExplicitBall,
                originSav: CreateFreshNoaSave(originVer),
                targetSav: targetSav,
                containerFormat: containerFormat,
                tryShiny: tryShiny,
                includeMovesInOriginBirth: false,
                relaxGenderToAny: true
            );
            if (relaxedRes != null) return relaxedRes;
        }

        if (GetVersionGeneration(originVer) < targetSav.Generation)
        {
            return ExecuteBirthAndModernize(
                fullDesiredSet: fullDesiredSet,
                explicitBallLine: explicitBallLine,
                hasExplicitBall: hasExplicitBall,
                originSav: CreateFreshNoaSave(originVer),
                targetSav: targetSav,
                containerFormat: containerFormat,
                tryShiny: tryShiny,
                includeMovesInOriginBirth: true,
                relaxGenderToAny: false
            );
        }

        return null;
    }

    private static CollectorResult? ExecuteBirthAndModernize(
        ShowdownSet fullDesiredSet,
        string? explicitBallLine,
        bool hasExplicitBall,
        SaveFile originSav,
        SaveFile targetSav,
        string containerFormat,
        bool tryShiny,
        bool includeMovesInOriginBirth,
        bool relaxGenderToAny)
    {
        try
        {
            string birthText = BuildOriginBirthShowdownText(
                fullDesiredSet,
                explicitBallLine,
                targetSav.Generation,
                tryShiny,
                includeMovesInOriginBirth,
                relaxGenderToAny
            );

            var birthSet = new ShowdownSet(birthText);
            var legalRes = originSav.GetLegalFromSet(birthSet);
            if (legalRes.Status != LegalizationResult.Regenerated)
                return null;

            var pk = legalRes.Created;
            if (pk.Species == 0)
                return null;

            ApplyTrainerProfileSafely(pk);

            if (pk.GetType() != targetSav.BlankPKM.GetType())
            {
                var converted = EntityConverter.ConvertToType(pk, targetSav.BlankPKM.GetType(), out _);
                if (converted == null)
                    return null;
                pk = converted;
            }

            if (!hasExplicitBall)
            {
                OptimizeRarestThemeMatchingBall(pk);
            }

            MaximizeSizeScalarsSafely(pk);
            MaximizeContestStatsAndFriendship(pk);
            ApplyAllLegalRibbonsAndMarks(pk);
            ApplyModernCompetitiveBuild(pk, fullDesiredSet);
            EnsureValidDummyTrackerIfNeeded(pk);

            var la = new LegalityAnalysis(pk);
            if (!la.Valid)
                return null;

            return ScoreCandidate(pk, pk.Version, containerFormat, fromMasterVault: false);
        }
        catch
        {
            return null;
        }
    }

    private static string BuildOriginBirthShowdownText(
        ShowdownSet set,
        string? explicitBallLine,
        byte targetGen,
        bool tryShiny,
        bool includeMoves,
        bool relaxGenderToAny)
    {
        var lines = new List<string>();
        string speciesName = GameInfo.Strings.Species[set.Species];
        string formSuffix = string.IsNullOrWhiteSpace(set.FormName) ? "" : $"-{set.FormName}";
        string genderSuffix = relaxGenderToAny ? "" : set.Gender switch
        {
            1 => " (F)",
            0 => " (M)",
            _ => ""
        };

        lines.Add($"{speciesName}{formSuffix}{genderSuffix}");
        lines.Add($"Level: {set.Level}");
        if (tryShiny)
            lines.Add("Shiny: Yes");

        if (targetGen < 8 && set.Nature != Nature.Random)
            lines.Add($"{set.Nature} Nature");

        if (!string.IsNullOrWhiteSpace(explicitBallLine))
            lines.Add(explicitBallLine);

        if (includeMoves)
        {
            foreach (ushort moveId in set.Moves)
            {
                if (moveId != 0 && moveId < GameInfo.Strings.Move.Count)
                    lines.Add($"- {GameInfo.Strings.Move[moveId]}");
            }
        }

        return string.Join("\n", lines);
    }

    private static void ApplyModernCompetitiveBuild(PKM pk, ShowdownSet set)
    {
        // 1. 注入现代 4 个招式与合法招式记录（TR）标记，并拉满 3 级 PP 提升
        if (set.Moves.Any(m => m != 0))
        {
            pk.SetMoves(set.Moves);
            if (pk is ITechRecord tr)
            {
                var laRecord = new LegalityAnalysis(pk);
                tr.SetRecordFlags(set.Moves, laRecord.Info.EvoChainsAllGens.Get(pk.Context));
            }
        }

        pk.Move1_PPUps = pk.Move1 != 0 ? 3 : 0;
        pk.Move2_PPUps = pk.Move2 != 0 ? 3 : 0;
        pk.Move3_PPUps = pk.Move3 != 0 ? 3 : 0;
        pk.Move4_PPUps = pk.Move4 != 0 ? 3 : 0;
        pk.HealPP();

        // 2. 注入努力值 EVs（ShowdownSet.EVs 顺序：[HP, ATK, DEF, SPE, SPA, SPD]）
        if (set.EVs.Length >= 6)
        {
            pk.EV_HP = set.EVs[0];
            pk.EV_ATK = set.EVs[1];
            pk.EV_DEF = set.EVs[2];
            pk.EV_SPE = set.EVs[3];
            pk.EV_SPA = set.EVs[4];
            pk.EV_SPD = set.EVs[5];
        }

        // 3. 性格设置（Gen 8+ 自动走性格薄荷，不破坏 G3/G4 PID-Nature 绑定）
        if (set.Nature != Nature.Random && pk.Nature != set.Nature)
        {
            pk.SetNature(set.Nature);
        }

        // 4. 特性设置
        if (set.Ability != -1 && pk.Ability != set.Ability)
        {
            int origAbility = pk.Ability;
            int origAbilityNum = pk.AbilityNumber;
            pk.SetAbility(set.Ability);
            if (!new LegalityAnalysis(pk).Valid)
            {
                pk.Ability = origAbility;
                pk.AbilityNumber = origAbilityNum;
            }
        }

        // 5. 个体值与极限特训（Hyper Training）
        if (pk.Generation >= 6 && set.IVs.Length >= 6)
        {
            int[] origIvs = { pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA, pk.IV_SPD };
            pk.IV_HP = set.IVs[0];
            pk.IV_ATK = set.IVs[1];
            pk.IV_DEF = set.IVs[2];
            pk.IV_SPE = set.IVs[3];
            pk.IV_SPA = set.IVs[4];
            pk.IV_SPD = set.IVs[5];

            if (!new LegalityAnalysis(pk).Valid)
            {
                pk.IV_HP = origIvs[0];
                pk.IV_ATK = origIvs[1];
                pk.IV_DEF = origIvs[2];
                pk.IV_SPE = origIvs[3];
                pk.IV_SPA = origIvs[4];
                pk.IV_SPD = origIvs[5];
            }
        }

        if (pk is IHyperTrain ht && pk.CurrentLevel == 100 && set.IVs.Length >= 6)
        {
            ht.HT_HP = pk.IV_HP < 31 && set.IVs[0] == 31;
            ht.HT_ATK = pk.IV_ATK < 31 && set.IVs[1] == 31;
            ht.HT_DEF = pk.IV_DEF < 31 && set.IVs[2] == 31;
            ht.HT_SPE = pk.IV_SPE < 31 && set.IVs[3] == 31;
            ht.HT_SPA = pk.IV_SPA < 31 && set.IVs[4] == 31;
            ht.HT_SPD = pk.IV_SPD < 31 && set.IVs[5] == 31;
        }

        // 6. 携带道具与太晶属性（PK9）
        if (set.HeldItem > 0)
        {
            int origItem = pk.HeldItem;
            pk.HeldItem = set.HeldItem;
            if (!new LegalityAnalysis(pk).Valid)
                pk.HeldItem = origItem;
        }

        if (pk is ITeraType tera && set.TeraType != MoveType.Any && set.TeraType != tera.TeraTypeOriginal)
        {
            var origOverride = tera.TeraTypeOverride;
            tera.TeraTypeOverride = set.TeraType;
            if (!new LegalityAnalysis(pk).Valid)
                tera.TeraTypeOverride = origOverride;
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

    private static List<(SaveFile sav, string format)> ResolveTargetSaves(ushort species, byte form, string? forceContainer)
    {
        if (!string.IsNullOrWhiteSpace(forceContainer))
        {
            return forceContainer.ToUpperInvariant() switch
            {
                "PK8" or "SWSH" => new() { (CreateFreshNoaSave(GameVersion.SW), "PK8") },
                "PK7" or "USUM" => new() { (CreateFreshNoaSave(GameVersion.UM), "PK7") },
                "PK9" or "SV"   => new() { (CreateFreshNoaSave(GameVersion.SL), "PK9") },
                _               => ResolveTargetSaves(species, form, null)
            };
        }

        var plans = new List<(SaveFile sav, string format)>();

        if (PersonalTable.SWSH.IsPresentInGame(species, form))
            plans.Add((CreateFreshNoaSave(GameVersion.SW), "PK8"));
        else if (PersonalTable.USUM.IsPresentInGame(species, form))
            plans.Add((CreateFreshNoaSave(GameVersion.UM), "PK7"));

        if (PersonalTable.SV.IsPresentInGame(species, form))
            plans.Add((CreateFreshNoaSave(GameVersion.SL), "PK9"));

        if (plans.Count == 0)
            plans.Add((CreateFreshNoaSave(GameVersion.SL), "PK9"));

        return plans;
    }

    private static SaveFile CreateFreshNoaSave(GameVersion ver)
    {
        var sav = BlankSaveFile.Get(ver, "Noa", LanguageID.English);
        sav.Gender = (byte)(ver == GameVersion.CXD ? 0 : 1);

        ushort randomTid, randomSid;
        do { randomTid = (ushort)Random.Shared.Next(1024, 65000); } while (IsSuspiciousId(randomTid));
        do { randomSid = (ushort)Random.Shared.Next(1024, 65000); } while (IsSuspiciousId(randomSid));

        sav.TID16 = randomTid;
        sav.SID16 = randomSid;
        return sav;
    }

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
        => id is 12345 or 54321 or 11111 or 22222 or 33333 or 44444 or 55555 or 0 or 65535;

    private static bool IsSuspiciousId(uint displayTid)
        => displayTid is 12345 or 54321 or 11111 or 22222 or 33333 or 44444 or 55555 or 0;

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

    private static void MaximizeContestStatsAndFriendship(PKM pk)
    {
        pk.CurrentFriendship = 255;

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

    private static CollectorResult ScoreCandidate(PKM pk, GameVersion actualOriginVer, string containerFormat, bool fromMasterVault)
    {
        int score = 0;
        var highlights = new List<string>();

        if (fromMasterVault)
        {
            highlights.Add("⚡母版库秒出+PID重铸");
        }

        if (actualOriginVer == GameVersion.CXD)
        {
            score += 3500;
            highlights.Add("NGC竞技场/暗之旋风起源");
        }
        else
        {
            score += (10 - pk.Generation) * 140;
            highlights.Add($"Gen{pk.Generation} ({actualOriginVer}) 起源");
        }

        var activeRibbons = RibbonInfo.GetRibbonInfo(pk).Where(r => r.HasRibbon).ToList();
        bool hasEarthRibbon = activeRibbons.Any(r => r.Name == "RibbonNational");

        foreach (var r in activeRibbons)
        {
            if (RareRibbonWeights.TryGetValue(r.Name, out int rareBonus))
            {
                score += rareBonus;
                if (r.Name == "RibbonNational") highlights.Add("地球奖章(Earth)");
                else if (rareBonus >= 400) highlights.Add(r.Name.Replace("Ribbon", ""));
            }
            else
            {
                score += 25;
            }
        }
        highlights.Add($"共{activeRibbons.Count}枚合法奖章/证章");

        if (pk.IsShiny)
        {
            score += 900;
            highlights.Add("★闪光");
        }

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
        highlights.Add($"OT:{pk.OriginalTrainerName}({otGenderTag}) ID:{pk.DisplayTID:D5} PID:{pk.PID:X8}");

        var speciesName = GameInfo.Strings.Species[pk.Species];
        var earthTag = hasEarthRibbon ? "_Earth" : "";
        var shinyTag = pk.IsShiny ? "_Shiny" : "";
        var fileName = $"{pk.Species:0000}_{speciesName}_Gen{pk.Generation}_{activeRibbons.Count}Ribbons{earthTag}{shinyTag}.{pk.Extension}";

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
            HasEarthRibbon: hasEarthRibbon,
            FromMasterVault: fromMasterVault,
            Score: score,
            Highlights: highlights
        );
    }
}
