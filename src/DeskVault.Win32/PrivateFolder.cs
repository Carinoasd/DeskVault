using System.Security.AccessControl;
using System.Security.Principal;

namespace DeskVault.Win32;

/// <summary>
/// Creates folders outside the user profile (e.g. an archive on D:\) with a private ACL:
/// current user, SYSTEM and Administrators only, inheritance from the drive root disabled.
/// </summary>
public static class PrivateFolder
{
    public static bool IsInsideUserProfile(string path)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\') + "\\";
        try
        {
            return (Path.GetFullPath(path).TrimEnd('\\') + "\\").StartsWith(profile, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Creates <paramref name="path"/> if missing. Existing folders are left untouched.</summary>
    public static void Ensure(string path)
    {
        if (Directory.Exists(path)) return;
        if (IsInsideUserProfile(path))
        {
            // The profile already restricts access to this user.
            Directory.CreateDirectory(path);
            return;
        }
        var parent = Path.GetDirectoryName(path.TrimEnd('\\'));
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        new DirectoryInfo(path).Create(BuildSecurity());
    }

    public static DirectorySecurity BuildSecurity()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        var user = WindowsIdentity.GetCurrent().User!;
        foreach (var sid in new SecurityIdentifier[]
                 {
                     user,
                     new(WellKnownSidType.LocalSystemSid, null),
                     new(WellKnownSidType.BuiltinAdministratorsSid, null),
                 })
        {
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        }
        security.SetOwner(user);
        return security;
    }
}
