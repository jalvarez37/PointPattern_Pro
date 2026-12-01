# PointPattern Pro

Add-in para ArcGIS Pro 3.7 (.NET 10) que analiza patrones puntuales: intensidad, tipo de interacción
(agregación, regularidad o aleatoriedad espacial completa, CSR), patrones marcados y modelos de Poisson.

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

## Fase 3: patrones marcados (marcas categóricas)

Pestaña **Marcas** del analizador y grupo «Marcas» del ribbon («Funciones cruzadas» y «Riesgo relativo y
segregación»). Se elige un campo de texto o entero de la capa de puntos como marca (especie, tipo); las entidades
con marca nula se descartan. Las marcas numéricas continuas quedan fuera de la v1.

- **Funciones cruzadas**: K, L, g y G cruzadas entre dos tipos (de i hacia j), sus versiones «punto» (tipo i
  contra todos) y la **función de conexión de marcas** p_ij(r). Mismas correcciones de borde, mallas de r y
  denominadores que Kcross, Lcross, pcfcross, Gcross, Kdot, pcfdot, Gdot y markconnect de spatstat.
- **Envolventes y tests DCLF y MAD** bajo dos hipótesis nulas: **etiquetado aleatorio** (se permutan las marcas
  entre las ubicaciones; la referencia es la media de las simulaciones y la envolvente global usa un segundo grupo
  de simulaciones para esa media, como spatstat con `use.theory = FALSE`) y **CSR independiente** de cada tipo.
  En el etiquetado aleatorio los pares y sus pesos de borde se calculan una sola vez.
- **Riesgo relativo**: probabilidad de cada tipo p_k(u) = λ_k(u)/Σλ(u) con un kernel gaussiano común, como ráster
  PP_Riesgo_<tipo> (reemplazado al recalcular). Ancho de banda por validación cruzada de verosimilitud
  (bw.relrisk), regla de Scott o manual.
- **Test de segregación** (segregation.test): T = Σ (p̂_k(x_u) − n_k/n)² contra etiquetados aleatorios, con el
  aporte de cada tipo. El σ queda fijo en las simulaciones (spatstat lo vuelve a elegir si no se le da).
- Informe con lectura en lenguaje simple y **advertencias** (etiquetado aleatorio frente a independencia,
  agregación propia de cada tipo, asimetría de G cruzada, dependencia de p_ij de las proporciones, tipos con
  pocos puntos, sensibilidad a σ), gráfico, tabla PP_Funcion_Lcross/Kcross/gcross/Gcross/pij/… y PP_Historial.

El motor está en `src/PointPatterns.Core/Marked`.

## Fase 4: modelos de Poisson

Pestaña **Modelos** del analizador y grupo «Modelos» del ribbon («Ajustar modelo», «Comparar modelos» y «Simular modelo»).

- **Modelos**: Poisson homogéneo (λ = n/|W|), inhomogéneo con log λ(u) = β₀ + Σ βₖ·Zₖ(u) y multitipo (el tipo del campo de
  marca de la pestaña Marcas como factor, con o sin una pendiente propia por tipo). Cada covariable entra lineal, cuadrática
  o logarítmica, y se puede sumar una tendencia lineal o cuadrática en x, y.
- **Covariables**: rásteres del mapa (valor del píxel más cercano; se leen solo en la extensión de la ventana y se proyectan
  si hace falta) y distancia a capas de puntos, líneas o polígonos (0 dentro de un polígono), como `distfun` de spatstat.
- **Ajuste** por máxima verosimilitud con la cuadratura de Berman-Turner (ficticios en una grilla nd × nd, pesos por conteo
  en teselas, por tipo en el multitipo) y Newton-Raphson/IRLS sobre columnas estandarizadas. Coeficientes con error
  estándar, z, p, e^β e intervalo de confianza; log-verosimilitud y AIC.
