@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_ROOT=%CD%\.dotnet-sdk"
set "DOTNET_ROOT_X64=%CD%\.dotnet-sdk"
set "DOTNET_CLI_HOME=%CD%\.dotnet-home"
set "APPDATA=%DOTNET_CLI_HOME%\AppData\Roaming"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1"

if not exist "%DOTNET_ROOT%\dotnet.exe" (
  echo The local .NET runtime is missing from .dotnet-sdk.
  pause
  exit /b 1
)

if not exist "%CD%\NativeApp\bin\Release\staged21\LocalPhotoEditor.Desktop.dll" (
  echo The native editor has not been built yet.
  echo Run the build instructions in NativeApp\README.md.
  pause
  exit /b 1
)

"%DOTNET_ROOT%\dotnet.exe" "%CD%\NativeApp\bin\Release\staged21\LocalPhotoEditor.Desktop.dll"
if errorlevel 1 pause
