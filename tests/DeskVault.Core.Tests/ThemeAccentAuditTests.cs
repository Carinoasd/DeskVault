using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.3 static audits of the wallpaper colour: the picture file is only read (shared, never locked or written), decoded
/// to a thumbnail of at most 96 px with every COM object released, the screen is never captured, the path is never
/// logged, and a sandboxed run never sees the real wallpaper.
/// </summary>
public class ThemeAccentAuditTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Src(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { RepoRoot(), "src" }.Concat(parts).ToArray())).Replace("\r\n", "\n");

    [Fact]
    public void WallpaperExtractor_OnlyReadsThePictureFile_AndNeverTheScreen()
    {
        var x = Src("DeskVault.Win32", "WallpaperAccentExtractor.cs");
        Assert.Contains("new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete", x);
        Assert.Contains("SPI_GETDESKWALLPAPER = 0x0073", x);
        Assert.Contains("\"TranscodedWallpaper\"", x);
        Assert.Contains("public const int SampleSize = 96;", x);
        Assert.Contains("DominantColor.FitWithin(", x);
        Assert.Contains("scaler.Initialize(frame, (uint)tw, (uint)th, WICBitmapInterpolationModeFant)", x);
        // The file is closed before decoding starts, and every COM object is released in finally.
        var read = DockAppAuditTests.MethodBody(x, "public static PixelSample? ReadSample(");
        Assert.True(read.IndexOf("stream.ReadExactly(data);", StringComparison.Ordinal) < read.IndexOf("return Decode(", StringComparison.Ordinal));
        var decode = DockAppAuditTests.MethodBody(x, "private static PixelSample? Decode(");
        var final = decode[decode.IndexOf("finally", StringComparison.Ordinal)..];
        foreach (var com in new[] { "converter", "scaler", "frame", "decoder", "stream", "factory" }) Assert.Contains($"Release({com});", final);
        Assert.Contains("Marshal.FinalReleaseComObject(com)", x);
        // No screen capture, no writing, no path in the log (the code itself, not the comments that say so).
        var code = Code(x);
        Assert.DoesNotMatch(@"BitBlt|CopyFromScreen|GetDC\(|GetWindowDC|PrintWindow|CreateCompatibleBitmap", code);
        Assert.DoesNotMatch(@"File\.Write|File\.Create|FileAccess\.Write|FileMode\.Create|\.Save\(", code);
        foreach (Match m in Regex.Matches(x, @"AppLogger\.\w+\(([^;]*)\);")) Assert.DoesNotContain("path", m.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
        // A sandbox uses the stand-in picture only.
        Assert.Contains("if (DataPaths.SandboxWallpaper is { } sandbox) return", DockAppAuditTests.MethodBody(x, "public static string? WallpaperPath()"));
        Assert.Contains("DESKVAULT_WALLPAPER", Src("DeskVault.Core", "Infrastructure", "DataPaths.cs"));
    }

    [Fact]
    public void NoScreenCapture_IsAddedAnywhereForTheAccent()
    {
        // GenieFrameCapture (1.2) is the only file allowed to read pixels of a window; the colour engine never does.
        foreach (var file in new[] { Src("DeskVault.Core", "Theming", "DominantColor.cs"), Src("DeskVault.Core", "Theming", "AccentPalette.cs"),
                     Src("DeskVault.Core", "Theming", "StylePresets.cs"), Src("DeskVault.Core", "Theming", "ColorMath.cs") })
            Assert.DoesNotMatch(@"BitBlt|CopyFromScreen|PrintWindow|DllImport", Code(file));
    }

    /// <summary>Source without its comment lines.</summary>
    internal static string Code(string source) =>
        string.Join("\n", source.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
}
