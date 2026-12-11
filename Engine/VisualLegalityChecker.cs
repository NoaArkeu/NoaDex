using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using PKHeX.Core;
namespace PkGenerator.Engine;

public sealed record VisualLegalityRequest(string Text, string? ForceContainer = null, string? HonorMode = null,
    string? TargetTrainerName = null, string? TargetLanguage = null);

public sealed record VisualLegalityDifference(string Field, string Requested, string Actual, string Explanation);

public sealed record VisualLegalityResponse(bool Valid, bool CandidateLegal, bool ConfigurationMatches,
    string[] Summary, string? LegalityReport = null, string? Container = null, string TrackerPolicy = HomeTrackerPolicy.Revision)
{
    public VisualLegalityDifference[] Differences { get; init; } = [];
    public VisualLegalityDifference[] Adjustments { get; init; } = [];
    public string? Report { get; init; }
    [JsonIgnore] public int StatusCode { get; init; } = 200;
}

/// <summary>Shared desktop/mobile analysis. Never exports a candidate or saves a template.</summary>
public static class VisualLegalityChecker
{
    internal static readonly SemaphoreSlim Gate = new(1,1);
    private static VisualLegalityResponse Failure(string message, int status = 400) =>
        new(false,false,false,[message]) { StatusCode = status };

    public static async Task<VisualLegalityResponse> CheckAsync(VisualLegalityRequest request, CancellationToken cancellation = default)
    {
        if (string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 8000 ||
            Regex.IsMatch(request.Text.Trim(), @"\r?\n\s*\r?\n"))
            return Failure("请提供一只宝可梦的配置（最多 8000 字符）。");
        if (!string.IsNullOrEmpty(request.ForceContainer) && request.ForceContainer is not ("PK7" or "PK8" or "PK9"))
            return Failure("请选择有效的导出格式。");
        if (request.HonorMode is not (null or "HighestHonor" or "ForceShiny")) return Failure("请选择有效的荣誉策略。");
        if (!await Gate.WaitAsync(0,cancellation)) return Failure("已有检测正在运行，请稍后重试。",429);
        try { return await Task.Run(() => Check(request),cancellation); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return new(false,false,false,
                error is LegalityFailureException failure && failure.Reasons.Length > 0 ? failure.Reasons.ToArray() : new[] { error.Message },
                error is LegalityFailureException legal ? legal.LegalityReport : null) { StatusCode = 400 };
        }
        finally { Gate.Release(); }
    }

