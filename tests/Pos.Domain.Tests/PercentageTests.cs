using Pos.Domain.Common;

namespace Pos.Domain.Tests;

public class PercentageTests
{
    [Fact]
    public void Constructor_NegativeValue_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Percentage(-0.0001m));
    }

    [Fact]
    public void Constructor_MoreThanFourDecimalPlaces_Throws()
    {
        Assert.Throws<ArgumentException>(() => new Percentage(8.87501m));
    }

    [Fact]
    public void Constructor_FourDecimalPlaces_KeepsTheValue()
    {
        var percentage = new Percentage(8.8750m);

        Assert.Equal(8.8750m, percentage.Value);
    }
}
