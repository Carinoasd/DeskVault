using System.Security.AccessControl;
using System.Security.Principal;

namespace DeskVault.Win32;

public enum FolderTrust
{
    /// <summary>Inside the user profile, or private to the current user / SYSTEM / Administrators.</summary>
    Private,

    /// <summary>A folder the user chose that other accounts can also access (needs the user's confirmation).</summary>
    SharedAccess,
}

/// <summary>
/// Archive folders outside the user profile (e.g. on D:\) are created atomically with a private ACL —
/// current user, SYSTEM and Administrators only, no inheritance from the drive. Reparse points and
/// folders owned by other accounts are refused, on the archive folder and on every ancestor.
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
    /// Throws <see cref="UnauthorizedAccessException"/> for reparse points or folders owned by another account.
    /// </summary>
    public static FolderTrust Ensure(string path)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\');
        if (IsInsideUserProfile(full))
        {
            // The profile already restricts access to this user.
            Directory.CreateDirectory(full);
            return FolderTrust.Private;
        }

        var parent = Path.GetDirectoryName(full);
        if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) throw new DirectoryNotFoundException(parent ?? full);
        VerifyAncestors(parent);

        if (!Directory.Exists(full))
        {
            // Created in one step with its private ACL: no window with inherited permissions.
            new DirectoryInfo(full).Create(BuildSecurity());
            VerifyOwnerAndReparse(full);
            return FolderTrust.Private;
        }

        VerifyOwnerAndReparse(full);
        // Never silently re-privatise an existing folder: while it was open, other accounts may have placed
        // content inside that keeps its own permissions. Anything not private needs the user's confirmation.
        return IsDaclPrivate(new DirectoryInfo(full).GetAccessControl(AccessControlSections.Access))
            ? FolderTrust.Private
            : FolderTrust.SharedAccess;
    }

    /// <summary>Every ancestor up to the volume root must not be a reparse point; non-root ancestors must have a trusted owner.</summary>
    public static void VerifyAncestors(string folder)
    {
        for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
        {
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("A parent folder is a reparse point: " + dir.FullName);
            if (dir.Parent == null) break; // volume root: owned by the OS / TrustedInstaller
            var owner = OwnerOf(dir.FullName);
            if (owner == null || !TrustedOwners.Contains(owner))
                throw new UnauthorizedAccessException("A parent folder is owned by another account: " + dir.FullName);
        }
    }

    public static void VerifyOwnerAndReparse(string path)
    {
        var info = new DirectoryInfo(path);
        if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Archive folder is a reparse point: " + path);
        var owner = OwnerOf(path);
        if (owner == null || !TrustedOwners.Contains(owner))
            throw new UnauthorizedAccessException("Archive folder is owned by another account: " + path);
    }

    /// <summary>Protected DACL whose allow entries only name the current user, SYSTEM or Administrators.</summary>
    public static bool IsDaclPrivate(DirectorySecurity security)
    {
        if (!security.AreAccessRulesProtected) return false;
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow) continue;
            if (rule.IdentityReference is not SecurityIdentifier sid || !PrivateSids.Contains(sid)) return false;
        }
        return true;
    }

    private static SecurityIdentifier CurrentUser => WindowsIdentity.GetCurrent().User!;

    private static SecurityIdentifier? OwnerOf(string path) =>
        new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;

    private static HashSet<SecurityIdentifier> PrivateSids => new()
    {
        CurrentUser,
        new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
        new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
    };

    private static HashSet<SecurityIdentifier> TrustedOwners
    {
        get
        {
            var set = PrivateSids;
            // NT SERVICE\TrustedInstaller owns OS-created folders.
            set.Add(new SecurityIdentifier("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464"));
            return set;
        }
    }

    public static DirectorySecurity BuildSecurity()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        const InheritanceFlags inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (var sid in PrivateSids)
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        security.SetOwner(CurrentUser);
        return security;
    }
}
