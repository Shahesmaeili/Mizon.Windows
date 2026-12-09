// From DevWinUI ParticleGlobe (MIT). See LICENSE.txt and README.md.
using System.Text;

using System.IO;
using System.Linq;
using Windows.Foundation;

namespace Mizon.Windows.Features.Vpn.Globe;

internal static partial class WorldMapData
{
    private const int Magic = 0x50414D57;

    public const string DefaultPath = "ms-appx:///Assets/WorldMap/WorldMap.bin";

    public static Task<WorldMapDataSet> LoadAsync(Uri? source) => Task.Run(() =>
    {
        using var stream = OpenMap(source);
        return Read(stream);
    });

    private static Stream OpenMap(Uri? source)
    {
        if (source is null || source.OriginalString == DefaultPath)
            return typeof(WorldMapData).Assembly.GetManifestResourceStream("Mizon.Vpn.WorldMap.bin")
                ?? throw new FileNotFoundException("The embedded world map is missing.");

        var path = source switch
        {
            { IsAbsoluteUri: false } => Path.Combine(AppContext.BaseDirectory, source.OriginalString),
            { IsFile: true } => source.LocalPath,
            { Scheme: "ms-appx" } => Path.Combine(AppContext.BaseDirectory, source.LocalPath.TrimStart('/')),
            _ => throw new NotSupportedException("World map data requires a packaged or local file.")
        };
        return File.OpenRead(path);
    }

    private static WorldMapDataSet Read(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);

        if (reader.ReadInt32() != Magic)
        {
            throw new InvalidDataException("Invalid world map data file.");
        }

        reader.ReadInt32();
        float width = reader.ReadSingle();
        float height = reader.ReadSingle();
        int countryCount = reader.ReadInt32();

        var countries = new List<WorldMapCountry>(countryCount);
        var points = new List<float>(4096);

        for (int i = 0; i < countryCount; i++)
        {
            string code = reader.ReadString();
            string name = reader.ReadString();
            var main = new Rect(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

            int shapeCount = reader.ReadInt32();
            var shapes = new List<WorldMapShapeData>(shapeCount);

            for (int s = 0; s < shapeCount; s++)
            {
                var shape = new WorldMapShapeData();
                int figureCount = reader.ReadInt32();

                for (int f = 0; f < figureCount; f++)
                {
                    int commandCount = reader.ReadInt32();
                    var ops = new byte[commandCount];
                    points.Clear();

                    for (int c = 0; c < commandCount; c++)
                    {
                        byte op = reader.ReadByte();
                        ops[c] = op;

                        int pairs = op switch { 0 => 1, 1 => 1, 2 => 3, _ => 0 };
                        for (int p = 0; p < pairs * 2; p++)
                        {
                            points.Add(reader.ReadUInt16() / 10f);
                        }
                    }

                    shape.Figures.Add(new WorldMapFigureData(ops, points.ToArray()));
                }

                shapes.Add(shape);
            }

            countries.Add(new WorldMapCountry(code, name, main, shapes));
        }

        return new WorldMapDataSet(new Size(width, height), countries);
    }
}
