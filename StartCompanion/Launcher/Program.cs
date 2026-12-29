using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32;
using Mizon.Windows.Features.Music.Suggestions;

return Launcher.Run(args);

internal static class Launcher
{
    internal static int Run(string[] args)
    {
        bool testSuggestion = args is ["--test-suggestion"];
        bool test = testSuggestion || args is ["--test"];
        if (args.Length != 0 && !test)
        {
            Console.Error.WriteLine("Usage: Mizon.Launcher [--test | --test-suggestion]");
            return 2;
        }

        try
        {
            const string windhawkMod = @"HKEY_LOCAL_MACHINE\SOFTWARE\Windhawk\Engine\Mods\mizon-start-companion";
            if (Registry.GetValue(windhawkMod, "Disabled", null) is 0)
                throw new InvalidOperationException("Disable the existing Windhawk mod before running this version.");

            using var instance = new Mutex(false, StartProfileChannel.PublisherName, out var created);
            if (!created) throw new InvalidOperationException("The Start companion launcher is already running.");
            using var profile = new StartProfilePublisher();
            profile.Refresh();

            var (window, thread) = FindStart();
            if (GetProp(window, StartPanelSession.Owner) != 0 ||
                GetProp(window, StartPanelSession.Attached) != 0)
                throw new InvalidOperationException("Start already has a Mizon panel session. Close the previous session before starting another.");

            var module = NativeLibrary.Load(StagePanel());
            var callback = NativeLibrary.GetExport(module, "MizonStartHook");
            var message = RegisterWindowMessage(StartPanelSession.Control);
            if (message == 0) throw HookError("RegisterWindowMessage");
            var hook = SetWindowsHookEx(4, callback, module, thread);
            if (hook == 0) throw HookError("SetWindowsHookEx");

            using var stop = new ManualResetEventSlim();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };
            try
            {
                Send(window, message, 1);
                const string attached = StartPanelSession.Attached;
                for (int i = 0; i < 30 && GetProp(window, attached) == 0; i++)
                    Thread.Sleep(100);
                if (GetProp(window, attached) == 0)
                    throw new InvalidOperationException($"Start did not confirm attachment. Status: 0x{(uint)GetProp(window, "Mizon.StartCompanion.Status.v1"):X8}, HRESULT: 0x{(uint)GetProp(window, "Mizon.StartCompanion.Error.v1"):X8}.");
                Console.WriteLine("Start confirmed attachment of the XAML panel.");
                if (test)
                {
                    Console.WriteLine(GetProp(window, "Mizon.StartCompanion.Acrylic.v1") == 1
                        ? "Phone Link background matched."
                        : "Phone Link background not observed.");
                    Send(window, message, 2);
                    var markup = RemoveProp(window, StartPanelSession.SuggestionMarkupTest);
                    if (markup != 1) throw new InvalidOperationException($"Start suggestion XAML could not load (0x{(uint)markup:X8}).");
                    Console.WriteLine("Start loaded the shared song suggestion XAML.");
                    if (testSuggestion)
                    {
                        using var testLease = new EventWaitHandle(false, EventResetMode.ManualReset, SuggestionLaunch.LauncherLease);
                        WarmSuggestionHost();
                        Send(window, message, 3);
                        for (var attempt = 0; attempt < 220 && GetProp(window, StartPanelSession.SuggestionRequestTest) == 0; attempt++)
                            Thread.Sleep(100);
                        if (RemoveProp(window, StartPanelSession.SuggestionRequestTest) != 1)
                            throw new InvalidOperationException("Start did not display a song from the suggestion host.");
                        Console.WriteLine("Start received a song, populated the card and hid its loading indicator.");
                    }
                    Send(window, message, 0);
                    if (GetProp(window, attached) != 0 || GetProp(window, StartPanelSession.Owner) != 0)
                        throw new InvalidOperationException("The panel did not confirm detach.");
                    Console.WriteLine("Panel detached.");
                    return 0;
                }
                using var suggestionLease = new EventWaitHandle(false, EventResetMode.ManualReset,
                    SuggestionLaunch.LauncherLease);
                var sessionId = Process.GetCurrentProcess().SessionId;
                WarmSuggestionHost();
                var nextHostCheck = Environment.TickCount64 + 3000;
                Console.WriteLine("Press Ctrl+C to detach.");
                while (!stop.Wait(500) && OwnsSession(window))
                {
                    profile.Refresh();
                    var now = Environment.TickCount64;
                    if (now < nextHostCheck) continue;
                    nextHostCheck = now + 3000;
                    if (!IsSuggestionHostRunning(sessionId)) WarmSuggestionHost();
                }
            }
            finally
            {
                try { if (OwnsSession(window)) Send(window, message, 0); }
                finally { UnhookWindowsHookEx(hook); }
            }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    private static bool IsSuggestionHostRunning(int sessionId)
    {
        var processes = Process.GetProcessesByName("Mizon.Suggestions");
        try
        {
            return processes.Any(process => process.SessionId == sessionId && !process.HasExited);
        }
        catch (InvalidOperationException) { return false; }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static void WarmSuggestionHost()
    {
        try
        {
            using var protocol = Registry.ClassesRoot.OpenSubKey("mizon-suggestion");
            if (protocol is null) return;
            using var activation = Process.Start(new ProcessStartInfo(SuggestionLaunch.WarmupUri)
            {
                UseShellExecute = true
            });
        }
        catch (Win32Exception error)
        {
            Console.Error.WriteLine($"Could not warm the song suggestion host: {error.Message}");
        }
    }

    private static string StagePanel()
    {
        const string libraryName = "Mizon.Panel.dll";
        var source = Path.Combine(AppContext.BaseDirectory, "StartPanel");
        if (!Directory.Exists(source)) source = AppContext.BaseDirectory;

        var library = Path.Combine(source, libraryName);
        string[] assets = [Path.Combine("Fonts", "IRANSANS.TTF"),
            Path.Combine("Cursors", "grab.cur"), Path.Combine("Cursors", "grabbing.cur")];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var path in assets.Prepend(libraryName))
        {
            var file = Path.Combine(source, path);
            if (!File.Exists(file) && path != libraryName) continue;
            using var stream = File.OpenRead(file);
            hash.AppendData(SHA256.HashData(stream));
        }
        var version = Convert.ToHexString(hash.GetHashAndReset());

        // Start pins the module until it exits. Keep the build output replaceable.
        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Mizon", "StartCompanion", "PanelCache");
        var directory = Path.Combine(cache, version);
        Directory.CreateDirectory(directory);
        var stagedLibrary = Path.Combine(directory, libraryName);
        if (!File.Exists(stagedLibrary))
        {
            var pendingLibrary = Path.Combine(directory, "Mizon.Panel.pending");
            foreach (var asset in assets)
            {
                var file = Path.Combine(source, asset);
                if (!File.Exists(file)) continue;
                var destination = Path.Combine(directory, asset);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination, overwrite: true);
            }
            File.Copy(library, pendingLibrary, overwrite: true);
            File.Move(pendingLibrary, stagedLibrary);
        }

        foreach (var oldVersion in Directory.EnumerateDirectories(cache))
        {
            if (oldVersion == directory) continue;
            try
            {
                File.Delete(Path.Combine(oldVersion, libraryName));
                File.Delete(Path.Combine(oldVersion, "Mizon.Panel.pending"));
                foreach (var asset in assets)
                {
                    var path = Path.Combine(oldVersion, asset);
                    if (File.Exists(path)) File.Delete(path);
                }
                foreach (var folder in new[] { "Fonts", "Cursors" })
                {
                    var path = Path.Combine(oldVersion, folder);
                    if (Directory.Exists(path)) Directory.Delete(path);
                }
                Directory.Delete(oldVersion);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return stagedLibrary;
    }

    private static void Send(nint window, uint message, nuint command)
    {
        if (SendMessageTimeout(window, message, command, Environment.ProcessId, 2, 3000, out _) == 0)
            throw HookError("SendMessageTimeout");
    }

    private static Win32Exception HookError(string operation)
    {
        var error = Marshal.GetLastPInvokeError();
        return new Win32Exception(error, $"{operation} failed (Win32 {error}).");
    }

    private static bool OwnsSession(nint window) =>
        IsWindow(window) && GetProp(window, StartPanelSession.Owner) == Environment.ProcessId;

    private static (nint Window, uint Thread) FindStart()
    {
        var session = Process.GetCurrentProcess().SessionId;
        var ids = Process.GetProcessesByName("StartMenuExperienceHost")
            .Where(p => p.SessionId == session)
            .Select(p => (uint)p.Id).ToHashSet();
        nint window = 0;
        while ((window = FindWindowEx(0, window, "Windows.UI.Core.CoreWindow", null)) != 0)
        {
            uint thread = GetWindowThreadProcessId(window, out uint id);
            if (thread != 0 && ids.Contains(id)) return (window, thread);
        }
        throw new InvalidOperationException("Open Start once before launching Mizon.");
    }

    [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string value);
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static extern nint SetWindowsHookEx(int type, nint callback, nint module, uint thread);
    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "GetPropW", CharSet = CharSet.Unicode)]
    private static extern nint GetProp(nint window, string name);
    [DllImport("user32.dll", EntryPoint = "RemovePropW", CharSet = CharSet.Unicode)]
    private static extern nint RemoveProp(nint window, string name);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    private static extern nint SendMessageTimeout(nint window, uint message, nuint wParam,
        nint lParam, uint flags, uint milliseconds, out nuint result);
}
