using System.IO;
using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using OpenRGB.NET;

namespace Mizon.Windows.Features.Music.Playback;

// OpenRGB.NET 3.1.1 exposes the reported brightness but UpdateMode has no
// brightness argument. Use the documented protocol 4 UpdateMode write.
internal sealed class OpenRgbBrightnessConnection : IDisposable
{
    private const uint ProtocolVersion = 4;
    private const uint RequestProtocolVersion = 40;
    private const uint UpdateMode = 1101;
    private readonly TcpClient _client = new(AddressFamily.InterNetwork);

    internal OpenRgbBrightnessConnection()
    {
        try
        {
            _client.NoDelay = true;
            _client.ReceiveTimeout = 750;
            _client.SendTimeout = 750;
            using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(750));
            _client.ConnectAsync(IPAddress.Loopback, 6742, timeout.Token).AsTask().GetAwaiter().GetResult();
            var stream = _client.GetStream();
            Span<byte> request = stackalloc byte[20];
            WriteHeader(request, 0, RequestProtocolVersion, 4);
            BinaryPrimitives.WriteUInt32LittleEndian(request[16..], ProtocolVersion);
            stream.Write(request);
            Span<byte> response = stackalloc byte[20];
            stream.ReadExactly(response[..16]);
            if (!response[..4].SequenceEqual("ORGB"u8) ||
                BinaryPrimitives.ReadUInt32LittleEndian(response[8..]) != RequestProtocolVersion ||
                BinaryPrimitives.ReadUInt32LittleEndian(response[12..]) != 4)
                throw new IOException("Unexpected OpenRGB protocol response.");
            stream.ReadExactly(response[16..]);
            if (BinaryPrimitives.ReadUInt32LittleEndian(response[16..]) < ProtocolVersion)
                throw new IOException("OpenRGB protocol 4 is required for hardware brightness.");
        }
        catch
        {
            _client.Dispose();
            throw;
        }
    }

    internal void Send(byte[] packet, int brightnessOffset, uint brightness)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(packet.AsSpan(brightnessOffset), brightness);
        _client.GetStream().Write(packet);
    }

    internal static (byte[] Packet, int BrightnessOffset) CreatePacket(int deviceId, Mode mode)
    {
        var name = Encoding.UTF8.GetBytes(mode.Name);
        var colors = mode.Colors;
        var payloadLength = 8 + 2 + name.Length + 1 + 12 * sizeof(uint) + 2 + colors.Length * 4;
        var packet = new byte[16 + payloadLength];
        WriteHeader(packet, deviceId, UpdateMode, payloadLength);
        using var buffer = new MemoryStream(packet, 16, payloadLength, writable: true);
        using var writer = new BinaryWriter(buffer, Encoding.UTF8);
        writer.Write(payloadLength);
        writer.Write(mode.Index);
        writer.Write(checked((ushort)(name.Length + 1)));
        writer.Write(name);
        writer.Write((byte)0);
        writer.Write(mode.Value);
        writer.Write((uint)mode.Flags);
        writer.Write(mode.SpeedMin);
        writer.Write(mode.SpeedMax);
        writer.Write(mode.BrightnessMin);
        writer.Write(mode.BrightnessMax);
        writer.Write(mode.ColorMin);
        writer.Write(mode.ColorMax);
        writer.Write(mode.Speed);
        var brightnessOffset = 16 + (int)buffer.Position;
        writer.Write(mode.Brightness);
        writer.Write((uint)mode.Direction);
        writer.Write((uint)mode.ColorMode);
        writer.Write(checked((ushort)colors.Length));
        foreach (var color in colors)
        {
            writer.Write(color.R);
            writer.Write(color.G);
            writer.Write(color.B);
            writer.Write((byte)0);
        }
        return (packet, brightnessOffset);
    }

    private static void WriteHeader(Span<byte> packet, int device, uint command, int size)
    {
        "ORGB"u8.CopyTo(packet);
        BinaryPrimitives.WriteInt32LittleEndian(packet[4..], device);
        BinaryPrimitives.WriteUInt32LittleEndian(packet[8..], command);
        BinaryPrimitives.WriteInt32LittleEndian(packet[12..], size);
    }

    public void Dispose() => _client.Dispose();
}

internal sealed class OpenRgbBrightnessLevel(int deviceId, Mode mode)
{
    private readonly (byte[] Packet, int BrightnessOffset) _command = OpenRgbBrightnessConnection.CreatePacket(deviceId, mode);
    private readonly uint _original = Math.Clamp(mode.Brightness, mode.BrightnessMin, mode.BrightnessMax);
    private uint _current = Math.Clamp(mode.Brightness, mode.BrightnessMin, mode.BrightnessMax);
    private long _nextWrite;

    // Coarse controllers expose an intensity cap, not enough steps for a smooth waveform.
    internal bool UsesColorDimming => mode.BrightnessMax - mode.BrightnessMin <= 5;

    internal double OriginalFraction => (_original - mode.BrightnessMin) / (double)(mode.BrightnessMax - mode.BrightnessMin);

    internal bool Apply(OpenRgbBrightnessConnection connection, double fraction, long now, bool force)
    {
        var range = mode.BrightnessMax - mode.BrightnessMin;
        var target = UsesColorDimming ? mode.BrightnessMax
            : mode.BrightnessMin + (uint)Math.Round(range * Math.Clamp(fraction, 0d, 1d));
        if (target == _current || !force && now < _nextWrite) return false;
        connection.Send(_command.Packet, _command.BrightnessOffset, target);
        _current = target;
        _nextWrite = now + 80;
        return true;
    }

    internal void Restore(OpenRgbBrightnessConnection connection)
    {
        if (_current == _original) return;
        connection.Send(_command.Packet, _command.BrightnessOffset, _original);
        _current = _original;
    }
}
