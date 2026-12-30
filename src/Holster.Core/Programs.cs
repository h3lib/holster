using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Holster;

/// <summary>Starts programs that don't belong to Holster, and ends the game.</summary>
public static class Programs
{
    /// <summary>
    /// Starts a program as if Windows' own shell did. As a child of Holster it would end together with it, such as with End task in Task Manager.
    /// </summary>
    /// <param name="wait">How long to wait for its end, in milliseconds.</param>
    /// <returns>Its exit code, or null if it still runs.</returns>
    public static int? Start(string program, IEnumerable<string> arguments, string folder, int wait = 0, bool hidden = false)
    {
        var line = string.Join(' ', arguments.Prepend(program).Select(Quoted));
        nint shell = 0, list = 0, parent = 0;
        try
        {
            if (GetWindowThreadProcessId(GetShellWindow(), out var id) != 0) shell = OpenProcess(CreateBelow, false, id);
            if (shell != 0)
            {
                nint size = 0;
                InitializeProcThreadAttributeList(0, 1, 0, ref size);
                list = Marshal.AllocHGlobal(size);
                parent = Marshal.AllocHGlobal(nint.Size);
                Marshal.WriteIntPtr(parent, shell);
                if (!InitializeProcThreadAttributeList(list, 1, 0, ref size)) list = Free(list);
                else if (!UpdateProcThreadAttribute(list, 0, ParentProcess, parent, nint.Size, 0, 0)) { DeleteProcThreadAttributeList(list); list = Free(list); }
            }
            // Without a shell, or if it doesn't let us, an ordinary child is better than nothing.
            if ((list == 0 || !Create(line, folder, list, hidden, out var started)) && !Create(line, folder, 0, hidden, out started))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            CloseHandle(started.Thread);
            try { return wait > 0 && WaitForSingleObject(started.Process, (uint)wait) == 0 && GetExitCodeProcess(started.Process, out var code) ? code : null; }
            finally { CloseHandle(started.Process); }
        }
        finally
        {
            if (list != 0) { DeleteProcThreadAttributeList(list); Free(list); }
            Free(parent);
            if (shell != 0) CloseHandle(shell);
        }
    }

    static bool Create(string line, string folder, nint list, bool hidden, out ProcessInfo started)
    {
        var info = new StartupInfo { Length = Marshal.SizeOf<StartupInfo>(), Attributes = list };
        if (list == 0) info.Length -= nint.Size;
        // Windows writes into the line.
        return CreateProcess(null, (line + '\0').ToCharArray(), 0, 0, false, (list == 0 ? 0 : HasAttributes) | (hidden ? NoWindow : 0), 0, folder, ref info, out started);
    }

    static nint Free(nint memory) { Marshal.FreeHGlobal(memory); return 0; }

    static string Quoted(string argument) => argument.Contains('"') || argument.EndsWith('\\') ? throw new ArgumentException("It can't be passed on: " + argument) : argument.Contains(' ') || argument == "" ? $"\"{argument}\"" : argument;

    /// <summary>Ends the game if it runs, and waits until it is gone. Its window has nothing that could be asked to close.</summary>
    public static void QuitGame()
    {
        var games = Process.GetProcessesByName("venture-runtime").Where(IsOurs).Concat(Process.GetProcessesByName("RETUBED").Where(Retubed.IsGame)).ToList();
        if (games.Count == 0) throw new ModException("Holster can’t tell which program is H3VR2. Quit it in the headset.");
        try
        {
            End(games);
            var until = Stopwatch.StartNew();
            foreach (var p in games)
                if (!p.WaitForExit(Math.Max(0, 10_000 - (int)until.ElapsedMilliseconds))) throw new ModException("H3VR2 didn’t close. Try again, or end it in Task Manager.");
        }
        finally { games.ForEach(p => p.Dispose()); }
    }

    internal static void End(IEnumerable<Process> games)
    {
        foreach (var p in games)
            try { p.Kill(); }
            catch (InvalidOperationException) { }   // it was gone already
            catch (Win32Exception e) { throw new ModException($"Windows doesn’t let Holster close H3VR2: {e.Message}", e); }
    }

    /// <summary>Venture runs other games with the same program.</summary>
    static bool IsOurs(Process p) => CommandLine(p)?.Contains(ModFolder.Package, StringComparison.OrdinalIgnoreCase) == true;

    internal static string? CommandLine(Process p)
    {
        const int Room = 1 << 16;
        var to = Marshal.AllocHGlobal(Room);
        try
        {
            // A UNICODE_STRING: its length in bytes, then where the text is.
            if (NtQueryInformationProcess(p.Handle, 60, to, Room, out _) != 0) return null;
            return Marshal.PtrToStringUni(Marshal.ReadIntPtr(to, nint.Size), (ushort)Marshal.ReadInt16(to) / 2);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException) { return null; }
        finally { Marshal.FreeHGlobal(to); }
    }

    const uint CreateBelow = 0x80, HasAttributes = 0x80000, NoWindow = 0x8000000;
    const nint ParentProcess = 0x20000;

    [StructLayout(LayoutKind.Sequential)]
    struct StartupInfo
    {
        public int Length; public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, CharsX, CharsY, Fill, Flags; public short Show, More;
        public nint MoreData, Input, Output, Error, Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo { public nint Process, Thread; public int Id, ThreadId; }

    [DllImport("kernel32", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(string? program, char[] line, nint a, nint b, bool inherit, uint flags, nint environment, string folder, ref StartupInfo info, out ProcessInfo started);
    [DllImport("kernel32", SetLastError = true)] static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);
    [DllImport("kernel32", SetLastError = true)] static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint what, nint value, nint size, nint a, nint b);
    [DllImport("kernel32")] static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport("kernel32")] static extern nint OpenProcess(uint access, bool inherit, uint id);
    [DllImport("kernel32")] static extern bool CloseHandle(nint handle);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("kernel32")] static extern bool GetExitCodeProcess(nint process, out int code);
    [DllImport("user32")] static extern nint GetShellWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint window, out uint id);
    [DllImport("ntdll")] static extern int NtQueryInformationProcess(nint process, int what, nint to, int room, out int needed);
}
