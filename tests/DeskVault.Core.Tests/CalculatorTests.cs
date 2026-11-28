using DeskVault.Core.Search;

namespace DeskVault.Core.Tests;

/// <summary>Alt+Q calculator and engineer conversions: correct results, and malicious or broken input never throws.</summary>
public class CalculatorTests
{
    [Theory]
    [InlineData("1+2*3", 7)]
    [InlineData("(1+2)*3", 9)]
    [InlineData("2^3^2", 512)]
    [InlineData("-2^2", -4)]
    [InlineData("2^-1", 0.5)]
    [InlineData("10 % 3", 1)]
    [InlineData("7/2", 3.5)]
    [InlineData("0xFF + 1", 256)]
    [InlineData("0b1010 * 2", 20)]
    [InlineData("1,024 * 4", 4096)]
    [InlineData("1e3 + 2.5E-1", 1000.25)]
    [InlineData("--3", 3)]
    [InlineData("  ( ( 4 ) )  ", 4)]
    [InlineData("6 × 7 ÷ 2", 21)]
    public void Evaluates(string expression, double expected)
    {
        var r = Calculator.Evaluate(expression);
        Assert.True(r.Ok, r.Error.ToString());
        Assert.Equal(expected, r.Value, 9);
    }

    [Theory]
    [InlineData("", Calculator.Error.Empty)]
    [InlineData("1/0", Calculator.Error.DivideByZero)]
    [InlineData("5 % (2-2)", Calculator.Error.DivideByZero)]
    [InlineData("10^400", Calculator.Error.Overflow)]
    [InlineData("1e400", Calculator.Error.Overflow)]
    [InlineData("0x1FFFFFFFFFFFFFFFF", Calculator.Error.Overflow)]
    [InlineData("1+", Calculator.Error.Syntax)]
    [InlineData("(1+2", Calculator.Error.Syntax)]
    [InlineData("1+2)", Calculator.Error.Syntax)]
    [InlineData("0x", Calculator.Error.Syntax)]
    [InlineData("abc", Calculator.Error.Syntax)]
    [InlineData("Process.Start(\"calc\")", Calculator.Error.Syntax)]
    [InlineData("1; DROP TABLE items", Calculator.Error.Syntax)]
    [InlineData("2 ** 3", Calculator.Error.Syntax)]
    public void RefusesBadInput_WithoutThrowing(string expression, Calculator.Error error) =>
        Assert.Equal(error, Calculator.Evaluate(expression).Error);

    [Fact]
    public void DeepNesting_AndLongInput_AreBounded()
    {
        Assert.Equal(Calculator.Error.TooDeep, Calculator.Evaluate(new string('(', 100) + "1" + new string(')', 100)).Error);
        Assert.Equal(Calculator.Error.TooDeep, Calculator.Evaluate(new string('-', 200) + "1").Error);
        Assert.Equal(Calculator.Error.TooLong, Calculator.Evaluate(string.Join("+", Enumerable.Repeat("1", 200))).Error);
        Assert.True(Calculator.Evaluate(new string('(', 30) + "1" + new string(')', 30)).Ok);
    }

    [Theory]
    [InlineData(1234567.0, "1,234,567")]
    [InlineData(0.1 + 0.2, "0.3")]
    [InlineData(-42.0, "-42")]
    [InlineData(1e20, "1E+20")]
    public void Formats(double value, string text) => Assert.Equal(text, Calculator.Format(value));

    [Fact]
    public void Bases_ShowDecimalHexAndBinary()
    {
        var rows = NumberConversions.Bases("0x1F")!;
        Assert.Equal(new[] { "31", "0x1F", "0b11111" }, rows.Select(r => r.Text));
        Assert.Equal(new[] { "10", "0xA", "0b1010" }, NumberConversions.Bases(" 0b1010 ")!.Select(r => r.Text));
        Assert.Equal("18,446,744,073,709,551,615", NumberConversions.Bases("0xFFFFFFFFFFFFFFFF")![0].Text);
        Assert.Null(NumberConversions.Bases("0x"));
        Assert.Null(NumberConversions.Bases("0xG1"));
        Assert.Null(NumberConversions.Bases("123"));
    }

    [Fact]
    public void Sizes_ShowBytesDecimalAndBinaryUnits()
    {
        var gb = NumberConversions.Sizes("512 GB")!;
        Assert.Equal(new[] { "512,000,000,000", "512 GB", "476.84 GiB" }, gb.Select(r => r.Text));
        var mb = NumberConversions.Sizes("4096MB")!;
        Assert.Equal(new[] { "4,096,000,000", "4.096 GB", "3.815 GiB" }, mb.Select(r => r.Text));
        Assert.Equal("1,649,267,441,664", NumberConversions.Sizes("1.5 TiB")![0].Text);
        Assert.Equal("1 KiB", NumberConversions.Sizes("1024 b")![2].Text);
        Assert.Null(NumberConversions.Sizes("12 parsecs"));
        Assert.Null(NumberConversions.Sizes("GB"));
        Assert.Null(NumberConversions.Sizes("9999999999999 PB"));
    }
}
