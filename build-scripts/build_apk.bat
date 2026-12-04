@echo off
rem Genera demo-racing.apk sin abrir el editor: actualiza el repo y exporta el preset "Android".
rem Uso: doble clic, o "build_apk.bat" desde una consola en la carpeta del proyecto.
rem Si Godot no esta en Descargas, pon su ruta aqui (el .exe "_console" muestra el progreso):
set "GODOT="

setlocal
rem The project is the folder above build-scripts.
cd /d "%~dp0.."

if not defined GODOT (
    for /r "%USERPROFILE%\Downloads" %%f in (Godot_v4.7.2-stable_mono_win64_console.exe) do if exist "%%f" set "GODOT=%%f"
)
if not defined GODOT (
    for /r "%USERPROFILE%\Downloads" %%f in (Godot_v4.7.2-stable_mono_win64.exe) do if exist "%%f" set "GODOT=%%f"
)
if not defined GODOT (
    echo No encuentro Godot 4.7.2 .NET en Descargas. Edita la linea "set GODOT=" de este archivo.
    pause
    exit /b 1
)
echo Godot: %GODOT%

echo.
echo === Actualizando el repositorio ===
git pull --ff-only || echo (No se pudo hacer git pull; se exporta lo que hay en la carpeta.)

echo.
echo === Importando recursos ===
"%GODOT%" --headless --path . --import

echo.
echo === Exportando APK ===
if exist demo-racing.apk del demo-racing.apk
"%GODOT%" --headless --path . --export-debug "Android" demo-racing.apk

if exist demo-racing.apk (
    echo.
    echo APK lista: %CD%\demo-racing.apk
) else (
    echo.
    echo La exportacion ha fallado: revisa los mensajes de arriba.
)
pause
