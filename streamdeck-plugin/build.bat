@echo off
REM ===========================================================================
REM Builds the TFTDeck plugin and packs it into a .streamDeckPlugin archive.
REM The archive contains the com.yourname.tftdeck.sdPlugin FOLDER at its root,
REM which is what Stream Deck expects.
REM
REM Output: com.yourname.tftdeck.streamDeckPlugin
REM ===========================================================================
setlocal
set "ROOT=%~dp0"
set "PROJECT=%ROOT%src\TftDeck.csproj"
set "PLUGIN=%ROOT%com.yourname.tftdeck.sdPlugin"
set "ZIP=%ROOT%com.yourname.tftdeck.streamDeckPlugin"

echo.
echo === [1/3] Publishing plugin (self-contained, win-x64) into the .sdPlugin folder ===
dotnet publish "%PROJECT%" -c Release -r win-x64 --self-contained true -o "%PLUGIN%"
if errorlevel 1 (
  echo BUILD FAILED.
  exit /b 1
)

echo.
echo === [2/3] (Re)generating placeholder icons ===
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%gen-icons.ps1"

echo.
echo === [3/3] Packing %ZIP% (the .sdPlugin folder is the archive root) ===
powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%pack-plugin.ps1"
if errorlevel 1 (
  echo PACKING FAILED.
  exit /b 1
)

echo.
echo === Done. Install by double-clicking: %ZIP% ===
endlocal
