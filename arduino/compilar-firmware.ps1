# =====================================================================
# Compila el programa del teclado (AccesoESP32) y copia a la carpeta
# Firmware\ de la app todo lo necesario para que el botón "Programar
# teclado" lo grabe en la placa sin Arduino IDE.
#
# Correrlo cada vez que se cambie el sketch:
#   powershell -ExecutionPolicy Bypass -File arduino\compilar-firmware.ps1
#
# Requiere el Arduino IDE 2 instalado, con el paquete "esp32" y la librería
# "Keypad" (solo en la PC de desarrollo, no en la del gimnasio).
# =====================================================================
$ErrorActionPreference = 'Stop'

$proyecto = Split-Path $PSScriptRoot -Parent
$sketch   = Join-Path $PSScriptRoot 'AccesoESP32'
$destino  = Join-Path $proyecto 'Firmware'
$temporal = Join-Path $env:TEMP 'appgym-firmware'
$fqbn     = 'esp32:esp32:esp32'

$cli = Get-ChildItem "$env:LOCALAPPDATA\Programs\Arduino IDE" -Recurse -Filter arduino-cli.exe -ErrorAction SilentlyContinue |
       Select-Object -First 1 -ExpandProperty FullName
if (-not $cli) { throw 'No se encontró arduino-cli. ¿Está instalado el Arduino IDE 2?' }

$paquete   = Join-Path $env:LOCALAPPDATA 'Arduino15\packages\esp32'
$esptool   = Get-ChildItem (Join-Path $paquete 'tools\esptool_py') -Recurse -Filter esptool.exe | Sort-Object FullName -Descending | Select-Object -First 1
$bootApp0  = Get-ChildItem (Join-Path $paquete 'hardware\esp32') -Recurse -Filter boot_app0.bin | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $esptool -or -not $bootApp0) { throw 'No se encontró esptool o boot_app0.bin. ¿Está instalado el paquete esp32?' }

Write-Host "Compilando $sketch ..."
if (Test-Path $temporal) { Remove-Item $temporal -Recurse -Force }
& $cli compile --fqbn $fqbn --output-dir $temporal $sketch
if ($LASTEXITCODE -ne 0) { throw 'La compilación falló.' }

New-Item -ItemType Directory -Force $destino | Out-Null
Copy-Item (Join-Path $temporal 'AccesoESP32.ino.bootloader.bin')  (Join-Path $destino 'bootloader.bin')  -Force
Copy-Item (Join-Path $temporal 'AccesoESP32.ino.partitions.bin')  (Join-Path $destino 'partitions.bin')  -Force
Copy-Item (Join-Path $temporal 'AccesoESP32.ino.bin')             (Join-Path $destino 'acceso.bin')      -Force
Copy-Item $bootApp0.FullName                                      (Join-Path $destino 'boot_app0.bin')   -Force
Copy-Item $esptool.FullName                                       (Join-Path $destino 'esptool.exe')     -Force
Copy-Item (Join-Path $esptool.DirectoryName 'LICENSE')            (Join-Path $destino 'esptool-LICENSE.txt') -Force

# Fecha de compilación: la app la muestra junto al botón.
(Get-Date -Format 'yyyy-MM-dd HH:mm') | Set-Content (Join-Path $destino 'version.txt') -Encoding UTF8

Write-Host "Listo. Firmware actualizado en $destino"
Get-ChildItem $destino | ForEach-Object { '{0,10}  {1}' -f $_.Length, $_.Name }
