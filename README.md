# PointPattern Pro

Add-in para ArcGIS Pro 3.7 (.NET 10) que analiza patrones puntuales: intensidad, tipo de interacción
(agregación, regularidad o aleatoriedad espacial completa, CSR), patrones marcados, modelos de Poisson, Gibbs y Cox, y las herramientas del taller de Gimond (teselas por covariable, ρ(z),
ANN de orden k y test Monte Carlo).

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
  Donnelly en ventanas rectangulares. Las líneas al vecino más cercano (PP_VecinoCercano) se colorean con la rampa
  «Cold to Hot Diverging» de ArcGIS Colors invertida: rojo las distancias más cortas, azul las más largas.
- **Cuadrantes**: χ² de Pearson frente a CSR con cuadrantes recortados a la ventana, razón varianza/media e
  índice de Morisita.
- **Densidad kernel**: kernel gaussiano, cuártico, Epanechnikov, lineal, coseno, exponencial o de disco, σ por la regla
  de Scott o de Silverman, por validación cruzada de verosimilitud o manual, corrección de borde uniforme o de Diggle. Se
  guarda como ráster en la geodatabase del proyecto con el nombre del kernel — PP_Densidad_Gaussiano,
  PP_Densidad_Cuartico, PP_Densidad_Epanechnikov, PP_Densidad_Lineal, PP_Densidad_Coseno, PP_Densidad_Exponencial o
  PP_Densidad_Disco — y se agrega al mapa con la rampa «Cold to Hot Diverging» (azul = densidad baja, rojo = alta). Cada
  corrida reemplaza solo el ráster del mismo kernel, así se pueden comparar varios en el mapa. Si el proyecto no tiene el
  estilo «ArcGIS Colors», se usa una rampa equivalente y queda un aviso en el registro.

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

**Simular con parámetros** (botón del ribbon, o pestaña **Simulación**, «Un modelo con parámetros dados»): genera
patrones aleatorios (CSR), regulares (Strauss, núcleo duro, Strauss con núcleo duro, Geyer con γ < 1) o agregados (Geyer
con γ > 1, Thomas, Matérn, LGCP) con los parámetros que se escriban, sobre la capa de polígonos de la ventana o la
extensión visible del mapa, como PP_Simulacion. Pide solo los parámetros del modelo elegido y puede copiar los del último
modelo ajustado.

El área-interacción queda fuera (necesita el área exacta de una unión de discos recortada a la ventana).

## Herramientas del taller (v0.6)

Lo que hace falta para seguir en ArcGIS Pro el taller de Manuel Gimond sobre los Starbucks de Massachusetts
(R/spatstat: `starbucks`, `ma` y `pop`, en km con `rescale`).

- **Unidades del informe** (pestaña Datos, «Unidades del informe»): las del mapa (por defecto, como antes), km, m, millas
  o pies. Como `rescale()`, las coordenadas se dividen por el factor al leer: distancias, áreas, intensidades, ejes de los
  gráficos, tablas y valores que se escriben (σ, r, celda) quedan en la unidad elegida, y el intercepto de los modelos pasa
  a β₀ − 2·ln(factor) (las pendientes de las covariables ráster no cambian). Capas y rásteres se siguen guardando en las
  coordenadas del mapa.
- **Cuadrantes por teselas de una covariable** (pestaña Cuadrantes, «Forma del cuadrante»): «Teselas por clases de un
  ráster» (cortes manuales, p. ej. `4; 6; 8`, con −∞ y +∞ agregados e intervalos cerrados a la derecha como `cut()`, o N
  clases por cuantiles; transformación opcional log(Z)) y «Teselas de una capa de polígonos» (un campo agrupa los
  polígonos, recortados a la ventana). Para cada tesela: conteo, área dentro de la ventana, intensidad, esperado bajo CSR y
  residuo, y el test χ²; capa PP_Teselas coloreada por intensidad.
- **ρ(z)** (pestaña nueva **Covariable**, botón del ribbon «Intensidad ρ(z)»): intensidad en función de un ráster (o de la
  distancia a una capa) sin modelo, con los métodos ratio, reweight y transform de `rhohat`, suavizado kernel con el ancho
  `bw.nrd0` (factor de ajuste) y banda de confianza puntual; gráfico ρ̂ frente a z con la banda y la intensidad media, y
  ráster PP_Rho = ρ̂(Z(u)). A diferencia de spatstat no se agrega ruido aleatorio a los valores (`jitter = FALSE`).
