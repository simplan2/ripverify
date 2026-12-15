# RipVerify

Aplicación de escritorio para Windows que verifica rips de audio CD y analiza espectros.

## Funciones

- **Verificación de audio**: cola por carpetas/álbumes, lectura de metadatos y CUE, verificación con AccurateRip (mediante `CUETools.ARCUE.exe`) y consulta CTDB.
- **Detalle por álbum**: resultado por pista (AR/CTDB), CRC, cobertura, confianza, advertencias y log técnico.
- **Analizador de espectro**: visualización de espectrograma para archivos de audio, con controles de FFT/canal/rango/gamma/paleta/modo y exportación/copia de imagen.
- **Interfaz bilingüe**: español e inglés.
- **Ajustes y acerca de**: configuración de ruta de CUETools e idioma.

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
