# PCHealth — Guía de Despliegue y Manual de Uso

Documentación completa para desplegar el servicio agente **`PCHealth.Agent`** en equipos Windows de un dominio (Active Directory / LDAP) y operar la consola de escritorio **`PCHealth.App`** (WinUI 3 Unpackaged).

---

## 1. Visión General y Requisitos Previos

PCHealth utiliza una arquitectura **Consola + Agente ligero**:

- **Consola (`PCHealth.App`)**: aplicación de escritorio WinUI 3 Unpackaged en el equipo del técnico. Permite inspeccionar equipos individualmente y ejecutar mantenimiento por lotes.
- **Agente (`PCHealth.Agent`)**: servicio de Windows (`LocalSystem`) instalado en cada equipo administrado. Expone una API **HTTPS** con **Autenticación Integrada de Windows (`Negotiate`/Kerberos)** y ejecuta las operaciones localmente (WMI, Registro `Uninstall`, Windows Update Agent COM, limpieza de temporales y `Win32_UserProfile`).

### Requisitos del entorno

| Componente | Requisitos |
|---|---|
| **Red / Dominio** | Equipos unidos al mismo dominio Active Directory (autenticación Kerberos). Puerto TCP **5443** (configurable) abierto en perfil `Domain` desde el equipo del técnico hacia los equipos administrados. |
| **Certificado TLS** | Certificado de servidor HTTPS emitido por la CA interna del dominio (ADCS) instalado en `LocalMachine\My` de cada equipo destino (recomendado mediante auto-inscripción por GPO). |
| **Equipo destino (Agente)** | Windows 10 (2004+) o Windows 11 x64. Runtime **.NET 8 ASP.NET Core Hosting / Runtime** (o publicación `--self-contained true` para no instalar runtime). |
| **Equipo del técnico (Consola)** | Windows 10 (2004+) o Windows 11 x64. Usuario de dominio perteneciente al grupo autorizado (por ejemplo, `DOMINIO\PCHealth-Admins`). |

---

## 2. Guía de Despliegue Paso a Paso

### Paso 1 — Crear el grupo de seguridad en Active Directory

1. Abre **Usuarios y equipos de Active Directory (`dsa.msc`)**.
2. Crea un grupo de seguridad global llamado, por ejemplo, `PCHealth-Admins` (nombre completo `TU_DOMINIO\PCHealth-Admins`).
3. Añade al grupo las cuentas de dominio de los técnicos que utilizarán la consola PCHealth.

> [!NOTE]
> No es necesario compartir contraseñas ni claves API. La consola envía automáticamente tu sesión Kerberos de Windows (`UseDefaultCredentials = true`) y el agente valida la pertenencia al grupo configurado en `Agent:AuthorizedRole`.

---

### Paso 2 — Compilar y publicar los binarios

Desde la raíz del repositorio (`PCHealth/`), abre PowerShell y ejecuta:

#### A) Publicar el Agente (`PCHealth.Agent`)

- **Opción recomendada (autocontenido, no requiere instalar .NET 8 en cada PC destino):**
  ```powershell
  dotnet publish src\PCHealth.Agent\PCHealth.Agent.csproj -c Release -r win-x64 --self-contained true -o publish\agent
  ```
- **Opción ligera (si los equipos ya tienen .NET 8 ASP.NET Core Runtime):**
  ```powershell
  dotnet publish src\PCHealth.Agent\PCHealth.Agent.csproj -c Release -r win-x64 --self-contained false -o publish\agent
  ```

#### B) Publicar la Consola WinUI 3 (`PCHealth.App`)

```powershell
dotnet publish src\PCHealth.App\PCHealth.App.csproj -c Release -r win-x64 --self-contained true -o publish\console
```

El ejecutable de la consola quedará en `publish\console\PCHealth.App.exe`.

---

### Paso 3 — Configurar TLS y autorización en el Agente

Antes de copiar `publish\agent` a los equipos destino, edita `publish\agent\appsettings.json` para indicar el grupo de dominio autorizado y el certificado TLS del almacén local de Windows (evitando guardar archivos `.pfx` con contraseña en disco):

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "Agent": {
    "Port": 5443,
    "AuthorizedRole": "TU_DOMINIO\\PCHealth-Admins",
    "AuditLogDirectory": ""
  },
  "Kestrel": {
    "Endpoints": {
      "Https": {
        "Url": "https://0.0.0.0:5443",
        "Certificate": {
          "Subject": "CN=*.tu-dominio.local",
          "Store": "My",
          "Location": "LocalMachine",
          "AllowInvalid": false
        }
      }
    }
  }
}
```

> [!TIP]
> Si cada equipo tiene un certificado de máquina emitido por tu CA interna con su propio FQDN (`CN=PC-01.tu-dominio.local`), puedes usar `"Subject": "tu-dominio.local"` o cargar por plantilla de certificado de equipo en `LocalMachine\My`. Asegúrate de que el equipo del técnico confía en la CA raíz del dominio.

---

### Paso 4 — Instalar el Agente en los equipos administrados

#### Instalación en un equipo (PowerShell como Administrador)

1. Copia el contenido de `publish\agent\` a `C:\Program Files\PCHealthAgent\` en el equipo destino.
2. Copia el script [`deploy\install-agent.ps1`](../deploy/install-agent.ps1) y ejecútalo:

```powershell
.\deploy\install-agent.ps1 `
    -BinaryPath "C:\Program Files\PCHealthAgent\PCHealth.Agent.exe" `
    -AuthorizedRole "TU_DOMINIO\PCHealth-Admins" `
    -Port 5443
```