    private static VisualLegalityResponse Check(VisualLegalityRequest request)
    {
        var normalized = CollectorEngine.NormalizeChampionsFormat(request.Text);
        // Retain engine extensions for generation/comparison, omit from the strict parser input.
        var parserText = string.Join("\n", normalized.Split('\n').Where(line =>
            !Regex.IsMatch(line.Trim(),@"^(?:Shiny:\s*No|Ball:\s*\w+)$",RegexOptions.IgnoreCase)));
        var requested = new ShowdownSet(parserText);
        if (requested.Species == 0 || requested.InvalidLines.Count != 0) return Failure("配置中含无法识别的名称或字段。");
        var result = CollectorEngine.GenerateBest(request.Text,request.ForceContainer,
            request.HonorMode ?? "HighestHonor",request.TargetTrainerName,request.TargetLanguage,persistTemplate: false);
        var candidate = result.Pokemon;
        HomeTrackerPolicy.EnsureCanGenerate(candidate);
        var analysis = new LegalityAnalysis(candidate);
        var adjustments = new List<VisualLegalityDifference>();
        var differences = Compare(requested,normalized,candidate,adjustments);
        var original = new ShowdownSet(request.Text);
        if (request.Text.Split('\n')[0].Contains('@') && original.HeldItem != requested.HeldItem)
        {
            differences.RemoveAll(x => x.Field == "携带道具");
            differences.Add(new("携带道具", request.Text.Split('\n')[0].Split('@', 2)[1].Trim(),
                Name(GameInfo.GetStrings("zh-Hans").Item, candidate.HeldItem),
                "所选道具已被现有生成规则替换；替换后的候选不符合原请求。"));
        }
        var valid = analysis.Valid && differences.Count == 0;
        var summary = new List<string>();
        if (valid) summary.Add("候选合法，且满足目标配置（性格按能力修正、努力值按有效档位核对）。未保存或下载候选文件。");
        else if (analysis.Valid) summary.Add($"候选本身合法，但有 {differences.Count} 项目标配置未满足，因此本次检测未通过。");
        else summary.AddRange(LegalityFeedback.Reasons(analysis));
        var differenceLines = differences.Select(x => $"{x.Field}：请求 {x.Requested}；实际 {x.Actual}。{x.Explanation}").ToArray();
        summary.AddRange(differenceLines);
        var adjustmentLines = adjustments.Select(x => $"{x.Field}（已满足目标）：请求 {x.Requested}；实际 {x.Actual}。{x.Explanation}").ToArray();
        summary.AddRange(adjustmentLines);
        var report = string.Join("\n", new[] {
            "综合结论：" + (valid ? "检测通过" : "检测未通过"),
            "PKHeX 本地合法性：" + (analysis.Valid ? "通过" : "未通过"),
            "目标配置检查：" + (differences.Count == 0 ? "通过" : $"未通过（{differences.Count} 项不一致）"),
            "候选格式：" + candidate.Extension.ToUpperInvariant(),
            "", "配置差异（请求值 → 候选实际值）：",
            differences.Count == 0 ? "未发现差异。" : string.Join("\n", differenceLines),
            "", "已满足目标的调整（不计为失败）：",
            adjustments.Count == 0 ? "无。" : string.Join("\n",adjustmentLines),
            "", "PKHeX 原始合法性报告（仅判断候选本身）：", analysis.Report(),
            "", "Legal! 仅表示候选通过 PKHeX 本地合法性分析，不表示满足请求配置。"
        });
        return new(valid,analysis.Valid,differences.Count == 0,summary.ToArray(),analysis.Report(),candidate.Extension)
        { Differences = differences.ToArray(), Adjustments = adjustments.ToArray(), Report = report };
    }

    private static string Name(IReadOnlyList<string> names, int value) =>
        value >= 0 && value < names.Count ? names[value] : value.ToString();

