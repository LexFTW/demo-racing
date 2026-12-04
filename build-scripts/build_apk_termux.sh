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

# .NET under proot: these avoid the usual "Failed to create CoreCLR" / W^X mapping errors.
export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_EnableWriteXorExecute=0
export DOTNET_GCHeapHardLimit=0x60000000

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
if ! command -v apksigner >/dev/null || ! command -v keytool >/dev/null; then
    apt-get update
    DEBIAN_FRONTEND=noninteractive apt-get install -y openjdk-17-jdk-headless apksigner zipalign git unzip wget ca-certificates libicu-dev
fi

echo "=== .NET 9 SDK ==="
# Downloaded straight from Microsoft with a progress bar (dotnet-install.sh prints nothing for minutes).
DOTNET_FEED="https://builds.dotnet.microsoft.com/dotnet"
if ! "$DOTNET_ROOT/dotnet" --list-sdks 2>/dev/null | grep -q '^9\.'; then
    echo "[1/4] Buscando la última versión del SDK 9..."
    DOTNET_VER=$(wget -qO- "$DOTNET_FEED/Sdk/9.0/latest.version" | tr -d '\r' | grep -E '^[0-9]+\.[0-9]+\.[0-9]+' | tail -n1 || true)
    if [ -z "$DOTNET_VER" ]; then
        echo "No se ha podido consultar $DOTNET_FEED. Pruebo con el .NET 10 de Ubuntu (también compila net9)..."
        DEBIAN_FRONTEND=noninteractive apt-get install -y dotnet-sdk-10.0
        export DOTNET_ROOT=/usr/lib/dotnet
        export PATH="$DOTNET_ROOT:$PATH"
    fi
fi
if [ -z "${DOTNET_VER-x}" ]; then :  # Ubuntu fallback used
elif ! "$DOTNET_ROOT/dotnet" --list-sdks 2>/dev/null | grep -q '^9\.'; then
    echo "      SDK $DOTNET_VER"
    echo "[2/4] Descargando (~210 MB)..."
    wget --progress=bar:force:noscroll -O dotnet-sdk.tar.gz \
        "$DOTNET_FEED/Sdk/$DOTNET_VER/dotnet-sdk-$DOTNET_VER-linux-arm64.tar.gz"
    echo "[3/4] Descomprimiendo en $DOTNET_ROOT (un par de minutos)..."
    mkdir -p "$DOTNET_ROOT"
    tar -xzf dotnet-sdk.tar.gz -C "$DOTNET_ROOT" --checkpoint=2000 --checkpoint-action=dot
    echo
    rm -f dotnet-sdk.tar.gz
    echo "[4/4] Comprobando..."
fi
if ! "$DOTNET_ROOT/dotnet" --list-sdks; then
    echo "El SDK de .NET está descargado pero no arranca. Salida de 'dotnet --info':"
    "$DOTNET_ROOT/dotnet" --info || true
    exit 1
fi

echo "=== Godot ${GODOT_VER} .NET (arm64) ==="
if [ ! -x "$GODOT" ]; then
    wget -q --show-progress -O godot.zip "$RELEASES/Godot_v${GODOT_VER}-stable_mono_linux_arm64.zip"
    unzip -q -o godot.zip && rm godot.zip
    chmod +x "$GODOT"
fi

echo "=== Plantillas de exportación (solo Android) ==="
if [ ! -f "$TEMPLATES/android_debug.apk" ]; then
    mkdir -p "$TEMPLATES"
    wget -q --show-progress -O templates.tpz "$RELEASES/Godot_v${GODOT_VER}-stable_mono_export_templates.tpz"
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
# The first headless run creates the editor settings; then point them at the SDK, Java and keystore.
"$GODOT" --headless --path . --quit >/dev/null 2>&1 || true
SETTINGS=$(ls "$HOME"/.config/godot/editor_settings-4*.tres | head -n1)
JAVA_HOME_DIR=$(dirname "$(dirname "$(readlink -f "$(command -v java)")")")
sed -i '/^export\/android\/\(android_sdk_path\|java_sdk_path\|debug_keystore\|debug_keystore_user\|debug_keystore_pass\) /d' "$SETTINGS"
cat >> "$SETTINGS" <<EOF
export/android/android_sdk_path = "$SDK"
export/android/java_sdk_path = "$JAVA_HOME_DIR"
export/android/debug_keystore = "$KEYSTORE"
export/android/debug_keystore_user = "androiddebugkey"
export/android/debug_keystore_pass = "android"
EOF

echo "=== Importando recursos (la primera vez tarda) ==="
"$GODOT" --headless --path . --import

echo "=== Exportando APK ==="
rm -f demo-racing.apk
"$GODOT" --headless --path . --export-debug "Android" demo-racing.apk 2>&1 | tee export.log
if grep -q "Failed to build project" export.log || [ ! -f demo-racing.apk ]; then
    echo "La exportación ha fallado (mira export.log)."
    exit 1
fi

if [ -d /sdcard/Download ]; then
    cp demo-racing.apk /sdcard/Download/demo-racing.apk
    echo "APK lista: Descargas/demo-racing.apk (ábrela desde el gestor de archivos para instalarla)."
else
    echo "APK lista: $PROJECT/demo-racing.apk"
fi
