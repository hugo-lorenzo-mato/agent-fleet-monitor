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

**Requisito imprescindible:** Windows 10 u 11 con WSL2, y Claude Code o Codex usados **dentro de Ubuntu (WSL)**. Las sondas leen `~/.claude` y `~/.codex` de ese Ubuntu. Si usas los agentes en Windows nativo, macOS o Linux, el panel no encontrará sus datos.

| Tu situación | ¿Aplica? | Qué obtienes |
|---|---|---|
| Un solo equipo, sin Tailscale | Sí, con alcance reducido | Cuota de Claude y Codex siempre visible, sesiones y subagentes trabajando, recursos y avisos al 85 %. Útil si trabajas con varias sesiones o agentes a la vez. |
| Varios equipos Windows en la misma red local, con SSH | Sí | Lo anterior para cada equipo, en una sola vista. Si uno no responde, sale «No responde», pero no se distingue si está apagado o si falla el SSH. |
| Varios equipos en un tailnet de Tailscale | **El caso para el que está pensado** | Además: conectado o desconectado y desde cuándo, conexión directa o por relé, nodo de salida y acceso por SSH desde cualquier red sin abrir puertos. |
| Equipos sin SSH en el tailnet (móvil, tableta) | Solo estado | Si están conectados y cómo. |
| Equipos remotos con Linux o macOS | No | Las sondas remotas necesitan Windows (PowerShell) con WSL. |
| Claude Code o Codex fuera de WSL | No | Sus datos no están donde los busca `cuota.sh`. |

**Qué añade Tailscale:** saber si un equipo está encendido aunque no responda, cuándo se vio por última vez, cómo está conectado y por qué nodo de salida sale. Sin Tailscale, el panel muestra lo que responde por SSH y nada más.

## Funciones

| | |
|---|---|
| **Cuotas por equipo** | Ventana de 5 h, semanal y límites por modelo de Claude; semanal de Codex. Las cuentas compartidas entre equipos se fusionan y se indica «también en X». |
| **Sesiones y subagentes** | `×N` sesiones abiertas (en blanco si alguna trabaja) y `+N` subagentes trabajando. Un subagente en espera no cuenta. |
| **Recursos** | CPU, RAM, GPU (uso, VRAM y temperatura), disco (por espacio **libre**), E/S y red. Avisa solo con motivo: RAM/VRAM ≥ 85 %, carga sostenida ≥ 85 % en dos lecturas seguidas, GPU ≥ 80 °C, disco con < 20 % libre, 20 o más PowerShell colgados por sondas cortadas. |
| **Tailscale (opcional)** | Conectado o no, conexión directa o por relé, nodo de salida y última vez visto. |
| **Siempre a mano** | Icono con la cuota fresca más alta, resumen integrado dentro de la barra de Windows 11 (Cápsulas, Tabla compacta o Mínimo; escala con el DPI y se oculta en pantalla completa), tira flotante movible (Tabla clásica v1 o Cápsulas) y ficha con pestañas que abre en **Con agentes** por defecto. |
| **Avisos** | Una sola fuente de verdad para la barra, la tira, la ficha (pestaña **Avisos** con «N avisos · M equipos», una fila por causa) el icono y los globos. Severidades Info · Atención · Crítico; los umbrales se configuran. |
| **Preferencias…** | Ventana nativa con pestañas Barra · Tira flotante · Ficha · Contenido · Avisos y vista previa en vivo con los mismos renderizadores de la aplicación. |
| **Discreto** | No roba el foco, no aparece en Alt+Tab y nunca tapa los menús del sistema. |
| **Se adapta** | Hasta cuatro tamaños por superficie; columnas Auto/1/2/3, desplazamiento con la rueda o el teclado y ancho máximo de la barra con «+N equipos». |

## Capturas

> Generadas por la propia aplicación con datos reales **anonimizados**: equipos, correos, nodo de salida y relé son ficticios. La interfaz está en español.

**Cápsulas en la barra**: una cápsula por cada equipo con agentes dentro de los 48 px de la barra de tareas de Windows 11 (más cápsula de alerta si algún otro equipo supera el 70 % de recursos).

<img src="docs/capturas/01-tira-resumen.png" alt="Tira de resumen" width="560">

**Icono de la bandeja**: la cuota más alta de todos los equipos, en el color de su tramo.

<img src="docs/capturas/02-icono-bandeja.png" alt="Estados del icono" width="560">

**Ficha de detalle** (tamaño «Grande», el predeterminado):

