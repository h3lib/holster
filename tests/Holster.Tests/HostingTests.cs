namespace Holster.Tests;

public sealed class HostingTests
{
    const string Game = @"C:\V\venture-runtime.exe";

    static bool Allows(params string[] rules) => Hosting.Allows(rules.Select(r => "v2.30|" + r + "|Name=x|"), Game, 7777);

    [Fact]
    public void Firewall_rules_are_read_as_windows_means_them()
    {
        Assert.False(Allows());
        Assert.True(Allows("Action=Allow|Active=TRUE|Dir=In|Protocol=17|LPort2_10=7777-7778"));
        Assert.True(Allows(@"Action=Allow|Active=TRUE|Dir=In|Protocol=17|App=c:\v\Venture-Runtime.exe"));
        Assert.True(Allows("Action=Allow|Active=TRUE|Dir=In|Protocol=17|LPort=80|LPort=7777"));
        Assert.False(Allows("Action=Allow|Active=FALSE|Dir=In|Protocol=17|LPort=7777"));
        Assert.False(Allows("Action=Allow|Active=TRUE|Dir=Out|Protocol=17|LPort=7777"));
        Assert.False(Allows("Action=Allow|Active=TRUE|Dir=In|Protocol=6|LPort=7777"));
        Assert.False(Allows(@"Action=Allow|Active=TRUE|Dir=In|Protocol=17|App=C:\other.exe"));
        Assert.False(Allows("Action=Allow|Active=TRUE|Dir=In|Protocol=17|LPort=7777|RA4=LocalSubnet"));
        Assert.False(Allows("Action=Allow|Active=TRUE|Dir=In|Profile=Domain|Profile=Private|LA6=fd7a::1"));   // Tailscale's own
        Assert.False(Allows("Action=Allow|Active=TRUE|Dir=In|Protocol=17|Profile=Private|LPort=7777"));
        Assert.True(Allows("Action=Allow|Active=TRUE|Dir=In|Protocol=17|Profile=Private|Profile=Public|LPort=7777"));
        // A block wins, whatever the order.
        Assert.False(Allows(@"Action=Block|Active=TRUE|Dir=In|Protocol=17|App=C:\V\venture-runtime.exe", "Action=Allow|Active=TRUE|Dir=In|Protocol=17|LPort=7777"));
    }

    [Theory]
    [InlineData("100.64.0.1", "100.64.0.1", null)]
    [InlineData(" 100.64.0.1:7800\n", "100.64.0.1", 7800)]
    [InlineData("26.118", null, null)]
    [InlineData("100.64.0.300", null, null)]
    [InlineData("100.64.0.1:0", null, null)]
    [InlineData("H3-7KQ2-M9TX", null, null)]
    [InlineData("friend.example", null, null)]
    public void Addresses_are_read(string text, string? address, int? port) =>
        Assert.Equal(address == null ? null : (address, port), Hosting.Parse(text));

    [Fact]
    public void Adapters_that_lead_nowhere_are_left_out()
    {
        Assert.Equal("For friends in your Tailscale network", Hosting.Reach("Tailscale Tailscale Tunnel", false));
        Assert.Equal("For players on your home network", Hosting.Reach("Ethernet Intel", true));
        Assert.Null(Hosting.Reach("vEthernet Hyper-V Virtual Ethernet Adapter", false));
    }

    [Fact]
    public void The_last_line_of_the_log_counts()
    {
        Assert.Null(H3mp2Log.Parse("nothing"));
        var log = "I [H3MP2] статус: подключён, я=0, игроков 2, пинг 0 мс\nI [H3MP2]     игрок 1 «Ann»: голова (0)\n";
        var now = H3mp2Log.Parse(log)!;
        Assert.Equal((true, 2, "Ann"), (now.Connected, now.Players, string.Join(",", now.Others)));
        now = H3mp2Log.Parse(log + "I [H3MP2] статус: не в сессии, сцена «x»\n")!;
        Assert.False(now.Connected);
        Assert.Empty(now.Others);
        Assert.False(H3mp2Log.Parse("I [H3MP2] статус: подключаюсь, я=65535, игроков 1, пинг 0 мс")!.Connected);
    }

    [Fact]
    public void A_pinned_copy_is_started_by_its_folder()
    {
        using var pc = new FakePc();
        var folder = pc.AddGame("200609-1", "20261221A", loader: true);
        Assert.Equal("com.rustltd.h3vr2", Venture.LaunchName(folder));
        File.WriteAllText(Path.Combine(folder, "plan.json"), """{ "pinned": true }""");
        Assert.Equal("com.rustltd.h3vr2@200609-1", Venture.LaunchName(folder));
    }

    [Fact]
    public void A_start_that_Venture_gives_up_is_told()
    {
        static System.Diagnostics.ProcessStartInfo Ends(int code) => new("cmd.exe", $"/d /c exit {code}") { CreateNoWindow = true };
        Venture.Launch(Ends(0));
        Assert.Contains("from Venture itself", Assert.Throws<ModException>(() => Venture.Launch(Ends(1))).Message);
    }
}
