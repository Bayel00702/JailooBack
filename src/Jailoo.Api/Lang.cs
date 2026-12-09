namespace Jailoo.Api;

public static class Lang
{
    /// <summary>Accept-Language: ky -> "ky", всё остальное -> "ru".</summary>
    public static string From(HttpRequest request)
    {
        var header = request.Headers.AcceptLanguage.ToString();
        var first = header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? "";
        return first.StartsWith("ky", StringComparison.OrdinalIgnoreCase) ? "ky" : "ru";
    }
}
