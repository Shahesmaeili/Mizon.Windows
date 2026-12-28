using System.IO;
using System.IO.MemoryMappedFiles;
using System.Security.Principal;

namespace Mizon.Windows.Features.Music.Suggestions;

// Widget-local gesture and premultiplied BGRA frames only. No account or media data.
internal readonly record struct StartSuggestionAnchor(int X, int Y, int Side, long Timestamp, long Invoke,
    long Gesture = 0, int Phase = 0, float OriginX = 0, float OriginY = 0, float TipX = 0, float TipY = 0)
{
    internal const int MaximumAge = 400;
    internal bool IsVisible(long now) => Side is >= 96 and <= 600 &&
        X is >= -100000 and <= 100000 && Y is >= -100000 and <= 100000 &&
        Phase is >= 0 and <= 3 && Gesture >= 0 && Gesture <= Timestamp &&
        OriginX is >= 0 and <= 116 && OriginY is >= 0 and <= 116 &&
        Math.Abs(TipX) <= 8192 && Math.Abs(TipY) <= 8192 &&
        Timestamp > 0 && now >= Timestamp && now - Timestamp <= MaximumAge;

    internal bool IsInvocation(long now) => IsVisible(now) && Invoke > 0 && Invoke <= Timestamp && now - Invoke <= MaximumAge;
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
internal sealed class StartSuggestionChannel : IDisposable
{
    private readonly MemoryMappedFile _map;
    private readonly MemoryMappedViewAccessor _data;
    internal readonly EventWaitHandle Changed;
    private readonly Mutex _gate;
    internal const int MaxSide = 1024;
    private const int Size = 128 + MaxSide * MaxSide * 4;
    internal StartSuggestionChannel(bool owner, string suffix = "")
    {
        using var id = WindowsIdentity.GetCurrent();
        var key = @"Local\Mizon.Cloud.v2." + id.User!.Value + suffix;
        _map = owner ? MemoryMappedFile.CreateOrOpen(key, Size) : MemoryMappedFile.OpenExisting(key);
        _data = _map.CreateViewAccessor(0, Size);
        _gate = new Mutex(false, key + ".gate");
        Changed = new EventWaitHandle(false, EventResetMode.AutoReset, key + ".changed");
    }

    private bool Enter()
    {
        try { return _gate.WaitOne(0); }
        catch (AbandonedMutexException) { return true; }
    }

    internal void Publish(StartSuggestionAnchor value)
    {
        if (!Enter()) return;
        try
        {
            _data.Write(0, 0L);
            _data.Write(8, value.X);
            _data.Write(12, value.Y);
            _data.Write(16, value.Side);
            _data.Write(24, value.Invoke);
            _data.Write(32, value.Gesture);
            _data.Write(40, value.Phase);
            _data.Write(44, value.OriginX);
            _data.Write(48, value.OriginY);
            _data.Write(52, value.TipX);
            _data.Write(56, value.TipY);
            _data.Write(0, value.Timestamp);
        }
        finally { _gate.ReleaseMutex(); }
        Changed.Set();
    }

    internal bool TryRead(out StartSuggestionAnchor value)
    {
        value = default;
        if (!Enter()) return false;
        try
        {
            value = new(_data.ReadInt32(8), _data.ReadInt32(12), _data.ReadInt32(16), _data.ReadInt64(0), _data.ReadInt64(24),
                _data.ReadInt64(32), _data.ReadInt32(40), _data.ReadSingle(44), _data.ReadSingle(48),
                _data.ReadSingle(52), _data.ReadSingle(56));
            return true;
        }
        finally { _gate.ReleaseMutex(); }
    }

    internal void Present(byte[] pixels, int side, int dips, double opacity)
    {
        if (side is < 1 or > MaxSide || pixels.Length != side * side * 4 || !Enter()) return;
        try
        {
            _data.Write(64, 0L);
            _data.WriteArray(128, pixels, 0, pixels.Length);
            _data.Write(72, side);
            _data.Write(76, dips);
            _data.Write(80, opacity);
            _data.Write(64, Environment.TickCount64);
        }
        finally { _gate.ReleaseMutex(); }
    }

    internal bool ReadFrame(ref byte[] pixels, ref long stamp, out int side, out int dips, out double opacity)
    {
        side = dips = 0;
        opacity = 0;
        if (!Enter()) return false;
        try
        {
            var next = _data.ReadInt64(64);
            if (next <= stamp || Environment.TickCount64 - next is < 0 or > StartSuggestionAnchor.MaximumAge) return false;
            side = _data.ReadInt32(72);
            dips = _data.ReadInt32(76);
            opacity = _data.ReadDouble(80);
            if (side is < 1 or > MaxSide || dips is < 116 or > 2048 || !(opacity is >= 0 and <= 1)) return false;
            var count = side * side * 4;
            if (pixels.Length < count) pixels = new byte[count];
            _data.ReadArray(128, pixels, 0, count);
            stamp = next;
            return true;
        }
        finally { _gate.ReleaseMutex(); }
    }

    public void Dispose()
    {
        Changed.Dispose();
        _gate.Dispose();
        _data.Dispose();
        _map.Dispose();
    }
}
