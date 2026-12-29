@echo off
setlocal
cd /d "%~dp0"
set "PORTAL_DLL=%~dp0app\Portal.dll"
if not exist "%PORTAL_DLL%" set "PORTAL_DLL=%~dp0artifacts\1.4.1\app\Portal.dll"
if not exist "%PORTAL_DLL%" (
  echo Build from source with deploy\package.ps1 first. See README.md.
  pause
  exit /b 1
)
for %%I in ("%PORTAL_DLL%") do set "PORTAL_WEB=%%~dpIwwwroot"
if exist "%~dp0.tools\dotnet\dotnet.exe" (
  set "DOTNET_ROOT=%~dp0.tools\dotnet"
  set "PATH=%~dp0.tools\dotnet;%PATH%"
)
where dotnet >nul 2>nul
if errorlevel 1 (
  echo Install ASP.NET Core Runtime 10 or use Docker. See README.md.
  pause
  exit /b 1
)
if defined ASPNETCORE_URLS (echo Open %ASPNETCORE_URLS% with the baseURL in config\settings.json) else (echo See config\settings.json for port and baseURL. Default http://127.0.0.1:8080/)
echo First setup code: config\setup-token.txt
echo Press Ctrl+C to stop the portal before copying config.
dotnet "%PORTAL_DLL%"
if errorlevel 1 pause
