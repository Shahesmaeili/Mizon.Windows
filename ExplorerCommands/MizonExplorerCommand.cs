using Mizon.Windows.Integrations.Explorer;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security.Cryptography;
using System.Text;

namespace Mizon.Windows.ExplorerCommands;

[GeneratedComClass]
public sealed partial class MizonExplorerCommand : IExplorerCommand
{
    public int GetTitle(nint items, out nint title) => ExplorerCommandText.Copy("Mizon", out title);
    public int GetIcon(nint items, out nint icon) => ExplorerCommandText.Copy(
        $"{Path.GetFullPath(Path.Combine(ExplorerCommandExports.ModuleDirectory, "..", "Assets", "Mizon.ico"))},0", out icon);
    public int GetToolTip(nint items, out nint tip) { tip = 0; return unchecked((int)0x80004001); }
    public int GetCanonicalName(out Guid name) { name = ExplorerCommandExports.MenuClassId; return 0; }

    public int GetState(nint items, bool okToBeSlow, out ExplorerCommandState state)
    {
        state = ExplorerMenuStore.Read()?.Items is { Length: > 0 } ? ExplorerCommandState.Enabled : ExplorerCommandState.Hidden;
        return 0;
    }

    public int Invoke(nint items, nint bindContext) => 0;

    public int GetFlags(out ExplorerCommandFlags flags) { flags = ExplorerCommandFlags.HasSubCommands; return 0; }

    public int EnumSubCommands(out IEnumExplorerCommand commands)
    {
        var snapshot = ExplorerMenuStore.Read();
        IExplorerCommand[] entries = snapshot is null ? [] : Array.ConvertAll(snapshot.Items,
            entry => (IExplorerCommand)new ExplorerMenuItemCommand(snapshot.Session, entry));
        commands = new MizonCommandEnumerator(entries);
        return 0;
    }
}

[GeneratedComClass]
internal sealed partial class ExplorerMenuItemCommand(string session, ExplorerMenuEntry entry) : IExplorerCommand
{
    public int GetTitle(nint items, out nint title) => ExplorerCommandText.Copy(entry.Title, out title);
    public int GetIcon(nint items, out nint icon) => ExplorerCommandText.Copy(
        $"{Path.Combine(ExplorerCommandExports.ModuleDirectory, ExplorerMenuSnapshot.LogoFile(entry.Logo)!)},0", out icon);
    public int GetToolTip(nint items, out nint tip) => ExplorerCommandText.Copy(entry.Title, out tip);
    public int GetCanonicalName(out Guid name)
    {
        name = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("Mizon.ExplorerMenu/" + entry.Key)).AsSpan(0, 16));
        return 0;
    }
    public int GetState(nint items, bool okToBeSlow, out ExplorerCommandState state) { state = ExplorerCommandState.Enabled; return 0; }

    public int Invoke(nint items, nint bindContext)
    {
        // A menu that Explorer kept open across sign-out or refresh cannot launch stale data.
        var current = ExplorerMenuStore.Read();
        if (current?.Session != session || current.Find(entry.Key) != entry) return 1;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(entry.Route) { UseShellExecute = true });
            return 0;
        }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return error.HResult;
        }
    }

    public int GetFlags(out ExplorerCommandFlags flags) { flags = ExplorerCommandFlags.Default; return 0; }
    public int EnumSubCommands(out IEnumExplorerCommand commands) { commands = null!; return unchecked((int)0x80004001); }
}

internal static class ExplorerCommandText
{
    internal static int Copy(string value, out nint result) { result = Marshal.StringToCoTaskMemUni(value); return 0; }
}

[GeneratedComClass]
public sealed unsafe partial class MizonCommandEnumerator : IEnumExplorerCommand
{
    private readonly IExplorerCommand[] _commands;

    internal MizonCommandEnumerator(IExplorerCommand[] commands) => _commands = commands;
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
        enumerator = new MizonCommandEnumerator(_commands) { _position = _position };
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

public enum ExplorerCommandState : uint { Enabled = 0, Hidden = 2 }
[Flags] public enum ExplorerCommandFlags : uint { Default = 0, HasSubCommands = 1 }
