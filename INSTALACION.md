# Instalación y Configuración — Biotra ZKTeco Web Bridge

## Requisitos previos

- Windows 10 / 11 (64-bit)
- .NET 10 Runtime instalado ([descargar aquí](https://dotnet.microsoft.com/download/dotnet/10.0))
- Lector biométrico ZKTeco conectado por USB
- Ejecutar los comandos como **Administrador**

---

## 1. Instalar como servicio de Windows

Abre una consola `cmd` o PowerShell **como Administrador** y ejecuta:

```cmd
cd "C:\Ruta\Donde\Esta\biotra"
ZKTecoWebBridge.exe install
```

Si todo está correcto verás:

```
Configuration Result:
[Success] Name BiotraService
[Success] DisplayName Biotra - Lector Biométrico ZKTeco
[Success] Description Puente WebSocket para lectores ZKTeco...
[Success] ServiceName BiotraService
```

Luego inicia el servicio:

```cmd
net start BiotraService
```

O desde el panel de Servicios de Windows (`services.msc`), busca **"Biotra - Lector Biométrico ZKTeco"** y haz clic en **Iniciar**.

> **El servicio está configurado para iniciar automáticamente** cada vez que arranque la PC. No se necesita ninguna acción manual después del primer inicio.

---

## 2. Configurar el employee_id correcto

El `employee_id` que se envía a la API proviene del campo `EmpleadoId` almacenado en la base de datos cuando se registra la huella.

**Requisito:** `EmpleadoId` debe ser un número entero válido (ej. `101`, `250`). Si contiene texto o está vacío, el marcaje no se enviará y se registrará el error:

```
❌ EmpleadoId inválido: no es un número (valor: 'abc')
```

### ¿Dónde se configura?

El `employee_id` se asigna en el momento del registro de huella, cuando la app web envía el mensaje WebSocket:

```json
{ "action": "start_register", "empleadoId": "101" }
```

Asegúrate de que tu sistema web envíe el ID numérico del empleado (no un nombre ni código alfanumérico).

### Parámetros del marcaje enviado a la API

Cada vez que una huella es reconocida, se envía automáticamente:

```json
{
  "employee_id": 101,
  "device_id": "ZK001",
  "punch_time": "2026-04-14 08:00:00",
  "punch_type": 0
}
```

| Campo | Valor | Descripción |
|---|---|---|
| `employee_id` | ID del empleado (int) | Tomado del registro de huella |
| `device_id` | `"ZK001"` | Identificador fijo del dispositivo |
| `punch_time` | Fecha/hora actual | Formato `yyyy-MM-dd HH:mm:ss` |
| `punch_type` | `0` | Tipo de marcaje (entrada) |

---

## 3. Verificar que el servicio está corriendo

### Opción A — Administrador de Servicios

1. Presiona `Win + R`, escribe `services.msc` y presiona Enter
2. Busca **"Biotra - Lector Biométrico ZKTeco"**
3. El estado debe mostrar **"En ejecución"**

### Opción B — Línea de comandos

```cmd
sc query BiotraService
```

Respuesta esperada:

```
STATE              : 4  RUNNING
```

### Opción C — Verificar el WebSocket

Desde la app web, intenta conectar a `ws://localhost:8080`. Si el servicio está corriendo, recibirás el evento `device_connected` o `device_disconnected` al conectar.

---

## 4. Ver los logs en el Visor de Eventos (Event Viewer)

Topshelf registra los eventos del servicio en el **Visor de Eventos de Windows**:

1. Presiona `Win + R`, escribe `eventvwr` y presiona Enter
2. Navega a: **Registros de Windows → Aplicación**
3. Filtra por origen: **BiotraService**

Verás entradas como:

```
[08:00:01] 🚀 Servidor WebSocket iniciado en ws://localhost:8080
[08:00:05] ✅ Lector ZKTeco conectado. Sensor: 256x360px
[08:00:12] ✅ Identificado: EmpleadoId=101, Score=85
[08:00:12] 📡 Marcaje enviado. Empleado: 101 → HTTP 200
```

### Ver logs en tiempo real (modo consola)

Para ver logs en tiempo real sin instalar como servicio, ejecuta el exe normalmente (doble clic) y aparecerá la ventana de la aplicación con el log en pantalla.

---

## 5. Desinstalar el servicio

Primero detén el servicio:

```cmd
net stop BiotraService
```

Luego desinstala:

```cmd
ZKTecoWebBridge.exe uninstall
```

Verás la confirmación:

```
[Success] The BiotraService service has been successfully uninstalled.
```

---

## Referencia rápida de comandos

| Comando | Descripción |
|---|---|
| `ZKTecoWebBridge.exe install` | Instala como servicio de Windows |
| `ZKTecoWebBridge.exe uninstall` | Desinstala el servicio |
| `net start BiotraService` | Inicia el servicio |
| `net stop BiotraService` | Detiene el servicio |
| `sc query BiotraService` | Consulta el estado del servicio |
| `ZKTecoWebBridge.exe` (doble clic) | Modo ventana con log en pantalla |

---

## Solución de problemas

| Síntoma | Causa probable | Solución |
|---|---|---|
| El servicio no inicia | .NET 10 Runtime no instalado | Instalar el runtime de .NET 10 |
| `Error 5: Acceso denegado` | No se ejecutó como Administrador | Abrir cmd como Administrador |
| `❌ No hay lectores USB conectados` | Lector no conectado al arrancar | Conectar el lector USB antes de iniciar el servicio |
| `⚠️ API respondió 401` | API Key incorrecta | Verificar `PUNCH_API_KEY` en `BiotraCore.cs` |
| `❌ EmpleadoId inválido` | EmpleadoId no es numérico | Registrar la huella con un ID numérico |
| Puerto 8080 ocupado | Otro proceso usa el puerto | Cerrar la otra aplicación o cambiar el puerto en `BiotraCore.cs` |
