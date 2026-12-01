# Genera las referencias de la fase 6 (herramientas del taller de Manuel Gimond sobre los Starbucks de
# Massachusetts): cuadrantes por teselas de una covariable, rho(z) (rhohat), vecino mas cercano de orden k,
# kernel de disco y grafico de efecto (effectfun).
#
# Uso (desde la raiz del repositorio):
#   Rscript tools/R/generate_workshop_fixtures.R [ruta/a/ppa.RData]
#
# Los datos del taller se cargaban con load(url("https://github.com/mgimond/Spatial/raw/master/Data/ppa.RData")).
# Ese archivo se quito del repositorio en 2026; sigue disponible en su historial:
#   https://github.com/mgimond/Spatial/raw/1ab71f5e4a465993cac6c06d6919c59dd26c3972/Data/ppa.RData
# El script intenta la URL original, luego la del historial, o usa el archivo local que se le pase.
#
# Escribe tests/PointPatterns.Tests/Fixtures/workshop_starbucks.json (puntos y ventana en km, como el taller:
# rescale(X, 1000, "km")) y workshop_bei.json (effectfun sobre bei, ventana rectangular).
# spatstat (GPL) solo se usa aqui para producir valores de referencia; su codigo no se porta.

suppressMessages({
  library(spatstat)
  library(jsonlite)
})

fix_dir <- file.path("tests", "PointPatterns.Tests", "Fixtures")

args <- commandArgs(trailingOnly = TRUE)
load_ppa <- function() {
  if (length(args) >= 1 && file.exists(args[1])) {
    load(args[1], envir = globalenv())
    return(invisible())
  }
  urls <- c("https://github.com/mgimond/Spatial/raw/master/Data/ppa.RData",
            "https://github.com/mgimond/Spatial/raw/1ab71f5e4a465993cac6c06d6919c59dd26c3972/Data/ppa.RData")
  for (u in urls) {
    ok <- tryCatch({ load(url(u), envir = globalenv()); TRUE }, error = function(e) FALSE, warning = function(w) FALSE)
    if (ok) return(invisible())
  }
  stop("No se pudo cargar ppa.RData (pase la ruta de una copia local como argumento).")
}
load_ppa()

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

write_fixture <- function(res, name) {
  path <- file.path(fix_dir, paste0(name, ".json"))
  writeLines(toJSON(res, auto_unbox = TRUE, digits = NA, null = "null", na = "null", pretty = FALSE), path)
  cat("escrito", path, "\n")
}

# Teselas de un ppp segun una teselacion: conteos, areas, intensidad y test chi2 (bilateral, como quadrat.test)
tess_json <- function(X, E) {
  Q <- quadratcount(X, tess = E)
  qt <- quadrat.test(X, tess = E)
  list(counts = as.integer(Q), areas = unname(tile.areas(E)), intensity = unname(as.numeric(intensity(Q))),
       expected = unname(as.numeric(qt$expected)), statistic = unname(qt$statistic),
       df = unname(qt$parameter), p = qt$p.value)
}

# Valores de la covariable en los puntos como spatialCovariateEvidence: interp.im y, donde da NA, safelookup
zx_values <- function(Z, X) {
  v <- interp.im(Z, X$x, X$y)
  bad <- is.na(v)
  if (any(bad)) v[bad] <- safelookup(Z, X[bad])
  v
}

rhohat_json <- function(X, Z, method) {
  r <- rhohat(X, Z, method = method, jitter = FALSE)
  s <- attr(r, "stuff")
  list(method = method, z = r[[1]], rho = r$rho, var = r$var, hi = r$hi, lo = r$lo, ave = r$ave[1],
       sigma = s$sigma)
}

