using Mizon.Windows.Features.Music.Details;


internal static class AudioOutputPopupLayoutTests
{
    internal static void Run()
    {
        CheckDeferredLayout();
        CheckFailedEnqueue();
        CheckPlacement();
        CheckNativeOffsetRoundTrip();
        Console.WriteLine("Playback device popup layout checks passed.");
    }

    private static void CheckDeferredLayout()
    {
        var callbacks = new Queue<Action>();
        var updateCount = 0;
        var old = new AudioOutputPopupPlacement(Enqueue, () => throw new InvalidOperationException("closed popup updated"));
        for (var i = 0; i < 12; i++)
            old.RequestUpdate();
        Check(callbacks.Count == 1 && updateCount == 0, "layout notifications must coalesce without inline mutation");

        old.Close();
        old.RequestUpdate();
        Check(callbacks.Count == 1, "a closed popup must ignore further layout events");
        AudioOutputPopupPlacement? placement = null;
        placement = new AudioOutputPopupPlacement(Enqueue, Update);
        placement.RequestUpdate();
        Check(callbacks.Count == 2, "reopen should schedule work independently of the closed popup");
        callbacks.Dequeue()();
        Check(updateCount == 0, "queued work from the previous popup must not update the current one");
        placement.RequestUpdate();
        Check(callbacks.Count == 1, "an old callback must not clear the new popup's pending update");

        callbacks.Dequeue()();
        Check(updateCount == 1 && callbacks.Count == 1, "layout changes during positioning must wait for one subsequent pass");
        callbacks.Dequeue()();
        Check(updateCount == 2 && callbacks.Count == 0, "the pass must settle when placement is stable");
        placement.RequestUpdate();
        placement.Close();
        callbacks.Dequeue()();
        Check(updateCount == 2 && callbacks.Count == 0, "a closed picker must stay inactive when its last callback arrives");

        bool Enqueue(Action callback)
        {
            callbacks.Enqueue(callback);
            return true;
        }

        void Update()
        {
            if (++updateCount == 1 && placement is { } openPopup)
            {
                openPopup.RequestUpdate();
                openPopup.RequestUpdate();
            }
        }
    }

    private static void CheckFailedEnqueue()
    {
        Action? accepted = null;
        var attempts = 0;
        var updates = 0;
        var placement = new AudioOutputPopupPlacement(callback =>
        {
            if (++attempts == 1) return false;
            accepted = callback;
            return true;
        }, () => updates++);
        placement.RequestUpdate();
        placement.RequestUpdate();
        Check(attempts == 2 && updates == 0 && accepted is not null, "failed dispatch must not suppress the next request");
        accepted!();
        Check(updates == 1, "the retried request must update once");
    }

    private static void CheckPlacement()
    {
        Check(AudioOutputPopupPlacement.Below(60, 332, 112, 328, 340, 1) == (0, 336) &&
              AudioOutputPopupPlacement.Below(500, 300, 112, 328, 630, 1) == (302, 304),
            "clamp at horizontal edges and allow the menu to extend below the window");
        foreach (var scale in new[] { 1.25, 1.5 })
        {
            var first = AudioOutputPopupPlacement.Below(410.10, 100.09, 100, 320, 1000, scale);
            var jitter = AudioOutputPopupPlacement.Below(410.18, 100.16, 100, 320, 1000, scale);
            Check(first == (300, 104) && first == jitter, "subpixel noise must preserve placement at fractional DPI");
            var moved = AudioOutputPopupPlacement.Below(414.10, 92.09, 100, 344, 1000, scale);
            Check(moved == (292, 96), "anchor movement and a wider device menu must reposition below the trigger");
            var fractional = AudioOutputPopupPlacement.Below(410.74, 100.74, 100, 320, 1000, scale);
            Check(Math.Abs(fractional.X * scale - (300 * scale + 1)) < 1e-8 &&
                  Math.Abs(fractional.Y * scale - (104 * scale + 1)) < 1e-8,
                "placement must snap in physical pixels, preserving fractional DIP positions");
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    private static void CheckNativeOffsetRoundTrip()
    {
        const double scale = 1.25;
        const double target = 270.4; // physical pixel 338; not exactly representable as a float
        double nativeOffset = (float)target;
        Check(nativeOffset != target && AudioOutputPopupPlacement.SamePixel(nativeOffset, target, scale),
            "WinUI's native float offset must not trigger another placement on the same display pixel");
        Check(!AudioOutputPopupPlacement.SamePixel(nativeOffset, target + 0.8, scale) &&
              !AudioOutputPopupPlacement.SamePixel(nativeOffset, target - 1.6, scale),
            "a real one- or two-pixel move must still update the native popup");
    }
}
