@echo off
setlocal

rem Compiles and runs the headless VinDecoder regression tests (no VIDA DLLs or database required).
set "CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
set "TESTS_DIR=%~dp0"
set "OUT=%TEMP%\OpenVIDA_VinDecoderTests.exe"

"%CSC%" /nologo /target:exe /out:"%OUT%" "%TESTS_DIR%..\VinDecoder.cs" "%TESTS_DIR%VinDecoderTests.cs"
if errorlevel 1 (
    echo Compilation failed.
    exit /b 1
)

"%OUT%"
set "RESULT=%ERRORLEVEL%"
del "%OUT%" >nul 2>&1
exit /b %RESULT%
