@echo off
setlocal EnableExtensions DisableDelayedExpansion

REM Sync only loadable mod files to RimWorld Mods. Place this file in the mod root.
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
for %%D in (About Defs Defs\Defs Defs\Languages Defs\Patches Defs\Odyssey Defs\Royalty 1.6 Content 1.6\AncientCorps 1.6\Motorized 1.6\CombatExtended 1.7) do (
    if not exist "%SRC%\%%D\" (
        echo [ERROR] Required mod folder is missing: %%D
        goto :fail
    )
)
if not exist "%SRC%\1.6\Assemblies\DMS_Legion.dll" (
    echo [ERROR] Main assembly is missing. Build it before syncing.
    goto :fail
)
if not exist "%SRC%\1.7\Assemblies\DMS_Legion.dll" (
    echo [ERROR] 1.7 main assembly is missing. Build it before syncing.
    goto :fail
)
if not exist "%SRC%\1.6\CombatExtended\Assemblies\DMS_Legion_CE.dll" (
    echo [ERROR] CE assembly is missing. Build it before syncing.
    goto :fail
)
if not exist "%DST_ROOT%\" (
    echo [ERROR] RimWorld Mods folder does not exist: %DST_ROOT%
    goto :fail
)

set "STAGE=%TEMP%\DMSL-release-%RANDOM%-%RANDOM%"
if exist "%STAGE%\" (
    echo [ERROR] Temporary staging folder already exists: %STAGE%
    set "STAGE="
    goto :fail
)
mkdir "%STAGE%"
if errorlevel 1 goto :fail

echo [1/4] Staging allowlisted mod files...
for %%D in (About Defs Content 1.6 1.7) do (
    robocopy "%SRC%\%%D" "%STAGE%\%%D" /E /R:1 /W:1 /XJ /NFL /NDL /NJH /NJS /NP /XD Source Doc Docs Scripts Test Tests bin obj obj_ce Debug Release __pycache__ /XF PublishedFileId.txt *.cs *.csproj *.sln *.user *.suo *.pdb *.mdb *.cache *.tmp *.bak *.log *.bat *.cmd *.ps1 *.py *.md .gitignore .gitattributes .DS_Store Thumbs.db *.deps.json AGENTS.md
    if errorlevel 8 goto :fail
)
copy /Y "%SRC%\LoadFolders.xml" "%STAGE%\LoadFolders.xml" >nul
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
