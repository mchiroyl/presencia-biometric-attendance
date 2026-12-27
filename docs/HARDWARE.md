# Lector físico: instalación, permisos y diagnóstico

Ruta activa en Docker: **U.are.U 4500 (`05ba:000a`) → Windows USB/IP → WSL2 → Docker Linux/`libfprint`**. No requiere SDK comercial `DPUruNet`. La variante local en C# (`bridge/`) sí requiere la DLL auténtica del fabricante. Para seguridad del contenedor y licencias de `libfprint`, consulte [MANUAL_TECNICO](MANUAL_TECNICO.md).

## Preparación en Windows (WSL2 + `usbipd-win`)

Windows reconoce el lector como *U.are.U 4500 Fingerprint Reader (WBF)*. Reconocerlo en Windows no implica que Linux/Docker puedan abrirlo.

En PowerShell administrador (una sola vez por unidad):

```powershell
winget install --interactive --exact dorssel.usbipd-win
& 'C:\Program Files\usbipd-win\usbipd.exe' list
& 'C:\Program Files\usbipd-win\usbipd.exe' bind --hardware-id 05ba:000a
```

Si `usbipd` no se reconoce después de instalar, abra una nueva terminal o use la ruta absoluta anterior. Compruebe WSL2/Ubuntu:

```powershell
wsl --list --verbose
wsl -d Ubuntu -- uname -r
```

Desde la raíz del proyecto, en PowerShell normal:

```powershell
powershell -ExecutionPolicy Bypass -File '.\scripts\start-docker.ps1' -Usb
```

`start-docker.ps1 -Usb` ejecuta `enable-reader-usb.ps1 -PrepareOnly` **antes** de `compose up` para adjuntar el lector a WSL y asegurar la existencia de `/dev/bus/usb` (evita `invalid mount config` tras reiniciar Windows). Luego inicia el supervisor `start-reader-autoattach.ps1` en segundo plano.

## Anfitrión Linux nativo (sin WSL2)

En un servidor Linux con Docker Engine, verifique con `lsusb` que aparezca `05ba:000a` y aplique permisos restringidos mediante `udev`:

```bash
sudo groupadd -g 10001 school-biometric
sudo install -m 0644 bridge-linux/99-school-reader.rules /etc/udev/rules.d/99-school-reader.rules
sudo udevadm control --reload-rules
sudo udevadm trigger --subsystem-match=usb
docker compose -f docker-compose.yml -f docker-compose.linux.yml up -d --build --wait
```

Si el GID `10001` ya existe, elija otro libre, ajuste la regla `udev` y defina `BIOMETRIC_USB_GID` en `.env`.

## Estados, comprobaciones y reconexión

- `Shared`: compartido en Windows pero sin cliente WSL.
- `Attached`: transportado a WSL (aún requiere apertura exitosa en `libfprint` para marcarse `available=true`).
- `Healthy` en Docker comprueba únicamente que el servicio responde, **no** que el lector físico esté abierto.

Comprobaciones de solo lectura (sin capturar huellas):

```powershell
& 'C:\Program Files\usbipd-win\usbipd.exe' list
docker compose -f docker-compose.yml -f docker-compose.linux.yml ps
docker compose -f docker-compose.yml -f docker-compose.linux.yml exec -T biometric python3 test_live.py
node scripts/check-hardware.cjs
```

El supervisor Windows consulta cada 3 segundos, reevalúa VID:PID/BUSID y adjunta únicamente un lector previamente autorizado (`05ba:000a`), sin imponer un puerto USB fijo. Se comprobó recuperación automática al interrumpir USB/IP con `usbipd detach --busid <BUSID>` y esperar ~10 s. Tras reiniciar Windows, vuelva a ejecutar `start-docker.ps1 -Usb`.

> Un LED apagado en reposo es normal; la apertura física se comprueba abriendo el dispositivo y la captura inicia únicamente al enrolar o marcar. No habilite `privileged`, permisos `0666` globales ni exponga Docker por TCP para diagnosticar USB.

## Sustituir el lector por otra unidad del mismo modelo

La selección usa `VID:PID 05ba:000a`, no número de serie ni puerto fijo (conecte solo una unidad a la vez). Si una unidad nueva aparece como `Not shared`, ejecute `usbipd bind --hardware-id 05ba:000a` como administrador y vuelva a arrancar con `-Usb`. Cambiar de unidad puede requerir reenrolamiento si las plantillas previas no coinciden; no se borran huellas ni historial automáticamente.

## Errores frecuentes y solución

| Situación observada | Causa | Solución |
|---|---|---|
| El script no existe desde `system32` | Ruta relativa fuera del proyecto | Entrar a la raíz del clon o usar ruta absoluta |
| `usbipd` no se reconoce | PATH anterior a la instalación | Nueva terminal o ruta completa `C:\Program Files\usbipd-win\usbipd.exe` |
| `/dev/bus/usb` no existe al montar | Arranque sin preparar el bus USB | Usar `start-docker.ps1 -Usb` (ejecuta `-PrepareOnly` antes de `up`) |
| Unidad en `Persisted`, ninguna conectada | Autorización guardada, cable/puerto ausente | Verificar conexión física en la sección `Connected` de `usbipd list` |
| Nueva unidad `05ba:000a` en `Not shared` | Falta autorización en Windows para esa unidad | `usbipd bind --hardware-id 05ba:000a` como administrador |
| Puente `Healthy` pero lector desconectado | Falta montaje USB o apertura física | Inspeccionar montaje del contenedor `biometric` y ejecutar `test_live.py` |
| Arranque sin `-Usb` | Override Desktop desactiva dispositivos | Preparar lector y volver a ejecutar con `-Usb` |

Para verificar si el contenedor actual recibe el bus USB:

```powershell
docker inspect $(docker compose -f docker-compose.yml -f docker-compose.linux.yml ps -q biometric) --format '{{json .Mounts}}'
```

Un arreglo vacío `[]` indica que el contenedor se inició sin `-Usb`.

Documentación oficial de referencia: [USB en WSL (Microsoft)](https://learn.microsoft.com/en-us/windows/wsl/connect-usb), [usbipd-win](https://github.com/dorssel/usbipd-win), [libfprint](https://fprint.freedesktop.org/).