<img src="docs/capturas/04-ficha-grande.png" alt="Ficha de detalle" width="680">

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
```

| Pieza | Lenguaje | Dónde corre | Por qué ahí |
|---|---|---|---|
| `app/` → `PanelEquipos.exe` | C# (.NET 8, WinForms) | Windows del equipo principal | El icono, la tira y la ficha son ventanas de Windows. |
| `recolector.sh` | Bash | Ubuntu del equipo principal | Allí están las claves y los alias SSH. Lanza todas las sondas en paralelo y fusiona las cuotas por cuenta. |
| `recursos.ps1` | PowerShell | Windows de cada equipo | CPU, RAM, GPU, disco, E/S, red y nodo de salida se leen desde Windows. |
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

Los equipos sin SSH (un móvil, por ejemplo) solo tienen sentido con Tailscale: muestran su estado en el tailnet.

## Instalación

```bash
# 1. Clonar en la ruta donde lo busca el .exe (es fija)
git clone git@github.com:<usuario>/agent-fleet-monitor.git ~/.local/share/panel-equipos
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

Después, abre `%LOCALAPPDATA%\PanelEquipos\PanelEquipos.exe` (puedes crear un acceso directo en el menú Inicio llamado **Agent Fleet Monitor**; el icono `app/agent-fleet-monitor.ico` queda embebido en el `.exe`) y activa «Iniciar con Windows» en su menú.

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
| `ssh` | `"local"` para el equipo principal, un alias de `~/.ssh/config` para los demás o `null` si no hay acceso. |
| `distro` | Opcional. Distribución de WSL de ese equipo donde corre `cuota.sh` (por defecto `Ubuntu`). Si no está en marcha, la sonda usa la primera en marcha cuyo nombre empiece igual (por ejemplo `Ubuntu-Recuperado`). |

**Sin Tailscale** (solo red local) el recolector sondea igualmente por SSH: un equipo cuenta como conectado si responde. Con Tailscale, uno que figura desconectado no se sondea y se muestran sus últimos datos.

Las preferencias se cambian en **Preferencias…** (menú de la bandeja) y se guardan de forma atómica en `%LOCALAPPDATA%\PanelEquipos\ajustes.json` (esquema v2; un fichero v1 se migra solo y uno dañado se aparta como `ajustes.json.corrupto`).

**Reglas de avisos por defecto** (todas configurables):

| Causa | Atención | Crítico |
|---|---|---|
| Cuota fresca | ≥ 85 % | ≥ 95 % |
| Cuota de hace > 1 h con reinicio pendiente | ≥ 85 % («puede seguir alta · hace X min»); por debajo, Info | — |
| RAM / VRAM | ≥ 85 % | ≥ 95 % |
| CPU, GPU, E/S de disco | ≥ 85 % en 2 lecturas seguidas | — |
| Temperatura de GPU | ≥ 80 °C | ≥ 87 °C |
| Disco | < 20 % libre | < 10 % libre o < 15 GB |
| PowerShell colgados (sesión 0, > 10 min, sin padre) | ≥ 20 | ≥ 100 |
| Equipo desconectado, Ubuntu apagado, datos viejos | Info (opcionalmente Atención) | — |

## Uso

| Acción | Resultado |
|---|---|
| Pasar el ratón por el icono o la tira | Abre la ficha de detalle. |
| Clic en el icono o la tira | Deja la ficha fija; se cierra con la ✕. |
| Arrastrar la tira o la ficha fija | La mueve; la posición se recuerda. |
| Clic derecho | Menú: Actualizar ahora · Ficha fija en pantalla · Resumen en la barra de Windows · Tira flotante movible · Preferencias… · Iniciar con Windows · Salir. |
| Esc (ficha fija) | Cierra la ficha. La rueda, las flechas, RePág/AvPág, Inicio y Fin la desplazan. |

**Cómo se leen las cifras**

- Los porcentajes son siempre lo **consumido**. Colores: verde < 50 %, amarillo 50–69 %, naranja 70–84 % y rojo ≥ 85 %.
- `~90 %` atenuado: dato de hace más de 1 h, porque ese equipo no ha usado Claude desde entonces.
- `×2` son dos sesiones abiertas: en blanco si alguna está trabajando, en gris si todas esperan. `+3` son tres subagentes trabajando ahora.
- Sistema: `OK`, o el aviso de recursos más grave (por ejemplo, `RAM 90 %`).
- `⚠ hace X min` en la cabecera, la barra y la tira: los datos del monitor llevan más de 4 min sin actualizarse.
- `↺`: la ventana de esa cuota ya se ha reiniciado desde la última lectura.
- Los equipos desconectados no salen en la tira; en la ficha aparecen como «Desconectado · visto hace X» (con Tailscale) o «No responde» (sin él).

## De dónde sale cada dato

