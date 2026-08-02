@echo off
setlocal

rem Run from the project folder no matter where the script was invoked from.
pushd "%~dp0"

rem Builds and deploys to every game install listed below. Add or edit a line in the for
rem list to change the targets.
rem A single target: dotnet build -c Release -p:GameDir="path\to\game" -p:Deploy=true

for %%G in (
    "I:\SteamLibrary\steamapps\common\Flipping is Hard Demo"
    "D:\playtest\Flipping is Hard Playtest v1.8.001"
    "D:\playtest\Flipping is Hard Offline Playtest v1.7.002 Fridge"
) do (
    if exist "%%~G\BepInEx\interop\Assembly-CSharp.dll" (
        echo.
        echo === %%~G ===
        dotnet build -c Release -p:GameDir="%%~G" -p:Deploy=true
        if errorlevel 1 (
            echo BUILD FAILED
            popd
            pause
            exit /b 1
        )
    ) else (
        echo Skipping "%%~G": no interop found, run the game once with BepInEx installed.
    )
)

popd

echo.
echo Done.
pause
