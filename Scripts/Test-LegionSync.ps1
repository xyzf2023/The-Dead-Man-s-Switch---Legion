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