Este script realiza automáticamente:
- Actualización de `Agent:Port`, `Agent:AuthorizedRole` y URL de Kestrel en `appsettings.json`.
- Registro del servicio Windows **`PCHealthAgent`** con inicio automático (`LocalSystem`).
- Creación de la regla de firewall entrante **`PCHealth Agent HTTPS (5443)`** limitada al perfil `Domain`.
- Arranque inmediato del servicio.

#### Despliegue masivo en varios equipos (ejemplo con PowerShell Remoting / recurso compartido)

```powershell
$equipos = Get-Content ".\equipos.txt"
$origen  = "\\SERVIDOR\Software\PCHealthAgent"

foreach ($pc in $equipos) {
    Copy-Item -Path $origen -Destination "\\$pc\C$\Program Files\PCHealthAgent" -Recurse -Force
    Invoke-Command -ComputerName $pc -ScriptBlock {
        & "C:\Program Files\PCHealthAgent\install-agent.ps1" `
            -BinaryPath "C:\Program Files\PCHealthAgent\PCHealth.Agent.exe" `
            -AuthorizedRole "TU_DOMINIO\PCHealth-Admins" `
            -Port 5443
    }
}
```

---

### Paso 5 — Verificar la conectividad y autenticación Kerberos

Desde tu equipo de técnico (con tu sesión perteneciente a `TU_DOMINIO\PCHealth-Admins`), prueba el endpoint de salud de un equipo administrado:

```powershell
Invoke-RestMethod -Uri "https://PC-01.tu-dominio.local:5443/api/v1/health" -UseDefaultCredentials
```

Respuesta esperada:

```text
machineName       : PC-01
agentVersion      : 1.0.0
osVersion         : Microsoft Windows NT 10.0.26100.0
serverTimeUtc     : 2026-12-04T18:10:00Z
authenticatedUser : TU_DOMINIO\tu.usuario
```

---

### Paso 6 — Desinstalar el Agente

En el equipo destino (PowerShell como Administrador):

```powershell
.\deploy\install-agent.ps1 -Uninstall
```

Detiene el servicio, elimina el registro de `PCHealthAgent` y borra la regla de firewall asociada.

---

## 3. Manual de Uso de la Consola (`PCHealth.App`)

Ejecuta `publish\console\PCHealth.App.exe` (o `dotnet run --project src\PCHealth.App\PCHealth.App.csproj` en desarrollo).

### 3.1 Barra superior y atajos de teclado

En la parte superior de la ventana dispones en todo momento de:
- **Selector de equipo activo**: cambia el equipo que estás inspeccionando sin volver a la lista.
- **Indicador de estado del agente**: icono + texto descriptivo (nunca solo color) y botón **Probar agente**.

| Atajo | Acción |
|---|---|
| `Ctrl + 1` | Equipos y Flota |
| `Ctrl + 2` | Resumen del Equipo (Dashboard) |
| `Ctrl + 3` | Hardware y Discos |
| `Ctrl + 4` | Software Instalado |
| `Ctrl + 5` | Windows Update |
| `Ctrl + 6` | Limpieza y Perfiles Inactivos |
| `Ctrl + 7` | Operaciones por Lote |
| `Ctrl + 8` | Registro de Actividad |
| `F5` | Actualizar la vista activa / comprobar conectividad |
| `Tab` / `Shift + Tab` | Navegación secuencial completa por todos los controles |
| `Espacio` / `Enter` | Marcar casillas, expandir secciones y activar botones |
| `Esc` | Cancelar diálogos de confirmación (botón seguro por defecto) |

---

### 3.2 Equipos y Flota (`Ctrl + 1`)

Es el punto de entrada para gestionar tus equipos administrados:

1. **Añadir equipo manualmente**: pulsa **Añadir equipo** e introduce `Hostname o FQDN`, `Nombre visible`, `Grupo`, `Puerto HTTPS` (por defecto `5443`) y notas opcionales.
2. **Importar desde CSV**: pulsa **Importar CSV**. Admite delimitador por coma (`,`) o punto y coma (`;`, formato Excel español). La única columna obligatoria es `Hostname`.

Ejemplo de archivo `equipos.csv`:

```csv
Hostname;DisplayName;Group;AgentPort;Notes
PC-CONTAB-01.empresa.local;Contabilidad 01;Finanzas;5443;Planta 2
PC-CONTAB-02.empresa.local;Contabilidad 02;Finanzas;5443;Planta 2
PC-RECEP-01.empresa.local;Recepción Principal;Recepción;5443;"Entrada edificio A"
```

- Si un `Hostname` ya existe en tu inventario, sus datos se actualizan sin duplicarse.
- Las filas duplicadas dentro del mismo CSV se omiten y los errores de formato se informan con su número de línea exacto.
- La lista se guarda automáticamente en `%LOCALAPPDATA%\PCHealth\machines.json`.

3. **Comprobar flota**: pulsa **Comprobar flota** (`F5`) para verificar en paralelo qué agentes están *En línea*, *Sin conexión* o *Sin autorización*.
4. **Inspeccionar un equipo**: pulsa **Inspeccionar** en cualquier fila para establecerlo como equipo activo y abrir su Resumen.
5. **Preparar un lote**: marca las casillas de varios equipos (o pulsa **Seleccionar visibles**) y haz clic en **Acción por lote**.

---

### 3.3 Resumen del Equipo (`Ctrl + 2`) y Hardware y Discos (`Ctrl + 3`)

- **Resumen (Dashboard)**: muestra de un vistazo el almacenamiento más crítico, CPU, porcentaje de uso de RAM, sistema operativo/tiempo encendido/BIOS y accesos rápidos a todas las secciones.
- **Hardware y Discos**:
  - **Unidades de disco**: barra de uso por unidad con alertas automáticas:
    - **Normal**: menos del 85 % ocupado.
    - **Advertencia**: 85 % a 94,9 % ocupado.
    - **Crítico**: 95 % o más ocupado.
  - **Secciones desplegables (`Expander`)**: CPU y SO, Memoria RAM y módulos físicos (banco, capacidad, tipo DDR, MHz, fabricante), Adaptadores gráficos (GPU, VRAM, versión de controlador) y Placa base / BIOS (fabricante, modelo, número de serie, versión y fecha).
  - Si una consulta tarda o cambias de equipo, puedes pulsar **Cancelar** en cualquier momento.

---

### 3.4 Software Instalado (`Ctrl + 4`)

Consulta las aplicaciones instaladas leyendo exclusivamente el **Registro de Windows** (`HKLM` 64-bit, `WOW6432Node` 32-bit, `HKCU` y perfiles cargados en `HKU`), evitando por diseño `Win32_Product`.

- Usa la caja de búsqueda para filtrar en tiempo real por nombre, fabricante, versión o ruta.
- Filtra por origen (*Todos*, *Sistema 64-bit*, *Sistema 32-bit*, *Usuario*) y ordena por nombre, fabricante, fecha o tamaño.
- Activa **Incl. sistema** solo si necesitas ver también entradas marcadas como `SystemComponent`.

---

### 3.5 Windows Update (`Ctrl + 5`)

Permite diagnosticar e instalar actualizaciones de Windows de forma remota a través del agente:

1. Pulsa **Buscar actualizaciones** (`F5`). Verás el progreso en tiempo real y un banner de advertencia si el equipo ya tiene un **reinicio pendiente**.
2. Marca o desmarca las actualizaciones que desees aplicar (con ratón o barra espaciadora).
3. Pulsa **Descargar e instalar**. Se abrirá un diálogo de confirmación indicando el equipo, número de actualizaciones, tamaño estimado y aviso de posible reinicio.
4. Sigue el avance en vivo (fase *Buscando* → *Descargando* → *Instalando*) o pulsa **Cancelar** si necesitas detener la operación.
5. Al terminar, las actualizaciones instaladas se retiran de la lista y el resultado completo (incluidos códigos `HRESULT`) queda registrado en auditoría.

---

### 3.6 Limpieza y Perfiles Inactivos (`Ctrl + 6`)

> [!IMPORTANT]
> Por seguridad, el conmutador **Modo Simulación (Dry Run)** viene **activado por defecto**. Ejecuta siempre primero una simulación para revisar el impacto real antes de cambiar a modo *Real*.

#### A) Carpetas temporales (Usuario y Sistema)
1. Marca **Temporales de usuario** (`AppData\Local\Temp` de perfiles) y/o **Temporales del sistema** (`%WINDIR%\Temp`).
2. Con **Modo Simulación** activado, pulsa **Simular limpieza (Dry Run)** para ver cuántos archivos y cuántos MB/GB se recuperarían sin borrar nada.
3. Desactiva **Modo Simulación**, pulsa **Ejecutar limpieza real** y confirma en el diálogo. Los archivos bloqueados/en uso y los enlaces simbólicos se omiten automáticamente sin detener la limpieza.

#### B) Perfiles de usuario inactivos
1. Indica los **Días mínimos de inactividad** (por defecto `90`) y pulsa **Buscar perfiles inactivos**.
2. Solo se listarán perfiles que cumplan estrictamente `Special = False` y `Loaded = False` en `Win32_UserProfile` (excluyendo cuentas de sistema, Administrador/Invitado integrados y usuarios con sesión iniciada).
3. Marca los perfiles deseados, ejecuta primero una simulación y, cuando estés seguro, cambia a modo *Real* y confirma en el **diálogo de confirmación reforzada** que enumera cada cuenta, SID y ruta.
4. El borrado se ejecuta **exclusivamente** mediante `Win32_UserProfile.Delete()` / `userenv.dll` (`DeleteProfileW`).

---

### 3.7 Operaciones por Lote (`Ctrl + 7`)

1. Marca los equipos en **Equipos y Flota** y pulsa **Acción por lote** (o pulsa **Cargar equipos de Flota** dentro de la vista).
2. Elige la acción:
   - *Comprobar Windows Update*
   - *Descargar e instalar Windows Update*
   - *Limpiar carpetas temporales*
   - *Eliminar perfiles inactivos*
3. Ajusta **Concurrencia** (de `1` a `16` equipos simultáneos; recomendado `4`), **Días perfil** si aplica, y mantén **Modo Simulación (Dry Run)** activado para validar primero.
4. Pulsa ejecutar. Cada fila muestra el progreso y estado individual en vivo; si un equipo está apagado o da error, el resto del lote continúa sin interrumpirse. Puedes detener el lote en cualquier momento con **Cancelar lote**.

---

### 3.8 Registro de Actividad y Auditoría (`Ctrl + 8`)

Todas las acciones de mantenimiento (simulaciones, limpiezas, borrado de perfiles, Windows Update, importaciones CSV y lotes) quedan registradas en formato **JSON Lines (`.jsonl`)** con rotación diaria:

- **Logs de la Consola**: `%LOCALAPPDATA%\PCHealth\logs\audit-YYYYMMDD.jsonl` (accesible desde el botón **Abrir carpeta de logs**).
- **Logs de cada Agente**: `%ProgramData%\PCHealth\Agent\logs\audit-YYYYMMDD.jsonl` (incluye la identidad Kerberos del operador).

En la vista puedes buscar por equipo, operador o texto y filtrar por severidad (*Información*, *Advertencia*, *Error*).

---

## 4. Accesibilidad y Temas Visuales

- **Modo Oscuro y Alto Contraste**: la consola usa exclusivamente recursos semánticos `ThemeResource` de Fluent Design 2 y se adapta automáticamente al tema configurado en Windows (Claro, Oscuro o cualquier tema de Alto Contraste).
- **Lectores de pantalla (Narrador / NVDA)**:
  - Encabezados jerárquicos (`HeadingLevel` 1 y 2) en todas las páginas.
  - Nombres accesibles (`AutomationProperties.Name`) en todos los controles interactivos, barras de progreso de discos y filas de listas.
  - Anuncios dinámicos (`LiveSetting="Polite"` para progresos/conteos y `LiveSetting="Assertive"` para errores críticos o avisos de reinicio).

---

## 5. Solución de Problemas Frecuentes

| Síntoma | Causa probable y solución |
|---|---|
| **Sin autorización (HTTP 401 / 403)** | Tu usuario de dominio no pertenece al grupo configurado en `Agent:AuthorizedRole` en el `appsettings.json` del equipo destino, o usaste una IP en lugar del FQDN (Kerberos requiere hostname/FQDN). |
| **Sin conexión al agente** | Comprueba que el servicio `PCHealthAgent` está en ejecución (`Get-Service PCHealthAgent`), que el puerto TCP `5443` está abierto en el perfil `Domain` y que el certificado HTTPS del equipo destino es de confianza en tu equipo. |
| **Un perfil inactivo no aparece en la lista** | Por seguridad, si el perfil tiene `Loaded = True` (sesión abierta o bloqueada), `Special = True`, es cuenta integrada (`-500`/`-501`) o su último uso es menor al umbral de días, queda excluido automáticamente. |
| **Windows Update devuelve error en el agente** | Verifica en el equipo destino que el servicio `wuauserv` no está deshabilitado y que el equipo tiene acceso a WSUS o Windows Update según las GPO de tu dominio. |
