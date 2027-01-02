using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Skimmer;

/// <summary>Deletes files the way Explorer does (Recycle Bin, Windows' own dialogs).</summary>
static class ShellOps
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    const uint FO_DELETE = 3;
    const uint FO_MOVE = 1, FO_COPY = 2;
    const string Effect = "Preferred DropEffect";
    [DllImport("user32.dll")]
    static extern uint GetClipboardSequenceNumber();

    public static void ToClipboard(string[] paths, bool cut)
    {
        if (paths.Length == 0) return;
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, paths);
        data.SetData(Effect, new MemoryStream(BitConverter.GetBytes(cut ? 2 : 1)));
        Clipboard.SetDataObject(data, true);
    }

    public static bool Paste(IWin32Window owner, string target)
    {
        uint sequence = GetClipboardSequenceNumber();
        var data = Clipboard.GetDataObject();
        if (data?.GetData(DataFormats.FileDrop) is not string[] paths || paths.Length == 0) return false;
        bool move = data.GetData(Effect) is MemoryStream ms && ms.Length >= 4 && BitConverter.ToInt32(ms.ToArray()) == 2;
        if (!Transfer(owner, paths, target, move)) return false;
        if (move && sequence != 0 && GetClipboardSequenceNumber() == sequence) Clipboard.Clear();
        return true;
    }

    // Keep name collisions, progress, cancellation and cross-volume moves
    // under Windows' control. Never suppress overwrite confirmation.
    internal static bool Transfer(IWin32Window owner, string[] paths, string target, bool move)
    {
        if (paths.Length == 0) return false;
        if (!Path.IsPathFullyQualified(target) || !Directory.Exists(target))
            throw new IOException(Lang.Get("err.nofolder"));
        target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
                path.IndexOfAny(['*', '?', '\0']) >= 0 || (!File.Exists(path) && !Directory.Exists(path)))
                throw new IOException(Lang.Get("viewer.changed"));
            if (move && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), target, StringComparison.OrdinalIgnoreCase))
                throw new IOException(Lang.Get("archive.same"));
        }
        var op = new SHFILEOPSTRUCT
        {
            hwnd = owner?.Handle ?? IntPtr.Zero,
            wFunc = move ? FO_MOVE : FO_COPY,
            pFrom = string.Join('\0', paths) + "\0\0",
            pTo = target + "\0\0",
            fFlags = FOF_ALLOWUNDO
        };
        int result = SHFileOperation(ref op);
        if (op.fAnyOperationsAborted) return false;
        if (result != 0) throw new IOException(Lang.Format("archive.error", result));
        return true;
    }

    public static bool Archive(IWin32Window owner, FileEntry[] files, bool second)
    {
        string target = second ? AppSettings.Current.Archive2 : AppSettings.Current.Archive1;
        if (string.IsNullOrWhiteSpace(target))
        {
            MessageBox.Show(owner, Lang.Format("archive.unset", second ? "Shift+M" : "M"), Lang.Get("app.title"),
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return false;
        }
        if (files.Any(f => !f.MatchesDisk())) throw new IOException(Lang.Get("viewer.changed"));
        return Transfer(owner, files.Select(f => f.FullPath).ToArray(), target, true);
    }

    public static bool Rename(IWin32Window owner, FileEntry file)
    {
        string name = PhotoNavigation.Prompt(owner, "nav.rename", file.Name, value => true);
        if (name == null || name == file.Name) return false;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') || !ImageLoader.IsImage(name))
            throw new IOException(Lang.Get("nav.invalid"));
        if (!file.MatchesDisk()) throw new IOException(Lang.Get("viewer.changed"));
        File.Move(file.FullPath, Path.Combine(Path.GetDirectoryName(file.FullPath), name));
        return true;
    }
    const ushort FOF_NOCONFIRMATION = 0x0010;
    const ushort FOF_ALLOWUNDO = 0x0040;
    const ushort FOF_WANTNUKEWARNING = 0x4000;

    // Bit 30 of WM_KEYDOWN is set by Windows for keyboard auto-repeat.
    internal static bool IgnoreDelete(Message message) =>
        message.Msg == 0x100 && message.WParam == (IntPtr)Keys.Delete && (message.LParam.ToInt64() & (1L << 30)) != 0;

    internal static bool IsPhotoPath(string path) =>
        !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) &&
        path.IndexOfAny(['*', '?', '\0']) < 0 && ImageLoader.IsImage(path) && File.Exists(path);

    /// <summary>
    /// permanent = false: to the Recycle Bin without a question (it can be undone); Windows still warns
    /// if a file cannot go to the Recycle Bin (e.g. on a network drive).
    /// permanent = true: Skimmer asks first ("No" is the default button).
    /// Returns true when the operation was not cancelled.
    /// </summary>
    public static bool Delete(IWin32Window owner, IReadOnlyCollection<string> paths, bool permanent, Func<bool> validate = null)
    {
        if (paths.Count == 0) return false;

        // Brand book ("Кнопки"): a dangerous action is confirmed by a separate question, "No" by default.
        // The Recycle Bin can be undone, so only the permanent delete asks.
        if (permanent && MessageBox.Show(owner, Lang.Format("del.confirm", paths.Count), Lang.Get("app.title"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return false;

        if (validate != null && !validate()) return false;
        if (!paths.All(IsPhotoPath)) return false;
        var op = new SHFILEOPSTRUCT
        {
            hwnd = owner?.Handle ?? IntPtr.Zero,
            wFunc = FO_DELETE,
            pFrom = string.Join("\0", paths) + "\0\0",
            fFlags = permanent ? FOF_NOCONFIRMATION : (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING)
        };
        int rc = SHFileOperation(ref op);
        return rc == 0 && !op.fAnyOperationsAborted;
    }
}
