# Compare the opened directories themselves. Their parents may be junctions or drive aliases.
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

public static class LegionSyncDirectory
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public Guid FileId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, System.IO.FileShare share,
        IntPtr security, System.IO.FileMode mode, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass,
        out FileIdInfo info, uint size);

    private static FileIdInfo? ReadId(string path, bool allowMissing)
    {
        const uint backupSemantics = 0x02000000; // Required to open a directory.
        const int fileIdInfoClass = 18;
        using (var handle = CreateFile(path, 0, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete,
            IntPtr.Zero, System.IO.FileMode.Open, backupSemantics, IntPtr.Zero))
        {
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                if (allowMissing && (error == 2 || error == 3))
                    return null; // First installation.
                throw new Win32Exception(error, "Cannot open directory: " + path);
            }
            FileIdInfo id;
            if (!GetFileInformationByHandleEx(handle, fileIdInfoClass, out id, (uint)Marshal.SizeOf(typeof(FileIdInfo))))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot identify directory: " + path);
            return id;
        }
    }

    public static bool AreSame(string source, string target)
    {
        return ReadId(source, false).Equals(ReadId(target, true));
    }
}
'@

if ([LegionSyncDirectory]::AreSame($env:SRC, $env:DST)) {
    throw 'Source and target are the same physical directory.'
}
