@echo off
setlocal EnableDelayedExpansion
rem Prisma Shell - compila com o csc do .NET Framework 4.8 (vem no Windows 10/11, sem SDK).
rem   build.cmd          shell + agente + wallpapers + "Prisma Shell Setup.exe"
rem   build.cmd shell    so o shell e o agente
cd /d "%~dp0"
set FW=C:\Windows\Microsoft.NET\Framework64\v4.0.30319
set WPF=%FW%\WPF
set WM=C:\Windows\System32\WinMetadata
if not exist out mkdir out
"%FW%\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /nowarn:1701,1702,0649,0169,0414 /out:out\PrismaShell.exe /win32icon:res\prisma.ico /win32manifest:res\app.manifest ^
 /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\PresentationFramework.dll" /r:"%WPF%\WindowsBase.dll" /r:"%FW%\System.Xaml.dll" ^
 /r:System.Drawing.dll /r:System.Security.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll /r:Microsoft.VisualBasic.dll /r:System.Data.dll /r:System.Core.dll /r:System.Management.dll /r:System.Xml.dll /r:System.Xml.Linq.dll ^
 /r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll" /r:"%FW%\System.Runtime.InteropServices.WindowsRuntime.dll" /r:"%FW%\System.Threading.Tasks.dll" ^
 /r:"%WM%\Windows.Foundation.winmd" /r:"%WM%\Windows.Media.winmd" /r:"%WM%\Windows.Storage.winmd" /r:"%WM%\Windows.Devices.winmd" ^
 src\*.cs || exit /b 1
"%FW%\csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /optimize+ /out:out\prisma-agent.exe agent\PrismaAgent.cs || exit /b 1
if not exist out\fonts mkdir out\fonts
copy /y res\fonts\*.ttf out\fonts\ >nul
copy /y res\fonts\OFL.txt out\fonts\ >nul
copy /y res\prisma-prompt.ps1 out\ >nul
echo OK: out\PrismaShell.exe
if /i "%~1"=="shell" exit /b 0

rem wallpapers, logo e icone sao desenhados pelo proprio shell
if exist out\assets rmdir /s /q out\assets
out\PrismaShell.exe --render-assets out\assets
if not exist out\assets\prisma-dark.jpg (echo falhou: wallpapers & exit /b 1)

rem instalador: tudo embutido num EXE so
set P=/resource:out\PrismaShell.exe,payload/Shell/PrismaShell.exe /resource:out\prisma-agent.exe,payload/Shell/prisma-agent.exe /resource:res\prisma-prompt.ps1,payload/Shell/prisma-prompt.ps1
for %%f in (res\fonts\*.ttf) do set P=!P! /resource:%%f,payload/Shell/fonts/%%~nxf
for %%f in (out\assets\prisma-*.jpg) do set P=!P! /resource:%%f,payload/Wallpapers/%%~nxf
set P=!P! /resource:scripts\debloat.ps1,payload/Setup/debloat.ps1 /resource:scripts\ensure-winget.ps1,payload/Setup/ensure-winget.ps1 /resource:LICENSE,payload/LICENSE.txt /resource:res\fonts\OFL.txt,payload/Shell/fonts/OFL.txt
"%FW%\csc.exe" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /nowarn:1701,1702,0649,0169,0414 ^
 /out:"out\Prisma Shell Setup.exe" /win32icon:res\prisma.ico /win32manifest:kit\res\app.manifest ^
 /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\PresentationFramework.dll" /r:"%WPF%\WindowsBase.dll" /r:"%FW%\System.Xaml.dll" ^
 /r:System.Drawing.dll /r:System.Xml.dll /r:System.Core.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll ^
 !P! kit\src\*.cs src\Brand.cs src\Theme.cs src\Glass.cs src\Assets.cs || exit /b 1
echo OK: out\Prisma Shell Setup.exe
