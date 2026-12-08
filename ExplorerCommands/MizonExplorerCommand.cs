using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Windows.Storage;
using Mizon.API;
using Mizon.API.Client.Operations.Clients;

namespace Mizon.Windows.ExplorerCommands;

[GeneratedComClass]
public sealed partial class MizonExplorerCommand : IExplorerCommand
{
    public int GetTitle(IntPtr _, out IntPtr title)
        => Copy($"Mizon · {ExplorerCommandCurrentUser.GetFullName()}", out title);
    public int GetIcon(IntPtr _, out IntPtr icon) => Copy("shell32.dll,-16769", out icon);
    public int GetToolTip(IntPtr _, out IntPtr tooltip) { tooltip = IntPtr.Zero; return unchecked((int)0x80004001); }
    public int GetCanonicalName(out Guid canonicalName) { canonicalName = Guid.Empty; return 0; }
    public int GetState(IntPtr _, bool __, out ExplorerCommandState state) { state = ExplorerCommandState.Enabled; return 0; }
    public int Invoke(IntPtr _, IntPtr __) => 0;
    public int GetFlags(out ExplorerCommandFlags flags) { flags = ExplorerCommandFlags.HasSubCommands; return 0; }
    public int EnumSubCommands(out IEnumExplorerCommand commands) { commands = new MizonCommandEnumerator(); return 0; }
    private static int Copy(string value, out IntPtr result) { result = Marshal.StringToCoTaskMemUni(value); return 0; }

}

/// <summary>
/// Command shown only when the user right-clicks an empty area of the desktop.
/// It intentionally has no subcommands, so Explorer invokes it immediately.
/// </summary>
[GeneratedComClass]
public sealed partial class SiloDesktopExplorerCommand : IExplorerCommand
{
    public int GetTitle(IntPtr _, out IntPtr title) => Copy("پخش سریال Silo", out title);
    public int GetIcon(IntPtr _, out IntPtr icon)
    {
        return Copy($"{Path.Combine(ExplorerCommandExports.ModuleDirectory, "Silo.ico")},0", out icon);
    }
    public int GetToolTip(IntPtr _, out IntPtr tooltip) => Copy("پخش سریال Silo با Mizon", out tooltip);
    public int GetCanonicalName(out Guid canonicalName) { canonicalName = new Guid("C1B40E19-79ED-4A8A-A099-9F7B4A5DD7E3"); return 0; }
    public int GetState(IntPtr _, bool __, out ExplorerCommandState state) { state = ExplorerCommandState.Enabled; return 0; }
    public int Invoke(IntPtr _, IntPtr __)
    {
        Process.Start(new ProcessStartInfo("mizon://play?series=silo") { UseShellExecute = true });
        return 0;
    }
    public int GetFlags(out ExplorerCommandFlags flags) { flags = ExplorerCommandFlags.Default; return 0; }
    public int EnumSubCommands(out IEnumExplorerCommand commands) { commands = null!; return unchecked((int)0x80004001); }

    private static int Copy(string value, out IntPtr result) { result = Marshal.StringToCoTaskMemUni(value); return 0; }
}

[GeneratedComClass]
public sealed partial class MizonSendCommand : IExplorerCommand
{
    internal MizonSendCommand(bool link) => _link = link;

    private readonly bool _link;

    public int GetTitle(nint _, out nint title)
        => Copy(_link ? "ارسال لینک با Mizon" : ExplorerCommandCurrentUser.GetFullName(), out title);
    public int GetIcon(nint _, out nint icon) => Copy(_link ? "shell32.dll,-16763" : "shell32.dll,-16715", out icon);
    public int GetToolTip(nint _, out nint tooltip) { tooltip = 0; return unchecked((int)0x80004001); }
    public int GetCanonicalName(out Guid name) { name = Guid.Empty; return 0; }
    public int GetState(nint _, bool __, out ExplorerCommandState state) { state = ExplorerCommandState.Enabled; return 0; }
    public int Invoke(nint _, nint __)
    {
        Process.Start(new ProcessStartInfo(_link ? "mizon://send?mode=link" : "mizon://send?mode=file") { UseShellExecute = true });
        return 0;
    }
    public int GetFlags(out ExplorerCommandFlags flags) { flags = ExplorerCommandFlags.Default; return 0; }
    public int EnumSubCommands(out IEnumExplorerCommand commands) { commands = null!; return unchecked((int)0x80004001); }
    private static int Copy(string value, out nint result) { result = Marshal.StringToCoTaskMemUni(value); return 0; }
}

