@echo off
setlocal
cd /d "%~dp0.."
dotnet publish src\Vox.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o release
if errorlevel 1 goto fail
echo Ready: release\Vox.exe
set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%LocalAppData%\Programs\Inno Setup 6\ISCC.exe"
if not exist "%ISCC%" (
 echo Install Inno Setup 6.3 or newer to generate Setup.exe as well.
 goto end
)
"%ISCC%" build\Setup.iss
if errorlevel 1 goto fail
echo Ready: installer\VoxStudio-Setup.exe
goto end
:fail
echo Build failed. Check the first error above.
pause
exit /b 1
:end
pause
