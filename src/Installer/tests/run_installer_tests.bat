@echo off
setlocal
rem Headless installer tests using synthetic metadata, without SQL Server or VIDA files.
set "OUT=%TEMP%\OpenVidaInstallerTests-%RANDOM%-%RANDOM%.exe"
"%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /target:exe /main:InstallerTests /out:"%OUT%" ^
    /r:System.ServiceProcess.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
    "%~dp0..\OpenVidaSetup.cs" "%~dp0..\..\Core\DummyIsoViewComRegistration.cs" ^
    "%~dp0..\..\Core\VersionInfo.cs" "%~dp0InstallerTests.cs"
if errorlevel 1 exit /b 1
"%OUT%" "%~dp0..\..\..\pack_data.bat"
set "RESULT=%ERRORLEVEL%"
del /q "%OUT%"
exit /b %RESULT%
