@echo off
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
  echo .NET SDK niet gevonden. Installeren via winget...
  winget install --id Microsoft.DotNet.SDK.8 -e --accept-source-agreements --accept-package-agreements
  echo.
  echo Open een NIEUW venster en start build.cmd opnieuw.
  pause
  exit /b 1
)

rem Bouwt naar "dist" (niet naar "publish"): een draaiende oude MoonDisplay.exe vergrendelt zijn eigen bestand.
set OUT=dist
if exist "%OUT%\MoonDisplay.exe" (
  del /f /q "%OUT%\MoonDisplay.exe" >nul 2>nul
  if exist "%OUT%\MoonDisplay.exe" (
    echo %OUT%\MoonDisplay.exe is in gebruik, er wordt naar een nieuwe map gebouwd.
    set OUT=dist-%RANDOM%
  )
)

echo.
echo Klein exe-bestand (vereist .NET 8 Desktop Runtime)...
dotnet publish src\MoonDisplay.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "%OUT%"
if errorlevel 1 goto :fail

if /i "%1"=="standalone" (
  echo.
  echo Standalone exe zonder runtime-vereiste...
  dotnet publish src\MoonDisplay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "%OUT%-standalone"
  if errorlevel 1 goto :fail
)

echo.
echo Klaar: %OUT%\MoonDisplay.exe
echo Dubbelklik die exe om MoonDisplay te installeren of bij te werken.
pause
exit /b 0

:fail
echo.
echo Build mislukt.
echo Tip: sluit een draaiende MoonDisplay (tray-icoon, rechtsklik, Afsluiten) en probeer opnieuw.
pause
exit /b 1
