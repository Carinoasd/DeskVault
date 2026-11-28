namespace DeskVault.Core.Rules;

/// <summary>Immutable snapshot of a file-system entry used by the rule engine.</summary>
public sealed record FileCandidate(
    string FullPath,
    string Name,
    string Extension,
    bool IsDirectory,
    long Size,
    DateTime Created,
    DateTime Modified,
    FileAttributes Attributes)
{
    public string NameWithoutExtension => IsDirectory ? Name : Path.GetFileNameWithoutExtension(Name);
    public string ParentFolder => Path.GetDirectoryName(FullPath.TrimEnd('\\', '/')) ?? "";

    public static FileCandidate? TryCreate(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var fi = new FileInfo(path);
                return new FileCandidate(fi.FullName, fi.Name, fi.Extension.ToLowerInvariant(), false, fi.Length,
                    fi.CreationTime, fi.LastWriteTime, fi.Attributes);
            }
            if (Directory.Exists(path))
            {
                var di = new DirectoryInfo(path);
                return new FileCandidate(di.FullName.TrimEnd('\\', '/'), di.Name, "", true, 0,
                    di.CreationTime, di.LastWriteTime, di.Attributes);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }
}