| Dato | Fuente |
|---|---|
| Cuota de Claude en vivo | La status line la guarda en `~/.cache/claude-cuota.json` en cada respuesta. |
| Cuota de Claude de respaldo | `cachedUsageUtilization` en `~/.claude.json`, que Claude Code actualiza; solo se lee. |
| Sesiones de Claude | `~/.claude/sessions/<pid>.json`, validadas contra `/proc` para descartar procesos muertos. |
| Subagentes de Claude | `~/.claude/projects/*/<sesión>/subagents/`: trabajando = sin terminar y con actividad en los últimos 30 min. |
| Cuenta y cuota de Codex | El correo y el plan de `~/.codex/auth.json` (sin copiar el token) y `rate_limits` del último `rollout-*.jsonl`. |
| Sesiones y subagentes de Codex | Procesos `codex`; trabajando = su último turno empezó y no ha terminado. |
| Recursos | Contadores CIM de Windows (independientes del idioma) y `nvidia-smi`. |
| Red | `tailscale.exe status --json`, si está instalado. Sin él, un equipo cuenta como conectado si ha respondido en esta lectura. |

## Estructura del repositorio

```text
agent-fleet-monitor/
├── README.md · README.es.md     documentación (inglés · español)
├── LICENSE                      MIT
├── equipos.example.json         plantilla de equipos.json (el real no se versiona)
├── recolector.sh                orquesta las sondas y devuelve un único JSON
├── cuota.sh                     sonda de Ubuntu: cuentas, cuotas (5 h y 7 d), sesiones y subagentes
├── recursos.ps1                 sonda de Windows: recursos, GPU, red y nodo de salida
├── consulta.py                  resumen opcional en terminal (`python3 consulta.py`)
├── obsidian.sh                  copia el código a una bóveda de Obsidian (opcional)
├── statusline/
│   └── statusline-command.sh    status line de Claude Code
├── docs/
│   ├── icon.png                 icono de la aplicación
│   └── capturas/                imágenes del README (anonimizadas)
├── tests/test_sondas.py         pruebas de las sondas con ssh/powershell/tailscale simulados
└── app/                         PanelEquipos.exe (.NET 8, WinForms)
    ├── agent-fleet-monitor.ico  icono embebido de la aplicación Windows
    ├── Program.cs               instancia única y modos de captura
    ├── Formato.cs               colores, fuentes y textos de la interfaz
    ├── Capturas.cs              genera docs/capturas anonimizadas
    ├── PanelEquipos.Core/       net8.0 sin Windows: Modelo, Reloj, Umbrales, Analisis, Avisos, Preferencias
    ├── PanelEquipos.Core.Tests/ pruebas xUnit del núcleo
    ├── Render/                  Lienzo, estilos de barra/tira (Cápsulas, Tabla clásica, Tabla compacta, Mínimo) y FichaRender
    ├── Ventanas/                Flotante (base), Resumen (barra y tira), Ficha y PreferenciasForm
    └── Bandeja/                 orquestador, menú, cliente del recolector, icono y globos
```

## Desarrollo

```bash
# Compilar (desde WSL; genera un único .exe autocontenido win-x64)
~/.dotnet/dotnet publish app/PanelEquipos.csproj -c Release -o app/out

# Pruebas
bash -n cuota.sh recolector.sh obsidian.sh && python3 -m py_compile consulta.py
python3 -m unittest discover -s tests -v
~/.dotnet/dotnet test app/PanelEquipos.Core.Tests

# Revisar el diseño sin tocar la aplicación en marcha
bash recolector.sh > estado.json
PanelEquipos.exe --captura estado.json ficha.png resumen.png 1.25 3440 1392   # zoom y pantalla

# Regenerar las capturas del README (anonimizadas)
PanelEquipos.exe --capturas estado.json docs/capturas
```

Para reemplazar el `.exe` instalado hay que cerrarlo antes; Windows tarda unos segundos en liberar el fichero.

## Seguridad y privacidad

- **Sin credenciales.** Las sondas leen el correo, el plan y la cuota; nunca copian, imprimen ni guardan tokens. Solo se leen `~/.claude.json` y `~/.codex/auth.json`.
- **Sin datos de tu red en el repositorio.** `equipos.json` y la ruta de Obsidian (`.obsidian-dir`) son locales y están en `.gitignore`, junto con claves, `.env`, `auth.json` y los JSON de estado.
- **Capturas anonimizadas.** `--capturas` sustituye equipos, correos, nodo de salida y relé antes de dibujar, y además tapa los correos.
- **Solo lectura.** El panel no cambia nada en los equipos que consulta. SSH con `BatchMode`, sin contraseñas ni preguntas.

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
| No arranca una segunda copia | Es intencionado: solo puede haber una instancia. |
| La distro no se llama `Ubuntu` | Cámbiala en Preferencias › Avisos (equipo principal) y en el campo `distro` de `equipos.json` (otros equipos). |

## Licencia

[MIT](LICENSE). Puedes usarlo, modificarlo y redistribuirlo, también con fines comerciales, siempre que conserves el aviso de copyright. Se ofrece sin garantía.
