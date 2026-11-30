# Genera los resultados de referencia de la fase 2 (interaccion): K, L, g, G, F, J,
# envolventes Monte Carlo y tests DCLF y MAD.
#
# Uso (desde la raiz del repositorio):
#   Rscript tools/R/generate_interaction_fixtures.R
#
# Escribe un JSON por dataset en tests/PointPatterns.Tests/Fixtures/interaction_<nombre>.json.
# Lee los puntos y la ventana de los fixtures de la fase 1 para usar exactamente los mismos datos.
# spatstat (GPL) solo se usa aqui para producir valores de referencia; su codigo no se porta.
#
# Dos referencias no salen de las funciones por defecto de spatstat, porque estas aproximan:
#  - La correccion de traslacion en ventanas poligonales: spatstat convierte la ventana en mascara de
#    pixeles; aqui se usa edge.Trans(exact = TRUE), que calcula |W n (W + v)| con poligonos exactos.
#  - g(r): pcf() suaviza por defecto con una FFT sobre una grilla (fast = TRUE); aqui se usa fast = FALSE,
#    la suma exacta del kernel. La version por defecto se guarda tambien para una comparacion holgada.

suppressMessages({
  library(spatstat)
  library(jsonlite)
})

fix_dir <- file.path("tests", "PointPatterns.Tests", "Fixtures")

read_pattern <- function(name) {
  f <- fromJSON(file.path(fix_dir, paste0(name, ".json")), simplifyVector = TRUE)
  rings <- f$window$rings
  if (f$window$type == "rectangle") {
    W <- owin(range(rings$x[[1]]), range(rings$y[[1]]))
  } else {
    W <- owin(poly = lapply(seq_len(nrow(rings)), function(i) list(x = rings$x[[i]], y = rings$y[[i]])))
  }
  ppp(f$points$x, f$points$y, window = W)
}

# Malla de r que evita empates exactos con distancias de datos redondeados (cells tiene 3 decimales).
r_grid <- function(rmax, n = 257) seq(0, rmax * 0.99731, length.out = n)

sim_json <- function(Y) list(x = Y$x, y = Y$y)

# F con distancias exactas. Fest() mide la distancia de cada pixel al punto mas cercano con una
# transformada de distancia sobre la grilla (exactdt), que se aleja hasta medio pixel de la distancia real.
# Esta referencia usa los mismos centros de pixel que Fest, pero distancias exactas al punto mas
# cercano (nncross) y al borde (bdist.points), y los mismos estimadores km.rs de spatstat.
F_exact <- function(X, r) {
  W <- Window(X)
  M <- as.mask(W)
  xy <- raster.xy(M, drop = TRUE)
  P <- ppp(xy$x, xy$y, window = W, check = FALSE)
  d <- nncross(P, X, what = "dist")
  b <- bdist.points(P)
  brk <- breakpts.from.r(r)
  kr <- km.rs.opt(pmin(d, b), b, d <= b, brk)
  raw <- cumsum(hist(d[d <= max(r)], breaks = brk$val, plot = FALSE)$counts) / length(d)
  list(raw = raw, rs = kr$rs, km = kr$km)
}

