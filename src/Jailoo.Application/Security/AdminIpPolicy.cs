using System.Net;

namespace Jailoo.Application.Security;

/// <summary>Список IP, с которых разрешены /api/v1/admin/*. Пустой список — ограничения нет.</summary>
public static class AdminIpPolicy
{
    /// <summary>Разбор строки «1.2.3.4, 5.6.7.8». Ошибка в адресе останавливает запуск, чтобы опечатка не сняла защиту.</summary>
    public static IReadOnlyList<string> Parse(string? csv)
    {
        var result = new List<string>();
        foreach (var part in (csv ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!IPAddress.TryParse(part, out var ip))
                throw new FormatException($"Security:AdminAllowedIps: '{part}' не IP-адрес");
            var text = NormalizeIp(ip);
            if (!result.Contains(text)) result.Add(text);
        }
        return result;
    }

    public static bool Allows(string? remoteIp, IReadOnlyCollection<string> allowed)
    {
        if (allowed.Count == 0) return true;
        if (!IPAddress.TryParse(remoteIp, out var ip)) return false;
        return allowed.Contains(NormalizeIp(ip));
    }

    private static string NormalizeIp(IPAddress ip) => (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
}
