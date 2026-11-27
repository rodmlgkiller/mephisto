# Mephisto — guía del proyecto para Claude

Piloto automático para **Limbus Company** (Steam, 1920×1080, interfaz en inglés). Programa de Windows aparte
(no toca archivos ni memoria del juego): mira la pantalla, reconoce plantillas/OCR y pulsa con `SendInput`.
El usuario configura **presets** (secuencias de pasos) en una interfaz oscura y los ejecuta con un botón,
F9, o un acceso directo del Escritorio (`Mephisto.exe --run "<preset>"`).

Pasos disponibles: Mirror Dungeon (MD8 "Mirror of Sisyphe", Canto X), Luxcavation de Hilo (Thread),
Luxcavation de EXP, reclamar recompensas pendientes de MD (con bonus semanal), misiones del Limbus Pass,
convertir Enkephalin en módulos, esperar N minutos.
Extras: tareas programadas (`Settings.Schedules`, abren Limbus por Steam y llegan al lobby solos), inicio con
Windows en la bandeja (`HKCU\...\Run` → `Mephisto.exe --tray`), conversión de Enkephalin antes de cada paso, y
"ejecutar un preset al abrir" (`Settings.RunOnOpen`: `StartupPrompt` con cuenta atrás → `StartRun(true, true, null)`,
como una tarea programada; con el inicio con Windows = el preset se hace al encender el PC).
- `Runner` solo llama a `ReachLobby` si Mephisto abrió el juego en esa ejecución (con el juego ya abierto puede estar en
  cualquier pantalla). `Bot.CheckPoint` no exige el juego con un frame fijo (`UseFrame`: pruebas/diagnóstico).
- Para recompilar con el Mephisto del usuario abierto: renombrar el exe en uso (`Mephisto.old.exe`, Windows lo permite)
  y compilar; el usuario usa la versión nueva al reiniciar Mephisto. `--uishot` no guarda ajustes (`snapshot`).

Basado en **Charge-Grinder** (github.com/Walpth/Charge-Grinder, GPLv3): plantillas `assets/ui/**` y la lógica
de la MD (mapa, eventos, regalos, cartas) están portadas de su Python. Por eso Mephisto es GPLv3 (LICENSE).
NO se usa su `bridge.dll` (input "humano"/anti-detección, binario cerrado): Mephisto usa `SendInput` normal.

## Compilar y probar

