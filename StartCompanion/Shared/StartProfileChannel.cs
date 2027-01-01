using System.IO.MemoryMappedFiles;
using System.Security.Principal;

internal static class StartProfileChannel
{
    internal const int Capacity = 8192;
    private static readonly string Prefix = GetUserPrefix();
    internal static string DataName => Prefix + ".Data";
    internal static string LockName => Prefix + ".Lock";
    internal static string PublisherName => Prefix + ".Publisher";

    private static string GetUserPrefix()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return @"Local\Mizon.StartProfile.v3." + identity.User!.Value;
    }

    internal static bool TryRead(out Account? account)
    {
        account = null;
        try
        {
            using var mutex = Mutex.OpenExisting(LockName);
            if (!TryLock(mutex, 0)) return false;
            try
            {
                using var map = MemoryMappedFile.OpenExisting(DataName, MemoryMappedFileRights.Read);
                using var reader = new BinaryReader(map.CreateViewStream(0, Capacity, MemoryMappedFileAccess.Read));
                var expires = reader.ReadInt64();
                if (expires <= Environment.TickCount64 || !reader.ReadBoolean()) return true;

                var revision = reader.ReadInt64();
                var persian = reader.ReadBoolean();
                var name = reader.ReadString();
                var path = reader.ReadString();
                var family = reader.ReadString();
                account = new(revision, name, path.Length > 0 ? path : null, persian, family.Length > 0 ? family : null, reader.ReadUInt32());
                return true;
            }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
        {
            return true;
        }
    }

    internal static bool TryLock(Mutex mutex, int timeoutMilliseconds = 75)
    {
        try { return mutex.WaitOne(timeoutMilliseconds); }
        catch (AbandonedMutexException) { return true; }
    }

    internal readonly record struct Account(long Revision, string Name, string? Photo, bool Persian, string? PackageFamily, uint Unread = 0);
}
