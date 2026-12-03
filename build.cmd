@echo off
setlocal enabledelayedexpansion
rem ---------------------------------------------------------------
rem  sginput_purify build script (pure ASCII, no external deps)
rem  Uses the .NET Framework C# compiler that ships with Windows.
rem
rem  NOTE: the target stays CONSOLE subsystem on purpose.
rem    The GUI is layered onto the SAME exe (mode=gui / no args),
rem    so cmd /c and the PowerShell call operator keep waiting for
rem    the process and keep receiving the real exit code.
rem    (Probe evidence: work\guitest\probe-summary.txt)
rem ---------------------------------------------------------------
set SRC=%~dp0src
set DIST=%~dp0dist
set CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe

if not exist "%CSC%" (
  echo [FAIL] csc.exe not found: %CSC%
  exit /b 1
)
if not exist "%DIST%" mkdir "%DIST%"

rem locate System.Web.Extensions.dll (JavaScriptSerializer)
set SWE=
for %%P in (
  "%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\System.Web.Extensions.dll"
  "%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\System.Web.Extensions.dll"
) do (
  if exist %%P if not defined SWE set SWE=%%~P
)
if not defined SWE (
  echo [FAIL] System.Web.Extensions.dll not found
  exit /b 1
)

set SSP=
for %%P in (
  "%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\System.ServiceProcess.dll"
  "%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\System.ServiceProcess.dll"
) do (
  if exist %%P if not defined SSP set SSP=%%~P
)
if not defined SSP (
  echo [FAIL] System.ServiceProcess.dll not found
  exit /b 1
)

rem locate System.Windows.Forms.dll + System.Drawing.dll (GUI layer)
set SWF=
for %%P in (
  "%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\System.Windows.Forms.dll"
  "%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\System.Windows.Forms.dll"
) do (
  if exist %%P if not defined SWF set SWF=%%~P
)
if not defined SWF (
  echo [FAIL] System.Windows.Forms.dll not found
  exit /b 1
)

set SDW=
for %%P in (
  "%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\System.Drawing.dll"
  "%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\System.Drawing.dll"
) do (
  if exist %%P if not defined SDW set SDW=%%~P
)
if not defined SDW (
  echo [FAIL] System.Drawing.dll not found
  exit /b 1
)

echo [BUILD] csc   : %CSC%
echo [BUILD] swe   : %SWE%
echo [BUILD] winforms: %SWF%
echo [BUILD] drawing : %SDW%
echo [BUILD] out   : %DIST%\sginput_purify.exe
echo.

"%CSC%" /nologo /target:exe /platform:anycpu /codepage:65001 /optimize+ /debug- ^
  /out:"%DIST%\sginput_purify.exe" ^
  /win32manifest:"%~dp0app.manifest" ^
  /reference:"%SWE%" /reference:"%SSP%" /reference:"%SWF%" /reference:"%SDW%" ^
  "%SRC%\AssemblyInfo.cs" "%SRC%\Core.cs" "%SRC%\Scan.cs" "%SRC%\Apply.cs" "%SRC%\Select.cs" "%SRC%\Program.cs" "%SRC%\Watch.cs" "%SRC%\Gui.cs" "%SRC%\Ui.cs"

if errorlevel 1 (
  echo.
  echo [FAIL] compile error
  exit /b 1
)

echo.
echo [OK] built: %DIST%\sginput_purify.exe
"%DIST%\sginput_purify.exe" --help > "%DIST%\_smoke.txt" 2>&1
if errorlevel 1 (
  echo [FAIL] smoke test failed, see %DIST%\_smoke.txt
  exit /b 1
)
"%DIST%\sginput_purify.exe" selftest > "%DIST%\_selftest.txt" 2>&1
if errorlevel 1 (
  echo [FAIL] selftest failed, see %DIST%\_selftest.txt
  exit /b 1
)
findstr /C:"SELFTEST_ALL_OK" "%DIST%\_selftest.txt" >nul
if errorlevel 1 (
  echo [FAIL] selftest did not report SELFTEST_ALL_OK
  exit /b 1
)
echo [OK] smoke test + selftest passed
exit /b 0
