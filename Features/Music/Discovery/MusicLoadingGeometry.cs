using System.Runtime.InteropServices;
using Windows.Foundation;

namespace Mizon.Windows.Features.Music.Discovery;

public enum MusicLoadingLayoutKind
{
    None, FeatureHero, ArtistSpotlight, ArtistRail, Genres, DiscoverNext, Recent, Library, Friends, Trending,
    PlaylistCards, PlaylistTracks
}

// Dimensions follow the music controls' actual card sizes, gutters and viewport breakpoints.
internal sealed class MusicLoadingGeometry
{
    internal readonly record struct Slot(Rect Bounds, double Radius, bool Surface);
    private readonly List<Slot> _slots = [];
    internal ReadOnlySpan<Slot> Slots => CollectionsMarshal.AsSpan(_slots);
    private MusicLoadingLayoutKind _kind;
    private double _width = double.NaN, _height;

    internal double Calculate(MusicLoadingLayoutKind kind, double width)
    {
        // Measure and arrange usually receive the same width, including subsequent
        // passes caused by neighboring widgets. Never reuse across a breakpoint.
        if (_kind == kind && _width == width) return _height;
        _slots.Clear();
        _height = kind switch
        {
            MusicLoadingLayoutKind.FeatureHero => Hero(width),
            MusicLoadingLayoutKind.ArtistSpotlight => Spotlight(width),
            MusicLoadingLayoutKind.ArtistRail => Rail(width, 224, 12, 6, Card.Artist),
            MusicLoadingLayoutKind.Genres => Rail(width, 194, 10, 7, Card.Genre),
            MusicLoadingLayoutKind.DiscoverNext => Rail(width, 224, 12, 6, Card.Music),
            MusicLoadingLayoutKind.Recent => Rail(width, 300, 12, 6, Card.Compact),
            MusicLoadingLayoutKind.Library => Widget(width, kind),
            MusicLoadingLayoutKind.Friends => Widget(width, kind),
            MusicLoadingLayoutKind.Trending => Widget(width, kind),
            MusicLoadingLayoutKind.PlaylistCards => PlaylistCards(width),
            MusicLoadingLayoutKind.PlaylistTracks => PlaylistTracks(width),
            _ => 0
        };
        _kind = kind;
        _width = width;
        return _height;
    }

    private void Block(double x, double y, double w, double h, double radius = 4, bool surface = false) =>
        _slots.Add(new(new Rect(x, y, Math.Max(0, w), Math.Max(0, h)), radius, surface));

    private void Face(double x, double y, double w, double h, double radius) => Block(x, y, w, h, radius, surface: true);

    private double Hero(double width)
    {
        var w = Math.Max(0, width - 16);
        var h = MusicHomeGeometry.HeroHeight(w);
        var compact = w < MusicHomeGeometry.HeroWideWidth;
        var inset = compact ? 12 : 20;
        var y = 12d;
        var left = 8 + inset;
        var right = width - left;
        var tile = compact ? 24 : 30;
        Face(8, y, w, h, 12);
        Block(8, y, w, h, 12);
        Block(left, y + inset, 30, 30, 7);
        Block(left + 38, y + inset + 9, Math.Min(104, w * .18), 9);
        for (var i = 0; i < 3; i++) Block(right - 18 - (3 - i) * (tile + 6), y + inset, tile, tile, 8);
        var info = y + h - (compact ? 66 : 78);
        var badge = compact ? 28 : 40;
        Block(left, info - badge - 21, badge, badge, 20);
        Block(right - badge, info - badge - 21, badge, badge, 20);
        Block(left, info - 16, Math.Min(168, w * .34), compact ? 12 : 17);
        Block(right - Math.Min(112, w * .28), info - 16, Math.Min(112, w * .28), 12);
        Block(width * .43, info - 13, compact ? 0 : width * .14, compact ? 0 : 7);
        Block(left, y + h - (compact ? 53 : 70), w - 2 * inset, 3, 1.5);
        Block(left, y + h - inset - 32, Math.Min(103, w * .29), 32, 8);
        Block((width - 72) / 2, y + h - inset - 26, 72, 22, 6);
        Block(right - Math.Min(95, w * .29), y + h - inset - 32, Math.Min(95, w * .29), 32, 8);
        return h + 28;
    }

