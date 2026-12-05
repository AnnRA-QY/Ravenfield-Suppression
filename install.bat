@echo off
chcp 65001 >nul
setlocal enabledelayedexpansion

echo ================================================
echo   Suppression AI - one click install
echo   (for Ravenfield + BepInEx 5)
echo ================================================
echo.

set "DLL=%~dp0SuppressionAI.dll"
if not exist "%DLL%" (
  echo [X] SuppressionAI.dll not found next to this script.
  echo     Put this .bat in the same folder as the dll.
  pause
  exit /b 1
)

REM --- locate the game ---
set "GAME="
for %%D in (
  "D:\SteamLibrary\steamapps\common\Ravenfield"
  "C:\Program Files (x86)\Steam\steamapps\common\Ravenfield"
  "C:\Program Files\Steam\steamapps\common\Ravenfield"
  "D:\Steam\steamapps\common\Ravenfield"
  "E:\SteamLibrary\steamapps\common\Ravenfield"
) do (
  if exist "%%~D\ravenfield_Data" if exist "%%~D\BepInEx" set "GAME=%%~D"
)

if not defined GAME (
  echo [!] Could not find Ravenfield automatically.
  echo     Please type the full game folder, for example:
  echo     D:\SteamLibrary\steamapps\common\Ravenfield
  echo.
  set /p GAME=Game folder: 
)

if not exist "!GAME!\ravenfield_Data" (
  echo [X] That does not look like a Ravenfield folder: !GAME!
  pause
  exit /b 1
)

if not exist "!GAME!\BepInEx" (
  echo [X] BepInEx was not found in:
  echo     !GAME!
  echo.
  echo     Install BepInEx 5.4.x (win_x64) FIRST:
  echo       https://github.com/BepInEx/BepInEx/releases
  echo     Extract it into the game folder, run the game once, then run this again.
  pause
  exit /b 1
)

if not exist "!GAME!\BepInEx\plugins" mkdir "!GAME!\BepInEx\plugins"

echo Installing to:
echo   !GAME!\BepInEx\plugins
echo.
copy /Y "%DLL%" "!GAME!\BepInEx\plugins\SuppressionAI.dll" >nul
if errorlevel 1 (
  echo [X] Copy failed. Close the game and try again, or run as administrator.
  pause
  exit /b 1
)

echo [OK] Installed.
echo.
echo   Start Ravenfield, then open:
echo     !GAME!\BepInEx\LogOutput.log
echo   Search for "Suppression AI" - if you see "Suppression AI v4.x loaded", it worked.
echo.
echo   Press F1 in game to tweak settings (needs BepInEx.ConfigurationManager).
echo.
pause