- **Comparación**: razón de verosimilitudes frente al modelo homogéneo y al quitar cada término (drop1), y tabla por AIC
  con pesos de Akaike de todos los modelos ajustados a los mismos datos (se guarda con el proyecto).
- **Diagnóstico**: test χ² de cuadrantes del modelo, gráfico de variable al acecho (residuo crudo acumulado con ±2 desvíos
  que descuentan la estimación), ráster de residuos suavizados y **envolvente de L inhomogénea** (simula el modelo y lo
  vuelve a ajustar en cada simulación), que dice si queda agregación (candidato a Cox, fase 5) o inhibición (Gibbs).
- **Salidas** (reemplazadas en cada corrida): PP_Intensidad_Poisson (y una por tipo), PP_Residuos_Poisson,
  PP_Modelo_Coeficientes, PP_Funcion_Linhom y PP_Simulacion; informe, registro y PP_Historial.
- Advertencias: independencia supuesta por los errores estándar, separación, puntos o área sin covariables, grilla de
  cuadratura más gruesa que los píxeles, unidades de los coeficientes, tipos con pocos puntos, y la conclusión de la
  pestaña Interacción (la agregación bajo CSR puede deberse a la inhomogeneidad).

El motor está en `src/PointPatterns.Core/Models`; K, L y g inhomogéneas en `Interaction/InhomogeneousFunctions.cs`.

## Fase 5: modelos de Gibbs y de Cox

En la pestaña **Modelos**, «Interacción entre puntos» agrega a la tendencia (homogénea, con covariables o multitipo):

- **Gibbs** (inhibición): Strauss, núcleo duro, Strauss con núcleo duro y saturación de Geyer (que también admite
  agregación). Con un patrón multitipo, la interacción es multitipo (un γ por par de tipos). Se ajustan por máxima
  pseudoverosimilitud con la cuadratura de Berman-Turner y corrección de borde; los errores estándar son los de
  Coeurjolly y Rubak (2013) y el AIC usa la penalización de Takeuchi, como `vcov.ppm` y `AIC.ppm`. Si r queda vacío se
  elige por **perfil** de la pseudoverosimilitud entre 12 radios alrededor de la pista de la pestaña Interacción
  (radio de inhibición o escala de cúmulos). Si ningún par de datos está a distancia ≤ r, γ̂ = 0 exacto.
- **Cox** (agregación): cúmulos de Thomas, de Matérn y log-gaussiano (LGCP, covarianza exponencial), por contraste
  mínimo sobre K o g (q = 1/4, p = 2), con la tendencia de un Poisson previo y K o g inhomogéneas si hay covariables.
- **Simulación**: Gibbs por nacimiento y muerte de Metropolis-Hastings (en la ventana agrandada si es estacionario);
  Thomas y Matérn por padres e hijos (adelgazados por la tendencia); LGCP con un campo gaussiano por incrustación
  circulante (FFT).
- **Diagnóstico**: envolvente de L (o L inhomogénea) bajo el modelo ajustado, con tests DCLF y MAD; gráfico del perfil
  de r o de la función observada frente a la del modelo de Cox.
- **Comparación**: los Gibbs entran en la tabla por AIC (con aviso de que es pseudoverosimilitud); los Cox se listan
  por su contraste. **Salidas**: PP_Modelo_Coeficientes (Gibbs), PP_Modelo_Cox, PP_Intensidad_Cox, PP_Funcion_L_Modelo
  y PP_Simulacion.

**Simular con parámetros** (botón del ribbon, o «Simular un modelo con parámetros dados» en la pestaña Modelos): genera
patrones aleatorios (CSR), regulares (Strauss, núcleo duro, Strauss con núcleo duro, Geyer con γ < 1) o agregados (Geyer
con γ > 1, Thomas, Matérn, LGCP) con los parámetros que se escriban, sobre la capa de polígonos de la ventana o la
extensión visible del mapa, como PP_Simulacion. Pide solo los parámetros del modelo elegido y puede copiar los del último
modelo ajustado.

