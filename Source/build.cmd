@echo off
cd /d "%~dp0.."
"%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /target:winexe /platform:anycpu /optimize+ /main:BusLab /out:BusLab.exe Source\*.cs