- `build.bat` → `Mephisto.exe` (GUI) y `tools\mcli.exe` (consola, mismo código) con el `csc.exe` de .NET Framework 4
  (C# 5: sin `$""`, `?.`, `nameof`, tuplas, `out var`…). OCR por WinRT referenciando `C:\Windows\System32\WinMetadata\*.winmd`
  + `System.Runtime(.WindowsRuntime).dll` (ver build.bat; no usar `AsTask`/`AsBuffer`: se espera con `IAsyncOperation.Status`
  y se crea el buffer con `CryptographicBuffer`).
- No se puede compilar mientras `tools\mcli.exe` o `Mephisto.exe` están abiertos.
- `tools\mcli.exe --test` → pruebas offline con capturas reales de `tests\*.png` (identificación de pantallas, selector
  de combates consecutivos, niveles de Thread, etapas de EXP, OCR de equipos). Deben pasar todas.
- Herramientas: `--cap [png]`, `--scan [--img f]`, `--find <plantilla> [región] [--rgb] [--method sqdiff] [--img f]`,
  `--ocr x y w h [--img f]`, `--identify <png>`, `--click x y`, `--key k`, `--seq "click x y; wait ms; key esc; cap f.png"`,
  `--battle <s> <dir>` (pulsa win rate y graba), `--watch <s> <ms> <dir>` (graba cambios), `--montage <dir> <out>`,
  `--crop in x y w h out` (crear plantillas), `--runpreset <nombre>` (ejecuta un preset con log en consola),
  `--ocr x y w h [--scale s] [--bin umbral]`, `--uishot <preset> <paso> <out.png> [scroll]` (renderiza la ventana fuera de
  pantalla sin quitar el foco al juego; NO pasar el preset como autoejecución: el constructor de MainForm lo ejecutaría).
- Con un bot en marcha no se puede recompilar su exe: compilar a `tools\mcli3.exe` para comprobar y lanzar pruebas en vivo
  con otra copia (`tools\mcli4.exe --runpreset ...`).

## Release para compartir

- Subir `Program.Version`, compilar (`build.bat`) y `powershell -ExecutionPolicy Bypass -File make_release.ps1` →
  `release\Mephisto-<versión>.zip`: Mephisto.exe, assets (sin `assets\custom`), LEEME.txt (CRLF), LICENSE y
  `codigo-fuente\` (src + build.bat + COMPILAR.txt; obligatorio por GPLv3). Nunca settings.json, presets, logs, debug
  ni tests (capturas con la cuenta del usuario). El LEEME.txt del proyecto es el que va en la release.
- En una carpeta nueva, el primer arranque crea los presets de ejemplo (`PresetStore.EnsureExamples`).
- "template not found" en casa de otra persona (2026-11-25) = `Mephisto.exe` sin su carpeta `assets` (abierto dentro del ZIP
  o copiado solo). Desde 0.2.2: `build.bat` incrusta la lista de plantillas (`tools\templates.lst`) y `Install.Problem`
  avisa al abrir (sin assets: avisa y sale; assets de otra versión o carpeta temporal: avisa y sigue). `--checkassets` lo
  comprueba, y `make_release.ps1` lo pasa sobre el ZIP ya hecho (y que no lleve nada privado). `make_release.ps1` debe
  seguir en ASCII (PowerShell 5.1 lo lee como ANSI sin BOM): los textos van en `LEEME.txt` y `COMPILAR.txt`.

## Arquitectura (src/)

| Archivo | Qué hace |
|---|---|
| `Program.cs` | `Main` (GUI, `--run`, mutex de instancia única) y `Cli` (herramientas de consola). |
| `MainForm.cs` | Interfaz: presets (izq.), secuencia de pasos (centro), editor del paso (der.), log, EJECUTAR/Pausa/Detener, F8/F9/F10, opciones, acceso directo. Autoguarda cada cambio. |
| `Theme.cs`, `Hud.cs` | Paleta/controles; HUD sobre el juego (click-through, sin foco, `WDA_EXCLUDEFROMCAPTURE`). |
| `Steps.cs` | `StepConfig` (todos los tipos de paso en una clase), `Preset`, `PresetStore` (presets\*.json), `Settings`, `Runner` (hilo del bot). |
| `Bot.cs` | Contexto del bot: capturas (caché 70 ms), `Find/Has/FindAll` con `Look`, OCR, clics/teclas, esperas, `ClickVerify`, pausa (F8, juego en segundo plano, ratón movido) y stop. |
| `Game.cs` | Pantallas (`Identify`), navegación (`GoToDrive/GoToLux`), popups, `SelectTeam` (OCR de la lista TEAMS), `SetConsecutive`, `FightWinrate`, `GuardPurchasePopup` (nunca gastar Lunacy), recompensas del pase. |
| `Lux.cs` | Thread y EXP con "Consecutive Battle ×N"; nivel/etapa elegido o el más alto (respaldo al más alto). |
| `MirrorDungeon.cs`, `MdMap.cs`, `Events.cs`, `MdData.cs` | MD: inicio (equipo, gracias, regalo inicial, búsqueda), bucle (packs por OCR, mapa, combates, eventos, regalos, cartas, tienda), final/derrota. `MdData.Recipes` = recetas de fusión de CG. |
| `GiftSearch.cs` | "E.G.O Gift Search" (MD8): pestañas, OCR del nombre en el panel "Selected E.G.O Gift", iconos aprendidos en `assets\custom\search\<pestaña>\search_<nombre>.png`. |
| `MdShop.cs` | Tienda: saldo (dígitos `cost0-9`), Skill 3 (`<sinner>_s3`), compra por palabra clave/nombre, fusiones SOLO de recetas elegidas. |
| `Enkephalin.cs` | Leer módulos y convertir Enkephalin (pestaña Modules, aviso "Insufficient Enkephalin"). |
| `Scheduling.cs`, `Controls.cs` | Inicio con Windows + diálogo de tareas programadas; `SinnerPicker`, `GiftPicker`, `RecipeList`. |
| `UiStyle.cs` | Estilo de interfaz del juego (Default/Dark): detectar, pasar a Default durante la ejecución y devolverlo. |
| `Install.cs` | Comprobación al abrir: carpeta `assets` completa y no estar en una carpeta temporal. |
| `Img.cs`, `Matcher.cs` | Imagen BGR, recortes, gris (pesos OpenCV), HSV, resize área/bilineal, warp; `matchTemplate` CCOEFF/SQDIFF/CCORR normalizados con pasada gruesa (½ o ¼) para regiones grandes. |
| `GameWindow.cs`, `Input.cs`, `Native.cs` | Ventana del juego, captura (PrintWindow siempre: ignora ventanas encima como un vídeo flotante; 35 ms, igual que BitBlt), `SendInput`. |
| `Ocr.cs` | OCR de Windows + utilidades de texto (`Similarity`, `ParseNumber` con letras parecidas a dígitos). |
| `Tests.cs` | Pruebas offline (`--test`). |

Coordenadas y regiones siempre en espacio 1920×1080 (`Assets.Reg`, copiado de `paths.py` de Charge-Grinder).
Plantillas por nombre de archivo (`Assets.Get("Confirm")`); `"Confirm.0"` = misma imagen, otra región.
`assets\custom\*.png` sustituye plantillas con el mismo nombre (para arreglos sin recompilar).

## Hechos del juego verificados en vivo (2026-10-21)

- **Consecutive Battle ×N** (Lux EXP y Thread, 1–10): es UN combate; recompensas y coste ×N. Ej.: Thread Lv40 ×2 →
  16 hilos (4×2×2 por bonus diario), coste 4 módulos, gasta 2 de los 3 bonus diarios. En Thread el selector está en la
  tarjeta y en el popup "Level Select"; en EXP en cada tarjeta. Se abre con la flecha ▲ (≈ label.Right + 95).
- Thread: solo la tarjeta del pecado del día tiene el Enter brillante (se distingue con SQDIFF en color).
  Level Select: filas "Difficulty LvNN" + Enter (plantilla `EnterSmall`); el OCR lee "Lv40" como "Lvqo"/"Lvlo" → se
  corrige por coherencia (filas de 10 en 10).
- Tras ganar: panel Victory (Clear Rewards / Module Cost / Confirm) → Confirm vuelve a la pestaña. Perder NO gasta módulos.
- EXP: miércoles = Pierce, etapas 8–10 visibles (10 = Lv63). Las etapas con oleadas necesitan un equipo completo
  (con 3 sinners se perdió la etapa 8).
- MD8: Drive → "Mirror Dungeons" → Enter → popup "Will you enter Mirror of Sisyphe?" (✓ Enter) → pantalla de equipo
  (lista TEAMS, Confirm) → gracias (10 Starter Buffs, 2 filas × 5) → …
- MD8 con recompensas pendientes: al pulsar Enter sale "Exploration Reward" (Give Up Rewards / To List / ✓ Claim −5)
  → "Claim the rewards?" (✓ Confirm = `ConfirmInvert`) → "Pass Level Up" (Confirm) → "Will you enter…?".
- Pantalla de equipo: cada equipo da un "Starlight Bonus" distinto; con nivel medio bajo sale "average level … lower
  than the recommended level. Proceed anyway?" (✓ Confirm). La Starlight "Available" de las gracias es ese bonus.
- Gracias: "Continue with selected effects?" con "Convert Starlight to Cost" DESMARCADO por defecto (lo sobrante va a
  las recompensas). Botones "+"/"++" bajo cada gracia y panel "Select All Graces / Enhance All".
- Regalo inicial: interruptor "Activate Gift Search" (`giftSearch` OFF / `giftSearchOn` ON en (1640,207)). Con ON, tras
  los "E.G.O Gift GET!" sale "E.G.O Gift Search": pestañas Burn…Blunt + Keywordless (x = 170 + 93·i, y = 284),
  rejilla 8 columnas (x = 197 + 125·c), panel derecho con nombre+descripción de lo elegido, "Select N/3".
  Comprar cuesta Starlight del banco (tier III = 70): "Consume 70 Starlight…?" (✓ Confirm) → "E.G.O Gift GET!".
  La plantilla `startGift` de CG ("Selected E.G.O Gift") identifica ESTA pantalla, no la del regalo inicial.
- Selección de pack: selector "HARD ///" arriba (la plantilla `hardDifficulty` = banda "H A R D") y botón "Pack Search".
- "Spiderweb Entangled in Red" (Keywordless, tier III): +1 nivel de Ataque/Defensa a todos por aliado caído (máx. 10);
  con Blade of the House of Spiders Ryōshū los caídos no se reviven. Estrategia HoS probada: con defensa los primeros
  turnos caen casi todos en el primer combate y Ryōshū gana sola (jefe del piso 1 en ~40 s).
- Popup "Exploration Reward" (MD8): "Weekly Bonuses n/3" = bonus que QUEDAN esta semana (el reinicio semanal fue el
  miércoles a las 23:00 hora de España); 3 interruptores ON/OFF independientes (ON = relleno amarillo, `MdRun.BonusOn`),
  y el juego los pone TODOS en ON por defecto si quedan: Claim pasa de −6 a −18 en Difícil (3 bonus; recompensas con
  750 de Lunacy). El primer clic tras abrir el popup se pierde (animación de cadenas). "To List" (al entrar) / "To Window"
  (al acabar) dejan las recompensas pendientes; el OCR solo las lee en la fila de botones (altura del ✓ Claim).
- El usuario deja las recompensas pendientes ("To Window") hasta tener bonus: modos de recompensa `bonus` (solo con bonus;
  si no queda, pendientes), `bonusclaim`, `claim` (apaga los bonus), `window`, `giveup`; paso `mdclaim` = entrar,
  reclamar las pendientes y cancelar "Will you enter…?" sin empezar partida.
- Ventana "Charge Enkephalin": pestañas Modules / Use Lunacy / Use Boxes, » = MAX (1208,496), "Insufficient
  Enkephalin." en rojo si no llega para un módulo; Cancel (778,801). Esc dos veces en el lobby pide salir del juego.
- Las plantillas de Charge-Grinder coinciden con la UI actual a 1920×1080 (To Battle 0.999, Lux 0.994, Exp 1.0…).
- Actualización de 2026-11 (verificado 2026-11-23):
  - Drive: panel de evento a la izquierda y botones más bajos (Luxcavation (592,170), Mirror Dungeons (568,312),
    "Under construction" debajo). Las plantillas viejas `Lux` (0.86) y `MD` (0.79) ya no llegan: `Game.DriveLux/DriveMd`
    prueban `drive_lux`/`drive_md` (texto, valen también en Dark) y si no las viejas. Hilo/EXP no cambiaron.
  - Estilo de interfaz: botón ↻ del vestíbulo (1430,186) → PREVIEW (pestañas Change UI Style / Change BGM / Set Loading
    Art) → MODE Default (1635,150) / Dark (1635,280) → "✓ Change" (1765,1015, se aplica sin confirmar) → ← (66,70).
    En Dark la barra inferior cambia por completo (plantilla `ui_dark_sinners`; `Drive`/`Window` ≤0.68): `UiStyle` lo
    pasa a Default si `Settings.FixUiStyle` (por defecto sí) y el Runner lo devuelve al terminar (no si el usuario detuvo).
    En el código del juego: `MainUI.UIPopups.SelectDUIThemeLibs.SelectDUIThemePopup`, `MainLobbyUIPanel.OnClickChangeSkin`.
  - Ojo: el botón ⇆ del vestíbulo cambia a la vista de perfil y los botones ♫ alternan la música DEFAULT/SINNER.
  - 2026-11-26: "Under construction" pasó a ser "Schemacraft" y el texto de Mirror Dungeons ahora va en dos líneas
    (plantilla `drive_md2`; `drive_md` daba 0.885). `AtDrive` acepta cualquiera de los dos botones (antes exigía los dos y
    un cambio en MD rompió también las Lux), y `GoToDrive` se rinde con un mensaje claro tras 2 intentos fallidos.
    Ese día se jugó entera la secuencia Hilo ×3 → EXP ×3 → MD Difícil de Ryōshū (59 min, cobro con 3 bonus).
  - Una MD justo después de una Lux decía «ya dentro de la Mirror Dungeon» (se recuperaba a los 30 s): `MdRun.Start`
    vuelve a Drive si está en la pantalla de Luxcavation. Los turnos defensivos de HoS fallaban a veces («no encuentro
    los engranajes», «el turno especial no empezó») por buscar la barra durante la animación «TURN n»: `DefenseTurn`
    espera hasta 5 s a ver los dos engranajes quietos. Ambos arreglos (0.2.4) compilados y con pruebas offline, sin
    probar aún en una partida real.
  - `mcli --nav drive|lux|md [--fixstyle]` (navegación sin gastar nada) y `--uistyle default|dark|check`.
- El usuario tiene equipos "THE INDEX" (todo nivel 60-65) y "TREMOR" (incluye un ID de nivel 1).

## Jugar en segundo plano: probado, NO funciona (2026-10-21)

- Captura sí: `PrintWindow(PW_RENDERFULLCONTENT)` ve el juego aunque esté detrás de otras ventanas (no minimizado).
- Input no: con `PostMessage` (`mcli --post click x y` / `--post key K` / `--post activate`) el juego en segundo plano
  solo acepta clics "en cualquier parte" (avanzar un diálogo). Los botones de su interfaz (p. ej. elegir sinner en
  una prueba de evento) ignoran el clic aunque el cursor real esté encima o se simule WM_ACTIVATE/WM_SETFOCUS;
  con el juego delante el mismo clic funciona. Las teclas posteadas se ignoran siempre.
  Conclusión: Unity ignora los eventos de UI sin foco. Se quitó el "modo segundo plano"; no reintentarlo salvo que el juego cambie.
- En combate, por si hiciera falta sin teclas: "Win Rate" = plantilla `winrate` + (51, −44) y el engranaje START = (−91, −26)
  (la plantilla `winrate` coincide con el botón Damage; su posición cambia con el número de sinners).

## Seguridad

- `GuardPurchasePopup`: tras pulsar botones que gastan módulos, si aparece texto de Lunacy/compra/Enkephalin se
  cancela y se detiene. Los botones que gastan se pulsan una sola vez (no `ClickVerify` con reintentos).
- Pausa automática si el juego pierde el foco o el usuario mueve el ratón; F8 reanuda (trae el juego al frente).
- Riesgo de baneo: automatizar va contra los ToS de Project Moon (avisado al usuario). No añadir evasión de detección.
- VERIFICADO en los archivos del juego (2026-10-22): Limbus detecta entrada sintética. `LimbusCompany_Data\Plugins\x86_64\
  CommonLib.dll` exporta `RawInput_Start/GetMouseReal/GetMouseSynthetic/GetMouseSyntheticRatio/GetKey*/IsInterceptionDetected/
  IsProton`; en Assembly-CSharp: `InputDetector` (MonoBehaviour: StartDetection/StartAnalyze/StartEscalation),
  `RawInputDetector`, `DllIntegrityCheck` (hash de la DLL) y `Server.MirrorDungeonInputAnalytics` (duración, reales,
  sintéticos, ratio, plataforma: datos para el servidor en la MD). También Code Stage Anti-Cheat Toolkit (speedhack,
  memoria, hora). SendInput de Mephisto = 100 % sintético. Avisado en el LEEME y en el editor de MD. No ayudar a evitarlo.
  (Leído con un pequeño lector de metadatos .NET sobre unas interop de BepInEx generadas para el juego.)
