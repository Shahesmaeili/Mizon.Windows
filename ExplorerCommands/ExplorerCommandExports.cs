using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Mizon.Windows.ExplorerCommands;

[GeneratedComInterface, Guid("00000001-0000-0000-C000-000000000046")]
internal partial interface IExplorerClassFactory
{
    [PreserveSig] int CreateInstance(nint outer, in Guid iid, out nint result);
    [PreserveSig] int LockServer(int locked);
}

internal static unsafe partial class ExplorerCommandExports
{
    private static readonly Guid FileCommandsId = new("E72D6A3B-29A8-4B1F-B0FB-D78D3DF8B8B7");
    private static readonly Guid DesktopCommandId = new("C1B40E19-79ED-4A8A-A099-9F7B4A5DD7E3");
    private static readonly ExplorerClassFactory FileCommands = new(desktop: false);
    private static readonly ExplorerClassFactory DesktopCommand = new(desktop: true);
    private static string? _moduleDirectory;
    internal static string ModuleDirectory => _moduleDirectory ?? AppContext.BaseDirectory;

    [UnmanagedCallersOnly(EntryPoint = "DllGetClassObject", CallConvs = [typeof(CallConvStdcall)])]
    internal static int GetClassObject(Guid* classId, Guid* iid, nint* result)
    {
        if (result == null) return unchecked((int)0x80004003); // E_POINTER
        *result = 0;
        if (classId == null || iid == null) return unchecked((int)0x80004003);
        var factory = *classId == FileCommandsId ? FileCommands : *classId == DesktopCommandId ? DesktopCommand : null;
        if (factory is null) return unchecked((int)0x80040111); // CLASS_E_CLASSNOTAVAILABLE
        try
        {
            // A NativeAOT COM server must stay loaded for the life of its surrogate.
            if (_moduleDirectory is null && GetModuleHandleEx(5, (nint)(delegate* unmanaged[Stdcall]<Guid*, Guid*, nint*, int>)&GetClassObject, out var module))
            {
                Span<char> path = stackalloc char[1024];
                fixed (char* buffer = path)
                {
                    uint length = GetModuleFileName(module, buffer, (uint)path.Length);
                    if (length > 0 && length < path.Length)
                        _moduleDirectory = Path.GetDirectoryName(new string(path[..(int)length]));
                }
            }

            var pointer = ComInterfaceMarshaller<IExplorerClassFactory>.ConvertToUnmanaged(factory);
            try { return Marshal.QueryInterface((nint)pointer, in *iid, out *result); }
            finally { ComInterfaceMarshaller<IExplorerClassFactory>.Free(pointer); }
        }
        catch (Exception error) { return error.HResult; }
    }

    [UnmanagedCallersOnly(EntryPoint = "DllCanUnloadNow", CallConvs = [typeof(CallConvStdcall)])]
    internal static int CanUnload() => 1;

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleExW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetModuleHandleEx(uint flags, nint address, out nint module);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleFileNameW")]
    private static partial uint GetModuleFileName(nint module, char* path, uint pathLength);
}

[GeneratedComClass]
internal sealed unsafe partial class ExplorerClassFactory(bool desktop) : IExplorerClassFactory
{
    public int CreateInstance(nint outer, in Guid iid, out nint result)
    {
        result = 0;
        if (outer != 0) return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION
        IExplorerCommand command = desktop ? new SiloDesktopExplorerCommand() : new MizonExplorerCommand();
        var pointer = ComInterfaceMarshaller<IExplorerCommand>.ConvertToUnmanaged(command);
        try { return Marshal.QueryInterface((nint)pointer, in iid, out result); }
        finally { ComInterfaceMarshaller<IExplorerCommand>.Free(pointer); }
    }

    public int LockServer(int locked) => 0;
}
