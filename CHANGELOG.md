# CHANGELOG

## Fase 2 - Evidencia y detección espectral (2026-11-15)
- Evidencia transparente por resultado (`EvidenceItem`) en UI, JSON y Markdown.
- Forma espectral (`FullSpectrum`, `NaturalRolloff`, `MasterLimited`, `Brickwall`) y agregación por pista.
- `Brickwall` por muro fuerte y silencio sobre el corte, sin exigir transición estrecha ni blockiness.
- Guard de alto corte relativo a Nyquist; los muros de códec a 19.9 kHz en 48 kHz ya no se ocultan como filtros de mastering.
- Consenso `Brickwall` sin protección ISRC cuando no hay filtro de mastering; Luno, Alex, Zar y José José pasan a `FakeLossless`.
- Tests de corpus y regresión para Luno, Alex, Zar WAV/MP3, José José y Salserin.
- Validación: 196/196 pruebas, builds Debug/Release sin warnings.

## 0.1.0 - Fase 1a
- Estructura inicial, MVVM, i18n EN/ES, Settings, FirstRunWizard
