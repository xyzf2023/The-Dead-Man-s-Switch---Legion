@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
set "ERRORLEVEL="
set "RANDOM="
set "buildRc=1"
set "interactive=1"
if /i "%~1"=="--no-pause" set "interactive="

pushd "%~dp0" || (
    echo [FAIL] Cannot enter the build script directory.
    goto :finish
)
set "project=DMS_Legion_CE.csproj"
set "assembly=DMS_Legion_CE.dll"
for %%D in ("..\1.6\CombatExtended\Assemblies") do set "publishDir=%%~fD"
if not exist "%project%" (
    echo [FAIL] Missing project "%project%".
    goto :leave
)

rem 同时启动的 cmd 可能取得相同随机数。只有成功创建目录的进程才能使用和清理它。
set "attempt=0"
:reserveStage
set /a attempt+=1 >nul
set "stageRel=..\.dmsl-build-%RANDOM%-%RANDOM%"
for %%D in ("%stageRel%") do set "stage=%%~fD"
mkdir "%stage%" 2>nul && goto :build
if exist "%stage%" if %attempt% LSS 8 goto :reserveStage
echo [FAIL] Cannot create staging directory "%stage%".
goto :leave

:build
rem MSBuild 在生成 PDB 路径时会使用单引号。相对输出路径避开仓库名中的单引号。
echo Building "%project%" ...
dotnet.exe build "%project%" --configuration Release --verbosity normal ^
    "-p:OutputPath=%stageRel%\out/" ^
    "-p:IntermediateOutputPath=%stageRel%\obj/" ^
    "-p:MSBuildProjectExtensionsPath=%stageRel%\obj/"
set "buildRc=%errorlevel%"
if not "%buildRc%"=="0" (
    echo [FAIL] Build of "%project%" returned %buildRc%.
    goto :cleanup
)

rem 发布前只检查本次产物。正式目录中已有的 DLL 保留到替换成功。
set "buildRc=1"
set "builtDll=%stage%\out\%assembly%"
if not exist "%builtDll%" goto :missing
for %%F in ("%builtDll%") do (
    set "attributes=%%~aF"
    if "%%~zF"=="0" goto :missing
)
if "%attributes:~0,1%"=="d" goto :missing
if not exist "%publishDir%" mkdir "%publishDir%"
rem 路径不存在时属性为空，补一个占位字符，保证 cmd 可以取首字符。
for %%D in ("%publishDir%") do set "attributes=%%~aD-"
if not "%attributes:~0,1%"=="d" goto :publishFailed
for %%F in ("%publishDir%\%assembly%") do set "attributes=%%~aF-"
if "%attributes:~0,1%"=="d" goto :publishFailed
move /y "%builtDll%" "%publishDir%\%assembly%" >nul
if errorlevel 1 goto :publishFailed
set "buildRc=0"
goto :cleanup

:missing
echo [FAIL] Build returned 0 without producing "%assembly%".
goto :cleanup

:publishFailed
echo [FAIL] Cannot publish "%assembly%" to "%publishDir%".

:cleanup
rmdir /s /q "%stage%"
if exist "%stage%" (
    echo [FAIL] Cannot remove staging directory "%stage%".
    if "%buildRc%"=="0" set "buildRc=1"
)
if "%buildRc%"=="0" echo [OK] CE compatibility build succeeded.

:leave
popd
:finish
if defined interactive pause
endlocal & exit /b %buildRc%
