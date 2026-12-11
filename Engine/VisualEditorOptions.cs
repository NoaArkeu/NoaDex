using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using PKHeX.Core;

namespace PkGenerator.Engine;

public sealed record VisualOptionsRequest(string Header, string? ForceContainer = null,
    string? HonorMode = null, int Level = 100, bool Shiny = false, string? Ball = null);

public sealed record VisualOptionsResponse(bool Available, string Message, ushort[] LegalMoves,
    ushort[] RecommendedItems, string? Container = null, string? Origin = null,
    ushort Species = 0, byte Form = 0)
{
    [JsonIgnore] public int StatusCode { get; init; } = 200;
}

/// <summary>PKHeX editor move classification for a reference candidate; never saves or exports.</summary>
public static class VisualEditorOptions
{
    private sealed record Cached(VisualOptionsResponse Value, DateTime Created);
    private static readonly ConcurrentDictionary<VisualOptionsRequest, Cached> Cache = new();
    private static VisualOptionsResponse Failure(string message, int status = 400) =>
        new(false,message,[],[]) { StatusCode = status };

    public static async Task<VisualOptionsResponse> GetAsync(VisualOptionsRequest request, CancellationToken cancellation = default)
    {
        if (string.IsNullOrWhiteSpace(request.Header) || request.Header.Length > 160 || request.Header.IndexOfAny(['\r','\n','@']) >= 0)
            return Failure("请选择有效的物种与形态。");
        if (request.Level is < 1 or > 100 || request.ForceContainer is not (null or "" or "PK7" or "PK8" or "PK9") ||
            request.HonorMode is not (null or "HighestHonor" or "ForceShiny"))
            return Failure("请选择有效的等级、格式与荣誉策略。");
        if (!string.IsNullOrEmpty(request.Ball) && (!Enum.TryParse<Ball>(request.Ball,out var ball) || !Enum.IsDefined(ball) || ball == Ball.None))
            return Failure("请选择有效球种。");
        var set = new ShowdownSet(request.Header);
        if (set.Species == 0 || set.InvalidLines.Count != 0) return Failure("请选择有效的物种与形态。");
        if (Cache.TryGetValue(request,out var cached) && DateTime.UtcNow - cached.Created < TimeSpan.FromMinutes(15)) return cached.Value;
        if (!await VisualLegalityChecker.Gate.WaitAsync(0,cancellation)) return Failure("正在核对来源，请稍候。",429);
        try
        {
            var response = await Task.Run(() => Build(request,set),cancellation);
            if (response.Available)
            {
                if (Cache.Count >= 128)
                    foreach (var entry in Cache.OrderBy(x => x.Value.Created).Take(32)) Cache.TryRemove(entry.Key,out _);
                Cache[request] = new(response,DateTime.UtcNow);
            }
            return response;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { return Failure("暂未取得参考来源，招式保持未核对状态：" + error.Message); }
        finally { VisualLegalityChecker.Gate.Release(); }
    }

    private static VisualOptionsResponse Build(VisualOptionsRequest request, ShowdownSet requested)
    {
        var text = $"{request.Header}\nLevel: {request.Level}\nShiny: {(request.Shiny ? "Yes" : "No")}";
        if (!string.IsNullOrEmpty(request.Ball)) text += "\nBall: " + request.Ball;
        // An illegal selected move must not prevent classification of the remaining list.
        var result = CollectorEngine.GenerateBest(text,string.IsNullOrEmpty(request.ForceContainer) ? null : request.ForceContainer,
            request.HonorMode ?? "HighestHonor",persistTemplate:false);
        var candidate = result.Pokemon;
        HomeTrackerPolicy.EnsureCanGenerate(candidate);
        var analysis = new LegalityAnalysis(candidate);
        if (!analysis.Valid || candidate.Species != requested.Species || candidate.Form != requested.Form)
            return Failure("未取得所选物种与形态的合法参考候选，暂不标注招式合法性。");
        var moveInfo = new LegalMoveInfo();
        moveInfo.ReloadMoves(analysis);
        var legalMoves = Enumerable.Range(1,GameInfo.GetStrings("en").Move.Count - 1)
            .Select(i => (ushort)i).Where(moveInfo.CanLearn).ToArray();
        return new(true,"招式按当前参考来源分组；配招组合与实际生成结果请运行完整检测。",legalMoves,
            RecommendedItems(candidate),candidate.Extension.ToUpperInvariant(),candidate.Version.ToString(),candidate.Species,candidate.Form);
    }

    private static ushort[] RecommendedItems(PKM candidate)
    {
        var names = new List<string>();
        if (candidate.Species == 25) names.Add("Light Ball");
        if (candidate.Species is 104 or 105) names.Add("Thick Club");
        if (candidate.Species is 83 or 865) names.Add("Leek");
        if (candidate.Species is 113 or 233 or 356) names.Add("Eviolite");
        if (GameInfo.GetStrings("en").Ability[candidate.Ability] is "Protosynthesis" or "Quark Drive") names.Add("Booster Energy");
        var personal = candidate.PersonalInfo;
        names.Add(personal.SPA >= personal.ATK ? "Choice Specs" : "Choice Band");
        names.AddRange(["Choice Scarf","Life Orb","Focus Sash","Leftovers","Sitrus Berry","Assault Vest",
            "Rocky Helmet","Lum Berry","Safety Goggles","Covert Cloak","Clear Amulet","Heavy-Duty Boots"]);
        var allNames = GameInfo.GetStrings("en").Item;
        var ids = new List<ushort>();
        if (candidate.HeldItem > 0) ids.Add((ushort)candidate.HeldItem);
        foreach (var name in names)
        {
            var id = Enumerable.Range(1,allNames.Count - 1).FirstOrDefault(i => allNames[i] == name);
            if (id == 0 || ids.Contains((ushort)id) || !ItemRestrictions.IsHeldItemAllowed(id,candidate.Context)) continue;
            var clone = candidate.Clone();
            clone.HeldItem = id;
            if (new LegalityAnalysis(clone).Valid) ids.Add((ushort)id);
        }
        return ids.ToArray();
    }
}