gen_starbucks <- function() {
  S <- starbucks
  Window(S) <- ma
  marks(S) <- NULL
  S <- rescale(S, 1000, "km")
  W <- Window(S)
  pop.km <- rescale(pop, 1000, "km")
  L <- log(pop.km)

  res <- list(points = list(x = S$x, y = S$y), window = window_json(W),
              logpop = image_json(L), pop = image_json(pop.km))

  # B1: teselas por clases del raster (cortes manuales y cuartiles)
  E1 <- tess(image = cut(L, breaks = c(-Inf, 4, 6, 8, Inf)))
  res$tess_breaks <- c(tess_json(S, E1), list(breaks = c(4, 6, 8)))
  qb <- quantile(L, probs = (0:4) / 4, type = 7)
  E2 <- tess(image = cut(L, breaks = qb, include.lowest = TRUE))
  res$tess_quantiles <- c(tess_json(S, E2), list(breaks = unname(qb)))
  # teselas poligonales: W cortada en 3 x 2 rectangulos
  E3 <- quadrats(W, nx = 3, ny = 2)
  til <- tiles(E3)
  res$tess_polygons <- c(tess_json(S, E3), list(tiles = unname(lapply(til, function(t) window_json(as.polygonal(t))))))

  # B2: rho(z) con los tres metodos, sin jitter (determinista)
  res$zx <- zx_values(L, S)
  res$rhohat <- lapply(c("ratio", "reweight", "transform"), function(m) rhohat_json(S, L, m))

  # B3 y B4: ANN de orden k y Clark-Evans
  K <- npoints(S) - 1
  nnk <- nndist(S, k = 1:K)
  res$ann <- unname(colMeans(nnk))
  res$nndist_k <- lapply(c(1, 2, 10, 100), function(k) list(k = k, d = unname(nnk[, k])))
  res$clarkevans_none <- unname(clarkevans(S, correction = "none"))

  # B9: kernel de disco (sigma = desviacion estandar; radio = 2 sigma)
  res$disc <- lapply(c(20, 50), function(s) {
    R <- 2 * s
    noedge <- as.numeric(density(S, kernel = "disc", sigma = s, at = "points", edge = FALSE, leaveoneout = FALSE))
    # e(x) = |W interseccion disco(x, R)| / (pi R^2), con un poligono de 32768 lados (error relativo < 1e-7)
    ex <- sapply(seq_len(npoints(S)), function(i) {
      D <- disc(radius = R, centre = c(S$x[i], S$y[i]), npoly = 32768)
      area(intersect.owin(W, D)) / (pi * R^2)
    })
    img <- density(S, kernel = "disc", sigma = s, edge = TRUE, dimyx = c(77, 150))
    list(sigma = s, noedge = noedge, edge_mass = ex, grid = image_json(img), grid_max = max(img), grid_integral = integral(img))
  })

  # B7: effectfun de ppm(S ~ logpop) (los coeficientes difieren por la cuadratura en poligonos; ver workshop_bei)
  logpop <- L
  fit <- ppm(S ~ logpop, gcontrol = list(epsilon = 1e-14, maxit = 200))
  ef <- effectfun(fit, "logpop", se.fit = TRUE)
  res$effect <- list(coef = unname(coef(fit)), z = ef$logpop, lambda = ef$lambda, se = ef$se, hi = ef$hi, lo = ef$lo)
  write_fixture(res, "workshop_starbucks")
}

gen_bei <- function() {
  GC <- list(epsilon = 1e-14, maxit = 200)
  elev <- bei.extra$elev
  grad <- bei.extra$grad
  fit <- ppm(bei ~ elev + grad, gcontrol = GC)
  g0 <- mean(grad)
  ef <- effectfun(fit, "elev", grad = g0, se.fit = TRUE)
  fit2 <- ppm(bei ~ elev + I(elev^2) + grad, gcontrol = GC)
  ef2 <- effectfun(fit2, "elev", grad = g0, se.fit = TRUE)
  res <- list(grad_mean = g0,
              linear = list(coef = unname(coef(fit)), z = ef$elev, lambda = ef$lambda, se = ef$se, hi = ef$hi, lo = ef$lo),
              quadratic = list(coef = unname(coef(fit2)), z = ef2$elev, lambda = ef2$lambda, se = ef2$se, hi = ef2$hi, lo = ef2$lo),
              rhohat = lapply(c("ratio", "reweight", "transform"), function(m) rhohat_json(bei, elev, m)),
              zx = zx_values(elev, bei))
  write_fixture(res, "workshop_bei")
}

gen_starbucks()
gen_bei()
