# Leaves the release workflow (.github/workflows/android-release.yml) one step from running: copies your
# Godot debug keystore (the one the installed app and the Google sign-in use) to the clipboard in base64
# and opens the page of the repository's secrets, where you paste it as ANDROID_KEYSTORE_BASE64.
# Alias and password default to Godot's (androiddebugkey / android); if yours are different, add
# ANDROID_KEYSTORE_ALIAS and ANDROID_KEYSTORE_PASSWORD there too. Run it from the project folder:
#
#   powershell -ExecutionPolicy Bypass -File tools\set_release_secrets.ps1

param(
    [string]$Repo = "LexFTW/demo-racing",
    [string]$Keystore = (Join-Path $env:APPDATA "Godot\keystores\debug.keystore")
)

if (-not (Test-Path $Keystore)) { Write-Error "No encuentro $Keystore"; exit 1 }
[Convert]::ToBase64String([IO.File]::ReadAllBytes($Keystore)) | Set-Clipboard
$url = "https://github.com/$Repo/settings/secrets/actions/new"
Start-Process $url
Write-Host "El keystore ($Keystore) está en el portapapeles."
Write-Host "En la página que se ha abierto: Name = ANDROID_KEYSTORE_BASE64, Secret = Ctrl+V, y 'Add secret'."
