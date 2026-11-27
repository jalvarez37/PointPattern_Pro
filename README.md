# PointPattern Pro

Add-in para ArcGIS Pro 3.7 (.NET 10) que analiza patrones puntuales: intensidad, tipo de interacción
(agregación, regularidad o aleatoriedad espacial completa, CSR) y, en fases siguientes, modelos.

## Estructura

| Proyecto | Qué contiene |
|---|---|
| `src/PointPatterns.Core` | Núcleo estadístico en C#, sin referencias a ArcGIS. Se prueba fuera de ArcGIS Pro. |
| `PointPattern_Pro` | Add-in: pestaña «Patrones puntuales» en el ribbon y dockpane «Analizador de patrones». |
| `tests/PointPatterns.Tests` | Pruebas xUnit contra resultados de referencia de spatstat. |
| `tools/R/generate_fixtures.R` | Script que genera esos resultados de referencia. |

## Fase 1: exploración

- **Datos**: capa de puntos (en sistema proyectado, con opción de usar solo la selección) y ventana de estudio
  (capa de polígonos, con huecos y varias partes, o el rectángulo envolvente de los puntos).
- **Intensidad**: λ = n / |W| con error estándar e intervalo de confianza.
- **Vecino más cercano**: distancias (árbol kd) e índice de Clark-Evans con test Z, sin corrección y con la de
  Donnelly en ventanas rectangulares.
- **Cuadrantes**: χ² de Pearson frente a CSR con cuadrantes recortados a la ventana, razón varianza/media e
  índice de Morisita.
- **Densidad kernel**: kernel gaussiano o cuártico, σ por la regla de Scott, por validación cruzada de
  verosimilitud o manual, corrección de borde uniforme o de Diggle. Se guarda como ráster en la geodatabase
  del proyecto y se agrega al mapa.

La corrección de borde en ventanas poligonales se calcula de forma exacta: la ventana se descompone en un
triángulo por arista con vértice en el punto, y la masa del kernel en cada triángulo se integra en coordenadas
polares. spatstat usa en cambio una convolución FFT sobre una máscara de píxeles, que se aleja varios puntos
porcentuales del valor real (más del 10 % con σ del orden del tamaño de la ventana).

## Validación

Cada método se compara con spatstat 3.4 sobre `cells` (regular), `redwood` (agregado), `japanesepines` (CSR)
y 80 puntos uniformes en la ventana `letterR` (polígono con hueco). Los estimadores deterministas
coinciden con error relativo ≤ 1e-6. La superficie kernel en grilla se compara con un margen de 5 % porque
spatstat traslada cada punto al centro de su píxel antes de convolucionar.

```powershell
dotnet test tests/PointPatterns.Tests/PointPatterns.Tests.csproj
```

Para regenerar las referencias (requiere R con los paquetes `spatstat` y `jsonlite`):

```powershell
Rscript tools/R/generate_fixtures.R
```

spatstat (GPL) solo se usa para producir valores de referencia; su código no se porta ni se distribuye.

## Compilar el add-in

Requiere ArcGIS Pro 3.7 instalado en `C:\Program Files\ArcGIS\Pro` y el SDK de .NET 10.

```powershell
dotnet build PointPattern_Pro.slnx
```

El paquete queda en `PointPattern_Pro\bin\Debug\net10.0-windows\PointPattern_Pro.esriAddinX`.
