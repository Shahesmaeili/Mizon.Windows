using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Text.Json;

internal sealed class StartProfilePublisher : IDisposable
{
    private static readonly string SnapshotPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".mizon", "TaskbarProfile", "profile.json");

    private readonly Mutex gate = new(false, StartProfileChannel.LockName);
    private readonly MemoryMappedFile map = MemoryMappedFile.CreateOrOpen(StartProfileChannel.DataName, StartProfileChannel.Capacity);

    internal void Refresh()
    {
        var account = ReadProfile();
        if (!StartProfileChannel.TryLock(gate)) return;
        try
        {
            using var writer = new BinaryWriter(map.CreateViewStream());
            writer.Write(Environment.TickCount64 + 3000);
            writer.Write(account.HasValue);
            if (account is { } current)
            {
                writer.Write(current.Revision);
                writer.Write(current.Persian);
                writer.Write(Limit(current.Name, 256));
                writer.Write(Limit(current.Photo ?? string.Empty, 2048));
                writer.Write(Limit(current.PackageFamily ?? string.Empty, 255));
                writer.Write(current.Unread);
            }
        }
        finally { gate.ReleaseMutex(); }
    }

    private static string Limit(string value, int length) =>
        value.Length <= length ? value : value[..length];

    public void Dispose()
    {
        map.Dispose();
        gate.Dispose();
    }
    private static StartProfileChannel.Account? ReadProfile()
    {
        try
        {
            using var stream = new FileStream(SnapshotPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length is <= 0 or > 16384) return null;
            using var doc = JsonDocument.Parse(stream);
            var data = doc.RootElement;
            if (data.GetProperty("version").GetInt32() != 1 || !data.GetProperty("isAuthenticated").GetBoolean())
                return null;
            using var owner = Process.GetProcessById(data.GetProperty("mainProcessId").GetInt32());
            if (!string.Equals(owner.ProcessName, "Mizon.Windows", StringComparison.OrdinalIgnoreCase) ||
                owner.StartTime.ToUniversalTime().Ticks != data.GetProperty("mainProcessStartTimeUtcTicks").GetInt64())
                return null;
            var fullName = data.TryGetProperty("fullName", out var full) ? full.GetString() : null;
            var name = string.IsNullOrWhiteSpace(fullName) ? data.GetProperty("displayName").GetString() : fullName;
            if (string.IsNullOrWhiteSpace(name)) return null;
            return new StartProfileChannel.Account(data.GetProperty("revision").GetInt64(), name,
                data.TryGetProperty("imagePath", out var path) ? path.GetString() : null,
                data.TryGetProperty("languageTag", out var tag) &&
                tag.GetString()?.StartsWith("fa", StringComparison.OrdinalIgnoreCase) == true,
                data.TryGetProperty("packageFamilyName", out var family) ? family.GetString() : null,
                data.TryGetProperty("unread", out var unread) && unread.TryGetUInt32(out var count) ? count : 0);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
            ArgumentException or InvalidOperationException or KeyNotFoundException or
            System.ComponentModel.Win32Exception or FormatException)
        {
            return null;
        }
    }

}
