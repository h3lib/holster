using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Win32;

namespace Holster;

/// <summary>An address of this PC that friends can type.</summary>
/// <param name="Reach">Who can use it.</param>
public sealed record OwnAddress(string Address, string Reach);

/// <summary>What a game on this PC needs so that others can join it: an address, an open port, and Windows letting them in.</summary>
public static class Hosting
{
    const string Rules = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";
    public const string RuleName = "H3VR2 multiplayer (Holster)";

    /// <summary>Virtual networks first: they work from anywhere, and without touching the router.</summary>
    public static IReadOnlyList<OwnAddress> Addresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
        .SelectMany(n => n.GetIPProperties() is var p ? p.UnicastAddresses.Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
            .Select(a => (a.Address, Reach: Reach($"{n.Name} {n.Description}", p.GatewayAddresses.Count > 0))) : [])
        .Where(a => a.Reach != null).OrderBy(a => a.Reach == SameNetwork)
        .Select(a => new OwnAddress(a.Address.ToString(), a.Reach!)).ToList();

    const string SameNetwork = "For players on your home network";

    /// <summary>Null for one that leads nowhere, such as that of a virtual machine.</summary>
    internal static string? Reach(string adapter, bool hasGateway)
    {
        foreach (var vpn in new[] { "Tailscale", "ZeroTier", "Radmin", "Hamachi" })
            if (adapter.Contains(vpn, StringComparison.OrdinalIgnoreCase)) return $"For friends in your {vpn} network";
        return hasGateway ? SameNetwork : null;
    }

    public static bool PortIsOpen(int port) => IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(l => l.Port == port);

    /// <summary>Whether Windows lets others reach this program at this port. Null if the rules can't be read.</summary>
    public static bool? FirewallAllows(string program, int port)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(Rules);
            return key == null ? null : Allows(Values(key), program, port);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static IEnumerable<string> Values(RegistryKey key)
    {
        foreach (var name in key.GetValueNames())
            if (key.GetValue(name) is string rule) yield return rule;
    }

    static readonly string[] General = ["Action", "Active", "Dir", "Protocol", "LPort", "LPort2_10", "App", "Profile", "Name", "Desc", "EmbedCtxt", "Edge", "Defer"];

    /// <param name="rules">As Windows keeps them: v2.30|Action=Allow|Active=TRUE|Dir=In|Protocol=17|LPort=7777|App=C:\...|Name=...|</param>
    internal static bool Allows(IEnumerable<string> rules, string program, int port)
    {
        var allowed = false;
        foreach (var rule in rules)
        {
            var parts = rule.Split('|').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToLookup(p => p[0], p => p[1], StringComparer.OrdinalIgnoreCase);
            bool Is(string key, string value) => parts[key].Contains(value, StringComparer.OrdinalIgnoreCase);
            if (!Is("Active", "TRUE") || !Is("Dir", "In") || parts["Protocol"].Any() && !Is("Protocol", "17")) continue;
            if (parts["App"].Any(a => !Environment.ExpandEnvironmentVariables(a).Equals(program, StringComparison.OrdinalIgnoreCase))) continue;
            var ports = parts["LPort"].Concat(parts["LPort2_10"]).ToList();
            if (ports.Count > 0 && !ports.Any(p => Covers(p, port))) continue;
            // Anything else in it, such as an address or a service, makes it a rule for something narrower.
            if (parts.Any(p => !General.Contains(p.Key, StringComparer.OrdinalIgnoreCase))) continue;
            if (Is("Action", "Block")) return false;   // counts more than any permission
            // Without knowing which kind of network this is, only one for both kinds is enough.
            if (!parts["Profile"].Any() || Is("Profile", "Private") && Is("Profile", "Public")) allowed = true;
        }
        return allowed;

        static bool Covers(string ports, int port)
        {
            var ends = ports.Split('-');
            return int.TryParse(ends[0], out var from) && int.TryParse(ends[^1], out var to) && port >= from && port <= to;
        }
    }

    /// <summary>Lets others reach the game at this port. Windows asks the user first. False if they said no.</summary>
    public static async Task<bool> OpenFirewall(string program, int port)
    {
        try
        {
            // The old rule goes first, so that another port replaces it.
            using var netsh = Process.Start(new ProcessStartInfo("cmd.exe",
                $"/d /c \"netsh advfirewall firewall delete rule name=\"{RuleName}\" >nul & netsh advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow protocol=UDP localport={port} program=\"{program}\"\"")
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            if (netsh == null) return false;
            await netsh.WaitForExitAsync();
            return netsh.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>An address as a friend sends it: 100.64.0.1 or 100.64.0.1:7777. H3MP2 looks up no names. Null if it isn't one.</summary>
    public static (string Address, int? Port)? Parse(string text)
    {
        var parts = text.Trim().Split(':');
        int? port = null;
        if (parts.Length == 2)
        {
            if (!int.TryParse(parts[1], out var p) || p is < 1 or > 65535) return null;
            port = p;
        }
        // IPAddress also takes 26.118 for 26.0.0.118.
        return parts.Length <= 2 && parts[0].Count(c => c == '.') == 3 && IPAddress.TryParse(parts[0], out var a) ? (a.ToString(), port) : null;
    }
}
