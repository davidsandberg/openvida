@echo off
setlocal DisableDelayedExpansion
title OpenVIDA — Data Archive Packer

cd /d "%~dp0" || exit /b 1
set "OUT_ARCHIVE=%~1"
if "%OUT_ARCHIVE%"=="" set "OUT_ARCHIVE=%~dp0..\OpenVIDA_Data_2014D.7z"
set "EXCLUDE_EWD=-xr!wiring_diagrams"
if /i "%~2"=="--include-ewd" set "EXCLUDE_EWD="
set "RECOVER="
if /i "%~1"=="--recover" set "RECOVER=1"

rem Keep the lock outside VIDA. Closing the console releases it even if the journal survives.
set "JOURNAL=%~dp0OpenVidaPack.pending"
set "LOCKED="
call :run 9>"%~dp0OpenVidaPack.lock"
set "RESULT=%ERRORLEVEL%"
if not defined LOCKED (
    echo [ERROR] Another packer is running or the installation directory is not writable.
    exit /b 1
)
del /q "%~dp0OpenVidaPack.lock"
exit /b %RESULT%

:run
set "LOCKED=1"
set "PACK_ERR=0"
set "SQL_ARGS=-S lpc:localhost\SQLEXPRESS -E -C -b -x -d master -l 10 -W"
set "DATABASES=BaseData EPC AccessServer DiagSwdlRepository CarCom DiagSwdlSession DiceTiming imagerepository servicerep_en-US"
set "DB_NAMES='%DATABASES: =','%'"
set "DB_DIR=%~dp0VIDA\db\"
set "FILES=SET NOCOUNT ON; DECLARE @dir nvarchar(4000)=N'%DB_DIR:'=''%';"
set "FILES=%FILES% SELECT d.name,d.database_id,d.create_date,d.state,d.state_desc,f.file_id,f.type,f.physical_name INTO #files FROM sys.databases d JOIN sys.master_files f ON d.database_id=f.database_id"
set "OUTSIDE=physical_name IS NULL OR LEFT(physical_name,LEN(@dir))<>@dir OR CHARINDEX(N'\',physical_name,LEN(@dir)+1)>0"

if defined RECOVER (
    if not exist "%JOURNAL%\" (
        echo [ERROR] No interrupted packing session was recorded here. No databases changed.
        exit /b 1
    )
    goto restore
)
if exist "%JOURNAL%\" (
    echo [ERROR] A previous packing session did not finish. Run pack_data.bat --recover first.
    exit /b 1
)

set "SEVENZIP=%~dp0tools\7z.exe"
if not exist "%SEVENZIP%" set "SEVENZIP=%~dp0tools\7za.exe"
if not exist "%SEVENZIP%" (
    echo [ERROR] 7-Zip binary not found in tools\ directory.
    pause
    exit /b 1
)

echo ============================================================
echo   OpenVIDA — Standalone Prerequisite Data Packer
echo ============================================================
echo.
echo Source VIDA Directory : "%~dp0VIDA"
echo Target Archive File   : "%OUT_ARCHIVE%"
echo.
echo Note: Electronic Wiring Diagrams (wiring_diagrams\US_Eng) are
echo excluded by default so you can keep Volvo_EWD_2014D.iso separate.
echo (Pass --include-ewd as 2nd argument to bundle EWD inside the archive).
echo.

if not defined EXCLUDE_EWD echo [INFO] Including wiring_diagrams in archive.

rem Verify all nine databases before taking even the first one offline.
set "CHECK=%FILES% WHERE d.name IN (%DB_NAMES%);"
set "CHECK=%CHECK% IF (SELECT COUNT(DISTINCT name) FROM #files WHERE type=0)<>9 OR (SELECT COUNT(DISTINCT name) FROM #files WHERE type=1)<>9"
set "CHECK=%CHECK% OR EXISTS (SELECT 1 FROM #files WHERE state<>0 OR %OUTSIDE%)"
set "CHECK=%CHECK% BEGIN SELECT name,state_desc,physical_name FROM #files ORDER BY name; RAISERROR('All nine online VIDA databases and their logs must be in the local VIDA\db directory.',16,1); END;"
echo Checking active database paths...
sqlcmd %SQL_ARGS% -Q "%CHECK%"
if not "%ERRORLEVEL%"=="0" (
    echo [ERROR] Cannot verify all active database files in "%DB_DIR%".
    echo No databases taken offline. Use SQL Server backup for databases outside VIDA\db.
    exit /b 1
)

