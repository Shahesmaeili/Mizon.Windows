@echo off
setlocal
set "host=x64"
if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" set "host=arm64"
set "arch=x64"
set "tools=x86.x64"
if /i "%~1"=="ARM64" (
  set "arch=arm64"
  set "tools=ARM64"
)
set "vs="
for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -prerelease -products * -requires Microsoft.VisualStudio.Component.VC.Tools.%tools% -property installationPath`) do set "vs=%%i"
if not defined vs (
  echo Install Visual Studio Desktop development with C++ for %arch% and the Windows SDK.
  exit /b 1
)
call "%vs%\Common7\Tools\VsDevCmd.bat" -no_logo -arch=%arch% -host_arch=%host%
if errorlevel 1 exit /b 1
set "test="
if /i "%~3"=="true" set "test=/DMESSENGER_MEDIA_TEST"
cl /nologo /std:c++20 /EHsc /W4 /O2 /MT /guard:cf /LD %test% "%~2" /Fe:Mizon.MediaBridge.dll /link /guard:cf /DYNAMICBASE /NXCOMPAT mf.lib mfplat.lib mfreadwrite.lib mfuuid.lib wmcodecdspuuid.lib ole32.lib windowscodecs.lib
exit /b %errorlevel%
