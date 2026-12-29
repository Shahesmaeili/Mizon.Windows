using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Mizon.Windows.Features.Music.Suggestions;

internal enum SuggestionAction { Next, TogglePlayback, Seek, Status }

internal sealed record SuggestionCommand(SuggestionAction Action, double Position = 0);

internal sealed record SuggestionCardState(
    Guid Id = default, string? Title = null, string? PersianTitle = null,
    string? Artist = null, string? Genre = null, string? PersianGenre = null,
    double Duration = 0, double Position = 0, bool Playing = false,
    string? CoverPath = null, float[]? Waveform = null, string? Error = null);

[JsonSerializable(typeof(SuggestionCommand))]
[JsonSerializable(typeof(SuggestionCardState))]
internal sealed partial class SuggestionCardJson : JsonSerializerContext { }

internal static class SuggestionLaunchPipe
{
    private const int MaximumFrame = 16 * 1024;
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;
    private static readonly string Name = GetName();

    internal static async Task<NamedPipeClientStream> ConnectAsync(int timeout, CancellationToken token)
    {
        var pipe = new NamedPipeClientStream(".", Name, PipeDirection.InOut, Options);
        try
        {
            await pipe.ConnectAsync(timeout, token);
            return pipe;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    internal static NamedPipeServerStream Listen() =>
        new(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, Options);

    internal static Task WriteCommandAsync(Stream stream, SuggestionCommand command, CancellationToken token) =>
        WriteAsync(stream, command, SuggestionCardJson.Default.SuggestionCommand, token);

    internal static Task<SuggestionCommand> ReadCommandAsync(Stream stream, CancellationToken token) =>
        ReadAsync(stream, SuggestionCardJson.Default.SuggestionCommand, token);

    internal static Task WriteStateAsync(Stream stream, SuggestionCardState state, CancellationToken token) =>
        WriteAsync(stream, state, SuggestionCardJson.Default.SuggestionCardState, token);

    internal static Task<SuggestionCardState> ReadStateAsync(Stream stream, CancellationToken token) =>
        ReadAsync(stream, SuggestionCardJson.Default.SuggestionCardState, token);

    private static async Task WriteAsync<T>(Stream stream, T value, JsonTypeInfo<T> type, CancellationToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(value, type);
        if (payload.Length > MaximumFrame) throw new InvalidDataException("Suggestion frame is too large.");
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, token).ConfigureAwait(false);
        await stream.WriteAsync(payload, token).ConfigureAwait(false);
    }

    private static async Task<T> ReadAsync<T>(Stream stream, JsonTypeInfo<T> type, CancellationToken token)
    {
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, token).ConfigureAwait(false);
        var size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size is < 1 or > MaximumFrame) throw new InvalidDataException("Invalid suggestion frame.");
        var payload = new byte[size];
        await stream.ReadExactlyAsync(payload, token).ConfigureAwait(false);
        return JsonSerializer.Deserialize(payload, type) ?? throw new InvalidDataException("Empty suggestion frame.");
    }

    private static string GetName()
    {
        using var process = Process.GetCurrentProcess();
        return $"Mizon.StartCompanion.SuggestionCard.{process.SessionId}";
    }
}
