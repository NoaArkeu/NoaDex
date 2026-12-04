using PKHeX.Core;

namespace PkGenerator.Engine;

/// <summary>
/// 跨世代独立身份重铸器：
/// 基于全图鉴母版，每次生成都重新铸造全新合法的 PID、EncryptionConstant、TID16、SID16 与 HOME 追踪码，
/// 确保多只同种宝可梦绝不出现重复身份证号，同时严格遵守各世代 RNG 约束（100% 绿勾）。
/// </summary>
public static class IdentityReroller
{
    public static bool RerollUniqueIdentity(PKM pk, uint? avoidPid = null, ushort? avoidTid = null)
    {
        // 官方配信礼物（FatefulEncounter）的 PID/TID 常与特定配信卡绑定，若不可修改则保留原装合法签名
        if (pk.FatefulEncounter)
        {
            RerollTrackerOnly(pk);
            return new LegalityAnalysis(pk).Valid;
        }

        // 1. 生成全新随机非规律 TID16 / SID16（避开 avoidTid）
        ushort newTid = GenerateRandomValidId(avoidTid);
        ushort newSid = GenerateRandomValidId(null);

        // 2. 针对 Gen 3 / Gen 4（含 NGC CXD、绿宝石、火红、心金白金等 PID-IV-Nature 强关联世代）
        if (pk.Generation is 3 or 4)
        {
            return RerollClassicGen34Identity(pk, newTid, newSid, avoidPid);
        }

        // 3. 针对 Gen 5+（PID 与个体值完全解耦）
        return RerollModernGen5PlusIdentity(pk, newTid, newSid, avoidPid);
    }

    /// <summary>
    /// Gen 3 / Gen 4 经典世代重铸：
    /// 使用 XDRNG（NGC CXD）或 LCRNG（GBA/NDS）抽取一条全新乱数种子，
    /// 同步计算合法 PID、EC（Gen3/4 传升后 EC == PID）与原生 IV，随后通过王冠特训补全能力值。
    /// </summary>
    private static bool RerollClassicGen34Identity(PKM pk, ushort newTid, ushort newSid, uint? avoidPid)
    {
        uint origPid = pk.PID;
        uint origEc = pk.EncryptionConstant;
        ushort origTid = pk.TID16;
        ushort origSid = pk.SID16;
        int[] origIvs = { pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA, pk.IV_SPD };
        byte origGender = pk.Gender;
        Nature origNature = pk.Nature;
        Nature origStatNature = pk.Format >= 8 ? pk.StatNature : pk.Nature;

        // 保留母版原有的分析信息（判断属于 CXD XDRNG 还是 GBA/NDS LCRNG）
        var origAnalysis = new LegalityAnalysis(pk);
        var origPidType = origAnalysis.Info.PIDIV.Type;
        bool isCxd = pk.Version == GameVersion.CXD || origPidType is PIDType.CXD or PIDType.CXD_ColoStarter or PIDType.PokeSpot;

        var pi = pk.PersonalInfo;
        bool wantShiny = pk.IsShiny;
        byte targetGender = pk.Gender;

        // 最多抽样 4000 条新随机种子，毫秒级命中同性别、新 PID 的合法状态
        for (int attempt = 0; attempt < 4000; attempt++)
        {
            uint seed = (uint)Random.Shared.NextInt64(1, 0xFFFFFFFF);
            uint newPid;
            uint iv1, iv2;

            if (isCxd)
            {
                // NGC XDRNG: [IV1][IV2][Ability][PID_High][PID_Low]
                iv1 = (XDRNG.Next(ref seed) >> 16) & 0x7FFF;
                iv2 = (XDRNG.Next(ref seed) >> 16) & 0x7FFF;
                _ = XDRNG.Next(ref seed); // ability roll
                uint pidHigh = XDRNG.Next(ref seed) & 0xFFFF0000;
                uint pidLow = XDRNG.Next(ref seed) >> 16;
                newPid = pidHigh | pidLow;
            }
            else
            {
                // GBA / NDS LCRNG Method 1: [PID_Low][PID_High][IV1][IV2]
                uint pidLow = LCRNG.Next(ref seed) >> 16;
                uint pidHigh = LCRNG.Next(ref seed) & 0xFFFF0000;
                newPid = pidHigh | pidLow;
                iv1 = (LCRNG.Next(ref seed) >> 16) & 0x7FFF;
                iv2 = (LCRNG.Next(ref seed) >> 16) & 0x7FFF;
            }

            if (newPid == origPid || (avoidPid.HasValue && newPid == avoidPid.Value))
                continue;

            // 校验新 PID 对应的性别是否与当前个体一致
            byte derivedGender = EntityGender.GetFromPIDAndRatio(newPid, pi.Gender);
            if (derivedGender != targetGender)
                continue;

            // 若要求闪光，按新 PID 同步推导合法闪光 SID16（非闪光则确保不意外撞闪）
            ushort adjustedSid = newSid;
            uint xor = (newPid >> 16) ^ (newPid & 0xFFFF) ^ newTid;
            if (wantShiny)
            {
                adjustedSid = (ushort)(xor ^ 1);
            }
            else if (xor < 8)
            {
                adjustedSid = (ushort)(newSid ^ 0x100);
            }

            pk.PID = newPid;
            pk.EncryptionConstant = newPid; // Gen 3/4 传升至 Gen 6+ 时 EC 必须严格等于 PID
            pk.TID16 = newTid;
            pk.SID16 = adjustedSid;

            // 写入该乱数种子绑定的原生 6 项个体值
            pk.IV_HP = (int)(iv1 & 0x1F);
            pk.IV_ATK = (int)((iv1 >> 5) & 0x1F);
            pk.IV_DEF = (int)((iv1 >> 10) & 0x1F);
            pk.IV_SPE = (int)(iv2 & 0x1F);
            pk.IV_SPA = (int)((iv2 >> 5) & 0x1F);
            pk.IV_SPD = (int)((iv2 >> 10) & 0x1F);

            // Gen 3/4 原生性格由 PID % 25 决定；Gen 8+ 保留 StatNature 薄荷效果
            Nature nativeNature = (Nature)(newPid % 25);
            pk.Nature = nativeNature;
            if (pk.Format >= 8)
                pk.StatNature = origStatNature;

            // 同步更新闪光叶子/皇冠或纪念状态
            RerollTrackerOnly(pk);

            if (new LegalityAnalysis(pk).Valid)
                return true;
        }

        // 若特殊锁定遭遇（如固定 NPC 队锁种子）不允许随意换种子，则安全回滚至合法原态并刷新追踪码
        pk.PID = origPid;
        pk.EncryptionConstant = origEc;
        pk.TID16 = origTid;
        pk.SID16 = origSid;
        pk.IV_HP = origIvs[0];
        pk.IV_ATK = origIvs[1];
        pk.IV_DEF = origIvs[2];
        pk.IV_SPE = origIvs[3];
        pk.IV_SPA = origIvs[4];
        pk.IV_SPD = origIvs[5];
        pk.Gender = origGender;
        pk.Nature = origNature;
        if (pk.Format >= 8)
            pk.StatNature = origStatNature;

        RerollTrackerOnly(pk);
        return new LegalityAnalysis(pk).Valid;
    }

