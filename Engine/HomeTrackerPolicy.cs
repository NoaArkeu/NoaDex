using PKHeX.Core;

namespace PkGenerator.Engine;

public sealed class HomeTrackerRequiredException(string message) : InvalidOperationException(message);

/// <summary>A local legality check cannot authenticate a HOME-issued tracker.</summary>
public static class HomeTrackerPolicy
{
    public const string Revision = "gen9-zero-v1";
    public static bool HasZeroTracker(PKM pk) => pk.Format < 9 || pk is IHomeTrack { Tracker: 0 };

    public static void EnsureZeroTracker(PKM pk)
    {
        if (!HasZeroTracker(pk))
            throw new HomeTrackerRequiredException("九代精灵文件的 HOME 追踪码必须为 0000000000000000，禁止填入、随机生成或保留母版旧码。");
    }

    public static bool TryNormalizeStoredFile(PKM pk)
    {
        if (pk.Format < 9) return true;
        if (pk is not IHomeTrack home) return false;
        ulong original = home.Tracker;
        home.Tracker = 0;
        if (new LegalityAnalysis(pk).Valid) return true;
        home.Tracker = original;
        return false;
    }
    // A newly generated/reidentified PK9 must be native and untracked. Keeping a
    // seed's tracker after changing its immutable identity is not a real transfer.
    public static bool CanGenerate(PKM pk) => pk.Format < 9 ||
        pk.Generation == 9 && HasZeroTracker(pk) &&
        (pk is PK9 && pk.Version is GameVersion.SL or GameVersion.VL ||
         pk is PA9 && pk.Version == GameVersion.ZA);

    public static void EnsureCanGenerate(PKM pk)
    {
        EnsureZeroTracker(pk);
        if (!CanGenerate(pk))
            throw new HomeTrackerRequiredException("此 PK9 需要真实 HOME 转入记录，不能随机编造或复用母版追踪码。请导出来源游戏格式（剑盾选 PK8），再实际通过 HOME 转入；或使用朱紫原生来源。");
    }

    public static bool TryPrepareForReidentification(PKM pk)
    {
        if (!CanGenerate(pk)) return false;
        if (pk is not PK8 { Generation: 8 } native || native.Version is not (GameVersion.SW or GameVersion.SH))
            return true;

        ulong original = native.Tracker;
        if (original == 0) return true;
        native.Tracker = 0;
        if (new LegalityAnalysis(native).Valid) return true;
        native.Tracker = original;
        // Visited-game fields cannot be kept on a new, untracked identity. Let the
        // normal origin search generate a fresh source instead of reusing this seed.
        return false;
    }
}
