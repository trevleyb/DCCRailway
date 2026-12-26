@echo off
rem Starts the DCCRailway launcher. In a package it runs dcc-launch.exe beside this file, built already. In the source
rem tree it is for working on DCCRailway: it builds the launcher and starts it with --debug, which offers to build the
rem server and the web app too. Double-click to open its window; from a command prompt any arguments go to it.
setlocal
set "ROOT=%~dp0"
set "EXE=%ROOT%dcc-launch.exe"
set "DEBUG="
if exist "%EXE%" goto run
if not exist "%ROOT%DCCRailway.sln" (
  echo No launcher here: dcc-launch.exe should be beside this file.
  pause
  exit /b 1
)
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
echo Building the launcher (debug mode: the source tree)...
"%DOTNET%" build "%ROOT%src\DCCRailway.Launcher" -c Release -nologo -v quiet -clp:NoSummary
if errorlevel 1 (
  echo The build failed: see the messages above.
  pause
  exit /b 1
)
set "EXE=%ROOT%src\DCCRailway.Launcher\bin\Release\net11.0\dcc-launch.exe"
set "DEBUG=--debug"
:run
if "%~1"=="" (
  start "" "%EXE%" %DEBUG%
) else (
  "%EXE%" %DEBUG% %*
)
