namespace Jailoo.Application.Common;

/// <summary>Часовой пояс проекта — Asia/Bishkek (UTC+6, без перехода на летнее время).</summary>
public static class Clock
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
}
