using System;
using System.Collections.Generic;
using System.Threading;

namespace Mizon.Windows.Services;

// Process-local history keyed by Windows' physical Bluetooth container. Only
// a verified basic/extended status packet can refresh the original timestamp.
internal static class SamsungCaseChargeCache
{
    internal const long RetentionMilliseconds = 30 * 60_000;
    private const int Capacity = 16;
    private readonly record struct Entry(byte Percent, long MeasuredAt, long Revision, bool Available);
    private static readonly Lock Gate = new();
    private static readonly Dictionary<Guid, Entry> Entries = [];
    private static long _revision;

    internal static long Revision { get { lock (Gate) return _revision; } }
    internal static event Action? Changed;

    internal static void RecordStatus(Guid container, PlaybackAccessorySnapshot status, long now)
    {
        if (container == Guid.Empty) return;
        lock (Gate)
        {
            var exists = Entries.TryGetValue(container, out var previous);
            if (status is { CaseCharge: > 0 and <= 100, CaseChargeIsLastKnown: false })
            {
                if (!exists && Entries.Count >= Capacity)
                {
                    var oldest = long.MaxValue;
                    var oldestId = Guid.Empty;
                    foreach (var pair in Entries)
                        if (pair.Value.MeasuredAt < oldest) (oldest, oldestId) = (pair.Value.MeasuredAt, pair.Key);
                    Entries.Remove(oldestId);
                }
                Entries[container] = new(status.CaseCharge.Value, now, ++_revision, true);
            }
            else if (exists && previous.Available) Entries[container] = previous with { Available = false };
            else return;
        }
        Changed?.Invoke();
    }

    internal static (byte? Percent, bool LastKnown) Read(Guid container, long? since, long now, long freshness)
    {
        lock (Gate)
        {
            if (!Entries.TryGetValue(container, out var entry)) return default;
            var age = now - entry.MeasuredAt;
            if (age >= RetentionMilliseconds)
            {
                Entries.Remove(container);
                return default;
            }
            var current = since is long revision && entry.Revision > revision && entry.Available && age < freshness;
            return (entry.Percent, !current);
        }
    }
}