    internal static List<VisualLegalityDifference> Compare(ShowdownSet requested, string text, PKM actual, List<VisualLegalityDifference>? adjustments = null)
    {
        var differences = new List<VisualLegalityDifference>();
        var zh = GameInfo.GetStrings("zh-Hans");
        bool Has(string label) => Regex.IsMatch(text, "^" + Regex.Escape(label) + @"\s*:", RegexOptions.Multiline | RegexOptions.IgnoreCase);
        void Check(bool matches, string field, string expected, string observed, string explanation = "")
        { if (!matches) differences.Add(new(field,expected,observed,explanation)); }
        string Gender(int value) => value == 0 ? "雄性" : value == 1 ? "雌性" : "无性别";
        string Stats(int[] values) => string.Join(" / ", new[] {0,1,2,4,5,3}.Select(i => new[] {"体力","攻击","防御","速度","特攻","特防"}[i] + " " + values[i]));
        Check(actual.Species == requested.Species,"物种",Name(zh.Species,requested.Species),Name(zh.Species,actual.Species));
        Check(actual.Form == requested.Form,"形态",requested.Form.ToString(),actual.Form.ToString());
        if (requested.Gender is 0 or 1) Check(actual.Gender == requested.Gender,"性别",Gender(requested.Gender.Value),Gender(actual.Gender));
        if (Regex.IsMatch(text, @"\bNature\s*$", RegexOptions.Multiline))
        {
            var effective = actual.Format >= 8 ? actual.StatAlignment : actual.Nature;
            Check(effective == requested.Nature,"性格能力修正",Name(zh.Natures,(int)requested.Nature),Name(zh.Natures,(int)effective),
                $"天生性格为 {Name(zh.Natures,(int)actual.Nature)}；此项核对实际生效的能力修正，允许合法薄荷。");
            if (effective == requested.Nature && actual.Nature != requested.Nature)
                adjustments?.Add(new("性格",Name(zh.Natures,(int)requested.Nature),
                    $"天生 {Name(zh.Natures,(int)actual.Nature)}，薄荷效果 {Name(zh.Natures,(int)actual.StatAlignment)}",
                    "薄荷后的能力修正已满足目标；保留原天生性格及其 PID/遭遇关联。"));
        }
        if (Has("Ability")) Check(actual.Ability == requested.Ability,"特性",Name(zh.Ability,requested.Ability),Name(zh.Ability,actual.Ability));
        if (text.Split('\n')[0].Contains('@')) Check(actual.HeldItem == requested.HeldItem,"携带道具",Name(zh.Item,requested.HeldItem),Name(zh.Item,actual.HeldItem));
        if (Has("Level")) Check(actual.CurrentLevel == requested.Level,"等级",requested.Level.ToString(),actual.CurrentLevel.ToString());
        if (Has("Shiny")) Check(actual.IsShiny == requested.Shiny,"闪光",requested.Shiny ? "闪光" : "非闪光",actual.IsShiny ? "闪光" : "非闪光",
            "候选的闪光状态未满足请求。此项差异不能证明该物种不存在可用来源。");
        if (Has("Ball"))
        {
            var value = Regex.Match(text,@"^Ball\s*:\s*(.+)$",RegexOptions.Multiline | RegexOptions.IgnoreCase).Groups[1].Value.Trim();
            Check(Enum.TryParse<Ball>(value,true,out var ball) && actual.Ball == (byte)ball,"球种",value,((Ball)actual.Ball).ToString());
        }
        if (Has("Tera Type"))
        {
            var actualType = actual is ITeraType tera ? (tera.TeraTypeOverride == MoveType.Any ? tera.TeraTypeOriginal : tera.TeraTypeOverride) : MoveType.Any;
            Check(actual is ITeraType && actualType == requested.TeraType,"太晶属性",Name(zh.Types,(int)requested.TeraType),
                actual is ITeraType ? Name(zh.Types,(int)actualType) : $"当前格式 {actual.Extension.ToUpperInvariant()} 不支持太晶属性",
                actual is ITeraType ? "" : "请选择支持太晶属性的格式，或取消太晶属性请求后重新检测。");
        }
        for (int i = 0; i < requested.Moves.Length; i++)
            if (requested.Moves[i] != 0) Check(actual.Moves[i] == requested.Moves[i],$"招式 {i + 1}",Name(zh.Move,requested.Moves[i]),Name(zh.Move,actual.Moves[i]));
        if (Has("EVs"))
        {
            var values = new[] {actual.EV_HP,actual.EV_ATK,actual.EV_DEF,actual.EV_SPE,actual.EV_SPA,actual.EV_SPD};
            var sameEffect = values.Select(x => x / 4).SequenceEqual(requested.EVs.Select(x => x / 4));
            Check(sameEffect,"努力值",Stats(requested.EVs),Stats(values),
                "请求值按现有输入换算后核对；至少一项有效档位不同。每 4 点努力值形成一个有效档位。");
            if (sameEffect && !values.SequenceEqual(requested.EVs))
                adjustments?.Add(new("努力值",Stats(requested.EVs),Stats(values),
                    "各项努力值除以 4 后取整一致，实际能力效果相同；未跨档的补点不计为失败。"));
        }
        if (Has("IVs"))
        {
            var values = new[] {actual.IV_HP,actual.IV_ATK,actual.IV_DEF,actual.IV_SPE,actual.IV_SPA,actual.IV_SPD};
            Check(values.SequenceEqual(requested.IVs),"个体值",Stats(requested.IVs),Stats(values));
        }
        return differences;
    }
}
