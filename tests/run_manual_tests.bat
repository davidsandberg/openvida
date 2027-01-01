@echo off
setlocal
cd /d "%~dp0.." || exit /b 1
"%windir%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /target:exe /out:tests\ManualIndexTests.exe /r:System.Data.dll src\Tabs\ManualIndex.cs tests\ManualIndexTests.cs || exit /b 1
tests\ManualIndexTests.exe
exit /b %errorlevel%
