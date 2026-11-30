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

## Fase 2: interacción

Pestaña **Interacción** del analizador y grupo «Interacción» del ribbon («Funciones resumen» y «Envolventes y tests»).

- **Funciones resumen**: K de Ripley y L de Besag (correcciones isotrópica de Ripley, traslación, borde y
  ninguna), correlación de pares g(r) (kernel de Epanechnikov con ancho de Stoyan, suma exacta), G y F
  (Kaplan-Meier, borde reducido y sin corrección) y J = (1 − G)/(1 − F). La malla de r y el r máximo por
  defecto son los de spatstat.
- **Envolventes Monte Carlo** bajo CSR (Poisson con la intensidad observada o n fijo), puntuales o globales,
  calculadas en paralelo con semilla explícita: la semilla queda en el informe, en el registro y en PP_Historial.
- **Tests globales DCLF y MAD** sobre las mismas simulaciones, bilaterales o hacia agregación o regularidad.
- **Gráfico** en el panel (observada, teórica y envolvente sombreada; L se muestra como L(r) − r) que se puede
  guardar como PNG, y **tabla** PP_Funcion_K/L/g/G/F/J en la geodatabase del proyecto, agregada al mapa y
  reemplazada al recalcular la misma función.
- Interpretación en lenguaje simple: por ejemplo «Se rechaza CSR: agregación significativa entre 0,045 y 0,25 m
  (DCLF, p = 0,005)».

El motor está en `src/PointPatterns.Core/Interaction`. Las funciones de pares aceptan dos conjuntos de puntos
(para las funciones cruzadas de los patrones marcados) y las envolventes reciben el simulador y la estadística
como funciones (para etiquetado aleatorio y modelos ajustados). Los resultados son registros serializables a JSON,
pensados para la caja de herramientas de geoprocesamiento.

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
Rscript tools/R/generate_interaction_fixtures.R
```

En la fase 2, K, L, G, J, las envolventes y los tests DCLF y MAD coinciden con spatstat 3.5 a 1e-6 (los tests
con los mismos patrones simulados que usa R). Tres referencias se calculan de forma exacta en R porque las
funciones por defecto de spatstat aproximan: la traslación en ventanas poligonales (spatstat usa una máscara de
píxeles), g(r) (spatstat suaviza con FFT; aquí `fast = FALSE`) y F (spatstat mide la distancia de cada píxel con
una transformada de distancia que se aleja hasta medio píxel). Una prueba de calibración comprueba que el test DCLF
rechaza CSR en 3,6–6,4 % de 1000 patrones CSR al 5 %.

spatstat (GPL) solo se usa para producir valores de referencia; su código no se porta ni se distribuye.

## Compilar el add-in

Requiere ArcGIS Pro 3.7 instalado en `C:\Program Files\ArcGIS\Pro` y el SDK de .NET 10.

```powershell
dotnet build PointPattern_Pro.slnx
```

El paquete queda en `PointPattern_Pro\bin\Debug\net10.0-windows\PointPattern_Pro.esriAddinX`.
