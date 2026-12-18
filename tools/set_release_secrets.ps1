# Puts the release keystore into the repository's secrets, for the Android release workflow
# (.github/workflows/android-release.yml). Run it on your PC from the project folder:
#
#   powershell -ExecutionPolicy Bypass -File tools\set_release_secrets.ps1
#
# It uses the GitHub CLI (gh, signed in with "gh auth login"). Without gh, it copies the keystore in
# base64 to the clipboard and tells you where to paste each value by hand.
# Use the same keystore as the app already installed on the phones: Android only updates an app over
# one signed with the same key.

param(
    [string]$Repo = "LexFTW/demo-racing"
)

$default = Join-Path $env:APPDATA "Godot\keystores"
Write-Host "Keystores en $default :"
Get-ChildItem $default -Filter *.keystore -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  $($_.FullName)" }
$path = Read-Host "Ruta del keystore de release"
if (-not (Test-Path $path)) { Write-Error "No existe $path"; exit 1 }
$alias = Read-Host "Alias de la clave"
$secure = Read-Host "Contraseña del keystore" -AsSecureString
$password = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
$base64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))

if (Get-Command gh -ErrorAction SilentlyContinue) {
    $base64 | gh secret set ANDROID_KEYSTORE_BASE64 --repo $Repo
    $alias | gh secret set ANDROID_KEYSTORE_ALIAS --repo $Repo
    $password | gh secret set ANDROID_KEYSTORE_PASSWORD --repo $Repo
    Write-Host "Listo: los tres secretos están en $Repo. Lanza el workflow 'Android release' desde la pestaña Actions."
} else {
    $base64 | Set-Clipboard
    Write-Host "No tienes gh. El keystore en base64 está en el portapapeles."
    Write-Host "En https://github.com/$Repo/settings/secrets/actions crea:"
    Write-Host "  ANDROID_KEYSTORE_BASE64   = (pega el portapapeles)"
    Write-Host "  ANDROID_KEYSTORE_ALIAS    = $alias"
    Write-Host "  ANDROID_KEYSTORE_PASSWORD = (tu contraseña)"
}
