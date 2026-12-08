using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Integrations.Audio;
using Mizon.Windows.Integrations.Audio.GalaxyBuds;


internal static class SamsungCasePowerTests
{
    internal static void Run()
    {
        const GalaxyBudsModel buds3 = GalaxyBudsModel.Buds3;
        static PlaybackAccessorySnapshot Extended(GalaxyBudsModel model, byte revision, int offset,
            byte flags, int length = 46, byte percent = 71)
        {
            var packet = new byte[length];
            packet[0] = revision;
            packet[6] = 0x22; // Neither bud in the case
            packet[7] = percent;
            if (offset >= 0 && offset < length) packet[offset] = flags;
            return SamsungBudsProtocol.ApplyStatus(SamsungBudsProtocol.Status, packet, null, model, false)!.Value;
        }
        static PlaybackAccessorySnapshot Basic(GalaxyBudsModel model, byte flags, byte percent = 71,
            byte revision = 1, PlaybackAccessorySnapshot? previous = null)
        {
            byte[] packet = [revision, 73, 82, 1, 0, 0x22, percent, flags];
            return SamsungBudsProtocol.ApplyStatus(SamsungBudsProtocol.LiveStatus, packet, previous, model, false)!.Value;
        }

        foreach (var model in new[] { buds3, GalaxyBudsModel.Buds3Pro })
        {
            foreach (var flags in new byte[] { 0, 1, 4, 5, 16, 17, 20, 21 })
            {
                var expected = (flags & 1) != 0;
                var basic = Basic(model, flags);
                Check(basic.CaseIsCharging == expected && Extended(model, 0, 42, flags).CaseIsCharging == expected);
                Check((basic.Left.Placement == EarbudPlacement.Charging) == ((flags & 16) != 0));
                Check((basic.Right.Placement == EarbudPlacement.Charging) == ((flags & 4) != 0));
            }
        }

        Check(Basic(buds3, 0xff).CaseIsCharging is null);
        Check(Basic(buds3, 1, percent: 101).CaseIsCharging is null);
        Check(Extended(buds3, 2, 42, 1, length: 42).CaseIsCharging is null);
        Check(Extended(GalaxyBudsModel.BudsLive, 10, 42, 1).CaseIsCharging is null);
        Check(Extended(GalaxyBudsModel.Buds3Fe, 10, 43, 1).CaseIsCharging is null);
        Check(Basic(GalaxyBudsModel.Buds3Fe, 1).CaseIsCharging == true);
        Check(Extended(GalaxyBudsModel.Buds4Pro, 4, 43, 1).CaseIsCharging == true);
        Check(Extended(GalaxyBudsModel.Buds4Pro, 4, 42, 1).CaseIsCharging == false);
        Check(Extended(GalaxyBudsModel.BudsFe, 2, 43, 1).CaseIsCharging == true);
        var buds2 = Extended(GalaxyBudsModel.Buds2, 10, 36, 1);
        Check(buds2.CaseIsCharging == true);
        Check(Basic(GalaxyBudsModel.Buds2, 1, previous: buds2).CaseIsCharging == true);
        Check(Extended(GalaxyBudsModel.Buds2, 9, 36, 1).CaseIsCharging is null);
        Check(Basic(GalaxyBudsModel.Buds2, 1).CaseIsCharging is null);
        Check(Extended(GalaxyBudsModel.Buds2Pro, 11, 43, 1).CaseIsCharging == true);
        Check(Extended(GalaxyBudsModel.Buds2Pro, 10, 43, 1).CaseIsCharging is null);
        Check(Basic(GalaxyBudsModel.Buds2Pro, 1, revision: 0).CaseIsCharging is null);

        var container = Guid.NewGuid();
        var item = new AudioDeviceItemViewModel { Id = "buds", Title = "Buds3", DeviceInformation = null!,
            Endpoint = AudioRenderEndpoint.FromParent(container, @"BTHENUM\fixture_VID&00010075_PID&A013") };
        const long fresh = 30_000;
        var now = 100L;
        item.SetCaseWatch(true, now, fresh);
        var on = Basic(buds3, 1);
        SamsungCaseChargeCache.RecordStatus(container, on, ++now);
        item.RefreshCaseCharge(now, fresh);
        Check(item.DisplayCaseIsCharging == true && item.DisplayCaseCharge == (71, false));
        var truncated = SamsungBudsProtocol.ApplyStatus(SamsungBudsProtocol.LiveStatus,
            [0, 80, 83, 1, 0, 0x22, 71], on, buds3, false)!.Value;
        Check(truncated.CaseIsCharging is null);
        SamsungCaseChargeCache.RecordStatus(container, truncated, ++now);
        item.RefreshCaseCharge(now, fresh);
        Check(item.DisplayCaseIsCharging is null && item.DisplayCaseCharge == (71, false));
        var off = Basic(buds3, 20);
        SamsungCaseChargeCache.RecordStatus(container, off, ++now);
        item.RefreshCaseCharge(now, fresh);
        Check(item.DisplayCaseIsCharging == false && item.DisplayCaseCharge == (71, false));
        item.SetCaseWatch(false, now, fresh);
        item.SetCaseWatch(true, now, fresh);
        Check(item.DisplayCaseIsCharging is null && item.DisplayCaseCharge == (71, true));

        SamsungCaseChargeCache.RecordStatus(container, on, ++now);
        var foreign = Guid.NewGuid();
        SamsungCaseChargeCache.RecordStatus(foreign, off, ++now);
        item.RefreshCaseCharge(now, fresh);
        Check(item.DisplayCaseIsCharging == true);
        Check(SamsungBudsProtocol.WithDiagnostics(on, new byte[100]).CaseIsCharging is null);
        Check(SamsungBudsProtocol.ApplyNoiseConfirmation(SamsungBudsProtocol.NoiseModeUpdate, [1], on) is { CaseIsCharging: null });
        item.RefreshCaseCharge(now + fresh, fresh);
        Check(item.DisplayCaseIsCharging is null && item.DisplayCaseCharge == (71, true));

        SamsungCaseChargeCache.RecordStatus(container, on, ++now);
        SamsungCaseChargeCache.EndReporting(container);
        item.RefreshCaseCharge(now, fresh);
        Check(item.DisplayCaseIsCharging is null && item.DisplayCaseCharge == (71, true));
        SamsungCaseChargeCache.RecordStatus(container, on, ++now);
        var absent = Basic(buds3, 0, 101, previous: on);
        Check(absent.CaseCharge == 71 && absent.CaseChargeIsLastKnown && absent.CaseIsCharging is null);
        SamsungCaseChargeCache.RecordStatus(container, absent, ++now);
        item.RefreshCaseCharge(now, fresh);
        Check(item.DisplayCaseIsCharging is null && item.DisplayCaseCharge == (71, true));
        Console.WriteLine("Case power: separate case/bud bits, model and revision layouts, repeated %, partial reports, expiry and watch lifetime passed.");
    }

    private static void Check(bool success, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(success))] string? message = null)
    {
        if (!success) throw new InvalidDataException(message);
    }
}
