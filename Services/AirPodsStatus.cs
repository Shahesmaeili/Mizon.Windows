using System;

namespace Mizon.Windows.Services;

internal sealed class AirPodsStatus
{
    private byte _primary;
    private byte? _primaryPlacement, _secondaryPlacement;
    private EarbudStatus _left, _right;
    private byte? _case, _headphone;
    private bool? _caseCharging, _headphoneCharging;
    private long? _caseObservedAt;
    internal HeadsetListeningMode? Mode { get; private set; }

    internal PlaybackAccessorySnapshot Snapshot
    {
        get
        {
            var left = _primary == 4 ? _primaryPlacement : _primary == 2 ? _secondaryPlacement : null;
            var right = _primary == 2 ? _primaryPlacement : _primary == 4 ? _secondaryPlacement : null;
            return new(Place(_left, left), Place(_right, right), _case,
                Mode.HasValue ? Mode == HeadsetListeningMode.NoiseCancellation : null,
                DeviceCharge: _headphone, CaseIsCharging: _caseCharging, DeviceIsCharging: _headphoneCharging)
                { ListeningMode = Mode, CaseObservedAt = _caseObservedAt };
        }
    }

    internal bool Apply(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 7 || packet[0] != 4 || packet[1] != 0 || packet[2] != 4 || packet[3] != 0 || packet[5] != 0)
            return false;
        switch (packet[4])
        {
            case 4 when packet[6] is > 0 and <= 4 && packet.Length >= 7 + 5 * packet[6]:
                for (var index = 0; index < packet[6]; index++)
                {
                    var component = packet.Slice(7 + 5 * index, 5);
                    byte? charge = component[2] <= 100 && component[3] != 4 ? component[2] : null;
                    bool? charging = component[3] switch { 1 or 5 => true, 2 => false, _ => null };
                    var status = new EarbudStatus(charge, component[3] == 4 ? EarbudPlacement.Disconnected :
                        charging == true ? EarbudPlacement.Charging : null);
                    switch (component[0])
                    {
                        case 1: _headphone = charge; _headphoneCharging = charging; break;
                        case 2: _right = status; break;
                        case 4: _left = status; break;
                        case 8:
                            _case = charge;
                            _caseCharging = charging;
                            _caseObservedAt = Environment.TickCount64;
                            break;
                    }
                    if (_primary == 0 && component[0] is 2 or 4) _primary = component[0];
                }
                return true;
            case 6 when packet.Length >= 8:
                _primaryPlacement = packet[6] == 4 ? _primaryPlacement : packet[6];
                _secondaryPlacement = packet[7] == 4 ? _secondaryPlacement : packet[7];
                return true;
            case 8 when packet[6] is 1 or 2:
                var primary = packet[6] == 1 ? (byte)4 : (byte)2;
                if (_primary != 0 && _primary != primary) (_primaryPlacement, _secondaryPlacement) = (_secondaryPlacement, _primaryPlacement);
                _primary = primary;
                return true;
            case 9 when packet.Length >= 8 && packet[6] == 0x0d && packet[7] is >= 1 and <= 4:
                Mode = (HeadsetListeningMode)packet[7];
                return true;
            default: return false;
        }
    }

    private static EarbudStatus Place(EarbudStatus status, byte? placement) => status with
    {
        Placement = placement switch
        {
            0 => EarbudPlacement.Wearing,
            1 => EarbudPlacement.Idle,
            2 => status.Placement == EarbudPlacement.Charging ? EarbudPlacement.Charging : EarbudPlacement.InCase,
            3 => EarbudPlacement.Disconnected,
            _ => status.Placement
        }
    };
}