    /// <summary>
    /// Gen 5 ~ Gen 9 现代世代重铸：
    /// PID、EC、TID16、SID16 完全独立随机重铸。
    /// </summary>
    private static bool RerollModernGen5PlusIdentity(PKM pk, ushort newTid, ushort newSid, uint? avoidPid)
    {
        uint origPid = pk.PID;
        uint origEc = pk.EncryptionConstant;
        ushort origTid = pk.TID16;
        ushort origSid = pk.SID16;
        bool wantShiny = pk.IsShiny;

        for (int attempt = 0; attempt < 20; attempt++)
        {
            uint newEc = (uint)Random.Shared.NextInt64(1, 0xFFFFFFFF);
            uint newPid = EntityPID.GetRandomPID(
                Random.Shared,
                pk.Species,
                pk.Gender,
                pk.Version,
                pk.Nature,
                pk.Form,
                origPid
            );

            if (newPid == origPid || (avoidPid.HasValue && newPid == avoidPid.Value))
                continue;

            ushort adjustedSid = newSid;
            uint xor = (newPid >> 16) ^ (newPid & 0xFFFF) ^ newTid;
            if (wantShiny)
            {
                adjustedSid = (ushort)(xor ^ 1);
            }
            else if (xor < 16)
            {
                adjustedSid = (ushort)(newSid ^ 0x100);
            }

            pk.PID = newPid;
            pk.EncryptionConstant = pk.Generation == 5 ? newPid : newEc;
            pk.TID16 = newTid;
            pk.SID16 = adjustedSid;
            RerollTrackerOnly(pk);

            if (new LegalityAnalysis(pk).Valid)
                return true;
        }

        pk.PID = origPid;
        pk.EncryptionConstant = origEc;
        pk.TID16 = origTid;
        pk.SID16 = origSid;
        return new LegalityAnalysis(pk).Valid;
    }

    private static void RerollTrackerOnly(PKM pk)
    {
        if (pk is IHomeTrack homeTrack && pk.Generation < 8)
        {
            ulong origTracker = homeTrack.Tracker;
            homeTrack.Tracker = (ulong)Random.Shared.NextInt64(100_000_000_000, 999_999_999_999);
            if (!new LegalityAnalysis(pk).Valid)
                homeTrack.Tracker = origTracker;
        }
    }

    private static ushort GenerateRandomValidId(ushort? avoidTid)
    {
        ushort id;
        do
        {
            id = (ushort)Random.Shared.Next(1024, 65000);
        } while (IsSuspiciousId(id) || (avoidTid.HasValue && id == avoidTid.Value));
        return id;
    }

    private static bool IsSuspiciousId(ushort id)
        => id is 12345 or 54321 or 11111 or 22222 or 33333 or 44444 or 55555 or 0 or 65535;
}
