using System.Runtime.InteropServices;
using System.Text;
using DeskVault.Core.Clipboard;
using DeskVault.Core.Infrastructure;

namespace DeskVault.Win32;

/// <summary>What was on the clipboard (only after the privacy check passed).</summary>
public sealed record ClipboardSnapshot(uint Sequence, ClipSkipReason Skipped, string? Text, byte[]? Dib);

/// <summary>
/// Clipboard history source: AddClipboardFormatListener on DeskVault's hidden message window (no polling, no
/// clipboard viewer chain). Reading opens the clipboard with the raw Win32 API and checks the format names first:
/// password-manager and "not in history" content is skipped before any data is touched. The listener is registered
/// with <see cref="ExitResources"/> and removed on every exit path.
/// </summary>
public sealed class ClipboardMonitor : IDisposable
{
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    private const uint CF_UNICODETEXT = 13;
    private const uint CF_DIB = 8;
    private const uint CF_DIBV5 = 17;
    private const uint GMEM_MOVEABLE = 0x0002;
    public const int MaxDibBytes = 96 * 1024 * 1024;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll")]
    private static extern uint EnumClipboardFormats(uint format);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClipboardFormatName(uint format, StringBuilder name, int max);

    [DllImport("user32.dll")]
    private static extern IntPtr GetClipboardData(uint format);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr mem);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr mem);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr mem);

    [DllImport("kernel32.dll")]
    private static extern UIntPtr GlobalSize(IntPtr mem);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalFree(IntPtr mem);

    private static readonly Dictionary<uint, string> StandardNames = new()
    {
        [1] = "CF_TEXT", [2] = "CF_BITMAP", [7] = "CF_OEMTEXT", [8] = "CF_DIB", [13] = "CF_UNICODETEXT", [15] = "CF_HDROP", [16] = "CF_LOCALE",
        [17] = "CF_DIBV5",
    };

    private readonly IntPtr _hwnd;
    private IntPtr _registered;
    private readonly IDisposable _exitToken;

    public ClipboardMonitor(IntPtr messageWindow)
    {
        _hwnd = messageWindow;
        if (AddClipboardFormatListener(messageWindow)) _registered = messageWindow;
        else AppLogger.Warn("AddClipboardFormatListener failed (" + Marshal.GetLastWin32Error() + ")");
        _exitToken = ExitResources.Shared.Register("AddClipboardFormatListener", Unregister);
    }

    public bool IsActive => _registered != IntPtr.Zero;

    /// <summary>The clipboard changed (raised from the message window procedure, on the UI thread).</summary>
    public event EventHandler? Changed;

    /// <summary>Call from the message window procedure.</summary>
    public bool ProcessMessage(int msg)
    {
        if (msg != WM_CLIPBOARDUPDATE) return false;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public static uint SequenceNumber => GetClipboardSequenceNumber();

    /// <summary>
    /// Reads the clipboard once. Returns null when it is busy (another program holds it open); the caller retries.
    /// Private content yields a snapshot with <see cref="ClipSkipReason"/> set and no data.
    /// </summary>
    public ClipboardSnapshot? TryRead(bool includeImages)
    {
        var sequence = GetClipboardSequenceNumber();
        if (!OpenClipboard(_hwnd)) return null;
        try
        {
            var names = new List<string>();
            for (var f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f)) names.Add(NameOf(f));
            var skip = ClipboardPolicy.Check(names, ReadFlag);
            if (skip != ClipSkipReason.None) return new ClipboardSnapshot(sequence, skip, null, null);

            if (IsClipboardFormatAvailable(CF_UNICODETEXT))
            {
                var bytes = ReadBytes(CF_UNICODETEXT, (ClipboardPolicy.MaxTextLength + 2) * 2, out var tooLarge);
                if (tooLarge) return new ClipboardSnapshot(sequence, ClipSkipReason.TooLarge, null, null);
                var text = DecodeText(bytes);
                var textSkip = ClipboardPolicy.CheckText(text);
                return textSkip == ClipSkipReason.None ? new ClipboardSnapshot(sequence, ClipSkipReason.None, text, null) : new ClipboardSnapshot(sequence, textSkip, null, null);
            }
            if (includeImages)
            {
                var format = IsClipboardFormatAvailable(CF_DIBV5) ? CF_DIBV5 : IsClipboardFormatAvailable(CF_DIB) ? CF_DIB : 0u;
                if (format != 0)
                {
                    var dib = ReadBytes(format, MaxDibBytes, out var tooLarge);
                    if (dib == null) return new ClipboardSnapshot(sequence, tooLarge ? ClipSkipReason.TooLarge : ClipSkipReason.Empty, null, null);
                    return new ClipboardSnapshot(sequence, ClipSkipReason.None, null, dib);
                }
            }
            return new ClipboardSnapshot(sequence, ClipSkipReason.Empty, null, null);
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>Puts plain Unicode text on the clipboard (no formatting). Returns the new sequence number, or 0.</summary>
    public uint WriteText(string text)
    {
        if (!OpenClipboard(_hwnd)) return 0;
        var mem = IntPtr.Zero;
        try
        {
            EmptyClipboard();
            var bytes = (text.Length + 1) * 2;
            mem = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)bytes);
            if (mem == IntPtr.Zero) return 0;
            var p = GlobalLock(mem);
            if (p == IntPtr.Zero) return 0;
            try
            {
                Marshal.Copy(text.ToCharArray(), 0, p, text.Length);
                Marshal.WriteInt16(p, text.Length * 2, 0);
            }
            finally
            {
                GlobalUnlock(mem);
            }
            if (SetClipboardData(CF_UNICODETEXT, mem) == IntPtr.Zero) return 0;
            mem = IntPtr.Zero; // owned by the clipboard now
            return GetClipboardSequenceNumber();
        }
        finally
        {
            if (mem != IntPtr.Zero) GlobalFree(mem);
            CloseClipboard();
        }
    }

    private static string NameOf(uint format)
    {
        if (StandardNames.TryGetValue(format, out var std)) return std;
        if (format < 0xC000) return "#" + format;
        var sb = new StringBuilder(256);
        return GetClipboardFormatName(format, sb, sb.Capacity) > 0 ? sb.ToString() : "#" + format;
    }

    /// <summary>A DWORD flag format ("CanIncludeInClipboardHistory"); null when it cannot be read.</summary>
    private static uint? ReadFlag(string name)
    {
        var bytes = ReadBytes(RegisterClipboardFormat(name), 64, out _);
        return bytes is { Length: >= 4 } ? BitConverter.ToUInt32(bytes, 0) : null;
    }

    private static string? DecodeText(byte[]? bytes)
    {
        if (bytes == null) return null;
        var chars = bytes.Length / 2;
        var text = Encoding.Unicode.GetString(bytes, 0, chars * 2);
        var nul = text.IndexOf('\0');
        return nul >= 0 ? text[..nul] : text;
    }

    /// <summary>Copies a global-memory clipboard format; null when missing or larger than <paramref name="max"/>.</summary>
    private static byte[]? ReadBytes(uint format, int max, out bool tooLarge)
    {
        tooLarge = false;
        if (format == 0) return null;
        var handle = GetClipboardData(format);
        if (handle == IntPtr.Zero) return null;
        var size = (long)GlobalSize(handle).ToUInt64();
        tooLarge = size > max;
        if (size <= 0 || tooLarge) return null;
        var p = GlobalLock(handle);
        if (p == IntPtr.Zero) return null;
        try
        {
            var data = new byte[size];
            Marshal.Copy(p, data, 0, (int)size);
            return data;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private void Unregister()
    {
        var h = Interlocked.Exchange(ref _registered, IntPtr.Zero);
        if (h != IntPtr.Zero) RemoveClipboardFormatListener(h);
    }

    public void Dispose() => _exitToken.Dispose();
}
