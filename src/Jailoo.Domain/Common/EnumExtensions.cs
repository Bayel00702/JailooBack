using System.Text;

namespace Jailoo.Domain.Common;

/// <summary>Enum &lt;-&gt; snake_case строка (как хранится в БД и отдаётся в API).</summary>
public static class EnumExtensions
{
    public static string ToSnake<T>(this T value) where T : struct, Enum
    {
        var name = value.ToString();
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(name[i]));
        }
        return sb.ToString();
    }

    public static bool TryParseSnake<T>(string? s, out T result) where T : struct, Enum
    {
        result = default;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var key = s.Trim().ToLowerInvariant();
        foreach (var v in Enum.GetValues<T>())
        {
            if (v.ToSnake() == key) { result = v; return true; }
        }
        return false;
    }
}
