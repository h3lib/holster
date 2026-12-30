using System.Diagnostics;

namespace Holster.Tests;

public sealed class ProgramsTests
{
    public static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    /// <summary>Starts a program that waits, and finds it by a mark in its command line.</summary>
    static Process StartWaiting(string mark)
    {
        Programs.Start(Cmd, ["/d", "/k", "rem", mark], Path.GetTempPath(), hidden: true);
        return Process.GetProcessesByName("cmd").Single(p => Programs.CommandLine(p)?.Contains(mark) == true);
    }

    static int ParentOf(Process p)
    {
        using var ask = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -Command \"(Get-CimInstance Win32_Process -Filter 'ProcessId={p.Id}').ParentProcessId\"")
            { RedirectStandardOutput = true, CreateNoWindow = true })!;
        return int.Parse(ask.StandardOutput.ReadToEnd());
    }

    [Fact]
    public void A_started_program_is_no_child_of_Holster_and_can_be_ended()
    {
        using var p = StartWaiting("holster-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Only where there is a desktop.
            if (Process.GetProcessesByName("explorer").Length > 0) Assert.NotEqual(Environment.ProcessId, ParentOf(p));
            Assert.False(p.HasExited);
            Programs.End([p]);
            Assert.True(p.WaitForExit(5000));
            Programs.End([p]);
        }
        finally { if (!p.HasExited) p.Kill(); }
    }

    [Fact]
    public void Arguments_and_the_exit_code_get_through()
    {
        Assert.Equal(7, Programs.Start(Cmd, ["/d", "/c", "exit", "7"], Path.GetTempPath(), 5000, hidden: true));
        Assert.Throws<System.ComponentModel.Win32Exception>(() => Programs.Start(@"C:\not\here.exe", [], Path.GetTempPath()));
    }

    [Fact]
    public void Each_step_of_an_installation_is_told()
    {
        using var pc = new FakePc();
        var steps = new List<Step>();
        ModPackage Big(string version) => pc.Mod("big", version, new string('x', 9 << 20));
        pc.Store.Install(Big("1.0.0"));
        Steps.Listener = steps.Add;
        pc.Store.Install(Big("1.1.0"));
        pc.Store.Undo();
        var before = steps.Count;
        pc.Store.SetOn("big", false);
        pc.Store.SetOn("big", true);
        Assert.Equal(["Moving it out of the game", "Moving it back into the game"], steps.Skip(before).Select(s => s.What).Where(w => w.StartsWith("Moving") || w.StartsWith("Copying")).Distinct());
        Steps.Listener = null;
        steps.RemoveRange(before, steps.Count - before);
        var said = steps.Select(s => s.What).Distinct().ToList();
        foreach (var what in new[] { "Unpacking libbig.so", "Keeping the old files for undo", "Copying into the game", "Saving BIG 1.1.0 to go back to", "Putting the old files back" })
        {
            Assert.Contains(what, said);
            var parts = steps.Where(s => s.What == what).Select(s => s.Part!.Value).ToList();
            Assert.Equal(parts.Order(), parts);
            Assert.Equal(1, parts[^1], 3);
        }
    }
}
