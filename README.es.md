<div align="center">

<img src="docs/icon.png" alt="Agent Fleet Monitor" width="128">

# Agent Fleet Monitor

**Cuota de Claude y Codex, sesiones de agentes y salud de cada uno de tus equipos, de un vistazo en la barra de tareas de Windows.**

[English](README.md) · **Español**

![Windows 10/11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows&logoColor=white)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet&logoColor=white)
![WSL2](https://img.shields.io/badge/WSL2-Ubuntu-E95420?logo=ubuntu&logoColor=white)
![Tailscale opcional](https://img.shields.io/badge/Tailscale-opcional-242424?logo=tailscale&logoColor=white)
![Bash · PowerShell · C#](https://img.shields.io/badge/Bash%20%C2%B7%20PowerShell%20%C2%B7%20C%23-555)
[![Licencia: MIT](https://img.shields.io/badge/licencia-MIT-3FB950)](LICENSE)

<img src="docs/capturas/01-tira-resumen.png" alt="Tira de resumen" width="560">

</div>

---

## Índice

- [Qué es](#qué-es)
- [¿Cuándo tiene sentido?](#cuándo-tiene-sentido)
- [Funciones](#funciones)
- [Capturas](#capturas)
- [Arquitectura](#arquitectura)
- [Requisitos](#requisitos)
- [Instalación](#instalación)
- [Configuración](#configuración)
- [Uso](#uso)
- [De dónde sale cada dato](#de-dónde-sale-cada-dato)
- [Estructura del repositorio](#estructura-del-repositorio)
- [Desarrollo](#desarrollo)
- [Seguridad y privacidad](#seguridad-y-privacidad)
- [Solución de problemas](#solución-de-problemas)
- [Licencia](#licencia)

## Qué es

Si trabajas con Claude Code y Codex en varios equipos, cada uno tiene su propia cuenta, su cuota y sus sesiones abiertas. **Agent Fleet Monitor** lo reúne todo en una utilidad de bandeja de Windows (`PanelEquipos.exe`). Cada 60 s lee todos tus equipos y muestra:

- cuánto has consumido de cada cuota y cuándo se reinicia;
- cuántas sesiones y subagentes están trabajando en cada equipo;
- si a algún equipo le falta CPU, RAM, GPU, disco o red;
- cómo está conectado cada equipo y por qué nodo de salida sale.

En los demás equipos no se instala nada: las sondas viajan por SSH en cada lectura.

## ¿Cuándo tiene sentido?

**Requisito imprescindible:** Windows 10 u 11 con WSL2, y Claude Code o Codex usados **dentro de Ubuntu (WSL)**. Las sondas leen `~/.claude` y `~/.codex` de ese Ubuntu. Si usas los agentes en Windows nativo o macOS, el panel no encontrará sus datos. Un equipo remoto con Linux nativo también vale (ver la tabla).

| Tu situación | ¿Aplica? | Qué obtienes |
|---|---|---|
| Un solo equipo, sin Tailscale | Sí, con alcance reducido | Cuota de Claude y Codex siempre visible, sesiones y subagentes trabajando, recursos y avisos al 85 %. Útil si trabajas con varias sesiones o agentes a la vez. |
| Varios equipos Windows en la misma red local, con SSH | Sí | Lo anterior para cada equipo, en una sola vista. Si uno no responde, sale «No responde», pero no se distingue si está apagado o si falla el SSH. |
| Varios equipos en un tailnet de Tailscale | **El caso para el que está pensado** | Además: conectado o desconectado y desde cuándo, conexión directa o por relé, nodo de salida y acceso por SSH desde cualquier red sin abrir puertos. |
| Equipos sin SSH en el tailnet (móvil, tableta) | Solo estado | Si están conectados y cómo. |
| Equipos remotos con Linux nativo | Sí, con `"sistema": "linux"` | Recursos, cuentas, cuotas y sesiones, directamente por SSH. |
| Equipos remotos con macOS | No | Las sondas leen `/proc` o PowerShell. |
| Claude Code o Codex fuera de WSL | No | Sus datos no están donde los busca `cuota.sh`. |

**Qué añade Tailscale:** saber si un equipo está encendido aunque no responda, cuándo se vio por última vez, cómo está conectado y por qué nodo de salida sale. Sin Tailscale, el panel muestra lo que responde por SSH y nada más.

## Funciones

| | |
|---|---|
| **Cuotas por equipo** | Porcentaje **usado** (0–100 %) tanto en Claude como en Codex, con etiqueta explícita (`usado` / `% usado`), barras horizontales alineadas por ventana (`5h`, `7d` con marca vertical de progreso semanal y límites por modelo), cuánto **queda** libre junto al reinicio y tooltips con plan, ritmo y detalle. Los límites por modelo (p. ej. Fable) no tapan la cuota general en la barra ni en el icono. Las cuentas compartidas entre equipos se fusionan y se indica «también en X». |
| **Sesiones, procesos y Antigravity (AGY)** | Indicador global de flota (`N trab. · Mp` / `Nt`) en la barra, la tira y la cabecera de la ficha; recuento discreto `Np` junto al nombre de cada equipo; desglose por servicio entre sesiones interactivas, workers no interactivos (`claude -p`, `codex exec`, `agy -p`), `+N` subagentes trabajando y procesos reales del servicio (sin inflarlos cuando varias sesiones comparten proceso); soporte nativo de Antigravity CLI (`Antigravity` en la ficha, `AGY` en la barra y vistas compactas). |
| **Inspector de procesos bajo demanda** | Haz clic en cualquier casilla de hardware (`CPU`, `RAM`, `GPU`, `E/S`, `RED`) o elige **Ver procesos…** (clic derecho o vista de equipo) para abrir una ventana independiente, oscura y de **solo lectura** con todos los procesos del equipo ordenables por **CPU, RAM, VRAM, GPU, E/S y conexiones TCP**, búsqueda instantánea y auto-refresco cada 5 s. En equipos Windows ofrece selector separado **Windows / WSL2** (sin mezclar denominadores ni atribuir falsamente `vmmemWSL`), sin añadir ninguna sobrecarga al ciclo periódico de 60 s. |
| **Sesiones olvidadas** | Sesiones de Claude, Codex o Antigravity que llevan más de 24 h en espera y sin actividad: «1 olvidada · 2 d» junto a las sesiones y un aviso Info. |
| **Previsión de la cuota** | Con el historial de lecturas de la propia aplicación estima el ritmo de la ventana semanal de cada cuenta (oculta si el dato es antiguo). Si a ese ritmo se agota antes del reinicio, la ficha lo dice junto al reinicio: «a este ritmo, se agota jue 18:00» y el tooltip detalla la velocidad (`+%/h`). |
| **Recursos** | CPU (uso, hilos y modelo), RAM, GPU (uso, microbarra de VRAM y temperatura), disco (por espacio **libre**, en base binaria 1024 con su total), E/S del disco del sistema (`L` lectura / `E` escritura) y red (bajada, subida y máximo del enlace). Al pasar el ratón por una casilla salen el componente, sus límites, mín./máx. de las últimas 2 h y el Top-3 de procesos de la última inspección reciente (< 30 s). Temperatura del procesador (`HP BIOS`, `ASUS ATKACPI`, `k10temp Tdie/Tctl`, `coretemp` Intel) y del disco solo donde la fuente es fiable. La severidad colorea el valor causante del aviso (p. ej. VRAM o temperatura, no un «0 %» sano) y las mini-gráficas respetan los umbrales configurados, dibujan bajada y subida en RED y no unen periodos sin datos. |
| **Tailscale (opcional)** | Conectado o no, conexión directa o por relé, nodo de salida y última vez visto. |
| **Equipo midiendo (opcional)** | Un patrón de `pgrep -f` por equipo: mientras haya un proceso que case, sale «midiendo» en la tira y en la ficha. |
| **Pendientes de la misión (opcional)** | Lee un Markdown con secciones `## N. Título` y muestra como Info las que siguen sin respuesta, con su recuento en la ficha. |
| **Acciones por equipo** | Clic derecho sobre un equipo de la ficha: cerrar sus PowerShell colgados (con confirmación), copiar `ssh <alias>` o el comando para engancharse a su tmux. |
| **Siempre a mano** | Icono con la cuota fresca más alta (naranja o rojo si hay un aviso de Atención o Crítico sin silenciar), resumen integrado dentro de la barra de Windows 11 (Cápsulas, Tabla compacta o Mínimo; escala con el DPI y se oculta en pantalla completa), tira flotante movible (Tabla clásica v1 o Cápsulas) y ficha con pestañas que abre en **Con agentes** por defecto. |
| **Avisos** | Una sola fuente de verdad para la barra, la tira, la ficha (pestaña **Avisos** con «N avisos · M equipos», una fila por causa) el icono y los globos. Severidades Info · Atención · Crítico; los umbrales se configuran. Cada aviso se puede silenciar 1 h, 8 h o 24 h: mientras dure no cuenta en ningún sitio y en la pestaña sale atenuado con «silenciado hasta …». |
| **Preferencias…** | Ventana nativa con pestañas Barra · Tira flotante · Ficha · Contenido · Avisos y vista previa en vivo con los mismos renderizadores de la aplicación. |
| **Discreto** | No roba el foco, no aparece en Alt+Tab y nunca tapa los menús del sistema. |
| **Se adapta** | Hasta cuatro tamaños por superficie; columnas Auto/1/2/3, desplazamiento con la rueda o el teclado y ancho máximo de la barra con «+N equipos». Si no caben todos, la barra conserva primero los equipos con avisos o sin SSH. La ficha se reduce para caber en pantalla, pero nunca hasta el tamaño inferior: si aun así no cabe, se desplaza. |

## Capturas

> Generadas por la propia aplicación con datos reales **anonimizados**: equipos, correos, nodo de salida y relé son ficticios. La interfaz está en español.

**Cápsulas en la barra**: una cápsula por cada equipo con agentes dentro de los 48 px de la barra de tareas de Windows 11 (más cápsula de alerta si algún otro equipo supera el 70 % de recursos).

<img src="docs/capturas/01-tira-resumen.png" alt="Tira de resumen" width="560">

**Icono de la bandeja**: la cuota más alta de todos los equipos, en el color de su tramo.

<img src="docs/capturas/02-icono-bandeja.png" alt="Estados del icono" width="560">

**Ficha de detalle** (tamaño «Grande», el predeterminado): mini-gráficas en todas las tarjetas de métricas, «midiendo», sesiones olvidadas, previsión de la cuota y, al pie, los pendientes de la misión.

<img src="docs/capturas/10-ficha-novedades.png" alt="Ficha de detalle" width="680">

**Menú** (clic derecho en el icono, la tira o la ficha):

<img src="docs/capturas/07-menu.png" alt="Menú" width="370">

<details>
<summary><b>Más capturas</b>: tamaño Normal, ficha fija y «Muy grande» en dos columnas</summary>

<br>

**Normal**

<img src="docs/capturas/03-ficha-normal.png" alt="Ficha, tamaño Normal" width="560">

**Ficha fija**: se queda abierta y siempre visible; se arrastra y se cierra con la ✕.

<img src="docs/capturas/06-ficha-fija.png" alt="Ficha fija" width="560">

**Muy grande**: si no cabe de alto, reparte los equipos en columnas (aquí, en una pantalla de 3440×1392).

<img src="docs/capturas/05-ficha-muy-grande-2-columnas.png" alt="Ficha Muy grande en dos columnas">

**Tira flotante · Tabla clásica (v1)**

<img src="docs/capturas/08-tira-tabla-clasica.png" alt="Tira flotante en Tabla clásica" width="560">

**Pestaña Avisos**: una fila por causa activa (clic para abrir el equipo) y la sección Info plegable.

<img src="docs/capturas/09-avisos.png" alt="Pestaña Avisos" width="560">

**Silenciar y pendientes**: un aviso silenciado 8 h, las sesiones olvidadas y los pendientes de la misión desplegados.

<img src="docs/capturas/11-avisos-silenciar.png" alt="Avisos silenciados y pendientes" width="560">

**Menús contextuales** de un equipo y de un aviso (clic derecho en la ficha).

<img src="docs/capturas/12-menu-equipo.png" alt="Menú de un equipo" width="300"> <img src="docs/capturas/13-menu-aviso.png" alt="Menú de un aviso" width="260">

</details>

## Arquitectura

El `.exe` es la única parte nativa de Windows. Cada 60 s pide los datos al Ubuntu (WSL) del mismo equipo; desde ahí se lanzan en paralelo las sondas de Windows (PowerShell) y de Ubuntu (Bash) de todos los equipos.

```mermaid
flowchart LR
    subgraph W["Equipo principal · Windows"]
        EXE["PanelEquipos.exe<br/>C# · WinForms<br/>icono · tira · ficha"]
        PSL["recursos.ps1<br/>PowerShell"]
        TS["tailscale.exe"]
    end

    subgraph U["Equipo principal · Ubuntu (WSL)"]
        REC["recolector.sh"]
        CUL["cuota.sh"]
        SL["statusline-command.sh<br/>la ejecuta Claude Code"]
        ACC["accion.sh<br/>a petición"]
        DATA[("~/.claude · ~/.codex")]
    end

    subgraph R["Otros equipos (SSH)"]
        PSR["recursos.ps1<br/>en su Windows"]
        CUR["cuota.sh<br/>en su Ubuntu, si está encendido"]
    end

    EXE -- "cada 60 s · wsl.exe" --> REC
    REC -- "un único JSON" --> EXE
    REC --> TS
    REC --> PSL
    REC --> CUL --> DATA
    SL -- "cuota en vivo" --> DATA
    REC -- "SSH · stdin" --> PSR
    REC -- "SSH · wsl.exe bash -s" --> CUR
    EXE -. "clic derecho · wsl.exe" .-> ACC
    ACC -. "SSH · stdin" .-> PSR
```

| Pieza | Lenguaje | Dónde corre | Por qué ahí |
|---|---|---|---|
| `app/` → `PanelEquipos.exe` | C# (.NET 8, WinForms) | Windows del equipo principal | El icono, la tira y la ficha son ventanas de Windows. |
| `recolector.sh` | Bash | Ubuntu del equipo principal | Allí están las claves y los alias SSH. Lanza todas las sondas en paralelo y fusiona las cuotas por cuenta. |
| `recursos.ps1` | PowerShell | Windows de cada equipo | CPU, RAM, GPU, disco, E/S, red, temperaturas y nodo de salida se leen desde Windows. |
| `recursos-linux.py` | Python | Equipos con Linux nativo | Lo mismo que `recursos.ps1`, leído de `/proc` y `/sys` sin privilegios. |
| `colgados.ps1` | PowerShell | Windows de cada equipo | Filtro común de PowerShell colgados: la sonda lo usa para contarlos y `accion.sh` para cerrarlos, así los dos ven los mismos procesos. |
| `procesos.sh` · `procesos.ps1` · `procesos-linux.py` | Bash · PowerShell · Python | A petición en Windows, WSL2 o Linux | Sonda bajo demanda y de solo lectura para el inspector de procesos (CPU, RAM, VRAM, GPU, E/S y conexiones TCP establecidas). No se ejecuta en el ciclo de 60 s ni despierta distros WSL paradas. |
| `accion.sh` | Bash | Ubuntu del equipo principal | Acciones que se piden desde la ficha (hoy, `accion.sh cerrar-colgados <equipo> <máximo> <acceso>`). Usa la misma vía que la sonda: SSH o, en el equipo local, el PowerShell de Windows. |
| `cuota.sh` | Bash | Ubuntu de cada equipo | Claude Code y Codex guardan cuentas, cuotas y sesiones en `~/.claude` y `~/.codex`. |
| `statusline/statusline-command.sh` | Bash | Ubuntu, dentro de Claude Code | Status line minimalista. Además de pintarse, guarda la cuota en vivo para el panel. |

## Requisitos

**Equipo principal** (donde se ve el panel):
- Windows 10 u 11 con WSL2 y una distribución (por defecto `Ubuntu`; se cambia en Preferencias › Avisos) con `jq` instalado.
- Claude Code o Codex instalados en ese Ubuntu.
- Opcional: Tailscale para Windows.
- Para compilar: el SDK de .NET 8 dentro de WSL. Para ejecutar no hace falta .NET.

**Otros equipos** (opcional, para ver sus recursos y cuotas):
- Servidor OpenSSH de Windows, accesible con clave (sin contraseña) por Tailscale o por la red local.
- Un alias en `~/.ssh/config` del Ubuntu del equipo principal.
- Para las cuotas: WSL (por defecto `Ubuntu`, o la distro del campo `distro`) con `jq`, y Claude Code o Codex en ella.
- Para la GPU: `nvidia-smi` (con otras GPU se usan los contadores de Windows, más lentos).
- Con Linux nativo, en lugar de Windows y WSL: servidor SSH, `python3` y `jq`.

Los equipos sin SSH (un móvil, por ejemplo) solo tienen sentido con Tailscale: muestran su estado en el tailnet.

## Instalación

```bash
# 0. Instalar el SDK de .NET 8 en WSL si no está instalado
curl -fsSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 8.0

# 1. Clonar en la ruta donde lo busca el .exe (es fija)
git clone git@github.com:hugo-lorenzo-mato/agent-fleet-monitor.git ~/.local/share/panel-equipos
# (o por HTTPS: git clone https://github.com/hugo-lorenzo-mato/agent-fleet-monitor.git ~/.local/share/panel-equipos)
cd ~/.local/share/panel-equipos

# 2. Declarar los equipos (ver Configuración)
cp equipos.example.json equipos.json && nano equipos.json

# 3. Comprobar que el recolector lee todos los equipos
bash recolector.sh | jq '.equipos[] | {nombre, acceso, online: .tailscale.online}'

# 4. Compilar e instalar
cd app && ~/.dotnet/dotnet publish -c Release -o out
mkdir -p "/mnt/c/Users/<usuario-windows>/AppData/Local/PanelEquipos"
cp out/PanelEquipos.exe "/mnt/c/Users/<usuario-windows>/AppData/Local/PanelEquipos/"
```

Después, abre `%LOCALAPPDATA%\PanelEquipos\PanelEquipos.exe` (también puedes lanzarlo desde WSL con `powershell.exe -NoProfile -NonInteractive -Command 'Start-Process "$env:LOCALAPPDATA\PanelEquipos\PanelEquipos.exe"' < /dev/null`, o crear un acceso directo en el menú Inicio llamado **Agent Fleet Monitor**; el icono `app/agent-fleet-monitor.ico` queda embebido en el `.exe`) y activa «Iniciar con Windows» en su menú.

**Status line de Claude Code** (opcional, en cada equipo; hace que la cuota de Claude llegue en vivo):

```bash
cp statusline/statusline-command.sh ~/.claude/statusline-command.sh
# en ~/.claude/settings.json:
#   "statusLine": { "type": "command", "command": "bash ~/.claude/statusline-command.sh" }
```

## Configuración

`equipos.json` (no se versiona) enumera los equipos en el orden en que se muestran:

```json
[
  { "nombre": "Portátil",  "tailscale": "portatil",  "ssh": "local" },
  { "nombre": "Sobremesa", "tailscale": "sobremesa", "ssh": "sobremesa" },
  { "nombre": "Móvil",     "tailscale": "movil",     "ssh": null }
]
```

| Campo | Significado |
|---|---|
| `nombre` | Nombre visible en el panel. |
| `tailscale` | `HostName` del equipo en Tailscale o primera parte de su nombre DNS (`tailscale status`). Sin Tailscale se ignora. |
| `ssh` | `"local"` para el equipo principal, un alias de `~/.ssh/config` para los demás (sesión OpenSSH estándar en Windows, sin `RemoteCommand` ni `RequestTTY force`) o `null` si no hay acceso. |
| `distro` | Opcional. Distribución de WSL de ese equipo donde corre `cuota.sh` (por defecto `Ubuntu`). Si no está en marcha, la sonda usa la primera en marcha cuyo nombre empiece igual (por ejemplo `Ubuntu-Recuperado`). |
| `midiendo` | Opcional. Patrón de `pgrep -f` que se busca en el Ubuntu de ese equipo. Mientras case con algún proceso, la tira y la ficha muestran «midiendo» en ese equipo. Sin patrón no se muestra nada. |
| `pendientes` | Opcional. Ruta (admite `~/`) de un Markdown en el Ubuntu de ese equipo con los pendientes de una misión. También vale `{"archivo": "<ruta>"}`. |
| `temp_zona` | Opcional. Zona térmica ACPI de Windows (por ejemplo `THRM`) que se ha comprobado a mano como temperatura del procesador de ese equipo. Solo se usa si no hay sensor del fabricante. Ver [Temperaturas](#temperaturas). |
| `sistema` | Opcional. `"linux"` si el equipo remoto es Linux nativo: se lee por SSH sin PowerShell ni WSL. Por defecto, `"windows"`. |

Ejemplo con los dos campos opcionales nuevos:

```json
{ "nombre": "Sobremesa", "tailscale": "sobremesa", "ssh": "sobremesa",
  "midiendo": "python3 .*benchmark", "pendientes": "~/proyecto/PENDIENTES.md" }
```

`equipos.json` también puede ser un objeto con la lista en `equipos` y los pendientes a nivel superior, indicando en qué equipo está el fichero:

```json
{
  "equipos": [ { "nombre": "Sobremesa", "tailscale": "sobremesa", "ssh": "sobremesa" } ],
  "pendientes": { "equipo": "Sobremesa", "archivo": "~/proyecto/PENDIENTES.md" }
}
```

**Pendientes de la misión.** Cada sección `## N. Título` del fichero es un pendiente salvo que su título lleve «(Hecho», «(Retirado», «(Cerrado», «(Resuelto» o «(Respondido» (sin distinguir mayúsculas), que el título empiece por esas palabras en mayúsculas («RESUELTO el 13-12 …») o que su primer párrafo empiece por `**RESPONDIDO` o `**RESUELTO`. Los pendientes salen en la pestaña Avisos como Info «§N Título» y, al pie de la ficha, su recuento.

**Sin Tailscale** (solo red local) el recolector sondea igualmente por SSH: un equipo cuenta como conectado si responde. Con Tailscale, uno que figura desconectado no se sondea y se muestran sus últimos datos.

Las preferencias se cambian en **Preferencias…** (menú de la bandeja) y se guardan de forma atómica en `%LOCALAPPDATA%\PanelEquipos\ajustes.json` (esquema v2; un fichero v1 se migra solo y uno dañado se aparta como `ajustes.json.corrupto`). Ahí se guardan también los avisos silenciados. El historial de cuotas para la previsión va aparte, en `historial-cuotas.json` de la misma carpeta (acotado: una lectura cada 5 min y 400 por cuenta como mucho).

### Temperaturas

La casilla CPU muestra la temperatura del procesador («63° · 20 hilos») y la casilla Disco la del disco de `C:` («41° 376/934 GB libres»). Solo se muestran si la fuente es fiable; si no, la casilla no lleva temperatura (nunca un valor inventado). Es la del **chip**, no la de la carcasa: un procesador de portátil en reposo a 60–75 °C es normal aunque el equipo esté frío al tacto.

| Fuente | Dónde | Notas |
|---|---|---|
| Sensor «CPU Temperature» de la BIOS de HP (`root/HP/InstrumentedBIOS`) | Portátiles HP | No pide administrador. |
| Interfaz `ATKACPI` de ASUS (la de Armoury Crate; consulta DSTS de solo lectura) | Portátiles ASUS | ~90 ms por lectura. |
| Zona térmica ACPI indicada en `temp_zona` | Cualquier equipo, marcándolo a mano | Muchas placas exponen zonas con valores fijos (27,9 o 29,9 °C) que no miden nada: por eso no se usan sin marca. Para comprobar una zona, cárgale la CPU unos segundos y mira si sube y baja con ella. |
| SMART del disco físico de `C:` | Equipos con sonda elevada (SSH de un administrador) | Los volúmenes RAID de Intel devuelven 0 y no se muestran. |

Los sobremesa sin sensor accesible desde Windows no muestran la del procesador: haría falta un controlador de terceros, que el panel no instala. El aviso de CPU exige dos lecturas seguidas porque el procesador sube y baja en segundos; la casilla solo se colorea con el aviso activo.

### Máximos

Las casillas llevan el máximo del equipo cuando el sistema lo da; si no, no se inventa. Al pasar el ratón por una casilla salen el componente y el detalle.

| Dato | Máximo | Qué significa |
|---|---|---|
| Red | `máx 119M` (1 Gbps) | Velocidad del enlace, en bytes por segundo. Con Wi-Fi es la negociada en ese momento: varía con la señal y en la práctica se alcanza bastante menos. |
| Disco | `490/934 GB libres` | Espacio total. |
| E/S | 100 % | Es el tiempo que el disco está ocupado, no la velocidad. El tooltip añade el límite de la **conexión** (p. ej. «PCIe 4.0 x4 · hasta 7,9 GB/s»); lo que rinde el disco depende del modelo y es menor. |
| GPU | Tooltip | Grados que faltan para su temperatura máxima de trabajo y vatios sobre el tope de la tarjeta (solo NVIDIA; algunas de portátil no dan el tope). |

Sin máximo: la temperatura del procesador (no hay forma fiable de leer el límite de cada modelo; avisa según los umbrales) y la conexión de un volumen RAID de Intel, que oculta sus discos.

**Reglas de avisos por defecto** (todas configurables):

| Causa | Atención | Crítico |
|---|---|---|
| Cuota fresca | ≥ 85 % | ≥ 95 % |
| Cuota de hace > 1 h con reinicio pendiente | ≥ 85 % («puede seguir alta · hace X min»); por debajo, Info | — |
| RAM / VRAM | ≥ 85 % | ≥ 95 % |
| CPU, GPU, E/S de disco | ≥ 85 % en 2 lecturas seguidas | — |
| Temperatura de GPU | ≥ 80 °C | ≥ 87 °C |
| Temperatura de CPU | ≥ 90 °C en 2 lecturas seguidas | ≥ 97 °C |
| Temperatura del disco | ≥ 60 °C | ≥ 70 °C |
| Disco | < 20 % libre | < 10 % libre o < 15 GB |
| PowerShell colgados (sesión 0, > 10 min, sin padre) | ≥ 20 | ≥ 100 |
| Equipo desconectado, Ubuntu apagado, datos viejos | Info (opcionalmente Atención) | — |
| Sesión de Claude o Codex en espera y sin actividad > 24 h | Info | — |
| Pendiente de la misión, fichero de pendientes no encontrado | Info | — |

Un aviso silenciado (1 h, 8 h o 24 h) no cuenta en la barra, la tira, la insignia, el icono ni los globos hasta que vence.

## Uso

| Acción | Resultado |
|---|---|
| Pasar el ratón por el icono o la tira | Abre la ficha de detalle. |
| Clic en el icono o la tira | Deja la ficha fija; se cierra con la ✕. |
| Arrastrar la tira o la ficha fija | La mueve; la posición se recuerda. |
| Clic derecho | Menú: Actualizar ahora · Ficha fija en pantalla · Resumen en la barra de Windows · Tira flotante movible · Preferencias… · Iniciar con Windows · Salir. |
| Clic derecho sobre un equipo de la ficha | Ver procesos… · Cerrar N PowerShell colgados… (solo Windows, pide confirmación) · Copiar «ssh &lt;alias&gt;» · Copiar el comando para engancharse a tmux (en Windows usa `wsl.exe -d <distro> tmux attach`; en Linux nativo `ssh -t <alias> tmux attach`). |
| Clic en el nombre o en una casilla (`CPU`, `RAM`, `GPU`, `E/S`, `RED`) | El nombre abre la vista de detalle del equipo; las casillas abren el **Inspector de procesos** ya ordenado por esa métrica (`DISCO` no abre procesos). |
| Clic derecho sobre un aviso, o «silenciar» en su fila | Silenciar 1 h · 8 h · 24 h, o quitar el silencio. |
| Esc / F5 | En la vista de un equipo, `Esc` vuelve a la pestaña anterior; en ficha fija cierra la ficha; `F5` actualiza ahora. La rueda, las flechas, RePág/AvPág, Inicio y Fin desplazan el contenido. |

**Cómo se leen las cifras**

- Los porcentajes son siempre lo **consumido**. Colores: verde < 50 %, amarillo 50–69 %, naranja 70–84 % y rojo ≥ 85 %.
- `~90 %` atenuado: dato de hace más de 1 h, porque ese equipo no ha usado Claude desde entonces.
- `×2` son dos sesiones abiertas: en blanco si alguna está trabajando, en gris si todas esperan. `+3` son tres subagentes trabajando ahora.
- Sistema: `OK`, o el aviso de recursos más grave (por ejemplo, `RAM 90 %`).
- `⚠ hace X min` en la cabecera, la barra y la tira: los datos del monitor llevan más de 4 min sin actualizarse.
- `↺`: la ventana de esa cuota ya se ha reiniciado desde la última lectura.
- «1 olvidada · 2 d» junto a las sesiones: una sesión en espera y sin actividad desde hace 2 días.
- «a este ritmo, se agota jue 18:00» junto al reinicio: al ritmo de las últimas 24 h de lecturas, la semanal llega al 100 % antes de reiniciarse. No sale si no se agota antes o si hay pocos datos (menos de 4 lecturas en 3 h).
- `CPU 23%` y debajo `20 hilos`: el porcentaje es sobre el total de hilos (procesadores lógicos) del equipo. El modelo va en pequeño en la cabecera de la tarjeta, si cabe entero; al pasar el ratón por la casilla salen el nombre completo, los núcleos y los hilos.
- `DISCO 47%` y debajo `490/934 GB libres`: porcentaje usado y, debajo, espacio libre sobre el total (convención binaria 1024 para GB y TB, coherente con Windows y Linux). En casillas estrechas el total se abrevia (`142/446G libres`) o queda solo en el tooltip.
- `E/S 5%` y debajo `L 307K E 2,4M`: porcentaje de tiempo ocupado del disco físico del sistema (`C:` o `/`; si solo hay contador agregado, el tooltip lo indica como global) y tasas de **L**ectura y **E**scritura.
- `RED ↓138K` y debajo `↑74K · máx 80M`: bajada, subida y máximo del enlace, todo en bytes por segundo (ver [Máximos](#máximos)).
- La línea fina al pie de cada tarjeta de métricas (CPU, RAM, GPU, disco, E/S y red) son sus últimas 2 h (se corta si hubo huecos sin lectura). Los porcentajes van en escala 0–100 coloreados según tus umbrales; GPU añade encima una microbarra de VRAM; RED dibuja bajada (azul) y subida (violeta) sobre la misma escala.
- En el **Inspector de procesos**: en Windows la RAM usa `WorkingSetPrivate` (si falla, `WorkingSetSize` indicado en el pie), VRAM y GPU salen de contadores WDDM (`GPUProcessMemory`/`GPUEngine`), la E/S es la **E/S total del proceso** (ficheros, red y dispositivos) y TCP cuenta conexiones establecidas (no caudal). En Linux y WSL2 se leen `/proc/<pid>/stat`, `status`, `io` (sin privilegios solo para procesos propios), `nvidia-smi` / DRM `fdinfo` y `ss`. La memoria de `vmmemWSL` en Windows incluye caché y kernel de WSL2 y se inspecciona aparte en la pestaña WSL2 sin mezclar totales.
- «midiendo»: en ese equipo hay un proceso que casa con su patrón `midiendo`.
- Los equipos desconectados no salen en la tira; en la ficha aparecen como «Desconectado · visto hace X» (con Tailscale) o «No responde» (sin él).

## De dónde sale cada dato

| Dato | Fuente |
|---|---|
| Cuota de Claude en vivo | La status line la guarda en `~/.cache/claude-cuota.json` en cada respuesta. |
| Cuota de Claude de respaldo | `cachedUsageUtilization` en `~/.claude.json`, que Claude Code actualiza; solo se lee. |
| Sesiones de Claude | `~/.claude/sessions/<pid>.json`, validadas contra `/proc` para descartar procesos muertos. |
| Subagentes de Claude | `~/.claude/projects/*/<sesión>/subagents/`: trabajando = sin terminar y con actividad en los últimos 30 min. |
| Cuenta y cuota de Codex | El correo y el plan de `~/.codex/auth.json` (sin copiar el token) y `rate_limits` del último `rollout-*.jsonl`. |
| Sesiones y subagentes de Codex | Procesos `codex` mediante `/proc/<pid>/comm` y `cmdline` delimitado por NUL (excluye `app-server` y `codex-linux-sandbox` de sesiones, pero registra procesos totales y workers `exec`); trabajando = descriptores de rollout abiertos en `/proc/<pid>/fd` cuyo último turno empezó y no ha terminado. |
| Sesiones de Antigravity (AGY) | Procesos `agy` mediante `/proc/<pid>/fd` (`presence/*.lock` y `conversations/*.db*`) cruzados en solo lectura con `~/.gemini/antigravity-cli/conversation_summaries.db` (no lee títulos ni contenido de conversaciones y no crea ficheros `-wal`/`-shm`). |
| Recursos | Contadores CIM de Windows (independientes del idioma) y `nvidia-smi`. En Linux nativo, `/proc` y `/sys`. |
| Máximo de red | Velocidad del enlace: `Win32_PerfFormattedData_Tcpip_NetworkInterface` en Windows y `/sys/class/net` en Linux nativo (solo por cable). |
| Modelo y conexión del disco | `MSFT_Disk` y las propiedades PCIe de su controladora en Windows; `/sys/block` en Linux nativo, hasta los discos físicos si hay RAID por software o LVM. |
| Límites de la GPU | `nvidia-smi`: grados que faltan para la temperatura máxima de trabajo y tope de vatios de la tarjeta. |
| Modelo, núcleos e hilos de CPU | `Win32_Processor` en Windows y `/proc/cpuinfo` en Linux nativo. Son los del equipo, no los que `.wslconfig` asigne a WSL. |
| Temperaturas | CPU: sensor de la BIOS de HP, interfaz ATKACPI de ASUS o la zona ACPI de `temp_zona`. Disco: SMART del disco de `C:`. |
| Red | `tailscale.exe status --json`, si está instalado. Sin él, un equipo cuenta como conectado si ha respondido en esta lectura. |
| Sesiones olvidadas | Claude: sesión viva que no está `busy`; su última actividad es lo más reciente entre el arranque del proceso, `statusUpdatedAt` y la última escritura de su transcripción. Codex: procesos interactivos (ni `exec` ni `app-server`), cada uno con los rollouts interactivos de su carpeta creados después de arrancar; ante la duda no se marca. |
| Previsión de la cuota | `historial-cuotas.json`: lecturas de la semanal de cada cuenta; pendiente por mínimos cuadrados de las últimas 24 h. |
| Mini-gráficas | Lecturas de las 2 últimas horas, en memoria (se pierden al cerrar la aplicación). |
| Midiendo | `pgrep -f "<patrón>"` en el Ubuntu del equipo; solo con una lectura actual. |
| Pendientes de la misión | `cuota.sh` lee el Markdown del campo `pendientes` en el Ubuntu de su equipo (títulos y comienzo del primer párrafo). |
| Sesiones de tmux | `tmux list-sessions` en el Ubuntu del equipo. |

## Estructura del repositorio

```text
agent-fleet-monitor/
├── README.md · README.es.md     documentación (inglés · español)
├── LICENSE                      MIT
├── equipos.example.json         plantilla de equipos.json (el real no se versiona)
├── recolector.sh                orquesta las sondas y devuelve un único JSON
├── cuota.sh                     sonda de Ubuntu: cuentas, cuotas (5 h y 7 d), sesiones y subagentes
├── recursos.ps1                 sonda de Windows: recursos, GPU, temperaturas, red y nodo de salida
├── recursos-linux.py            sonda de Linux nativo: lo mismo, desde /proc y /sys
├── procesos.sh                  orquestador bajo demanda del inspector de procesos (solo lectura)
├── procesos.ps1                 sonda de procesos de Windows (Win32_Process + WDDM GPU + TCP)
├── procesos-linux.py            sonda de procesos de Linux nativo y WSL2 (/proc + nvidia-smi/fdinfo + ss)
├── colgados.ps1                 filtro común de PowerShell colgados (sonda y accion.sh)
├── accion.sh                    acciones desde la ficha: cerrar PowerShell colgados
├── consulta.py                  resumen opcional en terminal (`python3 consulta.py`)
├── obsidian.sh                  copia el código a una bóveda de Obsidian (opcional)
├── statusline/
│   └── statusline-command.sh    status line de Claude Code
├── docs/
│   ├── icon.png                 icono de la aplicación
│   └── capturas/                imágenes del README (anonimizadas)
├── tests/                       pruebas de las sondas y de accion.sh con ssh/powershell/tailscale simulados
└── app/                         PanelEquipos.exe (.NET 8, WinForms)
    ├── agent-fleet-monitor.ico  icono embebido de la aplicación Windows
    ├── Program.cs               instancia única y modos de captura
    ├── Formato.cs               colores, fuentes y textos de la interfaz
    ├── Capturas.cs              genera docs/capturas anonimizadas
    ├── Revision.cs              --revision: todas las variantes de diseño a la escala real
    ├── PanelEquipos.Core/       net8.0 sin Windows: Modelo, Reloj, Umbrales, Analisis, Avisos, Preferencias, Procesos
    ├── PanelEquipos.Core.Tests/ pruebas xUnit del núcleo
    ├── Render/                  Lienzo, estilos de barra/tira (Cápsulas, Tabla clásica, Tabla compacta, Mínimo) y FichaRender
    ├── Ventanas/                Flotante (base), Resumen (barra y tira), Ficha, InspectorProcesosForm, TemaOscuro y PreferenciasForm
    └── Bandeja/                 orquestador, menú, cliente del recolector, cliente de procesos, icono y globos
```

## Desarrollo

```bash
# Compilar (desde WSL; genera un único .exe autocontenido win-x64)
~/.dotnet/dotnet publish app/PanelEquipos.csproj -c Release -o app/out

# Pruebas
bash -n cuota.sh recolector.sh accion.sh obsidian.sh && python3 -m py_compile consulta.py recursos-linux.py
python3 -m unittest discover -s tests -v
~/.dotnet/dotnet test app/PanelEquipos.Core.Tests

# Revisar el diseño sin tocar la aplicación en marcha
bash recolector.sh > estado.json
PanelEquipos.exe --captura estado.json ficha.png resumen.png 1.25 3440 1392   # zoom y pantalla

# Todas las variantes (barra, tira y ficha en cada estilo, disposición, tamaño y pestaña)
# con la escala real de la pantalla y tus ajustes. Sin anonimizar: solo para uso local.
PanelEquipos.exe --revision estado.json carpeta

# Regenerar las capturas del README (anonimizadas)
PanelEquipos.exe --capturas estado.json docs/capturas
```

Para reemplazar el `.exe` instalado hay que cerrarlo antes; Windows tarda unos segundos en liberar el fichero.

## Seguridad y privacidad

- **Sin credenciales.** Las sondas leen el correo, el plan y la cuota; nunca copian, imprimen ni guardan tokens. Solo se leen `~/.claude.json` y `~/.codex/auth.json`.
- **Sin datos de tu red en el repositorio.** `equipos.json` y la ruta de Obsidian (`.obsidian-dir`) son locales y están en `.gitignore`, junto con claves, `.env`, `auth.json` y los JSON de estado.
- **Capturas anonimizadas.** `--capturas` sustituye equipos, correos, nodo de salida y relé antes de dibujar, y además tapa los correos.
- **Solo lectura, salvo una acción explícita.** El panel no cambia nada en los equipos que consulta. La única excepción es «Cerrar PowerShell colgados» en el menú de un equipo: pide confirmación y cierra como mucho los N confirmados, empezando por los más antiguos. Solo toca procesos que casan con el filtro de `colgados.ps1` y además llevan la línea de órdenes de la sonda (`-NoProfile -NonInteractive -EncodedCommand`) con un `cmd.exe` padre coherente: cada `powershell.exe` elegido, sus `conhost.exe` y su `cmd.exe` solo si no tiene otros hijos. Si el acceso del equipo en `equipos.json` ha cambiado desde la lectura, no hace nada. Cada proceso se abre por su identificador, se comprueba con ese mismo handle que sigue siendo el mismo (nombre y hora de arranque) y se cierra con él. SSH con `BatchMode`, sin contraseñas ni preguntas.
- **Pendientes y patrones en local.** La ruta de `pendientes` y el patrón de `midiendo` viven en `equipos.json`; las capturas sustituyen los títulos de la misión por textos genéricos.

Antes de cada `push`:

```bash
git diff --cached | grep -n -E 'gh[pousr]_|github_pat_|sk-|eyJ[A-Za-z0-9_-]{15,}\.|PRIVATE KEY|tskey-' || echo limpio
```

## Solución de problemas

| Síntoma | Causa y solución |
|---|---|
| Un equipo sale «No responde» o «conectado» sin datos | No hay SSH (`ssh: null`) o falla. Prueba `ssh <alias> hostname` desde el Ubuntu del equipo principal. |
| «Ubuntu apagado» y cuotas atenuadas | El WSL de ese equipo está parado. El panel nunca lo arranca a distancia; se muestran los últimos datos. |
| La cuota de Claude se queda vieja | Ese equipo no ha usado Claude desde hace más de 1 h, o no tiene instalada la status line. |
| La GPU tarda o no aparece | Sin `nvidia-smi` se usan los contadores de Windows, que tardan ~10 s. |
| Un equipo no muestra la temperatura de CPU o de disco | No tiene una fuente fiable: ver [Temperaturas](#temperaturas). La del disco pide administrador, así que en el equipo principal (sonda sin elevar) no sale. |
| No arranca una segunda copia | Es intencionado: solo puede haber una instancia. |
| La distro no se llama `Ubuntu` | Cámbiala en Preferencias › Avisos (equipo principal) y en el campo `distro` de `equipos.json` (otros equipos). |
| «midiendo» no aparece | El patrón se busca con `pgrep -f` en el Ubuntu de ese equipo, no en su Windows, y solo cuenta con una lectura actual (Ubuntu en marcha). |
| «Cerrar colgados» deja procesos sin cerrar | El globo dice cuántos no se pudieron cerrar. En los demás equipos la sesión SSH de un administrador es elevada; en el equipo principal el PowerShell que se lanza desde WSL no lo es: ciérralos desde un PowerShell como administrador. |
| No sale la previsión de la cuota | Hacen falta al menos 4 lecturas en 3 h desde el último reinicio, con la aplicación abierta; el historial vive en `historial-cuotas.json`. |

## Licencia

[MIT](LICENSE). Puedes usarlo, modificarlo y redistribuirlo, también con fines comerciales, siempre que conserves el aviso de copyright. Se ofrece sin garantía.
