@echo off
setlocal
cd /d "%~dp0"
call ".\build.cmd"
if errorlevel 1 exit /b 1
call ".\build.cmd" --checks
if errorlevel 1 exit /b 1
if /i "%~1"=="--full" (
    out\Checks.exe
    if errorlevel 1 exit /b 1
    for %%T in (catalog host recovery layout dpi stress) do (
        echo Running %%T
        out\Checks.exe --%%T
        if errorlevel 1 exit /b 1
    )
    exit /b 0
)
out\Checks.exe %*
exit /b %errorlevel%
