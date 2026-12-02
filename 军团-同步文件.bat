@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "ERRORLEVEL="

REM Sync loadable mod files from this checkout to RimWorld Mods.
REM Usage: double-click to sync, or pass --preview to list changes only.

set "PREVIEW="
if /I "%~1"=="--preview" set "PREVIEW=/L"
if not "%~1"=="" if /I not "%~1"=="--preview" (
    echo Usage: "%~nx0" [--preview]
    exit /b 1
)

set "SRC=%~dp0"
if "%SRC:~-1%"=="\" set "SRC=%SRC:~0,-1%"
for %%I in ("%SRC%") do set "MOD_NAME=%%~nxI"
set "DST_ROOT=D:\steam\steamapps\common\RimWorld\Mods"
set "DST=%DST_ROOT%\%MOD_NAME%"
set "STAGE="

echo.
echo [DMSL] Sync loadable mod files to RimWorld local Mods folder
echo ------------------------------------------------------------
echo Source: %SRC%
echo Target: %DST%
echo ------------------------------------------------------------
echo.

if /I "%SRC%"=="%DST%" (
    echo [ERROR] Source and target are the same folder.
    goto :fail
)
if /I not "%MOD_NAME%"=="The Dead Man's Switch - Legion" (
    echo [ERROR] Unexpected mod folder name: %MOD_NAME%
    goto :fail
)
if not exist "%SRC%\About\About.xml" (
    echo [ERROR] This is not the Legion mod root.
    goto :fail
)
findstr /C:"<packageId>Srxf.DeadManSwitch.Legion</packageId>" "%SRC%\About\About.xml" >nul
if errorlevel 1 (
    echo [ERROR] Source packageId is not Srxf.DeadManSwitch.Legion.
    goto :fail
)
if not exist "%SRC%\LoadFolders.xml" (
    echo [ERROR] LoadFolders.xml is missing.
    goto :fail
)
if not exist "%DST_ROOT%\" (
    echo [ERROR] RimWorld Mods folder does not exist: %DST_ROOT%
    goto :fail
)

set "STAGE_CANDIDATE=%TEMP%\DMSL-release-%RANDOM%-%RANDOM%"
mkdir "%STAGE_CANDIDATE%"
if errorlevel 1 goto :fail
set "STAGE=%STAGE_CANDIDATE%"

echo [1/4] Staging allowlisted mod files...
for %%D in (About Defs Content 1.6 1.7) do (
    robocopy "%SRC%\%%D" "%STAGE%\%%D" /E /R:1 /W:1 /XJ /NFL /NDL /NJH /NJS /NP /XD Source Doc Docs Scripts Test Tests bin obj obj_ce Debug Release __pycache__ /XF PublishedFileId.txt *.cs *.csproj *.sln *.user *.suo *.pdb *.mdb *.cache *.tmp *.bak *.log *.bat *.cmd *.ps1 *.py *.md .gitignore .gitattributes .DS_Store Thumbs.db *.deps.json AGENTS.md
    if errorlevel 8 goto :fail
)
copy /Y "%SRC%\LoadFolders.xml" "%STAGE%\LoadFolders.xml" >nul
if errorlevel 1 goto :fail

set "DMSL_SYNC_SCRIPT=%~f0"
powershell.exe -NoProfile -NonInteractive -Command "$parts=[IO.File]::ReadAllText($env:DMSL_SYNC_SCRIPT) -csplit '(?m)^:validateRelease\r?$',2; if ([string]::IsNullOrWhiteSpace($parts[1])) { throw 'Release validation is missing.' }; & ([scriptblock]::Create($parts[1]))"
if errorlevel 1 goto :fail

echo.
echo [2/4] Mirroring staged files...
robocopy "%STAGE%" "%DST%" /MIR /R:1 /W:1 /XJ /XF PublishedFileId.txt %PREVIEW%
set "ROBOCOPY_EXIT=%ERRORLEVEL%"
if %ROBOCOPY_EXIT% GEQ 8 (
    echo [ERROR] Robocopy failed. Exit code: %ROBOCOPY_EXIT%
    goto :fail
)

echo.
echo [3/4] Preserving Workshop IDs...
if exist "%SRC%\About\PublishedFileId.txt" if not exist "%DST%\About\PublishedFileId.txt" (
    if defined PREVIEW (
        echo Would seed: %DST%\About\PublishedFileId.txt
    ) else (
        copy /Y "%SRC%\About\PublishedFileId.txt" "%DST%\About\PublishedFileId.txt" >nul
        if errorlevel 1 goto :fail
    )
)
if exist "%SRC%\PublishedFileId.txt" if not exist "%DST%\PublishedFileId.txt" (
    if defined PREVIEW (
        echo Would seed: %DST%\PublishedFileId.txt
    ) else (
        copy /Y "%SRC%\PublishedFileId.txt" "%DST%\PublishedFileId.txt" >nul
        if errorlevel 1 goto :fail
    )
)

echo.
echo [4/4] Checking result...
call :cleanup
if errorlevel 1 goto :fail
if defined PREVIEW (echo [OK] Preview complete. Target was not modified.) else (echo [OK] Sync complete.)
echo Target folder: %DST%
echo.
if "%~1"=="" pause
exit /b 0

:fail
call :cleanup
echo.
echo [DMSL] Sync failed.
if "%~1"=="" pause
exit /b 1

:cleanup
if not defined STAGE exit /b 0
if not exist "%STAGE%\" exit /b 0
rmdir /S /Q "%STAGE%"
if exist "%STAGE%\" (
    echo [ERROR] Failed to remove staging folder: %STAGE%
    exit /b 1
)
exit /b 0

:validateRelease
# 用目录句柄识别实际位置，源或目标都可能通过目录联接或盘符别名访问。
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
        const uint backupSemantics = 0x02000000; // 打开目录句柄需要此标志。
        var handle = CreateFile(path, 0, System.IO.FileShare.ReadWrite | System.IO.FileShare.Delete,
            IntPtr.Zero, System.IO.FileMode.Open, backupSemantics, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;

        int error = Marshal.GetLastWin32Error();
        handle.Dispose();
        if (allowMissing && (error == 2 || error == 3)) return null; // 首次安装时目标可以不存在。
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
        const uint volumeNameNt = 2; // 按实际卷识别目录，避开盘符别名。
        var path = new StringBuilder(260);
        uint length = GetFinalPathNameByHandle(handle, path, (uint)path.Capacity, volumeNameNt);
        if (length >= path.Capacity)
        {
            path.EnsureCapacity(checked((int)length)); // 所需长度包含字符串结束符。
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

# 这些加载目录还含有其他资源，须按文件类型验证贴图和补丁。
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