El área-interacción queda fuera (necesita el área exacta de una unión de discos recortada a la ventana).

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
Rscript tools/R/generate_marked_fixtures.R
Rscript tools/R/generate_model_fixtures.R
Rscript tools/R/generate_gibbs_fixtures.R
```

En la fase 2, K, L, G, J, las envolventes y los tests DCLF y MAD coinciden con spatstat 3.5 a 1e-6 (los tests
con los mismos patrones simulados que usa R). Tres referencias se calculan de forma exacta en R porque las
funciones por defecto de spatstat aproximan: la traslación en ventanas poligonales (spatstat usa una máscara de
píxeles), g(r) (spatstat suaviza con FFT; aquí `fast = FALSE`) y F (spatstat mide la distancia de cada píxel con
una transformada de distancia que se aleja hasta medio píxel). Una prueba de calibración comprueba que el test DCLF
rechaza CSR en 3,6–6,4 % de 1000 patrones CSR al 5 %.

En la fase 3 se usan `amacrine` (rectángulo, 2 tipos), `lansing` (6 especies) y 400 puntos de `urkiola` (ventana
poligonal). K, L, g y G cruzadas y «punto», p_ij, las probabilidades en los puntos, el criterio y el σ de bw.relrisk,
el estadístico de segregación y las envolventes y tests de etiquetado aleatorio coinciden con spatstat a 1e-6 (con
los mismos etiquetados que usa R). Como en la fase 2, la traslación en polígonos, g cruzada (suma exacta sin FFT) y
p_ij (suma exacta del kernel gaussiano en vez de density() con FFT) se calculan exactas en R.

En la fase 4 se usan `bei` (3604 árboles con rásteres de elevación y pendiente), `copper` (distancia a fallas), `amacrine` y
`lansing` (multitipo) y 80 puntos en `letterR`. Coeficientes, errores estándar, covarianza, log-verosimilitud, AIC, λ̂ en los
datos, cuadratura por defecto y razón de verosimilitudes coinciden con `ppm()` a 1e-6 (las referencias se ajustan con
`gcontrol = list(epsilon = 1e-14)`, porque el criterio por defecto de `glm` deja errores de ~1e-5). Kinhom y pcfinhom
(`fast = FALSE`) coinciden a 1e-6 y la variable al acecho a 1e-5. En polígonos la grilla de ficticios difiere de la de
spatstat (que usa centroides de píxeles), así que se valida también con su misma cuadratura; el test de cuadrantes del
modelo integra λ̂ con la cuadratura del ajuste y spatstat sobre una imagen de píxeles (≈ 1 % de diferencia).

En la fase 5, los modelos de Gibbs (`cells`: Strauss, Strauss con x, núcleo duro, Strauss con núcleo duro y perfil de
r; `redwood`: Geyer; `amacrine`: Strauss y núcleo duro multitipo) coinciden con `ppm()` y `profilepl()` a 1e-6 en
coeficientes y log-pseudoverosimilitud, y a 1e-5 en errores estándar, covarianza y AIC. Los de Cox (`redwood`: Thomas,
Matérn y LGCP sobre K, Thomas sobre g) reproducen las funciones teóricas de spatstat a 1e-6 y el mínimo del contraste de
`kppm()` a 1e-6 (los parámetros a 1e-3, porque el contraste es muy plano). Las simulaciones se validan
estadísticamente (número medio de puntos, núcleo duro respetado, parámetros recuperados al reajustar).

spatstat (GPL) solo se usa para producir valores de referencia; su código no se porta ni se distribuye.

## Compilar el add-in

Requiere ArcGIS Pro 3.7 instalado en `C:\Program Files\ArcGIS\Pro` y el SDK de .NET 10.

```powershell
dotnet build PointPattern_Pro.slnx
```

El paquete queda en `PointPattern_Pro\bin\Debug\net10.0-windows\PointPattern_Pro.esriAddinX`.