mkdir "%JOURNAL%" || exit /b 1
echo [1/3] Flushing and taking SQL Server databases temporarily OFFLINE...
for %%D in (%DATABASES%) do (
    call :transition %%D offline
    if errorlevel 1 (
        echo [ERROR] Could not take %%D offline safely. Skipping compression.
        set "PACK_ERR=1"
        goto restore
    )
)

echo [2/3] Compressing VIDA directory into "%OUT_ARCHIVE%"...
"%SEVENZIP%" a -t7z -mx=3 "%OUT_ARCHIVE%" "%~dp0VIDA\*" %EXCLUDE_EWD% -xr!*.log -xr!messagingjournal -xr!tmp -xr!data\tx-object-store

set "PACK_ERR=%ERRORLEVEL%"

:restore
echo Bringing recorded SQL Server databases back ONLINE...
for %%D in (%DATABASES%) do if exist "%JOURNAL%\%%D.offline" (
    call :transition %%D online
    if errorlevel 1 echo [ERROR] Could not restore %%D. Its recovery record was kept.
)
rd "%JOURNAL%" 2>nul
if exist "%JOURNAL%\" (
    echo [ERROR] Check SQLEXPRESS and "%JOURNAL%" before retrying pack_data.bat --recover.
    echo If only a .current file remains for a database, verify its state manually.
    exit /b 1
)
if defined RECOVER (
    echo Recovery complete. No archive was created.
    exit /b 0
)

echo.
if not "%PACK_ERR%"=="0" (
    echo [ERROR] Archive creation failed with exit code %PACK_ERR%.
    exit /b %PACK_ERR%
)

echo ============================================================
echo   DATA ARCHIVE CREATED SUCCESSFULLY!
echo   Output: "%OUT_ARCHIVE%"
echo ============================================================
exit /b 0

:transition
rem Only fixed database names reach SQL. Compare snapshots as data, never as commands.
set "RECORD=%JOURNAL%\%~1"
set "ONE=%FILES% WHERE d.name=N'%~1';"
set "ONE=%ONE% IF NOT EXISTS (SELECT 1 FROM #files WHERE type=0) OR NOT EXISTS (SELECT 1 FROM #files WHERE type=1)"
set "ONE=%ONE% OR EXISTS (SELECT 1 FROM #files WHERE state NOT IN (0,6) OR %OUTSIDE%) BEGIN RAISERROR('Cannot verify local database files for %~1.',16,1); RETURN; END;"
set "IDENTITY=SELECT name,database_id,CONVERT(varchar(23),create_date,121),file_id,type,physical_name FROM #files ORDER BY file_id;"
sqlcmd %SQL_ARGS% -u -h -1 -w 1024 -r1 -Q "%ONE% %IDENTITY%" >"%RECORD%.current" || goto failed
for %%F in ("%RECORD%.current") do if %%~zF LEQ 2 (
    echo [ERROR] Empty database file list for %~1.
    goto failed
)
if "%~2"=="online" goto online

sqlcmd %SQL_ARGS% -Q "%ONE% IF EXISTS (SELECT 1 FROM #files WHERE state=0) ALTER DATABASE [%~1] SET OFFLINE WITH ROLLBACK IMMEDIATE; ELSE RAISERROR('Database %~1 is not online.',16,1);" || goto failed
move /y "%RECORD%.current" "%RECORD%.offline" >nul || exit /b 1
exit /b 0

:online
fc.exe /b "%RECORD%.offline" "%RECORD%.current" >nul || (
    echo [ERROR] SQL registration or files changed for %~1. Refusing to bring it online.
    goto failed
)
sqlcmd %SQL_ARGS% -Q "%ONE% IF EXISTS (SELECT 1 FROM #files WHERE state=6) ALTER DATABASE [%~1] SET ONLINE; IF NOT EXISTS (SELECT 1 FROM sys.databases WHERE name=N'%~1' AND state=0) RAISERROR('Database %~1 is not online.',16,1);" || goto failed
del /q "%RECORD%.current" "%RECORD%.offline"
exit /b 0

:failed
if exist "%RECORD%.current" del /q "%RECORD%.current"
exit /b 1
