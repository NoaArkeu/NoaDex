using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace PkGenerator.Engine;

/// <summary>
/// 剑盾局域网交换相关配置。全部走环境变量带默认值，换机/改名不需要改代码。
/// </summary>
public sealed class SwshConfig
{
    /// <summary>swsh-lan 控制面主机名（与 pkhex-web 共用网络命名空间，默认回环）。</summary>
    public string Host { get; }

    /// <summary>swsh-lan 控制面端口。</summary>
    public int Port { get; }

    /// <summary>.pk8 导出目录（同时也是待交换队列的来源目录）。</summary>
    public string ExportDir { get; }

    /// <summary>游戏中显示的玩家名默认值。</summary>
    public string DefaultPlayer { get; }

    public SwshConfig()
    {
        Host = Read("SWSH_SERVICE_HOST", "127.0.0.1");
        Port = ReadInt("SWSH_SERVICE_PORT", 8099);
        ExportDir = Read("PK_EXPORT_DIR", "/app/exports");
        DefaultPlayer = Read("SWSH_PLAYER_NAME", "PKHEX-ALM");
    }

    static string Read(string key, string fallback)
    {
        string? value = Environment.GetEnvironmentVariable(key);
        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    static int ReadInt(string key, int fallback)
    {
        string? value = Environment.GetEnvironmentVariable(key);
        return int.TryParse(value, out int parsed) && parsed > 0 && parsed < 65536 ? parsed : fallback;
    }
}

/// <summary>一次局域网 IP 探测的结果。</summary>
public sealed record SwshIpResult(string Ip, string Iface, string Source);

/// <summary>
/// 局域网 IPv4 自动探测。优先取默认路由所在网卡（即系统首选出口），
/// 并主动避开 docker / veth / tailscale / wg / tun 等虚拟网卡。
/// 只用 .NET 自带 API 与 /proc，不依赖 ip / ifconfig 等外部命令。
/// </summary>
public static class SwshNetwork
{
    // 名字里带这些关键字的网卡一律视为虚拟/容器/VPN 网卡
    static readonly string[] VirtualNicHints =
    {
        "docker", "veth", "br-", "virbr", "cni", "flannel", "cali", "kube",
        "tailscale", "zerotier", "wg", "tun", "tap", "ppp", "vbox", "vmnet",
        "utun", "lxc", "lxd", "podman", "vxlan", "dummy", "bridge",
    };

    /// <summary>只接受私有局域网 IPv4：192.168/16、10/8、172.16-31/12。</summary>
    public static bool IsPrivateLanIpv4(string? ip)
    {
        if (!IPAddress.TryParse(ip ?? "", out var addr)) return false;
        if (addr.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = addr.GetAddressBytes();
        if (b[0] == 192 && b[1] == 168) return true;
        if (b[0] == 10) return true;
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
        return false;
    }

    public static bool IsVirtualNic(string? name)
    {
        if (string.IsNullOrEmpty(name)) return true;
        string lower = name.ToLowerInvariant();
        if (lower == "lo") return true;
        foreach (var hint in VirtualNicHints)
            if (lower.StartsWith(hint, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>.pk8 文件名白名单：只允许导出目录内的直接子文件。</summary>
    public static bool IsSafePk8Name(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (name != Path.GetFileName(name)) return false;
        if (name.StartsWith('.')) return false;
        if (!name.EndsWith(".pk8", StringComparison.OrdinalIgnoreCase)) return false;
        return name.IndexOfAny(new[] { '/', '\\', ':', '\0' }) < 0;
    }

    /// <summary>探测本机当前活跃的私有局域网 IPv4。</summary>
    public static SwshIpResult DetectLanIpv4()
    {
        var byIface = new Dictionary<string, string>(StringComparer.Ordinal);
        var defaultRoutes = new List<(string Iface, int Metric)>();

        // 1) /proc/net/route：默认路由（dest=0）的 metric 与出口网卡
        try
        {
            if (File.Exists("/proc/net/route"))
            {
                foreach (var raw in File.ReadLines("/proc/net/route").Skip(1))
                {
                    var parts = raw.Split('\t', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 8) continue;
                    if (!uint.TryParse(parts[1], System.Globalization.NumberStyles.HexNumber, null, out uint dest)) continue;
                    if (!uint.TryParse(parts[3], System.Globalization.NumberStyles.HexNumber, null, out uint flags)) continue;
                    if (dest != 0 || (flags & 0x2) == 0) continue;   // 只关心 RTF_GATEWAY 的默认路由
                    int metric = int.TryParse(parts[6], out int m) ? m : 0;
                    defaultRoutes.Add((parts[0], metric));
                }
            }
        }
        catch { /* /proc 不可读时静默退化 */ }

        // 2) 扫描网卡地址（容器内同样可用，因为共用宿主网络命名空间）
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string ip = ua.Address.ToString();
                    if (!IsPrivateLanIpv4(ip)) continue;
                    if (!byIface.ContainsKey(nic.Name)) byIface[nic.Name] = ip;
                }
            }
        }
        catch { /* 忽略 */ }

        if (byIface.Count == 0) return new SwshIpResult("", "", "none");

        // 3) 默认路由出口优先，且不能是虚拟网卡
        var primary = defaultRoutes
            .Where(r => byIface.ContainsKey(r.Iface) && !IsVirtualNic(r.Iface))
            .OrderBy(r => r.Metric)
            .FirstOrDefault();
        if (primary.Iface != null)
            return new SwshIpResult(byIface[primary.Iface], primary.Iface, "default-route");

        // 4) 退化：第一个物理网卡（以太网优先于无线，便于优先走有线）
        var physical = byIface
            .Where(kv => !IsVirtualNic(kv.Key))
            .OrderBy(kv => kv.Key.StartsWith("eth", StringComparison.Ordinal) || kv.Key.StartsWith("en", StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .ToList();
        if (physical.Count > 0)
            return new SwshIpResult(physical[0].Value, physical[0].Key, "physical-nic");

        // 5) 只剩虚拟网卡（例如只有 tailscale），最后兜底
        var any = byIface.First();
        return new SwshIpResult(any.Value, any.Key, "fallback");
    }

    /// <summary>列出所有私有局域网 IPv4 候选，供前端下拉选择。</summary>
    public static List<object> ListCandidates()
    {
        var list = new List<object>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    string ip = ua.Address.ToString();
                    if (!IsPrivateLanIpv4(ip)) continue;
                    list.Add(new
                    {
                        iface = nic.Name,
                        ip,
                        up = nic.OperationalStatus == OperationalStatus.Up,
                        virtualNic = IsVirtualNic(nic.Name),
                    });
                }
            }
        }
        catch { /* 忽略 */ }
        return list;
    }
}
