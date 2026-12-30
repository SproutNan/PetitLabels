@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ /unsafe /define:PORTABLE /win32icon:resource\PetitLabels.ico /out:ItemLabels.exe /r:System.Drawing.dll /r:System.Windows.Forms.dll Labels.cs Breeding.cs
