using System.Security.AccessControl;
using System.Security.Principal;

namespace DeskVault.Win32;

/// <summary>
/// Archive folders outside the user profile (e.g. on D:\) are created with a private ACL — current user,
/// SYSTEM and Administrators only, no inheritance from the drive root. Existing folders are refused when
/// they are reparse points or owned by someone else (pre-created by another user to read archived files).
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

    /// <summary>
    /// Makes sure <paramref name="path"/> exists and is safe to archive into.
    /// Throws <see cref="UnauthorizedAccessException"/> when an existing folder is not trustworthy.
    /// </summary>
    public static void Ensure(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\');
        if (IsInsideUserProfile(full))
        {
            // The profile already restricts access to this user.
            Directory.CreateDirectory(full);
            return;
        }

        if (Directory.Exists(full))
        {
            Verify(full);
            return;
        }

        // Every ancestor must exist and be trustworthy; the archive folder itself is created atomically
        // with its private ACL, so there is no window in which it exists with inherited permissions.
        var parent = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
            throw new DirectoryNotFoundException(parent ?? full);
        if (new DirectoryInfo(parent).Parent != null) Verify(parent);
        new DirectoryInfo(full).Create(BuildSecurity());
        Verify(full);
    }

    /// <summary>Rejects reparse points and folders whose owner is not the current user, SYSTEM or Administrators.</summary>
    public static void Verify(string path)
    {
        var info = new DirectoryInfo(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Archive folder is a reparse point: " + path);
        var owner = info.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        if (owner == null || !TrustedOwners().Contains(owner))
            throw new UnauthorizedAccessException("Archive folder is owned by another account: " + path);
    }

    private static HashSet<SecurityIdentifier> TrustedOwners() => new()
    {
        WindowsIdentity.GetCurrent().User!,
        new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
        new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
    };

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
