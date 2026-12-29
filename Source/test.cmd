@echo off
cd /d "%~dp0.."
"%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /target:exe /main:BusLab /out:Test.exe Source\*.cs
if errorlevel 1 exit /b 1
Test.exe --test
if errorlevel 1 exit /b 1
Test.exe --import-test
