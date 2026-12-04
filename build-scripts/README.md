# Scripts de compilación

Generan `demo-racing.apk` (modo debug) sin abrir el editor de Godot.

- `build_apk.bat`: solo Windows (no funciona con `bash`). Doble clic: hace `git pull`, importa y exporta el preset `Android`. La APK queda en la raíz del proyecto. Busca Godot 4.7.2 .NET en Descargas (o edita `set "GODOT="`).
- `build_apk_termux.sh`: móvil Android con Termux. Las instrucciones están al principio del script; se ejecuta dentro de Ubuntu (`proot-distro`) y deja la APK en Descargas.

Si ya tienes el repo clonado en Termux (`~/demo-racing`), entra en Ubuntu con tu carpeta de Termux y compila esa copia:

```
proot-distro login ubuntu --termux-home
cd ~/demo-racing && git pull
bash build-scripts/build_apk_termux.sh
```

Si no, copia el script a Ubuntu desde Termux:

```
cp ~/storage/downloads/build_apk_termux.sh $PREFIX/var/lib/proot-distro/installed-rootfs/ubuntu/root/
proot-distro login ubuntu
bash build_apk_termux.sh
```

No hace falta `sudo` en ningún paso.