fixture <- function(name) {
  X <- read_pattern(name)
  W <- Window(X)
  isrect <- W$type == "rectangle"
  n <- npoints(X)
  lambda <- intensity(X)
  areaW <- area(W)
  lambda2area <- n * (n - 1) / areaW

  res <- list(name = name, n = n)

  # K y L --------------------------------------------------------------------------------------
  rK <- r_grid(rmax.rule("K", W, lambda))
  K <- Kest(X, r = rK, correction = c("none", "border", "isotropic", "translate"))
  if (!isrect) {
    # traslacion exacta (spatstat usa una mascara de pixeles en poligonos)
    cp <- closepairs(X, max(rK), what = "all")
    w <- edge.Trans(dx = cp$dx, dy = cp$dy, W = W, paired = TRUE, exact = TRUE)
    K$trans <- cumsum(whist(cp$d, breakpts.from.r(rK)$val, w)) / lambda2area
  }
  res$K <- list(r = rK, theo = K$theo, un = K$un, border = K$border, iso = K$iso, trans = K$trans)
  L <- Lest(X, r = rK, correction = "isotropic")
  res$L <- list(iso = L$iso)
  res$rmaxK <- rmax.rule("K", W, lambda)
  res$boundingradius <- boundingradius(W)

  # g(r) ---------------------------------------------------------------------------------------
  rg <- seq(0, rmax.rule("K", W, lambda) * 0.99731, length.out = 257)
  stoyan <- 0.15
  h <- stoyan / sqrt(lambda)                       # semiancho del Epanechnikov
  bw <- h / sqrt(5)
  cp <- closepairs(X, max(rg) + h, what = "all")
  wiso <- edge.Ripley(ppp(cp$xi, cp$yi, window = W, check = FALSE), matrix(cp$d, ncol = 1))
  wtr <- edge.Trans(dx = cp$dx, dy = cp$dy, W = W, paired = TRUE, exact = TRUE)
  den <- list(kernel = "epanechnikov", bw = bw, n = length(rg), from = 0, to = max(rg))
  sew <- function(w, zerocor) spatstat.explore:::sewpcf(cp$d, w, den, lambda2area, "r", zerocor, fast = FALSE)$g
  res$pcf <- list(r = rg, h = h,
                iso_weighted = sew(wiso, "weighted"), trans_weighted = sew(wtr, "weighted"),
                iso_none = sew(wiso, "none"), trans_none = sew(wtr, "none"))
  # pcf por defecto de spatstat (FFT): referencia aproximada
  gdef <- pcf(X, r = rg, correction = "isotropic")
  res$pcf$iso_spatstat_default <- gdef$iso

  # F, G, J ------------------------------------------------------------------------------------
  Fx <- Fest(X, correction = c("none", "rs", "km"))
  rF <- Fx$r
  Gx <- Gest(X, r = rF, correction = c("none", "rs", "km"))
  Jx <- Jest(X, correction = c("none", "rs", "km"))
  M <- as.mask(W)
  Fe <- F_exact(X, rF)
  res$F <- list(r = rF, theo = Fx$theo, raw = Fx$raw, rs = Fx$rs, km = Fx$km,
                raw_exact = Fe$raw, rs_exact = Fe$rs, km_exact = Fe$km,
                xcol = M$xcol, yrow = M$yrow, npixel = length(M$xcol))
  res$G <- list(r = rF, theo = Gx$theo, raw = Gx$raw, rs = Gx$rs, km = Gx$km)
  rJ <- Jx$r
  GJ <- Gest(X, r = rJ, correction = c("none", "rs", "km"))
  FJ <- F_exact(X, rJ)
  ratio <- function(g, f) ifelse(1 - f == 0, NA, (1 - g) / (1 - f))
  res$J <- list(r = rJ, un = Jx$un, rs = Jx$rs, km = Jx$km,
                un_exact = ratio(GJ$raw, FJ$raw), rs_exact = ratio(GJ$rs, FJ$rs), km_exact = ratio(GJ$km, FJ$km))
  res$rmaxF <- rmax.rule("F", W, lambda)

  # Envolventes y tests con patrones simulados fijos --------------------------------------------
  set.seed(20261130)
  nsim <- 19
  sims <- lapply(seq_len(nsim), function(i) rpoispp(lambda, win = W))
  rE <- rK
  envp <- envelope(X, Lest, nsim = nsim, simulate = sims, r = rE, correction = "isotropic",
                   use.theory = TRUE, verbose = FALSE)
  envg <- envelope(X, Lest, nsim = nsim, simulate = sims, r = rE, correction = "isotropic",
                   use.theory = TRUE, global = TRUE, verbose = FALSE)
  test <- function(fun, alt) {
    t <- fun(X, Lest, nsim = nsim, simulate = sims, r = rE, correction = "isotropic",
             use.theory = TRUE, alternative = alt, verbose = FALSE)
    list(statistic = unname(t$statistic[[1]]), p = t$p.value)
  }
  res$envelope <- list(
    r = rE, nsim = nsim,
    sims = lapply(sims, sim_json),
    obs = envp$obs, theo = envp$theo,
    lo = envp$lo, hi = envp$hi,
    global_lo = envg$lo, global_hi = envg$hi,
    dclf = test(dclf.test, "two.sided"), mad = test(mad.test, "two.sided"),
    dclf_greater = test(dclf.test, "greater"), mad_greater = test(mad.test, "greater"),
    dclf_less = test(dclf.test, "less"), mad_less = test(mad.test, "less"))

  path <- file.path(fix_dir, paste0("interaction_", name, ".json"))
  writeLines(toJSON(res, auto_unbox = TRUE, digits = NA, null = "null", na = "null", pretty = FALSE), path)
  cat("escrito", path, "\n")
}

for (nm in c("cells", "redwood", "japanesepines", "letterR_uniform")) fixture(nm)
