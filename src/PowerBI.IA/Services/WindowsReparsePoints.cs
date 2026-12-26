using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PowerBI.IA.Services;

/// <summary>Reads Windows reparse metadata without following the final entry.</summary>
public static class WindowsReparsePoints
{
    private const uint ReparsePointAttribute = 0x00000400;
    private const uint NameSurrogateBit = 0x20000000;
    private const uint CloudTag = 0x9000001A;
    private const uint CloudTagMask = 0xFFFF0FFF;

    // Cloud variants CLOUD through CLOUD_F differ only in bits 12-15. They
    // represent synchronized content, not another named filesystem location.
    public static bool IsCloudTag(uint tag) =>
        (tag & NameSurrogateBit) == 0 && (tag & CloudTagMask) == CloudTag;

    /// <summary>Returns the tag, or zero for an entry that is not a reparse point.</summary>
    public static uint GetTag(string path)
    {
        if (!OperatingSystem.IsWindows())
            throw new IOException("La verificación de enlaces requiere Windows.");

        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var prefixLength = fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? 4 : 0;
        if (fullPath.AsSpan(prefixLength).IndexOfAny('*', '?') >= 0)
            throw new IOException("La ruta que se verifica no puede contener comodines.");

        // FindFirstFile cannot inspect a volume/share root directly. Such roots
        // normally have no reparse tag; never treat an unverified reparse root
        // as an ordinary folder.
        if (fullPath.Equals(Path.GetPathRoot(fullPath), StringComparison.OrdinalIgnoreCase))
        {
            if ((File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) == 0) return 0;
            throw new IOException("No se pudo verificar el enlace en la raíz: " + fullPath);
        }

        var nativePath = fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? fullPath
            : fullPath.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + fullPath[2..]
            : @"\\?\" + fullPath;

        using var handle = FindFirstFile(nativePath, out var data);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            throw new IOException("No se pudo verificar el tipo de enlace de Windows: " + fullPath,
                new Win32Exception(error));
        }

        // dwReserved0 is defined only when FILE_ATTRIBUTE_REPARSE_POINT is set.
        return (data.FileAttributes & ReparsePointAttribute) != 0 ? data.Reserved0 : 0;
    }

    // Native Windows WIN32_FIND_DATAW: 592 bytes, including both fixed Unicode
    // filename buffers. No buffer is omitted even though only metadata is used.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FindData
    {
        public uint FileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint Reserved0;
        public uint Reserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string FileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string AlternateFileName;
    }

    private sealed class FindHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public FindHandle() : base(true) { }
        protected override bool ReleaseHandle() => FindClose(handle);
    }

    [DllImport("kernel32.dll", EntryPoint = "FindFirstFileW", ExactSpelling = true,
        CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern FindHandle FindFirstFile(string fileName, out FindData findData);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr findHandle);
}
