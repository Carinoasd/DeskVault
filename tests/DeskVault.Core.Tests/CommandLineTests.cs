using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Tests;

public class CommandLineTests
{
    [Theory]
    [InlineData(@"C:\tools\run.bat")]
    [InlineData(@"C:\tools\run.CMD")]
    [InlineData(@"C:\Users\x\Desktop\Tool.lnk")]
    [InlineData(@"C:\Windows\System32\cmd.exe")]
    public void BatchTargets_QuoteEveryArgument_KeepingMetacharactersLiteral(string target)
    {
        Assert.True(CommandLine.TryBuildArguments(target, new[] { @"C:\a&calc.txt", @"C:\b|c.txt", @"C:\plain.txt" }, out var args));
        Assert.Equal("\"C:\\a&calc.txt\" \"C:\\b|c.txt\" \"C:\\plain.txt\"", args);
    }

    [Theory]
    [InlineData(@"C:\100%PATH%.txt")]
    [InlineData(@"C:\wow!.txt")]
    [InlineData(@"C:\a^b.txt")]
    public void BatchTargets_RejectCmdExpansionCharacters(string file)
    {
        Assert.False(CommandLine.TryBuildArguments(@"C:\t\run.bat", new[] { file }, out _));
    }

    [Fact]
    public void BatchTargets_DirectoryArguments_DoNotEscapeTheClosingQuote()
    {
        Assert.True(CommandLine.TryBuildArguments(@"C:\t\run.bat", new[] { @"C:\some dir\", @"D:\" }, out var args));
        Assert.Equal("\"C:\\some dir\" \"D:\\.\"", args);
    }

    [Fact]
    public void ExeTargets_UseArgvQuoting()
    {
        Assert.True(CommandLine.TryBuildArguments(@"C:\t\tool.exe", new[] { @"C:\plain.txt", @"C:\with space\a.txt", @"C:\dir\" }, out var args));
        Assert.Equal("C:\\plain.txt \"C:\\with space\\a.txt\" C:\\dir\\", args);
        Assert.Equal("\"C:\\my dir\\\\\"", CommandLine.Quote(@"C:\my dir\"));
        Assert.Equal("\"a&b\"", CommandLine.Quote("a&b"));
        Assert.Equal("\"\"", CommandLine.Quote(""));
    }
}
