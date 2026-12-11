using System.Text.Json;
using PKHeX.Core;

namespace PkGenerator.Engine;

/// <summary>Upgrade an existing active vault without deleting its original files.</summary>
public static class Gen9StorageMigration
{
    public static void Run(string directory)
    {
        if (!Directory.Exists(directory)) return;
        string backup = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(directory))!,
            "tracker-backup", HomeTrackerPolicy.Revision, Path.GetFileName(directory));
        var changed = new List<object>();
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                     .Where(IsGen9File))
        {
            byte[] bytes = File.ReadAllBytes(file);
            var pk = EntityFormat.GetFromBytes(bytes) ?? throw new InvalidDataException("无法读取九代库文件：" + file);
            if (pk.Format < 9) throw new InvalidDataException("九代库文件的真实格式不符：" + file);
            bool hadTracker = !HomeTrackerPolicy.HasZeroTracker(pk);
            bool allowed = HomeTrackerPolicy.TryNormalizeStoredFile(pk);
            if (!hadTracker && allowed) continue;
            Directory.CreateDirectory(backup);
            string index = Path.Combine(directory, "vault_index.json");
            string savedIndex = Path.Combine(backup, "vault_index.json");
            if (File.Exists(index) && !File.Exists(savedIndex)) File.Copy(index, savedIndex);
            string original = Path.Combine(backup, Path.GetFileName(file));
            // A revision may be retried: never overwrite the preserved original.
            if (!File.Exists(original)) File.Copy(file, original);
            if (allowed)
            {
                pk.RefreshChecksum();
                var raw = new byte[pk.SIZE_PARTY]; pk.WriteDecryptedDataParty(raw);
                File.WriteAllBytes(file + ".tmp", raw);
                File.Move(file + ".tmp", file, true);
            }
            else File.Delete(file); // Byte-for-byte original is safely retained above.
            changed.Add(new { file = Path.GetFileName(file), action = allowed ? "tracker-zero" : "quarantined", backup = original });
        }
        if (changed.Count > 0)
            File.WriteAllText(Path.Combine(backup, "migration.json"),
                JsonSerializer.Serialize(changed, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static bool IsGen9File(string file) => new[] { ".pk9", ".pa9", ".pk9.bin", ".pa9.bin" }
        .Any(ext => file.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
}