internal static class ExplorerCommandCurrentUser
{
    private const string JwtTokenKey = "JwtToken";
    private const string DefaultTitle = "ارسال با Mizon";
    private static readonly object SyncRoot = new();
    private static readonly HttpClient HttpClient = new();
    private static readonly MemoryCache MemoryCache = new(new MemoryCacheOptions());

    private static string? _fullName;
    private static DateTimeOffset _cacheExpiresAt;

    public static string GetFullName()
    {
        lock (SyncRoot)
        {
            if (!string.IsNullOrWhiteSpace(_fullName) && DateTimeOffset.UtcNow < _cacheExpiresAt)
                return _fullName;

            var token = GetJwtToken();
            if (string.IsNullOrWhiteSpace(token))
                return DefaultTitle;

            try
            {
                using var api = new MizonApi(HttpClient, MemoryCache, ownsHttpClient: false,
                    global::Mizon.Windows.Services.AppLanguagePreference.ReadShared);
                api.SetToken(token);

                var response = api.SendRequestAsync(new MeOperation(new()), CancellationToken.None)
                    .AsTask()
                    .GetAwaiter()
                    .GetResult();

                if (!response.IsSuccess || response.Content is null)
                    return DefaultTitle;

                var fullName = $"{response.Content.FirstName} {response.Content.LastName}".Trim();
                if (string.IsNullOrWhiteSpace(fullName))
                    fullName = response.Content.Username;

                if (string.IsNullOrWhiteSpace(fullName))
                    return DefaultTitle;

                _fullName = fullName;
                _cacheExpiresAt = DateTimeOffset.UtcNow.AddSeconds(30);
                return _fullName;
            }
            catch
            {
                return DefaultTitle;
            }
        }
    }

    private static string? GetJwtToken()
    {
        try
        {
            var localSettings = ApplicationData.GetDefault().LocalSettings;
            return localSettings.Values.TryGetValue(JwtTokenKey, out object? token)
                ? token as string
                : null;
        }
        catch
        {
            return null;
        }
    }
}

[GeneratedComClass]
public sealed unsafe partial class MizonCommandEnumerator : IEnumExplorerCommand
{
    private readonly IExplorerCommand[] _commands = [new MizonSendCommand(link: false), new MizonSendCommand(link: true)];
    private uint _position;

    public int Next(uint count, nint* commands, uint* fetched)
    {
        if (fetched != null) *fetched = 0;
        if (count == 0) return 0;
        if (commands == null || (count != 1 && fetched == null)) return unchecked((int)0x80004003);

        uint returned = 0;
        while (returned < count && _position < _commands.Length)
        {
            commands[returned++] = (nint)ComInterfaceMarshaller<IExplorerCommand>.ConvertToUnmanaged(_commands[_position++]);
            if (fetched != null) *fetched = returned;
        }
        return returned == count ? 0 : 1;
    }

    public int Skip(uint count)
    {
        var skipped = Math.Min(count, (uint)_commands.Length - _position);
        _position += skipped;
        return skipped == count ? 0 : 1;
    }

    public int Reset() { _position = 0; return 0; }

    public int Clone(out IEnumExplorerCommand enumerator)
    {
        enumerator = new MizonCommandEnumerator { _position = _position };
        return 0;
    }
}

[GeneratedComInterface, Guid("A08CE4D0-FA25-44AB-B57C-C7B1C323E0B9")]
public partial interface IExplorerCommand
{
    [PreserveSig] int GetTitle(nint items, out nint title);
    [PreserveSig] int GetIcon(nint items, out nint icon);
    [PreserveSig] int GetToolTip(nint items, out nint tip);
    [PreserveSig] int GetCanonicalName(out Guid name);
    [PreserveSig] int GetState(nint items, [MarshalAs(UnmanagedType.Bool)] bool okToBeSlow, out ExplorerCommandState state);
    [PreserveSig] int Invoke(nint items, nint bindContext);
    [PreserveSig] int GetFlags(out ExplorerCommandFlags flags);
    [PreserveSig] int EnumSubCommands(out IEnumExplorerCommand commands);
}

[GeneratedComInterface, Guid("A88826F8-186F-4987-AADE-EA0CEF8FBFE8")]
public unsafe partial interface IEnumExplorerCommand
{
    [PreserveSig] int Next(uint count, nint* commands, uint* fetched);
    [PreserveSig] int Skip(uint count);
    [PreserveSig] int Reset();
    [PreserveSig] int Clone(out IEnumExplorerCommand enumerator);
}

public enum ExplorerCommandState : uint { Enabled = 0, Hidden = 1 }
[Flags] public enum ExplorerCommandFlags : uint { Default = 0, HasSubCommands = 1 }
