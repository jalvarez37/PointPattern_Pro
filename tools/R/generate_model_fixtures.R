# Genera los resultados de referencia de la fase 4 (modelos de Poisson): coeficientes, errores estandar,
# covarianza, log-verosimilitud y AIC de ppm(), intensidad ajustada en los datos, comparacion por razon de
# verosimilitudes (anova), test de cuadrantes del modelo, grafico de variable al acecho (lurking) y
# K, L y g inhomogeneas con la intensidad del modelo.
#
# Uso (desde la raiz del repositorio):
#   Rscript tools/R/generate_model_fixtures.R [bei] [copper] [amacrine] [lansing] [letterR]
#
# Escribe tests/PointPatterns.Tests/Fixtures/models_<nombre>.json.
#  - bei: 3604 arboles con covariables raster de elevacion y pendiente (ventana rectangular).
#  - copper: depositos de cobre y distancia a las fallas (covariable de distancia, distfun).
#  - amacrine y lansing: Poisson multitipo (el tipo como factor, con y sin interaccion con las covariables).
#  - letterR: 80 puntos uniformes en una ventana poligonal; se exporta tambien la cuadratura de spatstat,
#    porque en poligonos spatstat calcula los pesos sobre una mascara de pixeles (el add-in usa areas exactas).
# spatstat (GPL) solo se usa aqui para producir valores de referencia; su codigo no se porta.

suppressMessages({
  library(spatstat)
  library(jsonlite)
})

fix_dir <- file.path("tests", "PointPatterns.Tests", "Fixtures")

# glm() se detiene con un criterio relativo de 1e-8 en la desviacion, que deja errores de hasta ~1e-5 en los
# coeficientes; con un criterio mas estricto la referencia es el maximo exacto de la verosimilitud.
GC <- list(epsilon = 1e-14, maxit = 200)

window_json <- function(W) {
  if (W$type == "rectangle") {
    list(type = "rectangle", rings = list(list(x = W$xrange[c(1, 2, 2, 1)], y = W$yrange[c(1, 1, 2, 2)])))
  } else {
    list(type = "polygonal", rings = lapply(W$bdry, function(b) list(x = b$x, y = b$y)))
  }
}

image_json <- function(im) {
  v <- as.vector(t(im$v)) # por filas, desde la fila inferior (y minima)
  list(xmin = im$xrange[1], xmax = im$xrange[2], ymin = im$yrange[1], ymax = im$yrange[2],
       columns = im$dim[2], rows = im$dim[1], values = v)
}

fit_json <- function(fit) {
  co <- coef(fit)
  V <- vcov(fit)
  Q <- quad.ppm(fit)
  list(formula = paste(deparse(formula(fit)), collapse = ""),
       names = I(names(co)), coef = I(unname(co)), se = I(unname(sqrt(diag(V)))),
       vcov = unname(lapply(seq_len(nrow(V)), function(i) I(unname(V[i, ])))),
       loglik = as.numeric(logLik(fit)), aic = AIC(fit),
       fitted_data = unname(fitted(fit, dataonly = TRUE)),
       ndata = npoints(Q$data), ndummy = npoints(Q$dummy), total_weight = sum(w.quad(Q)))
}

lrt_json <- function(a, b) {
  t <- anova(a, b, test = "LRT")
  list(deviance = t$Deviance[2], df = t$Df[2], p = t[["Pr(>Chi)"]][2])
}

points_json <- function(X) list(x = X$x, y = X$y)

write_fixture <- function(res, name) {
  path <- file.path(fix_dir, paste0("models_", name, ".json"))
  writeLines(toJSON(res, auto_unbox = TRUE, digits = NA, null = "null", na = "null", pretty = FALSE), path)
  cat("escrito", path, "\n")
}

