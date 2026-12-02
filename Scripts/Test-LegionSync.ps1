# Inspect the opened directories. Either path may pass through a junction or drive alias.
$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint size, uint flags);

    private static SafeFileHandle OpenDirectory(string path, bool allowMissing)
    {
        const uint backupSemantics = 0x02000000; // Required to open a directory.
        var handle = CreateFile(path, 0, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete,
            IntPtr.Zero, System.IO.FileMode.Open, backupSemantics, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;

        int error = Marshal.GetLastWin32Error();
        handle.Dispose();
        if (allowMissing && (error == 2 || error == 3)) return null; // First installation.
        throw new Win32Exception(error, "Cannot open directory: " + path);
    }

    private static FileIdInfo ReadId(SafeFileHandle handle)
    {
        const int fileIdInfoClass = 18;
        FileIdInfo id;
        if (!GetFileInformationByHandleEx(handle, fileIdInfoClass, out id, (uint)Marshal.SizeOf(typeof(FileIdInfo))))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return id;
    }

    private static string FinalPath(SafeFileHandle handle)
    {
        const uint volumeNameNt = 2; // Use the underlying volume, independent of drive letters.
        var path = new StringBuilder(260);
        uint length = GetFinalPathNameByHandle(handle, path, (uint)path.Capacity, volumeNameNt);
        if (length >= path.Capacity)
        {
            path.EnsureCapacity(checked((int)length)); // Required size includes the terminator.
            length = GetFinalPathNameByHandle(handle, path, (uint)path.Capacity, volumeNameNt);
        }
        if (length == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (length >= path.Capacity) throw new InvalidOperationException("Directory path changed during validation.");
        return path.ToString();
    }

    public static void CheckMirrorTarget(string source, string target)
    {
        using (var src = OpenDirectory(source, false))
        using (var dst = OpenDirectory(target, true))
        {
            if (dst == null) return;
            if (ReadId(src).Equals(ReadId(dst)))
                throw new InvalidOperationException("Source and target are the same physical directory.");
            string targetPrefix = FinalPath(dst).TrimEnd('\\') + "\\";
            if (FinalPath(src).StartsWith(targetPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Mirror target contains the source directory.");
        }
    }
}
'@

[LegionSyncDirectory]::CheckMirrorTarget($env:SRC, $env:DST)
if (Test-Path -LiteralPath (Join-Path $env:DST '.git')) {
    throw "Mirror target is a Git working tree: $env:DST"
}

foreach ($file in 'About/About.xml', '1.6/Assemblies/DMS_Legion.dll', '1.7/Assemblies/DMS_Legion.dll', '1.6/CombatExtended/Assemblies/DMS_Legion_CE.dll') {
    $path = Join-Path $env:STAGE $file
    if (![IO.File]::Exists($path) -or (Get-Item -LiteralPath $path).Length -eq 0) {
        throw "Missing or empty staged file: $file"
    }
}

$manifest = [xml][IO.File]::ReadAllText((Join-Path $env:STAGE 'LoadFolders.xml'))
$required = @('Defs/Defs', 'Defs/Languages', 'Defs/Patches', '1.6/Defs', '1.7/Defs', '1.7/Languages', '1.7/Patches')
foreach ($version in 'v1.6', 'v1.7') {
    $entries = $manifest.SelectNodes("/loadFolders/$version/li")
    if ($entries.Count -eq 0) { throw "Missing staged load folders for $version" }
    foreach ($entry in $entries) { $required += $entry.InnerText.Trim() }
}
foreach ($folder in ($required | Select-Object -Unique)) {
    $path = Join-Path $env:STAGE $folder
    if (!(Test-Path -LiteralPath $path -PathType Container) -or !(Get-ChildItem -LiteralPath $path -File -Recurse | Select-Object -First 1)) {
        throw "Missing or empty staged mod folder: $folder"
    }
}

# These payloads sit under load folders that also contain unrelated files.
$payloads = @{ 'Content/Textures' = '.png'; '1.6/CombatExtended/Patches' = '.xml' }
foreach ($folder in $payloads.Keys) {
    $path = Join-Path $env:STAGE $folder
    $extension = $payloads[$folder]
    if (Test-Path -LiteralPath $path -PathType Container) {
        $content = Get-ChildItem -LiteralPath $path -Filter "*$extension" -File -Recurse |
            Where-Object { $_.Length -gt 0 -and $_.Extension -eq $extension } |
            Select-Object -First 1
        if ($content) { continue }
    }
    throw "Missing non-empty $extension file in staged mod folder: $folder"
}
