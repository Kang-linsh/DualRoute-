@echo off
setlocal
cd /d "%~dp0"
set "cc=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%cc%" exit /b 2
if not exist bin mkdir bin
"%cc%" /nologo /optimize+ /platform:x64 /target:winexe /win32manifest:src\app.manifest /out:bin\DualRoute.exe src\Main.cs || exit /b 1
"%cc%" /nologo /platform:x64 /main:Tests /out:bin\Tests.exe src\Main.cs tests\Tests.cs || exit /b 1
bin\Tests.exe || exit /b 1
