namespace LIN.Cloud.Caddy.Services.Extensions;

// Ruta agrupable a partir del request-target de Caddy.
internal static class RequestUriExtensions
{
    internal const int MaxLength = 512;

    private const string Placeholder = "{id}";
    private const int MinHexIdLength = 16;
    private const int MinTokenIdLength = 32;

    private static readonly string[] GuidFormats = ["D", "N", "B", "P"];

    internal static string ToRoutePath(this string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return "/";

        var target = StripAuthority(uri.Split('?', '#')[0]);
        if (target is null)
            return "/";

        var segments = target
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => IsVariable(s) ? Placeholder : s);

        var path = $"/{string.Join('/', segments)}";
        return path.Length <= MaxLength ? path : path[..MaxLength];
    }

    // Forma absoluta ("https://x.com/a") → lo que sigue al host; null si no hay ruta.
    private static string? StripAuthority(string target)
    {
        if (!target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return target;

        var authorityStart = target.IndexOf("://", StringComparison.Ordinal) + 3;
        var slash = target.IndexOf('/', authorityStart);
        return slash < 0 ? null : target[(slash + 1)..];
    }

    private static bool IsVariable(string segment)
    {
        return segment.All(char.IsAsciiDigit)
            || GuidFormats.Any(f => Guid.TryParseExact(segment, f, out _))
            || (segment.Length >= MinHexIdLength && segment.All(char.IsAsciiHexDigit))
            || (segment.Length >= MinTokenIdLength && segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') && segment.Any(char.IsAsciiDigit));
    }
}
