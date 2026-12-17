# RipVerify

Aplicación de escritorio para Windows que verifica rips de audio CD y analiza espectros.

## Versión

**1.0.0** (misma versión que muestra **Acerca de** y la de `RipVerify.App.csproj`).

## Descargas

- Instalador EXE para Windows: `TODO: reemplazar por URL del instalador .exe`
- Versión portátil (ZIP): `TODO: reemplazar por URL del paquete portátil`

## Funciones

- **Verificación de audio**: cola por carpetas/álbumes u hojas CUE, lectura de metadatos, verificación con AccurateRip (mediante `CUETools.ARCUE.exe`) y consulta CTDB.
- **Entradas admitidas**: carpetas de álbum y hojas CUE; las pistas sueltas se rechazan para evitar TOCs parciales.
- **Detalle por álbum**: resultado por pista (AR/CTDB), CRC, cobertura, confianza, advertencias y log técnico.
- **Analizador de espectro**: visualización de espectrograma para archivos de audio, con controles de FFT/canal/rango/gamma/paleta/modo y exportación/copia de imagen.
- **Interfaz bilingüe**: español e inglés.
- **Ajustes y acerca de**: configuración de ruta de CUETools e idioma.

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

## Requisitos

- Windows
- [.NET SDK 11.0](https://dotnet.microsoft.com/) (ver `global.json`)
- `CUETools.ARCUE.exe` para la verificación AccurateRip (se configura desde Ajustes)

## Estructura

- `src/RipVerify.App` - aplicación Avalonia (UI)
- `src/RipVerify.Core` - modelos y contratos
- `src/RipVerify.Infrastructure` - servicios de verificación, análisis y soporte

## Compilar y ejecutar

```powershell
dotnet build RipVerify.sln -c Debug
dotnet run --project src/RipVerify.App/RipVerify.App.csproj
```

## Configuración

En la primera ejecución (o desde **Opciones > Configuración**) selecciona la ruta a `CUETools.ARCUE.exe` (no `CUETools.exe`).

## Licencia

MIT. Ver [LICENSE.txt](LICENSE.txt).
