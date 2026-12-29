using System.Globalization;

namespace Mizon.Windows.Features.Music.Suggestions;

// This activation deliberately cannot pass media ids, account state or commands.
internal readonly record struct SuggestionLaunch(int X, int Y, int Side, int Dx, int Dy)
{
    internal const string WarmupUri = "mizon-suggestion://warm/";
    internal const string LauncherLease = @"Local\Mizon.StartCompanion.SuggestionLease";

    internal Uri ToUri() => new(FormattableString.Invariant($"mizon-suggestion://open/{X}/{Y}/{Side}/{Dx}/{Dy}"));

    internal static bool TryParse(Uri? uri, out SuggestionLaunch request)
    {
        request = default;
        if (uri is not { IsAbsoluteUri: true, Scheme: "mizon-suggestion", Host: "open", Port: -1,
            UserInfo: "", Query: "", Fragment: "" } || uri.OriginalString.Length > 96) return false;
        var fields = uri.AbsolutePath[1..].Split('/');
        if (fields.Length != 5) return false;
        Span<int> values = stackalloc int[5];
        for (var i = 0; i < fields.Length; i++)
            if (!int.TryParse(fields[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out values[i])) return false;
        if (values[0] is < -100000 or > 100000 || values[1] is < -100000 or > 100000 ||
            values[2] is < 96 or > 600 || values[3] is < -364 or > 364 || values[4] is < -364 or > 364) return false;
        request = new(values[0], values[1], values[2], values[3], values[4]);
        return request.ToUri().OriginalString == uri.OriginalString;
    }
}
