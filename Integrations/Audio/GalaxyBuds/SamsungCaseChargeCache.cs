
using System;
using System.Collections.Generic;
using System.Threading;
namespace Mizon.Windows.Integrations.Audio.GalaxyBuds;

// Process-local history keyed by Windows' physical Bluetooth container. Only
// a verified basic/extended status packet can refresh the original timestamp.
internal static class SamsungCaseChargeCache
{
    internal const long RetentionMilliseconds = 30 * 60_000;
    private const int Capacity = 16;
    private readonly record struct Entry(byte Percent, long MeasuredAt, long Revision, bool Available, bool? IsCharging);
    private static readonly Lock Gate = new();
    private static readonly Dictionary<Guid, Entry> Entries = [];
    private static long _revision;

    internal static long Revision { get { lock (Gate) return _revision; } }
    internal static event Action? Changed;

    internal static void RecordStatus(Guid container, PlaybackAccessorySnapshot status, long now)
    {
        if (container == Guid.Empty) return;
        if (status is not { CaseCharge: > 0 and <= 100, CaseChargeIsLastKnown: false })
        {
            EndReporting(container);
            return;
        }

        lock (Gate)
        {
            if (!Entries.ContainsKey(container) && Entries.Count >= Capacity)
            {
                var oldest = long.MaxValue;
                var oldestId = Guid.Empty;
                foreach (var pair in Entries)
                    if (pair.Value.MeasuredAt < oldest) (oldest, oldestId) = (pair.Value.MeasuredAt, pair.Key);
                Entries.Remove(oldestId);
            }
            Entries[container] = new(status.CaseCharge.Value, now, ++_revision, true, status.CaseIsCharging);
        }
        Changed?.Invoke();
    }

    internal static void EndReporting(Guid container)
    {
        lock (Gate)
        {
            if (!Entries.TryGetValue(container, out var previous) || !previous.Available) return;
            Entries[container] = previous with { Available = false, IsCharging = null };
        }
        Changed?.Invoke();
    }

    internal static (byte? Percent, bool LastKnown, bool? IsCharging) Read(Guid container, long? since, long now, long freshness)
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
            return (entry.Percent, !current, current ? entry.IsCharging : null);
        }
    }
}
