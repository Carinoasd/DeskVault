using System.Globalization;
using System.Text.RegularExpressions;

namespace DeskVault.Core.Search;

/// <summary>A value shown as one row of Alt+Q results (the text is what Enter copies).</summary>
public sealed record ConversionRow(string Label, string Text);

/// <summary>
/// Engineer conversions for Alt+Q: "0x1F" / "0b1010" show decimal, hexadecimal and binary; "512 GB", "4096 MB",
/// "1.5 TiB" show the bytes and the decimal (kB, MB, GB…) and binary (KiB, MiB, GiB…) sizes.
/// </summary>
public static partial class NumberConversions
{
    private static readonly (string Unit, double Factor)[] Units =
    {
        ("B", 1), ("KB", 1e3), ("MB", 1e6), ("GB", 1e9), ("TB", 1e12), ("PB", 1e15),
        ("KIB", 1024d), ("MIB", Math.Pow(1024, 2)), ("GIB", Math.Pow(1024, 3)), ("TIB", Math.Pow(1024, 4)), ("PIB", Math.Pow(1024, 5)),
    };

    [GeneratedRegex(@"^\s*(0[xX][0-9a-fA-F]{1,16}|0[bB][01]{1,64})\s*$")]
    private static partial Regex BaseInput();

    [GeneratedRegex(@"^\s*([0-9][0-9_,]*(?:\.[0-9]+)?)\s*([kKmMgGtTpP]?[iI]?[bB])\s*$")]
    private static partial Regex SizeInput();

    /// <summary>"0x…" or "0b…": the number in decimal, hexadecimal and binary.</summary>
    public static IReadOnlyList<ConversionRow>? Bases(string? input)
    {
        if (input == null) return null;
        var m = BaseInput().Match(input);
        if (!m.Success) return null;
        var text = m.Groups[1].Value;
        ulong value;
        try
        {
            value = text[1] is 'x' or 'X' ? Convert.ToUInt64(text[2..], 16) : Convert.ToUInt64(text[2..], 2);
        }
        catch (OverflowException)
        {
            return null;
        }
        return new[]
        {
            new ConversionRow("DEC", value.ToString("#,0", CultureInfo.InvariantCulture)),
            new ConversionRow("HEX", "0x" + value.ToString("X", CultureInfo.InvariantCulture)),
            new ConversionRow("BIN", "0b" + Convert.ToString(unchecked((long)value), 2)),
        };
    }

    /// <summary>"512 GB" and friends: the exact bytes, then the size in decimal and in binary units.</summary>
    public static IReadOnlyList<ConversionRow>? Sizes(string? input)
    {
        if (input == null) return null;
        var m = SizeInput().Match(input);
        if (!m.Success) return null;
        var number = m.Groups[1].Value.Replace(",", "").Replace("_", "");
        var unit = m.Groups[2].Value.ToUpperInvariant();
        if (unit == "IB") return null;
        var factor = Units.FirstOrDefault(u => u.Unit == unit).Factor;
        if (factor == 0 || !double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount)) return null;
        var bytes = amount * factor;
        if (!double.IsFinite(bytes) || bytes > 1e21) return null;
        return new[]
        {
            new ConversionRow("Bytes", Math.Round(bytes).ToString("#,0", CultureInfo.InvariantCulture)),
            new ConversionRow("SI", Scaled(bytes, 1000, new[] { "B", "kB", "MB", "GB", "TB", "PB" })),
            new ConversionRow("IEC", Scaled(bytes, 1024, new[] { "B", "KiB", "MiB", "GiB", "TiB", "PiB" })),
        };
    }

    private static string Scaled(double bytes, double step, string[] names)
    {
        var i = 0;
        var v = bytes;
        while (v >= step && i < names.Length - 1)
        {
            v /= step;
            i++;
        }
        var digits = v >= 100 || i == 0 ? "#,0.##" : "#,0.###";
        return v.ToString(digits, CultureInfo.InvariantCulture) + " " + names[i];
    }
}
