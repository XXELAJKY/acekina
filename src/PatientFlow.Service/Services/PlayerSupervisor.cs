using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PatientFlow.Service.Services;

/// <summary>
/// Stráži prehrávač. Windows služba beží v izolovanej relácii 0 a nevidí obrazovku, preto prehrávač
/// beží v relácii prihláseného používateľa (autoštart pri prihlásení). Ak prehrávač 90 s neposlal heartbeat
/// a niekto je prihlásený na konzole, služba ho spustí znova v jeho relácii (CreateProcessAsUser).
/// </summary>
public sealed class PlayerSupervisor(AppState state, ILogger<PlayerSupervisor> log) : BackgroundService
{
    private DateTimeOffset _lastLaunch = DateTimeOffset.MinValue;

    /// <summary>Inštalátor dáva službu do {app}\service a prehrávač do {app}\player.</summary>
    public static string PlayerPath
    {
        get
        {
            var sameDir = Path.Combine(AppContext.BaseDirectory, "PatientFlow.Player.exe");
            return File.Exists(sameDir) ? sameDir : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "player", "PatientFlow.Player.exe"));
        }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows() || !Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService())
        {
            log.LogInformation("Stráženie prehrávača je vypnuté (nebeží ako Windows služba).");
            return;
        }
        // počkať, kým sa prehrávač spustí sám z autoštartu
        await Task.Delay(TimeSpan.FromSeconds(60), ct);
        while (!ct.IsCancellationRequested)
        {
            try { Check(); }
            catch (Exception ex) { log.LogWarning("Kontrola prehrávača zlyhala: {Msg}", ex.Message); }
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }
    }

    [SupportedOSPlatform("windows")]
    private void Check()
    {
        var now = state.Time.GetUtcNow();
        var stale = state.Settings.Displays.Any(d =>
            !state.Players.TryGetValue(d.Id, out var p) || now - p.LastSeen > TimeSpan.FromSeconds(90));
        if (!stale || now - _lastLaunch < TimeSpan.FromMinutes(2) || !File.Exists(PlayerPath)) return;

        var session = Native.WTSGetActiveConsoleSessionId();
        if (session == 0xFFFFFFFF) return; // nikto nie je prihlásený
        _lastLaunch = now;
        var pid = LaunchInSession(session, $"\"{PlayerPath}\" --from-service");
        state.LogEvent("player", "warning", $"Prehrávač neodpovedal, spustený znova (PID {pid}).");
        log.LogWarning("Prehrávač neodpovedal, spustený znova v relácii {Session} (PID {Pid})", session, pid);
    }

    [SupportedOSPlatform("windows")]
    private static int LaunchInSession(uint session, string commandLine)
    {
        if (!Native.WTSQueryUserToken(session, out var userToken)) throw new Win32Exception(Marshal.GetLastWin32Error());
        IntPtr primary = IntPtr.Zero, env = IntPtr.Zero;
        try
        {
            if (!Native.DuplicateTokenEx(userToken, 0x02000000 /*MAXIMUM_ALLOWED*/, IntPtr.Zero, 2 /*SecurityImpersonation*/, 1 /*TokenPrimary*/, out primary))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Native.CreateEnvironmentBlock(out env, primary, false);
            var si = new Native.STARTUPINFO { cb = Marshal.SizeOf<Native.STARTUPINFO>(), lpDesktop = @"winsta0\default" };
            const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
            if (!Native.CreateProcessAsUser(primary, null, commandLine, IntPtr.Zero, IntPtr.Zero, false, CREATE_UNICODE_ENVIRONMENT,
                    env, Path.GetDirectoryName(PlayerPath), ref si, out var pi))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            Native.CloseHandle(pi.hThread);
            Native.CloseHandle(pi.hProcess);
            return pi.dwProcessId;
        }
        finally
        {
            if (env != IntPtr.Zero) Native.DestroyEnvironmentBlock(env);
            if (primary != IntPtr.Zero) Native.CloseHandle(primary);
            Native.CloseHandle(userToken);
        }
    }

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb; public string? lpReserved; public string? lpDesktop; public string? lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [DllImport("kernel32.dll")] public static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("wtsapi32.dll", SetLastError = true)] public static extern bool WTSQueryUserToken(uint sessionId, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attrs, int level, int type, out IntPtr newToken);
        [DllImport("userenv.dll", SetLastError = true)] public static extern bool CreateEnvironmentBlock(out IntPtr env, IntPtr token, bool inherit);
        [DllImport("userenv.dll", SetLastError = true)] public static extern bool DestroyEnvironmentBlock(IntPtr env);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool CreateProcessAsUser(IntPtr token, string? app, string cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags,
            IntPtr env, string? dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool CloseHandle(IntPtr h);
    }
}
