#!/usr/bin/env bash
# Builds demo-racing.apk on an Android phone, inside Termux + proot-distro Ubuntu (Godot needs glibc, so
# it cannot run in plain Termux). One-time setup in Termux:
#
#   pkg update && pkg install -y proot-distro
#   termux-setup-storage                 # lets the APK be copied to the phone's Download folder
#   proot-distro install ubuntu
#   proot-distro login ubuntu
#
# Then, inside Ubuntu:   bash build_apk_termux.sh
#
# If the repo is already cloned in Termux (~/demo-racing), log in with your Termux home and run the script
# from the clone; it builds that copy instead of cloning again:
#   proot-distro login ubuntu --termux-home
#   bash ~/demo-racing/build-scripts/build_apk_termux.sh
# (the first run downloads ~1.5 GB: Godot, the export templates and .NET; later runs reuse them).
set -euo pipefail

GODOT_VER="4.7.2"
WORK="$HOME/godot-build"
REPO_URL="${REPO_URL:-https://github.com/LexFTW/demo-racing.git}"
PROJECT="$WORK/demo-racing"
# Run from inside a clone (build-scripts/ of the project): build that one.
SCRIPT_PROJECT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." 2>/dev/null && pwd)"
if [ -f "$SCRIPT_PROJECT/project.godot" ]; then PROJECT="$SCRIPT_PROJECT"; fi
GODOT_DIR="$WORK/Godot_v${GODOT_VER}-stable_mono_linux_arm64"
GODOT="$GODOT_DIR/Godot_v${GODOT_VER}-stable_mono_linux.arm64"
TEMPLATES="$HOME/.local/share/godot/export_templates/${GODOT_VER}.stable.mono"
SDK="$WORK/android-sdk"
KEYSTORE="$WORK/debug.keystore"
RELEASES="https://github.com/godotengine/godot-builds/releases/download/${GODOT_VER}-stable"

# .NET inside proot Ubuntu. Lessons from a real POCO X8 Pro run:
# - with --termux-home, PATH still holds Termux's bin folder, whose own `dotnet` fails with
#   "libhostfxr.so not found": drop every Termux entry so Ubuntu's .NET (and Godot) never pick it up;
# - DOTNET_ROOT must be set explicitly or the host looks in Termux's folders;
# - without a GC heap limit CoreCLR dies with "GC heap initialization failed 0x8007000E" (proot reports
#   the memory oddly): 0x1C0000000 = 7 GiB is the value that worked.
PATH=$(printf '%s' "$PATH" | tr ':' '\n' | grep -v 'com\.termux' | paste -sd: -)
DOTNET_ROOT="/usr/local/share/dotnet"
# An install from an older version of this script lives in ~/.dotnet: keep using it if it is there.
if [ ! -x "$DOTNET_ROOT/dotnet" ] && [ -x "$HOME/.dotnet/dotnet" ]; then DOTNET_ROOT="$HOME/.dotnet"; fi
export DOTNET_ROOT
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_EnableWriteXorExecute=0
export DOTNET_GCHeapHardLimit=1C0000000

# Plain Termux has no glibc (Godot and .NET cannot run there) and its apt has none of these packages.
if [ -n "${TERMUX_VERSION:-}" ] || [[ "${PREFIX:-}" == *com.termux* ]] || ! grep -qi ubuntu /etc/os-release 2>/dev/null; then
    echo "Este script se ejecuta dentro de Ubuntu, no en Termux. Primero:"
    echo "    proot-distro login ubuntu --termux-home"
    echo "y luego vuelve a lanzar:  bash ~/demo-racing/build-scripts/build_apk_termux.sh"
    exit 1
fi

mkdir -p "$WORK"
cd "$WORK"

echo "=== Paquetes del sistema ==="
if ! command -v apksigner >/dev/null || ! command -v keytool >/dev/null || ! command -v curl >/dev/null || ! command -v zipalign >/dev/null; then
    apt-get update
    DEBIAN_FRONTEND=noninteractive apt-get install -y default-jdk-headless apksigner zipalign git unzip curl ca-certificates libicu-dev
else
    echo "Ya instalados."
fi

echo "=== .NET 9 SDK ==="
# Straight tarball download with curl -4 (IPv6 can hang inside proot) and a progress bar.
DOTNET_FEED="https://builds.dotnet.microsoft.com/dotnet"
if "$DOTNET_ROOT/dotnet" --list-sdks 2>/dev/null | grep -q '^9\.'; then
    echo "Ya instalado en $DOTNET_ROOT."
else
    DOTNET_ROOT="/usr/local/share/dotnet"
    export DOTNET_ROOT
    export PATH="$DOTNET_ROOT:$PATH"
    echo "[1/4] Buscando la última versión del SDK 9..."
    DOTNET_VER=$(curl -4fsSL "$DOTNET_FEED/Sdk/9.0/latest.version" | tr -d '\r' | grep -E '^[0-9]+\.[0-9]+\.[0-9]+' | tail -n1 || true)
    if [ -z "$DOTNET_VER" ]; then
        echo "No se ha podido consultar $DOTNET_FEED (¿sin internet?)."
        exit 1
    fi
    echo "      SDK $DOTNET_VER"
    echo "[2/4] Descargando (~210 MB)..."
    curl -4fL --progress-bar -o dotnet-sdk.tar.gz "$DOTNET_FEED/Sdk/$DOTNET_VER/dotnet-sdk-$DOTNET_VER-linux-arm64.tar.gz"
    echo "[3/4] Descomprimiendo en $DOTNET_ROOT (un par de minutos)..."
    mkdir -p "$DOTNET_ROOT"
    tar -xzf dotnet-sdk.tar.gz -C "$DOTNET_ROOT" --checkpoint=2000 --checkpoint-action=dot
    echo
    rm -f dotnet-sdk.tar.gz
    ln -sf "$DOTNET_ROOT/dotnet" /usr/local/bin/dotnet
    echo "[4/4] Comprobando..."
