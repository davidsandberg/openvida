@echo off
setlocal DisableDelayedExpansion
title OpenVIDA — Data Archive Packer

cd /d "%~dp0"

set "SEVENZIP=%~dp0tools\7z.exe"
if not exist "%SEVENZIP%" set "SEVENZIP=%~dp0tools\7za.exe"
if not exist "%SEVENZIP%" (
    echo [ERROR] 7-Zip binary not found in tools\ directory.
    pause
    exit /b 1
)

set "OUT_ARCHIVE=%~1"
if "%OUT_ARCHIVE%"=="" set "OUT_ARCHIVE=%~dp0..\OpenVIDA_Data_2014D.7z"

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

set "EXCLUDE_EWD=-xr!wiring_diagrams"
if /i "%~2"=="--include-ewd" (
    set "EXCLUDE_EWD="
    echo [INFO] Including wiring_diagrams in archive.
)

rem Local shared memory only. Never take databases offline if the archive would contain stale copies.
set "SQL_ARGS=-S lpc:localhost\SQLEXPRESS -E -C -b -x -d master -l 10"
set "DB_NAMES='BaseData','EPC','AccessServer','DiagSwdlRepository','CarCom','DiagSwdlSession','DiceTiming','imagerepository','servicerep_en-US'"
set "DB_DIR=%~dp0VIDA\db\"
set "CHECK=SET NOCOUNT ON; DECLARE @dir nvarchar(4000)=N'%DB_DIR:'=''%';"
set "CHECK=%CHECK% SELECT d.name, d.state, f.type, f.physical_name INTO #files FROM sys.databases d JOIN sys.master_files f ON d.database_id=f.database_id WHERE d.name IN (%DB_NAMES%);"
set "CHECK=%CHECK% IF (SELECT COUNT(DISTINCT name) FROM #files WHERE type=0)<>9 OR (SELECT COUNT(DISTINCT name) FROM #files WHERE type=1)<>9"
set "CHECK=%CHECK% OR EXISTS (SELECT 1 FROM #files WHERE state<>0 OR physical_name IS NULL OR LEFT(physical_name,LEN(@dir))<>@dir OR CHARINDEX(N'\',physical_name,LEN(@dir)+1)>0)"
set "CHECK=%CHECK% BEGIN SELECT name,physical_name FROM #files ORDER BY name; RAISERROR('All nine online VIDA databases and their logs must be in the local VIDA\db directory.',16,1); END;"
echo Checking active database paths...
sqlcmd %SQL_ARGS% -W -Q "%CHECK%"
if errorlevel 1 (
    echo [ERROR] Cannot verify all active database files in "%DB_DIR%".
    echo No databases taken offline. Use SQL Server backup for databases outside VIDA\db.
    exit /b 1
)

echo [1/3] Flushing and taking SQL Server databases temporarily OFFLINE...
sqlcmd %SQL_ARGS% -Q "DECLARE @sql NVARCHAR(MAX) = N''; SELECT @sql += N'ALTER DATABASE ' + QUOTENAME(name) + N' SET OFFLINE WITH ROLLBACK IMMEDIATE; ' FROM sys.databases WHERE name IN (%DB_NAMES%) AND state = 0; EXEC sp_executesql @sql;"
if errorlevel 1 (
    echo [ERROR] Could not take all VIDA databases offline. Skipping compression.
    set "PACK_ERR=1"
    goto restore
)

echo [2/3] Compressing VIDA directory into "%OUT_ARCHIVE%"...
"%SEVENZIP%" a -t7z -mx=3 "%OUT_ARCHIVE%" "%~dp0VIDA\*" %EXCLUDE_EWD% -xr!*.log -xr!messagingjournal -xr!tmp -xr!data\tx-object-store

set "PACK_ERR=%ERRORLEVEL%"

:restore
echo [3/3] Bringing SQL Server databases back ONLINE...
sqlcmd %SQL_ARGS% -Q "DECLARE @sql NVARCHAR(MAX) = N''; SELECT @sql += N'ALTER DATABASE ' + QUOTENAME(name) + N' SET ONLINE; ' FROM sys.databases WHERE name IN (%DB_NAMES%) AND state = 6; EXEC sp_executesql @sql;"
if errorlevel 1 (
    echo [ERROR] Could not bring all databases online. Check SQLEXPRESS before using OpenVIDA.
    exit /b 1
)

echo.
if not "%PACK_ERR%"=="0" (
    echo [ERROR] Archive creation failed with exit code %PACK_ERR%.
    exit /b %PACK_ERR%
)

echo ============================================================
echo   DATA ARCHIVE CREATED SUCCESSFULLY!
echo   Output: %OUT_ARCHIVE%
echo ============================================================
exit /b 0
