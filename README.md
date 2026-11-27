# Mephisto

Piloto automático para **Limbus Company** (Steam, Windows): encadena en una secuencia guardada ("preset") Mirror
Dungeon (MD8, Normal o Difícil), Luxcavations de Hilo y EXP con *Consecutive Battle ×N*, las recompensas del Limbus
Pass y la conversión de Enkephalin, y la ejecuta con un botón, a una hora o al encender el PC.

Funciona mirando la pantalla (plantillas de imagen y el OCR de Windows) y moviendo el ratón y el teclado como lo harías
tú. No modifica el juego ni lee su memoria.

> **Aviso.** Automatizar el juego va contra los términos de servicio de Project Moon y el juego detecta la entrada
> simulada (ver `LEEME.txt`). Úsalo bajo tu responsabilidad. Mephisto nunca gasta Lunacy y no intenta ocultarse.

## Requisitos

- Windows 10 u 11 de 64 bits (usa .NET Framework 4.8 y el OCR que ya traen; no hay que instalar nada).
- Limbus Company en inglés, a 1920×1080.

## Compilar y usar

1. Descarga el código (botón **Code → Download ZIP**) y descomprímelo entero.
2. Ejecuta `build.bat`: compila `Mephisto.exe` con el compilador de C# que trae Windows.
3. Abre `Mephisto.exe` (tiene que estar junto a la carpeta `assets`).

La guía completa (presets, Mirror Dungeon, tiendas, estrategia de Ryōshū, horarios, problemas frecuentes) está en
[`LEEME.txt`](LEEME.txt).

## Para desarrollar

- C# 5 para .NET Framework 4 (`src/`), interfaz WinForms; se compila con `build.bat`.
- `tools\mcli.exe --test` pasa las pruebas sin conexión con las capturas de `tests/` (el ID de la cuenta está tapado).
- `make_release.ps1` crea el ZIP para compartir (programa, plantillas, guía, licencia y código fuente) y lo comprueba.
- `CLAUDE.md` recoge la arquitectura y los detalles del juego verificados.

## Créditos y licencia

Basado en [Charge-Grinder](https://github.com/Walpth/Charge-Grinder) de Walpth: las plantillas de imagen y la lógica de
la Mirror Dungeon están portadas de su Python a C#. Licencia **GPLv3** (ver [`LICENSE`](LICENSE)).
