@echo off
rem Starts the DCCRailway launcher from the source tree: builds it (quickly when nothing changed), then runs it.
rem Double-click to open its window; from a command prompt any arguments go to it, e.g. launcher.bat start
setlocal
set "ROOT=%~dp0"
set "DOTNET="
if defined DOTNET_ROOT if exist "%DOTNET_ROOT%\dotnet.exe" set "DOTNET=%DOTNET_ROOT%\dotnet.exe"
if not defined DOTNET if exist "%USERPROFILE%\.dotnet\dotnet.exe" set "DOTNET=%USERPROFILE%\.dotnet\dotnet.exe"
if not defined DOTNET if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
if not defined DOTNET for %%D in (dotnet.exe) do if not "%%~$PATH:D"=="" set "DOTNET=%%~$PATH:D"
if not defined DOTNET (
  echo The .NET SDK was not found. Install .NET 11 from https://dotnet.microsoft.com/download and try again.
  pause
  exit /b 1
)
echo Building the launcher...
"%DOTNET%" build "%ROOT%src\DCCRailway.Launcher" -c Release -nologo -v quiet -clp:NoSummary
if errorlevel 1 (
  echo The build failed: see the messages above.
  pause
  exit /b 1
)
if "%~1"=="" (
  start "" "%ROOT%src\DCCRailway.Launcher\bin\Release\net11.0\dcc-launch.exe"
) else (
  "%ROOT%src\DCCRailway.Launcher\bin\Release\net11.0\dcc-launch.exe" %*
)
