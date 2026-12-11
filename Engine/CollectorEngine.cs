using System.Collections.Concurrent;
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
        GameVersion.GP,  // Let's Go / Pokémon GO（美录坦/美录梅塔专属起源）
        GameVersion.SW,  // 剑
        GameVersion.PLA, // 传说 阿尔宙斯
        GameVersion.SL,  // 朱（朱版限定悖谬种如振翼发、轰鸣月等）
        GameVersion.VL   // 紫（紫版限定悖谬种如铁包袱、铁臂膀等）
    };

    private static readonly ConcurrentDictionary<(ushort Species, byte Form), bool> NativeGen9Encounters = new();

    // 2. 球种稀有度阶梯（同色系甘果球最优先，竞赛球降至低顺位备选，避免全员扎堆）
    private static readonly Dictionary<Ball, int> BallRarityRank = new()
    {
        [Ball.Moon] = 95,     // 月亮球（甘果球最优先）
        [Ball.Love] = 95,     // 甜蜜球
        [Ball.Heavy] = 95,    // 沉重球
        [Ball.Friend] = 95,   // 友友球
        [Ball.Lure] = 95,     // 诱饵球
        [Ball.Level] = 95,    // 等级球
        [Ball.Fast] = 95,     // 速度球
        [Ball.Dream] = 88,    // 梦境球
        [Ball.Beast] = 88,    // 究极球
        [Ball.Safari] = 80,   // 狩猎球
        [Ball.Luxury] = 75,   // 豪华球（G3/CXD 最高颜值稀有球）
        [Ball.Premier] = 72,  // 纪念球（G3/CXD 经典白球）
        [Ball.Sport] = 60,    // 竞赛球（降权为低顺位备选）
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
        ["RibbonTwinklingStar"] = 400,    // A: 璀璨之星奖章 (BDSP)
        ["RibbonChampionGalar"] = 300,    // A: 伽勒尔冠军奖章
        ["RibbonChampionPaldea"] = 300,   // A: 帕底亚冠军奖章
        ["RibbonMarkJumbo"] = 350,        // A: 大大之证（最大体型专属）
        ["RibbonMarkPartner"] = 200,      // A: 搭档之证
        ["RibbonMarkGourmand"] = 200,     // A: 美食家之证
        ["RibbonMarkItemfinder"] = 200    // A: 物拾之证
    };

    // 合法但名称以 "ite" 结尾的常规对战道具白名单（防止与 Mega 进化石混淆）
    private static readonly HashSet<string> ValidIteItems = new(StringComparer.OrdinalIgnoreCase)
    {
        "Eviolite", "Cell Battery"
    };

    // 4. 全勤跨世代 NGC 净化名单（42+ 枚奖章全贯家族 -> 映射至 Gen3 CXD 暗黑出生种）
    private static readonly Dictionary<ushort, ushort> CxdShadowBirthSpeciesMap = new()
    {
        // 六尾 / 九尾
        [37] = 37, [38] = 37,
        // 哥达鸭（XD 暗黑哥达鸭）
        [55] = 55,
        // 三合一磁怪 / 自爆磁怪
        [82] = 82, [462] = 82,
        // 吉利蛋 / 幸福蛋
        [113] = 113, [242] = 113,
        // 飞天螳螂 / 巨钳螳螂 / 劈斧螳螂
        [123] = 123, [212] = 123, [900] = 123,
        // 卡比兽
        [143] = 143,
        // 树才怪
        [185] = 185,
        // 赫拉克罗斯
        [214] = 214,
        // 狃拉 / 玛狃拉
        [215] = 215, [461] = 215,
        // 小山猪 / 长毛猪 / 象牙猪
        [220] = 220, [221] = 220, [473] = 220,
        // 拉鲁拉丝 / 奇鲁莉安 / 沙奈朵 / 艾路雷朵
        [280] = 280, [281] = 280, [282] = 280, [475] = 280,
        // 夜巡灵 / 彷徨夜灵 / 黑夜魔灵
        [355] = 355, [356] = 355, [477] = 355,
        // 雪童子 / 冰鬼护 / 雪妖女
        [361] = 361, [362] = 361, [478] = 361,
    };

    private static readonly EvolutionTree[] AllEvolutionTrees =
    {
        EvolutionTree.Evolves9,
        EvolutionTree.Evolves8a,
        EvolutionTree.Evolves8,
        EvolutionTree.Evolves7,
        EvolutionTree.Evolves6,
        EvolutionTree.Evolves4
    };

    private sealed record CxdOriginInfo(
        bool Eligible,
        bool HasShadow,
        bool HasColoShadow,
        ushort ShadowBirthSpecies,
        byte ShadowBirthForm,
        ushort NonShadowBirthSpecies,
        byte NonShadowBirthForm
    );

    private static readonly ConcurrentDictionary<(ushort, byte), CxdOriginInfo> CxdOriginCache = new();
    private static readonly ConcurrentDictionary<(ushort, byte), List<(ushort Species, byte Form)>> PreEvoCache = new();

    private static List<(ushort Species, byte Form)> GetAllPreEvolutions(ushort species, byte form)
    {
        return PreEvoCache.GetOrAdd((species, form), key =>
        {
            var visited = new HashSet<(ushort, byte)> { key };
            var order = new List<(ushort, byte)> { key };
            var q = new Queue<(ushort, byte)>();
            q.Enqueue(key);
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                foreach (var tree in AllEvolutionTrees)
                {
                    foreach (var pre in tree.Reverse.GetPreEvolutions(cur.Item1, cur.Item2))
                    {
                        if (pre.Species != 0 && visited.Add((pre.Species, pre.Form)))
                        {
                            order.Add((pre.Species, pre.Form));
                            q.Enqueue((pre.Species, pre.Form));
                        }
                    }
                }
            }
            return order;
        });
    }

    private static CxdOriginInfo GetCxdOriginInfo(ushort species, byte form)
    {
        return CxdOriginCache.GetOrAdd((species, form), key =>
        {
            var preEvos = GetAllPreEvolutions(key.Item1, key.Item2);
            var savCxd = BlankSaveFile.Get(GameVersion.CXD, "Noa", LanguageID.English);

            bool hasShadow = false, hasColoShadow = false;
            ushort shadowSp = 0; byte shadowForm = 0;
            int bestNonShadowPriority = -1;
            ushort nonShadowSp = 0; byte nonShadowForm = 0;

            foreach (var (ps, pf) in preEvos)
            {
                if (ps > 386 || !savCxd.Personal.IsPresentInGame(ps, pf))
                    continue;

                var encs = EncounterMovesetGenerator
                    .GenerateEncounters(new PK3 { Species = ps, Form = pf, Version = GameVersion.CXD }, savCxd, Array.Empty<ushort>(), GameVersion.CXD)
                    .Where(e => e.Species == ps && e.Form == pf && e.Version is GameVersion.CXD or GameVersion.XD or GameVersion.COLO)
                    .ToList();

                foreach (var enc in encs)
                {
                    if (enc is EncounterShadow3XD or EncounterShadow3Colo)
                    {
                        bool isColo = enc is EncounterShadow3Colo;
                        if (!hasShadow || (isColo && !hasColoShadow))
                        {
                            hasShadow = true;
                            shadowSp = ps;
                            shadowForm = pf;
                            if (isColo) hasColoShadow = true;
                        }
                    }
                    else
                    {
                        int prio = enc switch
                        {
                            EncounterStatic3XD => 4,
                            EncounterStarter3Colo => 3,
                            EncounterSlot3XD => 2,
                            EncounterTrade3XD => 1,
                            _ => 0
                        };
                        if (prio > bestNonShadowPriority)
                        {
                            bestNonShadowPriority = prio;
                            nonShadowSp = ps;
                            nonShadowForm = pf;
                        }
                    }
                }
            }

            if (key.Item2 == 0 && CxdShadowBirthSpeciesMap.TryGetValue(key.Item1, out var mapped))
            {
                hasShadow = true;
                if (shadowSp == 0)
                {
                    shadowSp = mapped;
                    shadowForm = 0;
                }
            }

            return new CxdOriginInfo(
                Eligible: hasShadow || nonShadowSp != 0,
                HasShadow: hasShadow,
                HasColoShadow: hasColoShadow,
                ShadowBirthSpecies: shadowSp,
                ShadowBirthForm: shadowForm,
                NonShadowBirthSpecies: nonShadowSp,
                NonShadowBirthForm: nonShadowForm
            );
        });
    }

    public static bool IsNgcFullAttendanceSpecies(ushort species, byte form)
        => GetCxdOriginInfo(species, form).HasShadow;

    public static bool IsCxdOriginEligible(ushort species, byte form)
        => GetCxdOriginInfo(species, form).Eligible;

    public static string GetVaultHonorMode(string normalizedHonorMode, bool isShiny)
        => isShiny ? normalizedHonorMode : $"{normalizedHonorMode}_NonShiny";

    private static ushort GetMaxSpeciesForGen(byte gen) => gen switch
    {
        1 => 151,
        2 => 251,
        3 => 386,
        4 => 493,
        5 => 649,
        6 => 721,
        7 => 809,
        8 => 905,
        _ => 1025
    };

    private static bool TryResolveBirthInOrigin(
        SaveFile originSav,
        ushort desiredSpecies,
        byte desiredForm,
        bool tryShiny,
        out ushort birthSpecies,
        out byte birthForm,
        out bool isCxdShadowBirth)
    {
        birthSpecies = 0;
        birthForm = 0;
        isCxdShadowBirth = false;

        if (originSav.Version is GameVersion.CXD or GameVersion.XD or GameVersion.COLO)
        {
            var cxd = GetCxdOriginInfo(desiredSpecies, desiredForm);
            if (!cxd.Eligible) return false;

            if (cxd.HasShadow && (!tryShiny || cxd.HasColoShadow || cxd.NonShadowBirthSpecies == 0))
            {
                birthSpecies = cxd.ShadowBirthSpecies;
                birthForm = cxd.ShadowBirthForm;
                isCxdShadowBirth = true;
                return true;
            }
            if (cxd.NonShadowBirthSpecies != 0)
            {
                birthSpecies = cxd.NonShadowBirthSpecies;
                birthForm = cxd.NonShadowBirthForm;
                isCxdShadowBirth = false;
                return true;
            }
            if (cxd.HasShadow)
            {
                birthSpecies = cxd.ShadowBirthSpecies;
                birthForm = cxd.ShadowBirthForm;
                isCxdShadowBirth = true;
                return true;
            }
            return false;
        }

        ushort maxSp = GetMaxSpeciesForGen(GetVersionGeneration(originSav.Version));
        foreach (var (ps, pf) in GetAllPreEvolutions(desiredSpecies, desiredForm))
        {
            if (ps <= maxSp && originSav.Personal.IsPresentInGame(ps, pf))
            {
                birthSpecies = ps;
                birthForm = pf;
                return true;
            }
        }
        return false;
    }

    public static CollectorResult GenerateBest(
        string rawShowdownText,
        string? forceContainer = null,
        string honorMode = "HighestHonor",
        string? targetTrainerName = null,
        string? targetLanguage = null,
        bool persistTemplate = true)
    {
        string normalizedHonorMode = string.Equals(honorMode, "ForceShiny", StringComparison.OrdinalIgnoreCase)
            ? "ForceShiny"
            : "HighestHonor";

        string normalizedText = NormalizeChampionsFormat(rawShowdownText);
        if (normalizedHonorMode == "ForceShiny" &&
            !Regex.IsMatch(normalizedText, @"^Shiny:", RegexOptions.Multiline | RegexOptions.IgnoreCase) &&
            !Regex.IsMatch(normalizedText, @"^Ball:\s*Cherish", RegexOptions.Multiline | RegexOptions.IgnoreCase))
        {
            normalizedText += "\nShiny: Yes";
        }

        var baseSet = new ShowdownSet(normalizedText);
        if (baseSet.Species == 0)
            throw new ArgumentException("无法识别宝可梦物种名称，请检查格式。");

        bool hasExplicitGender = Regex.IsMatch(normalizedText.Split('\n')[0], @"\((M|F)\)", RegexOptions.IgnoreCase);
        var ballMatch = Regex.Match(normalizedText, @"^Ball:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        string? explicitBallLine = ballMatch.Success ? $"Ball: {ballMatch.Groups[1].Value.Trim()}" : null;
        bool hasExplicitBall = explicitBallLine != null;

        var containerPlans = ResolveTargetSaves(baseSet.Species, baseSet.Form, forceContainer, normalizedHonorMode);

        string femaleText = EnforceFemaleIfPossible(normalizedText, baseSet.Species, baseSet.Form);
        string smartIvText = InjectSmartIVsIfNotSpecified(femaleText, baseSet);
        var desiredCompetitiveSet = new ShowdownSet(smartIvText);

        bool requestCherishBall = explicitBallLine != null &&
                                  explicitBallLine.Contains("Cherish", StringComparison.OrdinalIgnoreCase);

        if (requestCherishBall && string.IsNullOrWhiteSpace(forceContainer))
        {
            // 若显式要求贵重球礼物（如 Wolfe 炽焰咆哮虎 / Wei Chyr 轰擂金刚猩），优先检索 PK9/PK8 配信
            containerPlans = containerPlans
                .OrderByDescending(x => x.format == "PK9")
                .ThenByDescending(x => x.format == "PK8")
                .ToList();
        }

        string vaultHonorMode = GetVaultHonorMode(normalizedHonorMode, desiredCompetitiveSet.Shiny);

        foreach (var (targetSav, containerFormat) in containerPlans)
        {
            if (requestCherishBall)
            {
                var giftCandidate = TryGenerateCherishEventGift(
                    desiredCompetitiveSet, targetSav, containerFormat, targetTrainerName, targetLanguage);
                if (giftCandidate != null)
                    return giftCandidate;
            }

            byte lookupForm = (baseSet.Species == 774 && baseSet.Form == 0) ? (byte)7 : baseSet.Form;
            if (!hasExplicitBall &&
                (MasterTemplateVault.TryLoadTemplate(baseSet.Species, baseSet.Form, containerFormat, vaultHonorMode, out var templatePk, out var meta) ||
                 (lookupForm != baseSet.Form && MasterTemplateVault.TryLoadTemplate(baseSet.Species, lookupForm, containerFormat, vaultHonorMode, out templatePk, out meta))) &&
                templatePk != null && meta != null && HomeTrackerPolicy.CanGenerate(templatePk) &&
                (desiredCompetitiveSet.Shiny || !meta.IsShiny) &&
                !(normalizedHonorMode == "HighestHonor" && IsCxdOriginEligible(baseSet.Species, baseSet.Form) && meta.OriginVersion != GameVersion.CXD) &&
                !(normalizedHonorMode == "HighestHonor" && IsNgcFullAttendanceSpecies(baseSet.Species, baseSet.Form) && !meta.HasEarthRibbon) &&
                !(desiredCompetitiveSet.Shiny && !meta.IsShiny && !IsNgcFullAttendanceSpecies(baseSet.Species, baseSet.Form)))
            {
                uint templatePid = templatePk.PID;
                ushort templateTid = templatePk.TID16;

                if (normalizedHonorMode == "ForceShiny" && desiredCompetitiveSet.Shiny && !templatePk.IsShiny)
                {
                    templatePk.SetShiny();
                }

                byte explicitGenderVal = desiredCompetitiveSet.Gender == 1 ? (byte)1 : (byte)0;
                if (hasExplicitGender && desiredCompetitiveSet.Gender is 0 or 1 && templatePk.Gender != explicitGenderVal)
                {
                    templatePk.Gender = explicitGenderVal;
                }

                bool wantZeroAtk = desiredCompetitiveSet.IVs.Length >= 6 && desiredCompetitiveSet.IVs[1] == 0;
                bool wantZeroSpa = desiredCompetitiveSet.IVs.Length >= 6 && desiredCompetitiveSet.IVs[4] == 0;
                bool rerolled = IdentityReroller.RerollUniqueIdentity(
                    templatePk, templatePid, templateTid,
                    preferZeroAtk: wantZeroAtk, preferZeroSpa: wantZeroSpa);
                ApplyModernCompetitiveBuild(templatePk, desiredCompetitiveSet);
                TryPromoteGen7PlusToChineseS(templatePk);

                if (rerolled)
                {
                    ApplyTargetHandlerProfile(templatePk, targetTrainerName, targetLanguage);
                    if (new LegalityAnalysis(templatePk).Valid)
                        return ScoreCandidate(templatePk, templatePk.Version, containerFormat, fromMasterVault: true);
                }
            }

            var candidates = RunOriginSearchPass(
                desiredCompetitiveSet, baseSet.Species, baseSet.Form, explicitBallLine, hasExplicitBall,
                targetSav, containerFormat, normalizedHonorMode, hasExplicitGender, allowNonShinyFallback: false);

            // 若为最高荣誉模式且所有起源均无法出闪（锁闪神兽/幻兽等），回退非闪尝试
            if (candidates.Count == 0 && desiredCompetitiveSet.Shiny && normalizedHonorMode == "HighestHonor")
            {
                candidates = RunOriginSearchPass(
                    desiredCompetitiveSet, baseSet.Species, baseSet.Form, explicitBallLine, hasExplicitBall,
                    targetSav, containerFormat, normalizedHonorMode, hasExplicitGender, allowNonShinyFallback: true);
            }

            if (candidates.Count > 0)
            {
                var bestForContainer = candidates
                    .OrderByDescending(c => c.Score)
                    .ThenByDescending(c => IsGen7PlusChinese(c.Pokemon))
                    .First();

                if (!hasExplicitBall && persistTemplate)
                {
                    string saveVaultMode = GetVaultHonorMode(normalizedHonorMode, bestForContainer.Pokemon.IsShiny);
                    MasterTemplateVault.SaveTemplate(
                        pk: bestForContainer.Pokemon,
                        containerFormat: containerFormat,
                        honorMode: saveVaultMode,
                        hasEarthRibbon: bestForContainer.HasEarthRibbon,
                        ribbonCount: bestForContainer.RibbonAndMarkCount,
                        score: bestForContainer.Score
                    );
                }

                ApplyTargetHandlerProfile(bestForContainer.Pokemon, targetTrainerName, targetLanguage);
                return ScoreCandidate(bestForContainer.Pokemon, bestForContainer.Pokemon.Version, containerFormat, bestForContainer.FromMasterVault);
            }
        }

        var (lastSav, lastFormat) = containerPlans.Last();
        CollectorResult? GenerateFallbackWithLangPref(bool tryShiny)
        {
            var eng = TryGenerateTwoStage(
                fullDesiredSet: desiredCompetitiveSet,
                explicitBallLine: explicitBallLine,
                hasExplicitBall: hasExplicitBall,
                originVer: lastSav.Version,
                targetSav: lastSav,
                containerFormat: lastFormat,
                tryShiny: tryShiny,
                allowGenderRelaxation: !hasExplicitGender,
                originLanguage: LanguageID.English
            );
            if (lastSav.Generation < 7)
                return eng;

            var chs = TryGenerateTwoStage(
                fullDesiredSet: desiredCompetitiveSet,
                explicitBallLine: explicitBallLine,
                hasExplicitBall: hasExplicitBall,
                originVer: lastSav.Version,
                targetSav: lastSav,
                containerFormat: lastFormat,
                tryShiny: tryShiny,
                allowGenderRelaxation: !hasExplicitGender,
                originLanguage: LanguageID.ChineseS
            );
            return PickPreferredCandidate(chs, eng);
        }

        var fallback = GenerateFallbackWithLangPref(desiredCompetitiveSet.Shiny);
        if (fallback == null && desiredCompetitiveSet.Shiny && normalizedHonorMode == "HighestHonor")
        {
            fallback = GenerateFallbackWithLangPref(false);
        }

        if (fallback != null)
        {
            if (!hasExplicitBall && persistTemplate)
            {
                string saveVaultMode = GetVaultHonorMode(normalizedHonorMode, fallback.Pokemon.IsShiny);
                MasterTemplateVault.SaveTemplate(
                    pk: fallback.Pokemon,
                    containerFormat: lastFormat,
                    honorMode: saveVaultMode,
                    hasEarthRibbon: fallback.HasEarthRibbon,
                    ribbonCount: fallback.RibbonAndMarkCount,
                    score: fallback.Score
                );
            }
            ApplyTargetHandlerProfile(fallback.Pokemon, targetTrainerName, targetLanguage);
            return ScoreCandidate(fallback.Pokemon, fallback.Pokemon.Version, lastFormat, fallback.FromMasterVault);
        }

        if (lastSav.Generation >= 9 && PersonalTable.SWSH.IsPresentInGame(baseSet.Species, baseSet.Form) &&
            !HasNativeGen9Encounter(baseSet.Species, baseSet.Form))
            throw new InvalidOperationException("此物种在朱紫没有原生遭遇，PK9 需要真实 HOME 转入记录。请使用 AUTO 或 PK8，在剑盾产出后实际通过 HOME 转入；不能用随机追踪码代替。");

        var rawLegalRes = lastSav.GetLegalFromSet(desiredCompetitiveSet);
        if (rawLegalRes.Created.Species != 0)
            HomeTrackerPolicy.EnsureCanGenerate(rawLegalRes.Created);
        var la = new LegalityAnalysis(rawLegalRes.Created);
        throw new LegalityFailureException($"无法生成完全合法的个体（状态：{rawLegalRes.Status}）", la);
    }

    private static string GetShowdownSpeciesName(ushort species) => species switch
    {
        32 => "Nidoran-M",
        29 => "Nidoran-F",
        774 => "Minior-Red",
        _ => species < GameInfo.Strings.Species.Count
            ? GameInfo.Strings.Species[species]
            : throw new ArgumentException($"无效的全国图鉴编号: {species}")
    };

    private static List<CollectorResult> RunOriginSearchPass(
        ShowdownSet desiredCompetitiveSet,
        ushort baseSpecies,
        byte baseForm,
        string? explicitBallLine,
        bool hasExplicitBall,
        SaveFile targetSav,
        string containerFormat,
        string normalizedHonorMode,
        bool hasExplicitGender,
        bool allowNonShinyFallback)
    {
        var candidates = new List<CollectorResult>();

        foreach (var originVer in OriginPriority)
        {
            byte originGen = GetVersionGeneration(originVer);
            if (originGen > targetSav.Generation)
                continue;

            bool wantShinyForProbe = !allowNonShinyFallback && desiredCompetitiveSet.Shiny;
            var probeSav = CreateFreshNoaSave(originVer);
            if (!TryResolveBirthInOrigin(probeSav, baseSpecies, baseForm, wantShinyForProbe, out _, out _, out _))
                continue;

            IEnumerable<bool> shinyAttempts = allowNonShinyFallback
                ? new[] { false }
                : BuildShinyAttempts(originVer, desiredCompetitiveSet.Shiny, normalizedHonorMode);

            foreach (bool tryShiny in shinyAttempts)
            {
                var engCandidate = TryGenerateTwoStage(
                    fullDesiredSet: desiredCompetitiveSet,
                    explicitBallLine: explicitBallLine,
                    hasExplicitBall: hasExplicitBall,
                    originVer: originVer,
                    targetSav: targetSav,
                    containerFormat: containerFormat,
                    tryShiny: tryShiny,
                    allowGenderRelaxation: !hasExplicitGender,
                    originLanguage: LanguageID.English
                );

                CollectorResult? candidate = engCandidate;
                if (originGen >= 7)
                {
                    var chsCandidate = TryGenerateTwoStage(
                        fullDesiredSet: desiredCompetitiveSet,
                        explicitBallLine: explicitBallLine,
                        hasExplicitBall: hasExplicitBall,
                        originVer: originVer,
                        targetSav: targetSav,
                        containerFormat: containerFormat,
                        tryShiny: tryShiny,
                        allowGenderRelaxation: !hasExplicitGender,
                        originLanguage: LanguageID.ChineseS
                    );
                    candidate = PickPreferredCandidate(chsCandidate, engCandidate);
                }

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

        return candidates;
    }

    public static (bool Success, string Message, MasterTemplateMeta? Meta) PrebuildSpeciesTemplate(
        ushort species,
        byte form = 0,
        string honorMode = "HighestHonor")
    {
        try
        {
            string speciesName = GetShowdownSpeciesName(species);
            byte effectiveForm = (species == 774 && form == 0) ? (byte)7 : form;

            var (targetSav, containerFormat) = ResolveTargetSaves(species, effectiveForm, null).First();
            string normalizedMode = string.Equals(honorMode, "ForceShiny", StringComparison.OrdinalIgnoreCase) ? "ForceShiny" : "HighestHonor";
            string shinyKeyMode = GetVaultHonorMode(normalizedMode, true);
            string nonShinyKeyMode = GetVaultHonorMode(normalizedMode, false);

            if ((MasterTemplateVault.TryLoadTemplate(species, effectiveForm, containerFormat, shinyKeyMode, out _, out var existingMeta) ||
                 (normalizedMode == "HighestHonor" && MasterTemplateVault.TryLoadTemplate(species, effectiveForm, containerFormat, nonShinyKeyMode, out _, out existingMeta))) &&
                existingMeta != null &&
                !(normalizedMode == "HighestHonor" && IsCxdOriginEligible(species, effectiveForm) && existingMeta.OriginVersion != GameVersion.CXD))
            {
                return (true, "已存在母版，跳过", existingMeta);
            }

            var formSuffix = ShowdownParsing.GetStringFromForm(effectiveForm, GameInfo.Strings, species, targetSav.BlankPKM.Context);
            if (!string.IsNullOrWhiteSpace(formSuffix)) speciesName = GameInfo.Strings.Species[species] + "-" + formSuffix;
            var parsedForm = new ShowdownSet(speciesName);
            if (parsedForm.Species != species || parsedForm.Form != effectiveForm)
                throw new ArgumentException("此形态需使用形态清单预构建，不能静默回退默认形态。");
            string showdown = $"{speciesName}\nLevel: 100\nShiny: Yes";
            CollectorResult res;
            try
            {
                res = GenerateBest(showdown, containerFormat, normalizedMode);
            }
            catch when (normalizedMode == "HighestHonor")
            {
                res = GenerateBest($"{speciesName}\nLevel: 100", containerFormat, normalizedMode);
            }

            string savedKeyMode = GetVaultHonorMode(normalizedMode, res.Pokemon.IsShiny);
            MasterTemplateVault.TryLoadTemplate(species, res.Pokemon.Form, containerFormat, savedKeyMode, out _, out var savedMeta);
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
        bool allowGenderRelaxation,
        LanguageID originLanguage = LanguageID.English)
    {
        var res = ExecuteBirthAndModernize(
            fullDesiredSet: fullDesiredSet,
            explicitBallLine: explicitBallLine,
            hasExplicitBall: hasExplicitBall,
            originSav: CreateFreshNoaSave(originVer, originLanguage),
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
                originSav: CreateFreshNoaSave(originVer, originLanguage),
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
                originSav: CreateFreshNoaSave(originVer, originLanguage),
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
            ushort birthSpecies = fullDesiredSet.Species;
            byte birthForm = fullDesiredSet.Form;
            bool isCxdShadowBirth = false;
            if (TryResolveBirthInOrigin(originSav, fullDesiredSet.Species, fullDesiredSet.Form, tryShiny, out var resolvedSp, out var resolvedForm, out isCxdShadowBirth))
            {
                birthSpecies = resolvedSp;
                birthForm = resolvedForm;
            }

            bool isCxdOrigin = originSav.Version is GameVersion.CXD or GameVersion.XD or GameVersion.COLO;
            var targetPi = PersonalTable.SV.GetFormEntry(fullDesiredSet.Species, fullDesiredSet.Form);
            bool effectiveRelaxGender = relaxGenderToAny && !targetPi.OnlyMale && !targetPi.OnlyFemale;

            string birthText = BuildOriginBirthShowdownText(
                fullDesiredSet,
                birthSpecies,
                birthForm,
                explicitBallLine,
                targetSav.Generation,
                tryShiny,
                includeMovesInOriginBirth,
                effectiveRelaxGender
            );

            var birthSet = new ShowdownSet(birthText);
            var legalRes = originSav.GetLegalFromSet(birthSet);
            PKM? pk = (legalRes.Status == LegalizationResult.Regenerated && legalRes.Created.Species != 0)
                ? legalRes.Created
                : null;

            // CXD 起源绝不允许静默回退成 LG/E 孵蛋：若 tryShiny=true 被锁闪回退了，直接返回 null 让外部尝试 tryShiny=false
            if (isCxdOrigin && pk != null && pk.Version != GameVersion.CXD)
                pk = null;

            // Gen 7+ 锁闪/仅配信物种：AutoMod 默认常命中首个 ENG/JPN 卡片；若同一世代存在合法 CHS 配信卡片则优先取 CHS
            if (pk != null && pk.FatefulEncounter && !isCxdOrigin &&
                originSav.Generation >= 7 && originSav.Language == (int)LanguageID.ChineseS &&
                pk.Language != (int)LanguageID.ChineseS)
            {
                var chsGift = TryFindChineseSMysteryGift(originSav, birthSpecies, birthForm, tryShiny, explicitBallLine, hasExplicitBall);
                if (chsGift != null)
                    pk = chsGift;
            }

            // 若 AutoMod 对 XD/Colo 非指定进化或特殊暗黑形态未命中 Shadow，在 !tryShiny 时兜底直取暗黑遭遇确保拿到地球奖章
            if (pk == null && isCxdOrigin && !tryShiny && isCxdShadowBirth)
            {
                var probe = new PK3 { Species = birthSpecies, Form = birthForm, Version = GameVersion.CXD };
                var shadowEnc = EncounterMovesetGenerator
                    .GenerateEncounters(probe, originSav, Array.Empty<ushort>(), GameVersion.CXD)
                    .FirstOrDefault(e => e is EncounterShadow3XD or EncounterShadow3Colo);
                if (shadowEnc != null)
                {
                    pk = shadowEnc.ConvertToPKM(originSav);
                    if (pk.Species == 0 || pk.Version != GameVersion.CXD)
                        pk = null;
                }
            }

            // 对于非 CXD 的“非闪光/普通孵蛋”遭遇，若显式指定了特定球种但 AutoMod 没拿到该球，尝试从同起源非孵蛋遭遇获取
            if (pk != null && !isCxdOrigin && !hasExplicitBall && pk.Ball == (byte)Ball.Poke)
            {
                var wildUpgraded = TryUpgradeFromPokeBallWildEncounter(originSav, birthSpecies, birthForm, targetSav, fullDesiredSet, tryShiny);
                if (wildUpgraded != null)
                    pk = wildUpgraded;
            }

            if (pk == null)
                return null;

            ApplyTrainerProfileSafely(pk);
            if (isCxdOrigin)
            {
                bool wantZeroAtk = fullDesiredSet.IVs.Length >= 6 && fullDesiredSet.IVs[1] == 0;
                bool wantZeroSpa = fullDesiredSet.IVs.Length >= 6 && fullDesiredSet.IVs[4] == 0;
                IdentityReroller.RerollUniqueIdentity(pk, preferZeroAtk: wantZeroAtk, preferZeroSpa: wantZeroSpa);
            }

            if (pk.GetType() != targetSav.BlankPKM.GetType())
            {
                var converted = EntityConverter.ConvertToType(pk, targetSav.BlankPKM.GetType(), out _);
                if (converted == null)
                    return null;
                pk = converted;
            }

            if (!HomeTrackerPolicy.CanGenerate(pk))
            {
                // Do not replace an established Gen1-6 origin with a later native
                // encounter just because the authentic HOME transfer is unavailable.
                if (pk.Generation <= 6)
                    HomeTrackerPolicy.EnsureCanGenerate(pk);
                return null;
            }

            // 跨世代进化（伊布->仙子伊布/叶伊布/冰伊布、圈圈熊->月月熊、飞天螳螂->劈斧螳螂、惊角鹿->诡角鹿等）
            bool keepMiniorCoreForm = fullDesiredSet.Species == 774 && fullDesiredSet.Form == 0 && pk.Species == 774 && pk.Form >= 7;
            if (pk.Species != fullDesiredSet.Species || (!keepMiniorCoreForm && pk.Form != fullDesiredSet.Form))
            {
                pk.Species = fullDesiredSet.Species;
                if (!keepMiniorCoreForm)
                    pk.Form = fullDesiredSet.Form;
                pk.ClearNickname();
                pk.RefreshAbility(pk.AbilityNumber > 0 ? pk.AbilityNumber - 1 : 0);
            }

            // 必须先补全跨世代特定进化的 FormArgument，再补全 HOME 追踪码，否则 Tracker 会因合法性暂未通过而回滚为 0
            ApplyRequiredEvolutionFormArgument(pk, birthSpecies);
            EnsureValidDummyTrackerIfNeeded(pk);

            if (hasExplicitBall)
            {
                if (TryParseExplicitBall(explicitBallLine, out var reqBall) && pk.Ball != (byte)reqBall)
                {
                    pk.Ball = (byte)reqBall;
                    if (!new LegalityAnalysis(pk).Valid)
                        return null;
                }
            }
            else
            {
                OptimizeRarestThemeMatchingBall(pk);
            }

            MaximizeSizeScalarsSafely(pk);
            MaximizeContestStatsAndFriendship(pk);
            ApplyAllLegalRibbonsAndMarks(pk);
            ApplyModernCompetitiveBuild(pk, fullDesiredSet);

            if (tryShiny && !pk.IsShiny)
                return null;

            var la = new LegalityAnalysis(pk);
            if (!la.Valid)
                return null;

            TryPromoteGen7PlusToChineseS(pk);
            return ScoreCandidate(pk, pk.Version, containerFormat, fromMasterVault: false);
        }
        catch (HomeTrackerRequiredException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static string BuildOriginBirthShowdownText(
        ShowdownSet set,
        ushort birthSpecies,
        byte birthForm,
        string? explicitBallLine,
        byte targetGen,
        bool tryShiny,
        bool includeMoves,
        bool relaxGenderToAny)
    {
        var lines = new List<string>();
        string speciesName = birthSpecies == 774 && set.Form == 0
            ? "Minior-Red"
            : GetShowdownSpeciesName(birthSpecies);
        string formSuffix = "";
        if (birthSpecies == set.Species && birthSpecies is not (29 or 32) && set.Form > 0 && !string.IsNullOrWhiteSpace(set.FormName))
        {
            string cleanForm = set.FormName.Replace("C-", "", StringComparison.Ordinal).Trim().Replace(" ", "-");
            if (!string.IsNullOrEmpty(cleanForm))
                formSuffix = $"-{cleanForm}";
        }
        var targetFormPi = PersonalTable.SV.GetFormEntry(set.Species, set.Form);
        int desiredBirthGender = targetFormPi.OnlyMale ? 0 : (targetFormPi.OnlyFemale ? 1 : (set.Gender ?? -1));
        string genderSuffix = relaxGenderToAny ? "" : desiredBirthGender switch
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
        int targetLevel = set.Level is >= 1 and <= 100 ? set.Level : 100;
        if (pk.CurrentLevel != targetLevel && targetLevel >= pk.MetLevel)
        {
            byte origLevel = pk.CurrentLevel;
            uint origExp = pk.EXP;
            pk.CurrentLevel = (byte)targetLevel;
            if (!new LegalityAnalysis(pk).Valid)
            {
                pk.CurrentLevel = origLevel;
                pk.EXP = origExp;
            }
        }

        if (set.Moves.Any(m => m != 0))
        {
            pk.SetMoves(set.Moves);
            if (pk is ITechRecord tr)
            {
                var laRecord = new LegalityAnalysis(pk);
                tr.SetRecordFlags(set.Moves, laRecord.Info.EvoChainsAllGens.Get(pk.Context));
            }
        }

        SetMaxPPUpsSafely(pk);
        pk.HealPP();

        if (set.EVs.Length >= 6)
        {
            int[] evs = { set.EVs[0], set.EVs[1], set.EVs[2], set.EVs[3], set.EVs[4], set.EVs[5] };
            int evSum = evs.Sum();
            if (evSum is 508 or 509)
            {
                int rem = 510 - evSum;
                // 优先补到非 0 且 < 252 的属性（避免污染 0Atk/0SpA/0Spe），否则补到 HP/Def/SpD
                int targetIdx = Array.FindIndex(evs, e => e > 0 && e + rem <= 252);
                if (targetIdx < 0)
                {
                    foreach (int idx in new[] { 0, 2, 5 })
                    {
                        if (evs[idx] + rem <= 252) { targetIdx = idx; break; }
                    }
                }
                if (targetIdx >= 0) evs[targetIdx] += rem;
            }
            pk.EV_HP = evs[0];
            pk.EV_ATK = evs[1];
            pk.EV_DEF = evs[2];
            pk.EV_SPE = evs[3];
            pk.EV_SPA = evs[4];
            pk.EV_SPD = evs[5];
        }

        if (set.Nature != Nature.Random && (pk.StatAlignment != set.Nature || pk.Nature != set.Nature))
        {
            var origStatAlign = pk.StatAlignment;
            var origNature = pk.Nature;
            pk.SetNature(set.Nature);
            if (!new LegalityAnalysis(pk).Valid)
            {
                if (set.Nature is Nature.Hardy or Nature.Docile or Nature.Bashful or Nature.Quirky)
                {
                    pk.SetNature(Nature.Serious);
                }
                if (!new LegalityAnalysis(pk).Valid)
                {
                    pk.Nature = origNature;
                    pk.StatAlignment = origStatAlign;
                }
            }
        }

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

        // Gen 5+ 标准个体允许在合法性校验保护下直接覆写目标 IV（包含 0 攻 / 0 特攻与满 31）
        if (pk.Generation >= 5 && set.IVs.Length >= 6)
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

        bool canHyperTrain = pk.CurrentLevel == 100 || (pk.Format >= 9 && pk.CurrentLevel >= 50);
        if (pk is IHyperTrain ht && canHyperTrain && set.IVs.Length >= 6)
        {
            bool[] origHt = { ht.HT_HP, ht.HT_ATK, ht.HT_DEF, ht.HT_SPE, ht.HT_SPA, ht.HT_SPD };
            ht.HT_HP = pk.IV_HP < 31 && set.IVs[0] == 31;
            ht.HT_ATK = pk.IV_ATK < 31 && set.IVs[1] == 31;
            ht.HT_DEF = pk.IV_DEF < 31 && set.IVs[2] == 31;
            ht.HT_SPE = pk.IV_SPE < 31 && set.IVs[3] == 31;
            ht.HT_SPA = pk.IV_SPA < 31 && set.IVs[4] == 31;
            ht.HT_SPD = pk.IV_SPD < 31 && set.IVs[5] == 31;
            if (!new LegalityAnalysis(pk).Valid)
            {
                ht.HT_HP = origHt[0];
                ht.HT_ATK = origHt[1];
                ht.HT_DEF = origHt[2];
                ht.HT_SPE = origHt[3];
                ht.HT_SPA = origHt[4];
                ht.HT_SPD = origHt[5];
            }
        }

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

    private static void SetMaxPPUpsSafely(PKM pk)
    {
        void TrySlot(ushort move, Action<int> setUps)
        {
            if (move == 0) { setUps(0); return; }
            setUps(3);
            if (!new LegalityAnalysis(pk).Valid)
                setUps(0);
        }

        TrySlot(pk.Move1, v => pk.Move1_PPUps = v);
        TrySlot(pk.Move2, v => pk.Move2_PPUps = v);
        TrySlot(pk.Move3, v => pk.Move3_PPUps = v);
        TrySlot(pk.Move4, v => pk.Move4_PPUps = v);
    }

    private static byte GetVersionGeneration(GameVersion ver) => ver switch
    {
        GameVersion.CXD or GameVersion.E or GameVersion.FR or GameVersion.LG or GameVersion.R or GameVersion.S => 3,
        GameVersion.C or GameVersion.GD or GameVersion.SI => 2,
        GameVersion.HG or GameVersion.SS or GameVersion.Pt or GameVersion.D or GameVersion.P => 4,
        GameVersion.B2 or GameVersion.W2 or GameVersion.B or GameVersion.W => 5,
        GameVersion.X or GameVersion.Y or GameVersion.AS or GameVersion.OR => 6,
        GameVersion.UM or GameVersion.US or GameVersion.SN or GameVersion.MN or GameVersion.GP or GameVersion.GE or GameVersion.GO => 7,
        GameVersion.SW or GameVersion.SH or GameVersion.PLA or GameVersion.BD or GameVersion.SP => 8,
        GameVersion.SL or GameVersion.VL => 9,
        _ => 9
    };

    public static string NormalizeChampionsFormat(string rawText)
    {
        var lines = rawText.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines.Count == 0) return rawText;

        string firstLine = lines[0].Trim()
            .Replace("Nidoran♂", "Nidoran-M", StringComparison.Ordinal)
            .Replace("Nidoran♀", "Nidoran-F", StringComparison.Ordinal);
        lines[0] = firstLine;
        var zhStrings = GameInfo.GetStrings("zh-Hans");
        if (zhStrings != null)
        {
            string headOnly = firstLine.Split('@', 2)[0].Trim();
            string cleanHead = Regex.Replace(headOnly, @"\s*\((M|F)\)$", "", RegexOptions.IgnoreCase).Trim();
            var suffixMatch = Regex.Match(headOnly, @"(\s*\((M|F)\))$", RegexOptions.IgnoreCase);
            string genderTail = suffixMatch.Success ? suffixMatch.Value : "";
            string itemTail = firstLine.Contains('@') ? " @ " + firstLine.Split('@', 2)[1].Trim() : "";

            for (int i = 1; i < zhStrings.Species.Count && i < GameInfo.Strings.Species.Count; i++)
            {
                if (string.Equals(zhStrings.Species[i], cleanHead, StringComparison.OrdinalIgnoreCase))
                {
                    firstLine = $"{GameInfo.Strings.Species[i]}{genderTail}{itemTail}";
                    lines[0] = firstLine;
                    break;
                }
            }
        }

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

            // 兼容 "Nature: Careful"、"性格: 慎重"、"Careful · 慎重 Nature"、"慎重性格" 等非标准写法
            var natPrefix = Regex.Match(trimmed, @"^(?:Nature|性格)\s*[:：]\s*(.+)$", RegexOptions.IgnoreCase);
            var natSuffix = Regex.Match(trimmed, @"^([A-Za-z\u4e00-\u9fa5]+)(?:\s*[·(（].*)?\s*(?:Nature|性格)$", RegexOptions.IgnoreCase);
            string? rawNatCandidate = null;
            if (natPrefix.Success)
                rawNatCandidate = Regex.Split(natPrefix.Groups[1].Value.Trim(), @"[\s·(（]+")[0].Trim();
            else if (natSuffix.Success)
                rawNatCandidate = natSuffix.Groups[1].Value.Trim();

            if (!string.IsNullOrEmpty(rawNatCandidate))
            {
                var enNatures = GameInfo.Strings.Natures;
                var zhNatures = zhStrings?.Natures;
                for (int n = 0; n < enNatures.Count; n++)
                {
                    if (string.Equals(enNatures[n], rawNatCandidate, StringComparison.OrdinalIgnoreCase) ||
                        (zhNatures != null && n < zhNatures.Count && string.Equals(zhNatures[n], rawNatCandidate, StringComparison.OrdinalIgnoreCase)))
                    {
                        lines[i] = $"{enNatures[n]} Nature";
                        trimmed = lines[i];
                        break;
                    }
                }
            }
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

    private static List<(SaveFile sav, string format)> ResolveTargetSaves(ushort species, byte form, string? forceContainer, string honorMode = "HighestHonor")
    {
        if (!string.IsNullOrWhiteSpace(forceContainer))
        {
            return forceContainer.ToUpperInvariant() switch
            {
                "PK8" or "SWSH" => new() { (CreateFreshNoaSave(GameVersion.SW), "PK8") },
                "PK7" or "USUM" => new() { (CreateFreshNoaSave(GameVersion.UM), "PK7") },
                "PK9" or "SV"   => new() { (CreateFreshNoaSave(GameVersion.SL), "PK9") },
                _               => ResolveTargetSaves(species, form, null, honorMode)
            };
        }

        // 这批物种在 SV 个人表中可存放，但没有 Gen9 原生遭遇。
        // 不能让普通 AUTO 路由在 PK8 失败后退到 PK9 并伪造 HOME Tracker。
        // 按遭遇数据判断，不能只根据“SV 能存放此物种”就允许跨代回退。
        bool hasSwshContainer = PersonalTable.SWSH.IsPresentInGame(species, form);
        bool hasSvContainer = PersonalTable.SV.IsPresentInGame(species, form);
        if (hasSwshContainer && hasSvContainer && !HasNativeGen9Encounter(species, form))
            return new() { (CreateFreshNoaSave(GameVersion.SW), "PK8") };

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

    private static bool HasNativeGen9Encounter(ushort species, byte form)
        => NativeGen9Encounters.GetOrAdd((species, form), key =>
        {
            var sav = CreateFreshNoaSave(GameVersion.SL);
            var probe = sav.BlankPKM.Clone();
            probe.Species = key.Species;
            probe.Form = key.Form;
            probe.Version = GameVersion.SL;

            // GenerateEncounters is scoped to the supplied SV save. A Gen9 encounter
            // here means the PK9 can be born natively; an empty result means it can
            // only arrive in SV through HOME/another game.
            return EncounterMovesetGenerator
                .GenerateEncounters(probe, sav, Array.Empty<ushort>(), GameVersion.SL, GameVersion.VL)
                .Any(e => e.Generation == 9);
        });

    private static SaveFile CreateFreshNoaSave(GameVersion ver, LanguageID language = LanguageID.English)
    {
        LanguageID effectiveLang = GetVersionGeneration(ver) >= 7 ? language : LanguageID.English;
        var sav = BlankSaveFile.Get(ver, "Noa", effectiveLang);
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
        bool isEventGift = pk.FatefulEncounter && pk.Version != GameVersion.CXD;
        if (isEventGift && laBefore.Valid)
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

        bool wasShiny = pk.IsShiny;
        pk.TID16 = randomTid;
        pk.SID16 = randomSid;

        if (wasShiny)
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
                pk.TID16 = origTid;
                pk.SID16 = origSid;
                if (!new LegalityAnalysis(pk).Valid)
                {
                    pk.OriginalTrainerName = origOT;
                    pk.OriginalTrainerGender = origGender;
                }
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

        var specialNatures = new HashSet<Nature> { Nature.Modest, Nature.Timid, Nature.Bold, Nature.Calm, Nature.Quiet };
        var physicalNatures = new HashSet<Nature> { Nature.Adamant, Nature.Jolly, Nature.Impish, Nature.Careful, Nature.Brave };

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

    private static bool TryParseExplicitBall(string? explicitBallLine, out Ball ball)
    {
        ball = Ball.None;
        if (string.IsNullOrWhiteSpace(explicitBallLine)) return false;
        string raw = explicitBallLine.Replace("Ball:", "", StringComparison.OrdinalIgnoreCase)
            .Replace("Ball", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
        return Enum.TryParse<Ball>(raw, true, out ball) && ball != Ball.None;
    }

    private static GameVersion ResolveConcreteVersion(GameVersion v, GameVersion fallback) => v switch
    {
        GameVersion.FRLG => fallback is GameVersion.FR or GameVersion.LG ? fallback : GameVersion.FR,
        GameVersion.RSE  => fallback is GameVersion.R or GameVersion.S or GameVersion.E ? fallback : GameVersion.E,
        GameVersion.DP   => fallback is GameVersion.D or GameVersion.P ? fallback : GameVersion.D,
        GameVersion.DPPt => fallback is GameVersion.D or GameVersion.P or GameVersion.Pt ? fallback : GameVersion.Pt,
        GameVersion.HGSS => fallback is GameVersion.HG or GameVersion.SS ? fallback : GameVersion.HG,
        GameVersion.BW   => fallback is GameVersion.B or GameVersion.W ? fallback : GameVersion.B,
        GameVersion.B2W2 => fallback is GameVersion.B2 or GameVersion.W2 ? fallback : GameVersion.B2,
        GameVersion.XY   => fallback is GameVersion.X or GameVersion.Y ? fallback : GameVersion.X,
        GameVersion.ORAS => fallback is GameVersion.OR or GameVersion.AS ? fallback : GameVersion.OR,
        GameVersion.SM   => fallback is GameVersion.SN or GameVersion.MN ? fallback : GameVersion.SN,
        GameVersion.USUM => fallback is GameVersion.US or GameVersion.UM ? fallback : GameVersion.UM,
        GameVersion.SWSH => fallback is GameVersion.SW or GameVersion.SH ? fallback : GameVersion.SW,
        GameVersion.BDSP => fallback is GameVersion.BD or GameVersion.SP ? fallback : GameVersion.BD,
        GameVersion.SV   => fallback is GameVersion.SL or GameVersion.VL ? fallback : GameVersion.SL,
        _                => v
    };

    private static PKM? TryUpgradeFromPokeBallWildEncounter(
        SaveFile originSav,
        ushort birthSpecies,
        byte birthForm,
        SaveFile targetSav,
        ShowdownSet fullDesiredSet,
        bool tryShiny)
    {
        try
        {
            var probe = originSav.BlankPKM.Clone();
            probe.Species = birthSpecies;
            probe.Form = birthForm;
            probe.Version = originSav.Version;

            var nonEggEncs = EncounterMovesetGenerator
                .GenerateEncounters(probe, originSav, Array.Empty<ushort>())
                .Where(e => e.Generation == originSav.Generation &&
                            e.Version != GameVersion.CXD &&
                            !e.GetType().Name.StartsWith("EncounterEgg", StringComparison.Ordinal) &&
                            e.FixedBall == Ball.None)
                .OrderByDescending(e => e.GetType().Name.StartsWith("EncounterSlot", StringComparison.Ordinal) ? 2 : 1)
                .ToList();

            var piTarget = PersonalTable.SV.GetFormEntry(fullDesiredSet.Species, fullDesiredSet.Form);
            bool strictGender = piTarget.OnlyMale || piTarget.OnlyFemale;
            byte? strictGenderVal = piTarget.OnlyMale ? (byte)0 : (piTarget.OnlyFemale ? (byte)1 : (fullDesiredSet.Gender is 0 or 1 ? (byte)fullDesiredSet.Gender.Value : null));

            foreach (var enc in nonEggEncs.Take(12))
            {
                if (tryShiny && enc.Shiny == Shiny.Never)
                    continue;

                var concreteVer = ResolveConcreteVersion(enc.Version, originSav.Version);
                var encSav = CreateFreshNoaSave(concreteVer, (LanguageID)originSav.Language);
                var candidate = enc.ConvertToPKM(encSav);
                if (candidate.Species == 0)
                    continue;

                if (candidate.CurrentLevel < 100)
                    candidate.CurrentLevel = 100;

                if (candidate.Generation >= 6 && !piTarget.Genderless)
                {
                    byte desiredG = strictGenderVal ?? (byte)1;
                    if (candidate.Gender != desiredG)
                        candidate.SetGender(desiredG);
                }

                if (tryShiny && !candidate.IsShiny)
                {
                    candidate.SetShiny();
                    if (!new LegalityAnalysis(candidate).Valid)
                        IdentityReroller.RerollUniqueIdentity(candidate);
                }

                if (strictGender && strictGenderVal.HasValue && candidate.Gender != strictGenderVal.Value)
                    continue;

                // 先试算目标容器进化与最配高稀有度球种
                var testTarget = candidate.GetType() != targetSav.BlankPKM.GetType()
                    ? EntityConverter.ConvertToType(candidate, targetSav.BlankPKM.GetType(), out _)
                    : candidate.Clone();
                if (testTarget == null) continue;

                if (testTarget.Species != fullDesiredSet.Species || testTarget.Form != fullDesiredSet.Form)
                {
                    testTarget.Species = fullDesiredSet.Species;
                    testTarget.Form = fullDesiredSet.Form;
                    testTarget.ClearNickname();
                    testTarget.RefreshAbility(testTarget.AbilityNumber > 0 ? testTarget.AbilityNumber - 1 : 0);
                }
                ApplyRequiredEvolutionFormArgument(testTarget, birthSpecies);
                EnsureValidDummyTrackerIfNeeded(testTarget);
                OptimizeRarestThemeMatchingBall(testTarget);
                ApplyModernCompetitiveBuild(testTarget, fullDesiredSet);
                ApplyTargetHandlerProfile(testTarget, null, null);

                if (testTarget.Ball != (byte)Ball.Poke &&
                    BallRarityRank.GetValueOrDefault((Ball)testTarget.Ball, 10) > BallRarityRank[Ball.Poke] &&
                    new LegalityAnalysis(testTarget).Valid &&
                    (!tryShiny || testTarget.IsShiny))
                {
                    candidate.Ball = testTarget.Ball;
                    if (new LegalityAnalysis(candidate).Valid)
                        return candidate;
                }
            }
        }
        catch
        {
            // 回退默认遭遇
        }
        return null;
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

        var result = new List<Ball>();
        result.AddRange(apriballsByColor);
        foreach (var b in new[]
        {
            Ball.Moon, Ball.Love, Ball.Heavy, Ball.Friend, Ball.Lure, Ball.Level, Ball.Fast,
            Ball.Dream, Ball.Beast, Ball.Safari, Ball.Luxury, Ball.Premier, Ball.Sport
        })
        {
            if (!result.Contains(b))
                result.Add(b);
        }
        foreach (var b in BallRarityRank.Keys)
        {
            if (!result.Contains(b))
                result.Add(b);
        }
        return result;
    }

    private static void MaximizeSizeScalarsSafely(PKM pk)
    {
        var size = pk as IScaledSize;
        var size3 = pk as IScaledSize3;
        if (size == null && size3 == null)
            return;

        byte origH = size?.HeightScalar ?? 0;
        byte origW = size?.WeightScalar ?? 0;
        byte origS = size3?.Scale ?? 0;

        void ApplyScalars(byte? h, byte? w, byte? s)
        {
            if (size != null)
            {
                size.HeightScalar = h ?? origH;
                size.WeightScalar = w ?? origW;
            }
            if (size3 != null)
            {
                size3.Scale = s ?? origS;
            }
        }

        // Gen 8 -> PK9 等跨代个体要求 Scale 与 HeightScalar 一致，必须合并设置后再统一校验
        ApplyScalars(255, 255, 255);
        if (new LegalityAnalysis(pk).Valid)
            return;

        // 回退尝试：优先保住最大身高与 Scale=255（满足大大之证），其次仅 Scale=255 或仅 H/W=255
        if (size != null && size3 != null)
        {
            ApplyScalars(255, null, 255);
            if (new LegalityAnalysis(pk).Valid)
                return;

            ApplyScalars(null, null, 255);
            if (new LegalityAnalysis(pk).Valid)
                return;

            ApplyScalars(255, 255, null);
            if (new LegalityAnalysis(pk).Valid)
                return;
        }

        ApplyScalars(null, null, null);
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

        // 1. 逐项尝试所有非证章类历代奖章（含地球奖章 RibbonNational、洗翠 RibbonHisui、BDSP 璀璨之星、伽勒尔/帕底亚冠军、对战塔大师等）
        var ribbonList = RibbonInfo.GetRibbonInfo(pk);
        foreach (var r in ribbonList)
        {
            if (r.HasRibbon)
                continue;

            if (r.Type == RibbonValueType.Byte)
            {
                byte orig = Convert.ToByte(ReflectUtil.GetValue(pk, r.Name) ?? 0);
                byte maxCount = r.Name.Contains("Contest", StringComparison.Ordinal) ? (byte)40 : (byte)8;
                for (byte v = maxCount; v >= 1; v--)
                {
                    ReflectUtil.SetValue(pk, r.Name, v);
                    if (new LegalityAnalysis(pk).Valid)
                        break;
                    if (v == 1)
                        ReflectUtil.SetValue(pk, r.Name, orig);
                }
            }
            else if (!r.Name.StartsWith("RibbonMark", StringComparison.Ordinal))
            {
                ReflectUtil.SetValue(pk, r.Name, true);
                if (!new LegalityAnalysis(pk).Valid)
                    ReflectUtil.SetValue(pk, r.Name, false);
            }
        }

        // 2. 朱紫可并发获取的 4 项后天证章
        if (pk is IRibbonSetMark9 mark9)
        {
            TryEnableMark(() => mark9.RibbonMarkJumbo = true, () => mark9.RibbonMarkJumbo = false, pk);
            TryEnableMark(() => mark9.RibbonMarkPartner = true, () => mark9.RibbonMarkPartner = false, pk);
            TryEnableMark(() => mark9.RibbonMarkGourmand = true, () => mark9.RibbonMarkGourmand = false, pk);
            TryEnableMark(() => mark9.RibbonMarkItemfinder = true, () => mark9.RibbonMarkItemfinder = false, pk);
        }

        // 3. 若为 8/9 世代原生野外遭遇且尚未携带任何野生证章，尝试常见高价值野生证章
        if (pk.Generation >= 8)
        {
            bool hasWildMark = RibbonInfo.GetRibbonInfo(pk)
                .Any(r => r.HasRibbon && r.Name.StartsWith("RibbonMark", StringComparison.Ordinal) &&
                          r.Name is not ("RibbonMarkJumbo" or "RibbonMarkPartner" or "RibbonMarkGourmand" or "RibbonMarkItemfinder"));
            if (!hasWildMark)
            {
                foreach (var markName in new[] { "RibbonMarkRare", "RibbonMarkDestiny", "RibbonMarkAlpha", "RibbonMarkTitan", "RibbonMarkMini" })
                {
                    var prop = RibbonInfo.GetRibbonInfo(pk).FirstOrDefault(r => r.Name == markName);
                    if (prop != null && !prop.HasRibbon)
                    {
                        ReflectUtil.SetValue(pk, markName, true);
                        if (new LegalityAnalysis(pk).Valid)
                            break;
                        ReflectUtil.SetValue(pk, markName, false);
                    }
                }
            }
        }
    }

    private static void TryEnableMark(Action enable, Action revert, PKM pk)
    {
        enable();
        if (!new LegalityAnalysis(pk).Valid)
            revert();
    }

    private static void ApplyRequiredEvolutionFormArgument(PKM pk, ushort birthSpecies)
    {
        if (pk is IFormArgument fa && pk.Species != birthSpecies)
        {
            uint minArg = pk.Species switch
            {
                899 => 20,  // 诡角鹿 (屏障猛攻20次)
                979 => 20,  // 弃世猴 (愤怒之拳20次)
                983 => 3,   // 仆斩将军 (击败3只持有领袖之证的劈斩司令)
                904 => 20,  // 万针鱼 (毒千针20次)
                902 => 294, // 幽尾玄鱼
                867 => 49,  // 死神板
                _ => 0
            };
            if (fa.FormArgument < minArg)
                fa.FormArgument = minArg;
        }
    }

    private static void EnsureValidDummyTrackerIfNeeded(PKM pk)
    {
        // Historical PK8 behavior is retained. PK9 trackers must never be synthesized.
        if (pk.Format >= 9) return;
        if (pk is IHomeTrack homeTrack && pk.Generation < pk.Format && homeTrack.Tracker == 0)
        {
            homeTrack.Tracker = (ulong)Random.Shared.NextInt64(100_000_000_000, 999_999_999_999);
            if (!new LegalityAnalysis(pk).Valid)
                homeTrack.Tracker = 0;
        }
    }

    private static CollectorResult? TryGenerateCherishEventGift(
        ShowdownSet fullDesiredSet,
        SaveFile targetSav,
        string containerFormat,
        string? targetTrainerName,
        string? targetLanguage)
    {
        try
        {
            var probe = targetSav.BlankPKM.Clone();
            probe.Species = fullDesiredSet.Species;
            probe.Form = fullDesiredSet.Form;
            var gifts = EncounterMovesetGenerator
                .GenerateEncounters(probe, targetSav, Array.Empty<ushort>())
                .OfType<MysteryGift>()
                .Where(g => g.FixedBall == Ball.Cherish)
                .ToList();

            var candidateSaves = targetSav.Generation >= 7
                ? new[] { CreateFreshNoaSave(targetSav.Version, LanguageID.ChineseS), targetSav }
                : new[] { targetSav };

            CollectorResult? bestGift = null;
            foreach (var gift in gifts)
            {
                if (fullDesiredSet.Shiny && !gift.IsShiny)
                    continue;

                foreach (var sav in candidateSaves)
                {
                    var pk = gift.ConvertToPKM(sav);
                    if (pk.Species == 0) continue;

                    MaximizeSizeScalarsSafely(pk);
                    MaximizeContestStatsAndFriendship(pk);
                    ApplyAllLegalRibbonsAndMarks(pk);
                    ApplyModernCompetitiveBuild(pk, fullDesiredSet);
                    TryPromoteGen7PlusToChineseS(pk);
                    ApplyTargetHandlerProfile(pk, targetTrainerName, targetLanguage);

                    if (new LegalityAnalysis(pk).Valid)
                    {
                        var scored = ScoreCandidate(pk, pk.Version, containerFormat, fromMasterVault: false);
                        bestGift = PickPreferredCandidate(bestGift, scored);
                    }
                }
            }
            if (bestGift != null)
                return bestGift;
        }
        catch
        {
            // 回退至常规生成
        }
        return null;
    }

    private static void ApplyTargetHandlerProfile(PKM pk, string? targetTrainerName, string? targetLanguage)
    {
        string htName = string.IsNullOrWhiteSpace(targetTrainerName) ? "PKHeX" : targetTrainerName.Trim();
        LanguageID htLang = ParseLanguageId(targetLanguage);

        if (pk.Format < 6) return;

        // 若目标训练家与 OT 不同或为跨世代传入个体，将当前持有训练家 (HT) 设为目标存档并清空 HT 记忆，确保在对应存档或空白 PKHeX 下 100% 绿勾
        if (pk.CurrentHandler == 1 || !string.Equals(pk.OriginalTrainerName, htName, StringComparison.Ordinal))
        {
            string origHt = pk.HandlingTrainerName;
            byte origHandler = pk.CurrentHandler;
            byte origHtGender = pk.HandlingTrainerGender;
            byte origHtLang = pk is IHandlerLanguage hl0 ? hl0.HandlingTrainerLanguage : (byte)0;

            pk.CurrentHandler = 1;
            pk.HandlingTrainerName = htName;
            pk.HandlingTrainerGender = 0; // 默认男性 (♂)，与桌面端空白 PKHeX 默认持有人性别一致
            if (pk is IHandlerLanguage hl)
                hl.HandlingTrainerLanguage = (byte)htLang;
            if (pk is IMemoryHT mem)
            {
                mem.HandlingTrainerMemory = 0;
                mem.HandlingTrainerMemoryIntensity = 0;
                mem.HandlingTrainerMemoryFeeling = 0;
                mem.HandlingTrainerMemoryVariable = 0;
            }
            pk.HandlingTrainerFriendship = pk.CurrentFriendship;

            if (!new LegalityAnalysis(pk).Valid)
            {
                pk.CurrentHandler = origHandler;
                pk.HandlingTrainerName = origHt;
                pk.HandlingTrainerGender = origHtGender;
                if (pk is IHandlerLanguage hlRev)
                    hlRev.HandlingTrainerLanguage = origHtLang;
            }
        }
    }

    private static bool IsGen7PlusChinese(PKM pk)
        => pk.Generation >= 7 && pk.Language == (int)LanguageID.ChineseS;

    private static string FormatLanguageLabel(int langId) => (LanguageID)langId switch
    {
        LanguageID.ChineseS => "CHS",
        LanguageID.ChineseT => "CHT",
        LanguageID.English  => "ENG",
        LanguageID.Japanese => "JPN",
        LanguageID.Korean   => "KOR",
        LanguageID.French   => "FRE",
        LanguageID.German   => "GER",
        LanguageID.Italian  => "ITA",
        LanguageID.Spanish  => "SPA",
        _                   => ((LanguageID)langId).ToString()
    };

    /// <summary>
    /// 仅对 Gen 7+ 个体安全尝试切换为简体中文；若会破坏合法性（如锁语言的配信或特殊遭遇），立即原样回滚。
    /// </summary>
    private static PKM? TryFindChineseSMysteryGift(
        SaveFile originSav,
        ushort birthSpecies,
        byte birthForm,
        bool tryShiny,
        string? explicitBallLine,
        bool hasExplicitBall)
    {
        try
        {
            Ball reqBall = Ball.None;
            if (hasExplicitBall && !TryParseExplicitBall(explicitBallLine, out reqBall))
                return null;

            var probe = originSav.BlankPKM.Clone();
            probe.Species = birthSpecies;
            probe.Form = birthForm;
            var gifts = EncounterMovesetGenerator
                .GenerateEncounters(probe, originSav, Array.Empty<ushort>())
                .OfType<MysteryGift>();

            foreach (var gift in gifts)
            {
                if (tryShiny && !gift.IsShiny)
                    continue;
                if (hasExplicitBall && gift.FixedBall != reqBall)
                    continue;

                var gpk = gift.ConvertToPKM(originSav);
                if (gpk.Species == 0 || gpk.Language != (int)LanguageID.ChineseS)
                    continue;
                if (tryShiny && !gpk.IsShiny)
                    continue;
                if (new LegalityAnalysis(gpk).Valid)
                    return gpk;
            }
        }
        catch
        {
            // 找不到或异常时回退原 AutoMod 结果
        }
        return null;
    }

    private static void TryPromoteGen7PlusToChineseS(PKM pk)
    {
        if (pk.Generation < 7 || pk.Language == (int)LanguageID.ChineseS)
            return;

        int origLang = pk.Language;
        string origNickname = pk.Nickname;
        bool origIsNicknamed = pk.IsNicknamed;

        pk.Language = (int)LanguageID.ChineseS;
        if (!pk.IsNicknamed)
            pk.ClearNickname();

        if (!new LegalityAnalysis(pk).Valid)
        {
            pk.Language = origLang;
            pk.Nickname = origNickname;
            pk.IsNicknamed = origIsNicknamed;
        }
    }

    /// <summary>
    /// 核心收集条件（总分：起源世代、奖章、闪光、球种、性别、体型）绝对优先；
    /// 仅当两个合法候选项总分完全相同时，Gen 7+ 才优先选择简体中文。
    /// </summary>
    private static CollectorResult? PickPreferredCandidate(CollectorResult? a, CollectorResult? b)
    {
        if (a == null) return b;
        if (b == null) return a;
        if (a.Score != b.Score)
            return a.Score > b.Score ? a : b;

        bool aChs = IsGen7PlusChinese(a.Pokemon);
        bool bChs = IsGen7PlusChinese(b.Pokemon);
        if (aChs != bChs)
            return aChs ? a : b;

        return a;
    }

    private static LanguageID ParseLanguageId(string? raw) => (raw ?? "").Trim().ToUpperInvariant() switch
    {
        "CHS" or "ZH-CN" or "CHINESES" => LanguageID.ChineseS,
        "CHT" or "ZH-TW" or "CHINESET" => LanguageID.ChineseT,
        "JPN" or "JA" or "JAPANESE"     => LanguageID.Japanese,
        "KOR" or "KO" or "KOREAN"       => LanguageID.Korean,
        "FRE" or "FR" or "FRENCH"       => LanguageID.French,
        "GER" or "DE" or "GERMAN"       => LanguageID.German,
        "ITA" or "IT" or "ITALIAN"      => LanguageID.Italian,
        "SPA" or "ES" or "SPANISH"      => LanguageID.Spanish,
        _                               => LanguageID.English
    };

    private static CollectorResult ScoreCandidate(PKM pk, GameVersion actualOriginVer, string containerFormat, bool fromMasterVault)
    {
        HomeTrackerPolicy.EnsureCanGenerate(pk);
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
        highlights.Add($"语言:{FormatLanguageLabel(pk.Language)}");
        highlights.Add($"性格:{pk.StatAlignment}");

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

        var speciesName = string.Concat(GameInfo.Strings.Species[pk.Species].Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        var earthTag = hasEarthRibbon ? "_Earth" : "";
        var shinyTag = pk.IsShiny ? "_Shiny" : "";
        string genderTag = pk.Gender == 0 ? "M" : pk.Gender == 1 ? "F" : "N";
        string decorationTag = pk.Species == 869 && pk is IFormArgument arg ? $"_Sweet{arg.FormArgument}" : "";
        string unique = Guid.NewGuid().ToString("N");
        var fileName = $"{pk.Species:0000}_{speciesName}_Form{pk.Form:00}_{genderTag}{decorationTag}_{pk.GetType().Name}_Gen{pk.Generation}_{activeRibbons.Count}Ribbons{earthTag}{shinyTag}_{unique}.{pk.Extension}";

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
