using DeskVault.Core.Backup;

namespace DeskVault.Core.Tests;

/// <summary>
/// The optional .deskvault file association: only per-user values under HKCU\Software\Classes, a quoted command,
/// and launch arguments recognised strictly. Nothing here touches the real registry.
/// </summary>
public class FileAssociationTests
{
    private const string Exe = @"C:\Apps\DeskVault 1.1\DeskVault.exe";

    [Fact]
    public void Values_StayUnderTheUsersClasses_AndQuoteTheCommand()
    {
        Assert.Equal(@"Software\Classes", BackupFileAssociation.ClassesKey);
        var values = BackupFileAssociation.Values(Exe, "DeskVault 完整備份");
        Assert.Equal(new[] { ".deskvault", @".deskvault\OpenWithProgids", "DeskVault.Backup", @"DeskVault.Backup\DefaultIcon", @"DeskVault.Backup\shell\open\command" },
            values.Select(v => v.SubKey));
        Assert.All(values, v => Assert.False(Path.IsPathRooted(v.SubKey)));
        Assert.Equal("DeskVault.Backup", values[0].Value);
        Assert.Equal("\"C:\\Apps\\DeskVault 1.1\\DeskVault.exe\" \"%1\"", values.Single(v => v.SubKey.EndsWith(@"\command")).Value);
        Assert.Equal("\"C:\\Apps\\DeskVault 1.1\\DeskVault.exe\",0", values.Single(v => v.SubKey.EndsWith("DefaultIcon")).Value);
        Assert.Equal("DeskVault 完整備份", values.Single(v => v.SubKey == "DeskVault.Backup").Value);
    }

    [Theory]
    [InlineData("DeskVault.exe")]
    [InlineData(@"Apps\DeskVault.exe")]
    [InlineData(@"C:\Apps\DeskVault.bat")]
    [InlineData("C:\\Apps\\\"evil\".exe")]
    [InlineData(@"C:\100%\DeskVault.exe")]
    [InlineData("")]
    public void Values_RefuseAnUnsafeExecutablePath(string exe) =>
        Assert.Throws<ArgumentException>(() => BackupFileAssociation.Values(exe, "x"));

    [Theory]
    [InlineData(new[] { @"C:\Backups\DeskVault-20261129.deskvault" }, @"C:\Backups\DeskVault-20261129.deskvault")]
    [InlineData(new[] { "\"C:\\My Backups\\home.DeskVault\"" }, @"C:\My Backups\home.DeskVault")]
    [InlineData(new[] { "--startup", @"\\nas\share\備份\家用.deskvault" }, @"\\nas\share\備份\家用.deskvault")]
    [InlineData(new[] { @"C:\Backups\..\Backups\a.deskvault" }, @"C:\Backups\a.deskvault")]
    [InlineData(new[] { "--startup" }, null)]
    [InlineData(new[] { "--lang", @"C:\x.deskvault" }, null)]
    [InlineData(new[] { "--capture", @"C:\shots.deskvault", "--demo" }, null)]
    [InlineData(new[] { "relative.deskvault" }, null)]
    [InlineData(new[] { @"\no-drive.deskvault" }, null)]
    [InlineData(new[] { @"C:\Backups\notes.zip" }, null)]
    [InlineData(new[] { @"C:\Backups\a.deskvault.exe" }, null)]
    [InlineData(new[] { "C:\\Backups\\bad|name.deskvault" }, null)]
    [InlineData(new[] { "C:\\Backups\\a\u0001.deskvault" }, null)]
    [InlineData(new[] { "" }, null)]
    public void BackupArgument_IsRecognisedStrictly(string[] args, string? expected) =>
        Assert.Equal(expected, BackupFileAssociation.BackupArgument(args));

    [Fact]
    public void BackupArgument_RefusesVeryLongPaths()
    {
        Assert.Null(BackupFileAssociation.BackupArgument(new[] { @"C:\" + new string('a', 5000) + ".deskvault" }));
        Assert.NotNull(BackupFileAssociation.BackupArgument(new[] { @"C:\" + new string('a', 300) + ".deskvault" }));
    }
}
