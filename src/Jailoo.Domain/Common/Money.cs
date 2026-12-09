namespace Jailoo.Domain.Common;

/// <summary>Все суммы — целые сомы, ставки — базисные пункты (1000 = 10%).</summary>
public static class Money
{
    public const int MaxRateBp = 3000;

    /// <summary>Комиссия = round(lineTotal * rateBp / 10000) до целого сома (half away from zero).</summary>
    public static int Commission(int lineTotal, int rateBp)
    {
        if (lineTotal < 0) throw new ArgumentOutOfRangeException(nameof(lineTotal));
        if (rateBp is < 0 or > MaxRateBp) throw new ArgumentOutOfRangeException(nameof(rateBp));
        return (int)(((long)lineTotal * rateBp + 5000) / 10000);
    }
}
