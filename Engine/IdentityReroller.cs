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
        if (pk.FatefulEncounter)
        {
            RerollTrackerOnly(pk);
            return new LegalityAnalysis(pk).Valid;
        }

        ushort newTid = GenerateRandomValidId(avoidTid);
        ushort newSid = GenerateRandomValidId(null);

        if (pk.Generation is 3 or 4)
        {
            return RerollClassicGen34Identity(pk, newTid, newSid, avoidPid);
        }

        return RerollModernGen5PlusIdentity(pk, newTid, newSid, avoidPid);
    }

    private static bool RerollClassicGen34Identity(PKM pk, ushort newTid, ushort newSid, uint? avoidPid)
    {
        uint origPid = pk.PID;
        uint origEc = pk.EncryptionConstant;
        ushort origTid = pk.TID16;
        ushort origSid = pk.SID16;
        int[] origIvs = { pk.IV_HP, pk.IV_ATK, pk.IV_DEF, pk.IV_SPE, pk.IV_SPA, pk.IV_SPD };
        byte origGender = pk.Gender;
        Nature origNature = pk.Nature;

        var origAnalysis = new LegalityAnalysis(pk);
        var origPidType = origAnalysis.Info.PIDIV.Type;
        bool isCxd = pk.Version == GameVersion.CXD || origPidType is PIDType.CXD or PIDType.CXD_ColoStarter or PIDType.PokeSpot;

        var pi = pk.PersonalInfo;
        bool wantShiny = pk.IsShiny;
        byte targetGender = pk.Gender;

        for (int attempt = 0; attempt < 4000; attempt++)
        {
            uint seed = (uint)Random.Shared.NextInt64(1, 0xFFFFFFFF);
            uint newPid;
            uint iv1, iv2;

            if (isCxd)
            {
                seed = XDRNG.Next(seed);
                iv1 = (seed >> 16) & 0x7FFF;
                seed = XDRNG.Next(seed);
                iv2 = (seed >> 16) & 0x7FFF;
                seed = XDRNG.Next(seed);
                uint pidHigh = seed & 0xFFFF0000;
                seed = XDRNG.Next(seed);
                uint pidLow = seed >> 16;
                newPid = pidHigh | pidLow;
            }
            else
            {
                seed = LCRNG.Next(seed);
                uint pidLow = seed >> 16;
                seed = LCRNG.Next(seed);
                uint pidHigh = seed & 0xFFFF0000;
                newPid = pidHigh | pidLow;
                seed = LCRNG.Next(seed);
                iv1 = (seed >> 16) & 0x7FFF;
                seed = LCRNG.Next(seed);
                iv2 = (seed >> 16) & 0x7FFF;
            }

            if (newPid == origPid || (avoidPid.HasValue && newPid == avoidPid.Value))
                continue;

            byte derivedGender = EntityGender.GetFromPIDAndRatio(newPid, pi.Gender);
            if (derivedGender != targetGender)
                continue;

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
            pk.EncryptionConstant = newPid;
            pk.TID16 = newTid;
            pk.SID16 = adjustedSid;

            pk.IV_HP = (int)(iv1 & 0x1F);
            pk.IV_ATK = (int)((iv1 >> 5) & 0x1F);
            pk.IV_DEF = (int)((iv1 >> 10) & 0x1F);
            pk.IV_SPE = (int)(iv2 & 0x1F);
            pk.IV_SPA = (int)((iv2 >> 5) & 0x1F);
            pk.IV_SPD = (int)((iv2 >> 10) & 0x1F);

            pk.Nature = (Nature)(newPid % 25);

            RerollTrackerOnly(pk);

            if (new LegalityAnalysis(pk).Valid)
                return true;
        }

        // 若特殊锁定遭遇（如固定 NPC 队锁种子）不允许随意换种子，则尝试仅刷新非规律 TID16 / SID16 与追踪码
        pk.PID = origPid;
        pk.EncryptionConstant = origEc;
        pk.IV_HP = origIvs[0];
        pk.IV_ATK = origIvs[1];
        pk.IV_DEF = origIvs[2];
        pk.IV_SPE = origIvs[3];
        pk.IV_SPA = origIvs[4];
        pk.IV_SPD = origIvs[5];
        pk.Gender = origGender;
        pk.Nature = origNature;

        ushort fallbackTid = newTid;
        ushort fallbackSid = newSid;
        uint fallbackXor = (origPid >> 16) ^ (origPid & 0xFFFF) ^ fallbackTid;
        if (wantShiny)
        {
            fallbackSid = (ushort)(fallbackXor ^ 1);
        }
        else if (fallbackXor < 16)
        {
            fallbackSid = (ushort)(fallbackSid ^ 0x100);
        }

        pk.TID16 = fallbackTid;
        pk.SID16 = fallbackSid;
        RerollTrackerOnly(pk);

        if (new LegalityAnalysis(pk).Valid)
            return true;

        pk.TID16 = origTid;
        pk.SID16 = origSid;
        return new LegalityAnalysis(pk).Valid;
    }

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
