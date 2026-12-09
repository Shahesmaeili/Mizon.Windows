using System.Globalization;

namespace Mizon.Windows.Features.Music.Details;

internal readonly record struct TimedLyricWord(string Text, int Start, int End);

internal readonly record struct LyricHeaderWord(int Index, int Offset, int Length, int Start, int End);

internal readonly record struct LyricHeaderGrapheme(int Offset, int Length, int Word, int Start, int End);

internal sealed class LyricHeaderTimeline
{
    private LyricHeaderTimeline(int lineOrder, string text, LyricHeaderGrapheme[] graphemes, LyricHeaderWord[] words)
    {
        LineOrder = lineOrder;
        Text = text;
        Graphemes = graphemes;
        Words = words;
    }

    internal int LineOrder { get; }
    internal string Text { get; }
    internal LyricHeaderGrapheme[] Graphemes { get; }
    internal LyricHeaderWord[] Words { get; }

    internal int? GetWordStart(int index)
    {
        foreach (var word in Words)
        {
            if (word.Index == index)
                return word.Start;
        }
        return null;
    }

    internal static LyricHeaderTimeline Create(int lineOrder, string text, int start, int end, IEnumerable<TimedLyricWord> timedWords)
    {
        text = text.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Replace('\u2028', ' ').Replace('\u2029', ' ');
        if (start < 0 || end <= start)
            return new(lineOrder, text, [], []);

        var words = GetWordRanges(text);
        var offsets = StringInfo.ParseCombiningCharacters(text);
        var glyphs = new List<LyricHeaderGrapheme>(offsets.Length);
        var timedRanges = new List<LyricHeaderWord>(words.Count);
        var wordCursor = 0;
        var glyphCursor = 0;
        var lastEnd = start;
        foreach (var timing in timedWords)
        {
            var wordStart = Math.Clamp(timing.Start, lastEnd, end);
            var wordEnd = Math.Min(timing.End, end);
            if (wordStart >= wordEnd || string.IsNullOrWhiteSpace(timing.Text))
                continue;
            var expected = MatchText(timing.Text.AsSpan());
            var match = words.FindIndex(wordCursor, range => MatchText(text.AsSpan(range.Start, range.End - range.Start)) == expected);
            if (match < 0)
                continue;

            var range = words[match];
            timedRanges.Add(new(match, range.Start, range.End - range.Start, wordStart, wordEnd));
            while (glyphCursor < offsets.Length && offsets[glyphCursor] < range.Start)
                glyphCursor++;
            var firstGlyph = glyphCursor;
            while (glyphCursor < offsets.Length && offsets[glyphCursor] < range.End)
                glyphCursor++;

            var count = glyphCursor - firstGlyph;
            for (var index = 0; index < count; index++)
            {
                var offsetIndex = firstGlyph + index;
                var offset = offsets[offsetIndex];
                var nextOffset = offsetIndex + 1 < offsets.Length ? offsets[offsetIndex + 1] : text.Length;
                glyphs.Add(new(offset, nextOffset - offset, match,
                    Interpolate(wordStart, wordEnd, index, count), Interpolate(wordStart, wordEnd, index + 1, count)));
            }

            wordCursor = match + 1;
            lastEnd = wordEnd;
        }

        return new(lineOrder, text, glyphs.ToArray(), timedRanges.ToArray());
    }

    internal int FindActiveGrapheme(int position)
    {
        var low = 0;
        var high = Graphemes.Length;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if (Graphemes[mid].End <= position) low = mid + 1;
            else high = mid;
        }

        return low < Graphemes.Length && position >= Graphemes[low].Start ? low : -1;
    }

    private static int Interpolate(int start, int end, int offset, int count) =>
        start + (int)((long)(end - start) * offset / count);

    private static List<(int Start, int End)> GetWordRanges(string text)
    {
        var words = new List<(int, int)>();
        for (var position = 0; position < text.Length;)
        {
            if (char.IsWhiteSpace(text[position]))
            {
                position++;
                continue;
            }

            var first = position++;
            while (position < text.Length && !char.IsWhiteSpace(text[position]))
                position++;
            words.Add((first, position));
        }
        return words;
    }

    private static string MatchText(ReadOnlySpan<char> text)
    {
        text = text.Trim();
        while (text.Length > 1 && char.IsPunctuation(text[0])) text = text[1..];
        while (text.Length > 1 && char.IsPunctuation(text[^1])) text = text[..^1];
        return text.ToString().Normalize().Replace('\u064a', '\u06cc').Replace('\u0643', '\u06a9');
    }
}
