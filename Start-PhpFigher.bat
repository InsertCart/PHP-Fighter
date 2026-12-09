@echo off
cd /d "%~dp0"
if exist "%~dp0phpfigher.exe" (
    start "" "%~dp0phpfigher.exe"
) else (
    dotnet run --project "%~dp0src\PhpFigher.App\PhpFigher.App.csproj" -c Release
)