    private double Spotlight(double width)
    {
        var compact = width < MusicHomeGeometry.SpotlightWideWidth;
        var h = compact ? MusicHomeGeometry.SpotlightCompactHeight : MusicHomeGeometry.SpotlightWideHeight;
        var portrait = compact ? 118 : 174;
        var image = Math.Max(0, Math.Min(portrait, width * (compact ? .3 : .245)));
        var informationX = width * (compact ? .325 : .58);
        var informationWidth = Math.Max(0, width - informationX - 18);
        Face(0, 0, width, h, 18);
        Block(10, 10, 52, 12);
        Block((informationX - image) / 4, (compact ? 90 : h / 2) - image / 2, image, image, 90);
        Block(informationX, compact ? 22 : 27, informationWidth * .66, compact ? 17 : 22);
        Block(informationX, compact ? 49 : 62, informationWidth * .84, 9);
        for (var i = 0; i < 3; i++)
        {
            var slot = informationWidth / 3;
            var x = informationX + i * slot;
            Face(x, compact ? 70 : 89, slot - 5, compact ? 49 : 54, 8);
            Block(x + 7, compact ? 80 : 100, Math.Max(0, slot - 19), 13);
            Block(x + 7, compact ? 102 : 123, Math.Max(0, slot - 23), 6);
        }
        Block(informationX, compact ? 132 : 169, Math.Min(72, informationWidth * .49), 30, 8);
        Block(width - 49, compact ? 132 : 169, 30, 30, 8);
        for (var i = 0; i < 3; i++)
        {
            var x = compact ? 12 + i * (width - 12) / 3 : width * .255 + 8;
            var y = compact ? h - 54 : 31 + i * 53;
            var w = compact ? (width - 36) / 3 : width * .31 - 16;
            Face(x, y, w, 44, 8);
            Block(x + Math.Max(0, w - 39), y + 6, 32, 32, 7);
            Block(x + 7, y + 10, Math.Max(0, w - 56), 8);
            Block(x + 7, y + 25, Math.Max(0, w * .39 - 12), 6);
        }
        return h;
    }

    private enum Card { Artist, Genre, Music, Compact }

    private double Rail(double width, double cardWidth, double spacing, int count, Card kind)
    {
        var toolbar = kind is Card.Artist or Card.Genre;
        Header(0, 0, width, full: true, actions: toolbar);
        var subtitle = !toolbar;
        if (subtitle) Block(0, 56, Math.Min(180, width * .56), 8);
        var y = kind switch { Card.Genre => 56, Card.Artist => 64, _ => 81 };
        var h = kind switch { Card.Genre => 138, Card.Artist => 282, Card.Music => 336, _ => 114 };
        for (var i = 0; i < count; i++)
        {
            var x = i * (cardWidth + spacing);
            Face(x, y, cardWidth, h, kind == Card.Genre ? 8 : 16);
            switch (kind)
            {
                case Card.Artist:
                    Block(x + 8, y + 8, cardWidth - 16, 92, 10);
                    Block(x + cardWidth - 72, y + 72, 56, 56, 28);
                    Block(x + 14, y + 123, 108, 12);
                    Block(x + 14, y + 142, 70, 7);
                    Block(x + 14, y + 173, 64, 13);
                    Block(x + 120, y + 173, 65, 13);
                    Block(x + 14, y + 194, 62, 7);
                    Block(x + 120, y + 194, 62, 7);
                    Block(x + 12, y + h - 48, cardWidth - 24, 36, 8);
                    break;
                case Card.Genre:
                    Block(x, y, cardWidth, h, 8);
                    Block(x + 144, y + 13, 38, 38, 8);
                    Block(x + 14, y + 84, 99, 13);
                    Block(x + 14, y + 105, 68, 7);
                    Block(x + 151, y + 104, 29, 21, 6);
                    break;
                case Card.Music:
                    Block(x + 8, y + 8, 208, 208, 10);
                    Block(x + 151, y + 18, 54, 19, 6);
                    Block(x + 18, y + 185, 49, 18, 6);
                    Block(x + 13, y + 232, 32, 32, 16);
                    Block(x + 54, y + 235, 117, 13);
                    Block(x + 54, y + 258, 81, 8);
                    Block(x + 13, y + 282, 198, 1, 0);
                    Block(x + 14, y + 300, 49, 9);
                    Block(x + 185, y + 292, 24, 24, 12);
                    break;
                case Card.Compact:
                    Block(x + 200, y + 12, 88, 88, 9);
                    Block(x + 12, y + 13, 148, 12);
                    Block(x + 12, y + 33, 99, 7);
                    Block(x + 164, y + 48, 28, 28, 14);
                    Block(x + 12, y + 52, 72, 8);
                    Block(x + 12, y + 85, 55, 8);
                    break;
            }
        }
        return y + h + (kind == Card.Genre ? 0 : 6);
    }

    private void Header(double x, double y, double w, bool full, bool actions)
    {
        Block(x, y + (full ? 8 : 6), Math.Min(full ? 172 : 126, w * .56), full ? 19 : 14);
        Block(x, y + (full ? 38 : 28), Math.Min(76, w * .25), 2, 1);
        Block(x + w - (full ? 38 : 28), y, full ? 38 : 28, full ? 38 : 28, 10);
        Block(x + w - (full ? 76 : 60), y + 4, actions ? 30 : 0, actions ? 30 : 0, 8);
    }