gen_bei <- function() {
  X <- bei
  elev <- bei.extra$elev
  grad <- bei.extra$grad
  m0 <- ppm(X ~ 1, gcontrol = GC)
  m1 <- ppm(X ~ elev + grad, data = bei.extra, gcontrol = GC)
  m2 <- ppm(X ~ elev + I(elev^2) + grad, data = bei.extra, gcontrol = GC)
  m3 <- ppm(X ~ elev + grad + x + y, data = bei.extra, gcontrol = GC)
  m4 <- ppm(X ~ log(grad) + elev, data = bei.extra, gcontrol = GC)

  # Variable al acecho de m1 frente a la elevacion (residuos crudos, varianza nueva)
  lk <- lurking(m1, elev, type = "raw", plot.it = FALSE)

  # Test de cuadrantes del modelo m1
  qt <- quadrat.test(m1, nx = 4, ny = 2)

  # Funciones inhomogeneas con la intensidad de m1 en los datos
  lam <- fitted(m1, dataonly = TRUE)
  r <- seq(0, 100, length.out = 51)
  K <- Kinhom(X, lambda = lam, r = r, correction = c("isotropic", "translate"))
  K0 <- Kinhom(X, lambda = lam, r = r, correction = c("isotropic", "translate"), renormalise = FALSE)
  rg <- seq(0, 60, length.out = 31)
  # fast = FALSE: suma exacta del kernel (por defecto spatstat suaviza con FFT, como en la fase 2)
  g <- pcfinhom(X, lambda = lam, r = rg, correction = c("translate", "Ripley"), fast = FALSE)

  list(
    points = points_json(X), window = window_json(Window(X)),
    elev = image_json(elev), grad = image_json(grad),
    # valores que ppm() uso en los datos (lookup.im con strict = FALSE; en empates difiere de elev[X])
    elev_at_data = getglmdata(m1)$elev[seq_len(npoints(X))], grad_at_data = getglmdata(m1)$grad[seq_len(npoints(X))],
    models = list(m0 = fit_json(m0), m1 = fit_json(m1), m2 = fit_json(m2), m3 = fit_json(m3), m4 = fit_json(m4)),
    lrt_m1_m2 = lrt_json(m1, m2), lrt_m0_m1 = lrt_json(m0, m1),
    lurking = list(covariate = lk$empirical$covariate, value = lk$empirical$value,
                   theo_covariate = lk$theoretical$covariate, theo_sd = lk$theoretical$sd),
    quadrat = list(nx = 4, ny = 2, observed = as.vector(qt$observed), expected = as.vector(qt$expected),
                   statistic = unname(qt$statistic), df = unname(qt$parameter), p = qt$p.value),
    kinhom = list(r = r, iso = K$iso, trans = K$trans, iso_raw = K0$iso, trans_raw = K0$trans),
    pcfinhom = list(r = rg, trans = g$trans, iso = g$iso)
  )
}

gen_copper <- function() {
  X <- copper$SouthPoints
  L <- copper$SouthLines
  W <- Window(X)
  d <- distfun(L)
  m1 <- ppm(X ~ d, gcontrol = GC)
  m2 <- ppm(X ~ d + I(d^2), gcontrol = GC)
  ends <- as.data.frame(L)
  list(points = points_json(X), window = window_json(W),
       lines = list(x0 = ends$x0, y0 = ends$y0, x1 = ends$x1, y1 = ends$y1),
       dist_at_data = d(X),
       models = list(m1 = fit_json(m1), m2 = fit_json(m2)))
}

gen_multitype <- function(X) {
  m0 <- ppm(X ~ marks, gcontrol = GC)
  m1 <- ppm(X ~ marks + x + y, gcontrol = GC)
  m2 <- ppm(X ~ marks * x, gcontrol = GC)
  Q <- quad.ppm(m1)
  U <- union.quad(Q)
  dummy_by_type <- as.vector(table(marks(Q$dummy)))
  list(points = points_json(X), marks = as.character(marks(X)), types = levels(marks(X)), window = window_json(Window(X)),
       dummy_by_type = dummy_by_type,
       quadrature = list(x = U$x, y = U$y, w = w.quad(Q), is_data = is.data(Q), marks = as.character(marks(U))),
       models = list(m0 = fit_json(m0), m1 = fit_json(m1), m2 = fit_json(m2)),
       lrt_m0_m1 = lrt_json(m0, m1))
}

gen_letterR <- function() {
  set.seed(42)
  X <- runifpoint(80, letterR)
  m1 <- ppm(X ~ x + y, gcontrol = GC)
  Q <- quad.ppm(m1)
  U <- union.quad(Q)
  list(points = points_json(X), window = window_json(Window(X)),
       quadrature = list(x = U$x, y = U$y, w = w.quad(Q), is_data = is.data(Q)),
       models = list(m1 = fit_json(m1)))
}

args <- commandArgs(trailingOnly = TRUE)
if (length(args) == 0) args <- c("bei", "copper", "amacrine", "lansing", "letterR")
for (a in args) {
  res <- switch(a,
    bei = gen_bei(),
    copper = gen_copper(),
    amacrine = gen_multitype(amacrine),
    lansing = gen_multitype(lansing),
    letterR = gen_letterR(),
    stop("dataset desconocido: ", a))
  write_fixture(res, a)
}