fi
if ! dotnet --list-sdks; then
    echo "El SDK de .NET está instalado pero no arranca. Salida de 'dotnet --info':"
    dotnet --info || true
    exit 1
fi
echo "dotnet: $(command -v dotnet)"
echo "=== Godot ${GODOT_VER} .NET (arm64) ==="
if [ ! -x "$GODOT" ]; then
    echo "Descargando Godot (~100 MB)..."
    curl -4fL --progress-bar -o godot.zip "$RELEASES/Godot_v${GODOT_VER}-stable_mono_linux_arm64.zip"
    unzip -q -o godot.zip && rm godot.zip
    chmod +x "$GODOT"
fi

echo "=== Plantillas de exportación (solo Android) ==="
if [ ! -f "$TEMPLATES/android_debug.apk" ]; then
    mkdir -p "$TEMPLATES"
    echo "Descargando plantillas (~1,2 GB, la descarga más larga; si se corta, se reanuda)..."
    curl -4fL --progress-bar -C - -o templates.tpz "$RELEASES/Godot_v${GODOT_VER}-stable_mono_export_templates.tpz" \
        || echo "(curl ha terminado con aviso; si el archivo está completo, se descomprime igual)"
    unzip -q -o -j templates.tpz 'templates/android_debug.apk' 'templates/android_release.apk' 'templates/version.txt' -d "$TEMPLATES"
    rm templates.tpz
fi

echo "=== Firma y SDK mínimo ==="
# Godot only needs apksigner/zipalign from the Android SDK for a non-Gradle export.
mkdir -p "$SDK/build-tools/35.0.0" "$SDK/platform-tools" "$SDK/cmdline-tools/latest/bin" "$SDK/platforms/android-35"
ln -sf "$(command -v apksigner)" "$SDK/build-tools/35.0.0/apksigner"
ln -sf "$(command -v zipalign)" "$SDK/build-tools/35.0.0/zipalign"
printf '#!/bin/sh\necho "Android Debug Bridge version 1.0.41"\n' > "$SDK/platform-tools/adb"
chmod +x "$SDK/platform-tools/adb"
cp "$SDK/platform-tools/adb" "$SDK/cmdline-tools/latest/bin/sdkmanager"
if [ ! -f "$KEYSTORE" ]; then
    keytool -genkeypair -keystore "$KEYSTORE" -storepass android -alias androiddebugkey -keypass android \
        -dname "CN=Android Debug,O=Android,C=US" -keyalg RSA -keysize 2048 -validity 10000
fi

echo "=== Proyecto ==="
if [ -d "$PROJECT/.git" ]; then
    git -C "$PROJECT" pull --ff-only || echo "(git pull ha fallado; se compila lo que hay en la carpeta)"
else
    # Private repo: git asks for your GitHub user and a personal access token as the password.
    git clone "$REPO_URL" "$PROJECT"
fi
cd "$PROJECT"

echo "=== Ajustes del editor ==="
echo -n "Godot: "
if ! "$GODOT" --headless --version; then
    echo "Godot no arranca dentro de Ubuntu. Salida completa:"
    "$GODOT" --headless --verbose --version || true
    exit 1
fi
# Godot only writes its editor settings when the editor itself runs, so create them if they do not exist
# yet (same file name the editor uses: editor_settings-<major>.<minor>.tres).
SETTINGS_DIR="$HOME/.config/godot"
SETTINGS="$SETTINGS_DIR/editor_settings-${GODOT_VER%.*}.tres"
mkdir -p "$SETTINGS_DIR"
if [ ! -f "$SETTINGS" ]; then
    printf '[gd_resource type="EditorSettings" format=3]\n\n[resource]\n' > "$SETTINGS"
fi
JAVA_HOME_DIR=$(dirname "$(dirname "$(readlink -f "$(command -v java)")")")
sed -i '/^export\/android\/\(android_sdk_path\|java_sdk_path\|debug_keystore\|debug_keystore_user\|debug_keystore_pass\) /d' "$SETTINGS"
cat >> "$SETTINGS" <<EOF
export/android/android_sdk_path = "$SDK"
export/android/java_sdk_path = "$JAVA_HOME_DIR"
export/android/debug_keystore = "$KEYSTORE"
export/android/debug_keystore_user = "androiddebugkey"
export/android/debug_keystore_pass = "android"
EOF
echo "Ajustes: $SETTINGS (SDK $SDK, Java $JAVA_HOME_DIR)"

echo "=== Importando recursos (la primera vez tarda) ==="
"$GODOT" --headless --path . --import

echo "=== Exportando APK ==="
rm -f demo-racing.apk
"$GODOT" --headless --path . --export-debug "Android" demo-racing.apk 2>&1 | tee export.log
if grep -q "Failed to build project" export.log || [ ! -f demo-racing.apk ]; then
    echo "La exportación ha fallado (mira export.log)."
    if grep -q "Failed to build project" export.log; then
        echo "Falló la compilación de C#. Errores de MSBuild:"
        dotnet publish demo-racing.csproj -c ExportDebug -r android-arm64 --self-contained -p:GodotTargetPlatform=android 2>&1 \
            | tee msbuild.log | grep -E "error|Error" | head -n 25 || true
        echo "(completo en msbuild.log)"
    fi
    exit 1
fi

if [ -d /sdcard/Download ]; then
    cp demo-racing.apk /sdcard/Download/demo-racing.apk
    echo "APK lista: Descargas/demo-racing.apk (ábrela desde el gestor de archivos para instalarla)."
else
    echo "APK lista: $PROJECT/demo-racing.apk"
fi
