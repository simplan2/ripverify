# RipVerify

Aplicación de escritorio para Windows que verifica rips de audio CD y analiza espectros.

## Descargas

- **Instalador (EXE):** [ripverify-1.0.1-x64.exe](https://github.com/simplan2/ripverify/releases/download/v1.0.1/ripverify-1.0.1-x64.exe)
- **Versión portátil (ZIP):** [ripverify-1.0.1-x64-portable.zip](https://github.com/simplan2/ripverify/releases/download/v1.0.1/ripverify-1.0.1-x64-portable.zip)

## Funciones

- **Verificación de audio**: cola por carpetas/álbumes u hojas CUE, lectura de metadatos, verificación con AccurateRip y consulta CTDB (ambas a partir de la salida de `CUETools.ARCUE.exe`).
- **Entradas admitidas**: carpetas de álbum y hojas CUE. Las pistas sueltas se rechazan para evitar TOCs parciales.
- **Detalle por álbum**: resultado por pista (AR/CTDB), CRC, cobertura, confianza, advertencias y log técnico.
- **Analizador de espectro**: visualización de espectrograma para archivos de audio, con controles de FFT/canal/rango/gamma/paleta/modo y exportación/copia de imagen.
- **Interfaz bilingüe**: español e inglés.
- **Ajustes**: ruta de CUETools, idioma, verificaciones en paralelo configurables (1–4, por defecto 3), paleta/modo por defecto del espectro y restaurar valores por defecto.

## Sistema de resultado del análisis

RipVerify ejecuta `CUETools.ARCUE.exe` sobre el CUE y analiza su salida para clasificar cada fuente:

- **AccurateRip** y **CTDB**: `AccuratelyRipped`, `Inaccurate`, `NotFound` o `Unprocessable`.
- El resumen global combina ambas fuentes:
  - `Verified` (verde): coincidencia completa en AR o CTDB.
  - `Partial` (aviso): hay coincidencias y discrepancias a la vez.
  - `Mismatch` (aviso): solo discrepancias en alguna fuente.
  - `NotFound` (gris): disco no encontrado y sin datos concluyentes.
  - `NoData` (gris): sin datos procesables.
- La precedencia actual es: coincidencia completa > parcial > discrepancia > no encontrado > sin datos. Si una fuente coincide y la otra no, el resumen global es `Verified`, pero el estado concreto de cada fuente sigue visible en el detalle.
- El detalle por álbum muestra IDs de AccurateRip/CTDB, confianza y coincidencias por pista, CRC32 / CRC sin NULL / LOG CRC, peak, diferencias en muestras, offsets aplicados, origen del CUE, avisos del analizador y el log técnico completo.

### Formatos de audio admitidos

AccurateRip y CTDB solo verifican audio con formato de CD (PCM 16-bit/44.1 kHz/estéreo). Si una pista del álbum no cumple ese formato, RipVerify marca el álbum como incompleto y muestra un aviso indicando la pista y el formato detectado. Convertir o excluir la pista no es una solución válida: la conversión modifica la señal y la exclusión rompe la TOC.

## Requisitos

Para **usar** RipVerify:

- Windows (x64)
- `CUETools.ARCUE.exe` (incluido en [CUETools](https://github.com/gchudov/cuetools.net/releases)), configurable desde Ajustes. Probado con CUETools 2.2.6.

Para **compilar**:

- [.NET SDK 11.0.100](https://dotnet.microsoft.com/) o superior dentro de la serie 11.0.x (ver `global.json`)

## Estructura

- `src/RipVerify.App` — aplicación Avalonia (UI)
- `src/RipVerify.Core` — modelos y contratos
- `src/RipVerify.Infrastructure` — servicios de verificación, análisis y soporte
- `global.json` — fija el SDK mínimo (`11.0.100`, `rollForward: latestFeature`)
- `Directory.Build.props` — TFM (`net11.0`), versión, analyzers y `TreatWarningsAsErrors`

## Compilar y ejecutar

```powershell
dotnet build RipVerify.sln -c Debug
dotnet run --project src/RipVerify.App/RipVerify.App.csproj