    private double Widget(double width, MusicLoadingLayoutKind kind)
    {
        var w = Math.Max(0, width - 24);
        var wide = width >= MusicHomeGeometry.WidgetWideWidth;
        var y = 74d;
        var library = kind == MusicLoadingLayoutKind.Library;
        var friends = kind == MusicLoadingLayoutKind.Friends;
        var tileCount = library ? 5 : friends ? 3 : 5;
        var rowHeight = library ? 68d : friends ? 146 : 62;
        var spacing = library ? 6d : friends ? 10 : 5;
        var listWidth = wide && !friends ? (w - 12) * (library ? .574 : .55) : w;
        var listX = wide && !friends && !library ? width - 12 - listWidth : 12;
        var listHeight = tileCount * rowHeight + (tileCount - 1) * spacing;
        if (friends && wide) listHeight = 2 * rowHeight + spacing;
        var heroHeight = library ? 80 : wide ? Math.Max(190, listHeight) : 190;
        var listY = friends ? y : wide ? y + (library ? 22 : 0) : y + heroHeight + (library ? 31 : 8);
        var height = Math.Max(listY + listHeight, friends ? 0 : y + heroHeight) + 32;
        Face(0, 0, width, height, 16);
        Header(15, 14, Math.Max(0, w - 6), full: false, actions: false);
        Block(15, 55, Math.Min(120, w * .65), 8);
        var heroX = wide && library ? 12 + listWidth + 12 : 12;
        var heroW = friends ? 0 : wide ? w - listWidth - 12 : w;
        Face(heroX, y, heroW, friends ? 0 : heroHeight, library ? 11 : 13);
        Block(heroX + 12, y + (library ? 10 : 14), friends ? 0 : 30, friends ? 0 : 25, 6);
        Block(heroX + 12, y + heroHeight - 37, Math.Min(heroW * .65, 145), friends ? 0 : 12);
        Block(heroX + 12, y + heroHeight - 17, Math.Min(heroW * .45, 93), friends ? 0 : 7);
        for (var i = 0; i < tileCount; i++)
        {
            var paired = friends && wide;
            var tileW = paired ? (w - 10) / 2 : listWidth;
            var x = paired ? listX + i % 2 * (tileW + 10) : listX;
            var top = listY + (paired ? i / 2 : i) * (rowHeight + spacing);
            Face(x, top, tileW, rowHeight, 11);
            var art = library ? 48 : friends ? 64 : 42;
            Block(x + tileW - art - 8, top + (friends ? 66 : 9), art, art, 9);
            Block(x + (friends ? tileW - 44 : 9), top + 8, friends ? 36 : 13, friends ? 36 : 10, friends ? 13 : 4);
            var lead = friends || library ? 11 : 32;
            Block(x + lead, top + (friends ? 19 : 17), Math.Min(tileW * .46, 118), 10);
            Block(x + lead, top + 36, Math.Min(tileW * .36, 91), 7);
            Block(x + lead, top + (friends ? 95 : 49), Math.Min(tileW * .26, 68), 7);
        }
        Block(15, height - 19, w * .53, 1, 0);
        Block(15 + w * .56, height - 22, w * .39, 7);
        return height;
    }

    private double PlaylistCards(double width)
    {
        var columns = MusicHomeGeometry.PlaylistColumns(width);
        var item = MusicHomeGeometry.PlaylistColumnWidth(width);
        var w = Math.Max(0, item - 12);
        var art = Math.Max(0, w - 24);
        var artHeight = art * 212 / 240;
        var h = artHeight + 91;
        for (var i = 0; i < 6; i++)
        {
            var x = width - (i % columns + 1) * item + 6;
            var y = 8 + i / columns * (h + 12);
            Face(x, y, w, h, 16);
            Block(x + 12, y + 17, art, artHeight, 12);
            Block(x + 24, y + artHeight - 16, Math.Min(64, art * .42), 22, 8);
            Block(x + w * .29, y + artHeight + 38, w * .62, 13);
            Block(x + w * .48, y + artHeight + 64, w * .43, 8);
        }
        return 16 + ((6 + columns - 1) / columns) * (h + 12);
    }

    private double PlaylistTracks(double width)
    {
        for (var i = 0; i < 7; i++)
        {
            var y = 5 + i * 80;
            Face(4, y, width - 8, 74, 13);
            Block(20, y + 29, 16, 16, 5);
            Block(52, y + 31, 31, 10);
            Block(width - 100, y + 11, 52, 52, 9);
            Block(width - 32, y + 31, 12, 10);
            var textWidth = Math.Max(0, Math.Min(200, width - 198));
            Block(width - 112 - textWidth, y + 23, textWidth, 12);
            Block(width - 112 - textWidth * .64, y + 45, textWidth * .64, 8);
        }
        return 568;
    }
}
