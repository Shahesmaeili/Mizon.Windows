using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Mizon.Windows.Services;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Mizon.Windows.Controls;

// One decoded image is shared by all visible cells. Cell lookup never touches disk.
internal sealed class MoodEmojiAtlas(BitmapImage image, int columns, int rows, Dictionary<string, int> cells)
{
    internal bool Contains(string emoji) => cells.ContainsKey(emoji);

    internal bool TryGetCell(string emoji, out BitmapImage source, out Matrix transform)
    {
        source = image;
        transform = default;
        if (!cells.TryGetValue(emoji, out var index)) return false;
        transform = new Matrix
        {
            M11 = columns, M22 = rows,
            OffsetX = -(index % columns), OffsetY = -(index / columns)
        };
        return true;
    }

    internal static async Task<MoodEmojiAtlas?> LoadAsync(CancellationToken token)
    {
        try
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "Assets", "MoodEmojis");
            var lines = await File.ReadAllLinesAsync(Path.Combine(directory, "Previews.txt"), token);
            var layout = lines.Length > 0 ? lines[0].Split(' ') : [];
            if (layout.Length != 3 ||
                !int.TryParse(layout[0], CultureInfo.InvariantCulture, out var columns) ||
                !int.TryParse(layout[1], CultureInfo.InvariantCulture, out var rows) ||
                !int.TryParse(layout[2], CultureInfo.InvariantCulture, out var cellSize) ||
                columns is < 1 or > 64 || rows is < 1 or > 64 || cellSize is < 1 or > 64 ||
                lines.Length < 2 || lines.Length - 1 > columns * rows)
                throw new InvalidDataException("Invalid mood emoji atlas index.");

            var cells = new Dictionary<string, int>(lines.Length - 1, StringComparer.Ordinal);
            for (var i = 1; i < lines.Length; i++) cells.Add(lines[i], i - 1);
            using var file = File.OpenRead(Path.Combine(directory, "Previews.png"));
            using var stream = file.AsRandomAccessStream();
            var image = new BitmapImage
            {
                // Force one full-size decode. Adaptive decode would size the shared
                // source for its first 32-DIP brush instead of the complete sheet.
                DecodePixelWidth = columns * cellSize
            };
            await image.SetSourceAsync(stream).AsTask(token);
            token.ThrowIfCancellationRequested();
            if (image.PixelWidth != columns * cellSize || image.PixelHeight != rows * cellSize)
                throw new InvalidDataException("Invalid mood emoji atlas size.");
            return new(image, columns, rows, cells);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return null; }
        catch (Exception exception)
        {
            AppLog.Information("Bundled mood previews could not be loaded: " + exception.GetType().Name);
            return null; // The existing authenticated preview endpoint can still supply the artwork.
        }
    }
}