- **Vecino de orden k** (pestaña Vecino más cercano, «Curva ANN(k)»): distancia media al k-ésimo vecino para k = 1…K con la
  esperada bajo CSR, Γ(k + ½)/(Γ(k)·√(πλ)); gráfico y tabla PP_ANN_k.
- **Test Monte Carlo** (misma pestaña, «Test Monte Carlo (ANN o Clark-Evans)»): ANN de orden k o el índice R de
  Clark-Evans frente a CSR (n fijo o de Poisson), un Poisson con λ proporcional a un ráster (n fijo, como `rpoint(n, f = Z)`,
  o de Poisson) o el último modelo ajustado. Histograma de los simulados con el observado; p bilateral del taller,
  min(N₊ + 1, n + 1 − N₊)/(n + 1), y unilaterales; la semilla queda en el informe, el registro y PP_Historial.
- **Poisson con λ proporcional a un ráster**: nuevo modelo en la pestaña Simulación (n fijo, n de Poisson o el ráster
  como λ, como `rpoispp(Z)`), y nueva hipótesis nula de las envolventes de la pestaña Interacción (G, F, J, K, L y g), con la
  media de las simulaciones como referencia.
- **Gráfico de efecto** (pestaña Modelos, «Gráfico de efecto de una covariable»): λ̂(z) del Poisson ajustado con banda
  λ̂ ± 2 EE (método delta), las demás covariables en su media en la ventana, como `effectfun(fit, "Z", se.fit = TRUE)`; si se
  calculó ρ̂(z) para la misma capa (y en la misma escala, valor o logaritmo), se superpone.
- **Envolventes de G y F del modelo** (pestaña Modelos, lista bajo «Envolvente…»): además de L, G y F homogéneas
  (Kaplan-Meier) bajo el modelo ajustado (Poisson, Gibbs o Cox), con tests DCLF y MAD, como `envelope(fit, Gest)`; tabla
  PP_Funcion_G_Modelo o PP_Funcion_F_Modelo.
- **Kernel de disco** (pestaña Densidad kernel): uniforme en un círculo con la convención de spatstat (σ = desviación
  estándar de cada coordenada, radio = 2σ), con corrección de borde uniforme o de Diggle (e(x) exacto en polígonos).

Con los datos del taller (Starbucks en km, log de la población): las clases z ≤ 4, 4 < z ≤ 6, 6 < z ≤ 8 y z > 8 tienen
0, 3, 86 y 82 puntos e intensidades 0; 0,00037; 0,0103 y 0,0889 por km² (χ² = 796, 3 gl); ANN(1) = 3,28 km y el test
Monte Carlo con 599 simulaciones da p = 1/600 tanto bajo CSR como con λ proporcional a la población.

## Diseño del panel

- **Panel único con una pestaña por paso**: una tira de pestañas numeradas arriba del panel — 1 · Datos, Vecino más
  cercano, Cuadrantes, Densidad kernel, Interacción, Marcas, Modelos, Covariable y **Simulación** — y debajo el
  contenido del paso activo. Con el panel estrecho las pestañas pasan a otra fila sin cambiar de orden. «Datos» es
  siempre el paso 1 y el botón «Analizador de patrones» de la cinta abre esa pestaña; cada otro botón de la cinta abre
  su pestaña. El botón **«Siguiente: …»** al pie del paso pasa a la pestaña siguiente.
- **Pestañas habilitadas según los datos**: sin capa de puntos solo se abren Datos y Simulación; las demás aparecen
  atenuadas y su ayuda dice qué falta. Si un botón de la cinta (o el proyecto guardado) pide una pestaña deshabilitada,
  el panel muestra Datos y abre esa pestaña en cuanto se elige la capa.
- **Diseño**: cada pestaña (salvo Datos) se cierra con su × y se vuelve a abrir desde **«Pestañas ▾»** (casillas por
  pestaña) o con su botón de la cinta. Se reordenan arrastrándolas (soltando sobre la mitad izquierda o derecha de otra)
  o con su menú contextual («Mover a la izquierda», «Mover a la derecha», «Cerrar la pestaña»). «Pestañas ▾» también
  tiene «Expandir todos los grupos», «Colapsar todos los grupos» y «Restablecer diseño». El contenido de cada pestaña se
  crea una vez y se oculta al cambiar, así que gráficos, listas y resultados se conservan.
