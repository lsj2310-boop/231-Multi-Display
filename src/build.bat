@echo off
rem 231 멀티 디스플레이 - Windows 기본 .NET Framework 컴파일러로 다시 빌드
chcp 65001 >nul
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /win32icon:app.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll /out:231MultiDisplay.exe MultiDisplay231.cs
pause
