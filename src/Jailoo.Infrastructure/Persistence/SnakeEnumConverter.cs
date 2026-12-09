using System.Text;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Jailoo.Infrastructure.Persistence;

internal static class EnumSnake<T> where T : struct, Enum
{
    private static readonly Dictionary<T, string> ToDbMap =
        Enum.GetValues<T>().ToDictionary(v => v, v => ToSnake(v.ToString()));
    private static readonly Dictionary<string, T> FromDbMap =
        ToDbMap.ToDictionary(kv => kv.Value, kv => kv.Key);

    public static string ToDb(T v) => ToDbMap[v];
    public static T FromDb(string s) => FromDbMap[s];

    private static string ToSnake(string name)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0) sb.Append('_');
            sb.Append(char.ToLowerInvariant(name[i]));
        }
        return sb.ToString();
    }
}

public class SnakeEnumConverter<T>() : ValueConverter<T, string>(v => EnumSnake<T>.ToDb(v), s => EnumSnake<T>.FromDb(s))
    where T : struct, Enum;