- **Simulación**: «Qué simular» = «Un modelo con parámetros dados» (CSR, Gibbs, Cox o Poisson con λ ∝ ráster) o «El
  último modelo ajustado (pestaña Modelos)», con los patrones, la semilla y el botón «Simular». Los botones de la cinta
  «Simular con parámetros» y «Simular modelo» abren esta pestaña con la opción correspondiente. La lista «Análisis» de
  Modelos queda en «Ajustar un modelo» y «Comparar los modelos ajustados (AIC)».
- **Grupos colapsables**: abiertos por defecto Curva ANN(k), Test Monte Carlo, Envolventes Monte Carlo y tests
  globales (Interacción y Marcas), Covariables y tendencia, Diagnóstico y salidas, Modelo y parámetros, Área y Patrones y
  semilla; cerrados por defecto los avanzados: Opciones avanzadas (densidad kernel: población y tamaño de celda),
  Distancias (r máximo), Cuadratura (avanzado) y Opciones del estimador (ρ(z)).
- El orden, las pestañas cerradas, la pestaña activa, el estado de cada grupo y la opción de Simulación se guardan con el
  proyecto.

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
Rscript tools/R/generate_workshop_fixtures.R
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

En la fase 6 (herramientas del taller) se usan los Starbucks de Massachusetts en km con log(población) (`ppa.RData` del
taller; ya no está en la rama principal de mgimond/Spatial, el script lo toma de su historial) y `bei`. Las teselas por
clases de ráster (cortes manuales y cuartiles) y por polígonos coinciden con `quadratcount(X, tess = …)`, `intensity()` y
`quadrat.test(X, tess = …)` a 1e-6, con la misma clasificación de píxeles (los de centro en W y con datos). ρ̂(z), su
varianza y la banda coinciden con `rhohat(X, Z, method = …, jitter = FALSE)` a 1e-6 en los tres métodos: se reproduce
exactamente la densidad por binning lineal de `density()` de R (la convolución directa en vez de FFT solo cambia el
redondeo, que en las colas, donde ρ̂ ≈ 1e-13, se compara con error absoluto ≤ 1e-8 del máximo); los valores de z en los
puntos coinciden con `interp.im` a 1e-10. `nndist(X, k)` y la media de ANN(k) para k = 1…170 y el R de Clark-Evans coinciden
a 1e-6; la calibración del test Monte Carlo rechaza ≈ 5 % de 400 patrones CSR. El kernel de disco coincide con
`density(X, kernel = "disc", at = "points")` a 1e-6 sin borde; e(x) se compara a 2e-6 con el área de W ∩ disco calculada en R
con un polígono de 32 768 lados, y la superficie en máximo e integral a 5 % (spatstat discretiza puntos y kernel). El efecto
de la covariable coincide con `effectfun` en `bei` a 1e-6 (λ̂) y 1e-5 (EE y banda), con un término lineal y uno cuadrático.
El Poisson proporcional al ráster y las envolventes de G y F del modelo se validan estadísticamente (proporción de puntos
por clase, tasa de rechazo del DCLF ≈ 5 % bajo el modelo verdadero y rechazo de un patrón de Thomas bajo Poisson), y el cambio
de unidades se comprueba con β₀(km) = β₀(m) − 2·ln(1/1000).

spatstat (GPL) solo se usa para producir valores de referencia; su código no se porta ni se distribuye.

## Compilar el add-in

Requiere ArcGIS Pro 3.7 instalado en `C:\Program Files\ArcGIS\Pro` y el SDK de .NET 10.

```powershell
dotnet build PointPattern_Pro.slnx
```

El paquete queda en `PointPattern_Pro\bin\Debug\net10.0-windows\PointPattern_Pro.esriAddinX`.

## Licencia

PointPattern Pro es software libre: puedes redistribuirlo y modificarlo bajo los términos de la
[Licencia Pública General de GNU, versión 3](LICENSE) (GPL-3.0-only), publicada por la Free Software Foundation.
Se distribuye con la esperanza de que sea útil, pero SIN NINGUNA GARANTÍA. Consulta el archivo `LICENSE` para más detalles.

Como el add-in se enlaza con ArcGIS Pro y su SDK, que son propietarios, se otorga un permiso adicional
(sección 7 de la GPL v3) que permite distribuirlo combinado con esas bibliotecas. Ver [`LICENSE-EXCEPTION.md`](LICENSE-EXCEPTION.md).

Copyright (C) 2026 Juan Alvarez
