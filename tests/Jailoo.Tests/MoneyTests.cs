using Jailoo.Domain.Common;
using Xunit;

namespace Jailoo.Tests;

public class MoneyTests
{
    // Проверочный пример из ТЗ, раздел 7
    [Theory]
    [InlineData(7000, 1000, 700)]   // юрта 3500 × 2 ночи, 10%
    [InlineData(2400, 1200, 288)]   // питание 1200 × 2, 12%
    [InlineData(3000, 1500, 450)]   // трансфер, 15%
    [InlineData(3000, 1200, 360)]   // конная прогулка 1500 × 2, 12%
    public void Commission_matches_spec_example(int line, int rateBp, int expected)
        => Assert.Equal(expected, Money.Commission(line, rateBp));

    [Fact]
    public void Spec_example_totals_15400_and_commission_1798()
    {
        int[] lines = [7000, 2400, 3000, 3000];
        int[] rates = [1000, 1200, 1500, 1200];
        Assert.Equal(15400, lines.Sum());
        Assert.Equal(1798, lines.Zip(rates, Money.Commission).Sum());
    }

    [Theory]
    [InlineData(5, 1000, 1)]  // 0.5 -> 1 (вверх)
    [InlineData(4, 1000, 0)]  // 0.4 -> 0
    [InlineData(0, 3000, 0)]
    public void Commission_rounds_half_up(int line, int rateBp, int expected)
        => Assert.Equal(expected, Money.Commission(line, rateBp));

    [Theory]
    [InlineData(-1, 1000)]
    [InlineData(1000, -1)]
    [InlineData(1000, 3001)]
    public void Commission_rejects_invalid_input(int line, int rateBp)
        => Assert.Throws<ArgumentOutOfRangeException>(() => Money.Commission(line, rateBp));
}
