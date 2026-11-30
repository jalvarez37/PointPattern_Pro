# Genera los resultados de referencia de la fase 3 (patrones marcados categoricos): K, L, g y G
# cruzadas y "punto", funcion de conexion de marcas, riesgo relativo, ancho de banda de bw.relrisk,
# estadistico del test de segregacion y envolventes de etiquetado aleatorio con tests DCLF y MAD.
#
# Uso (desde la raiz del repositorio):
#   Rscript tools/R/generate_marked_fixtures.R [amacrine] [urkiola] [lansing]
#
# Escribe tests/PointPatterns.Tests/Fixtures/marked_<nombre>.json para amacrine (rectangulo, 2 tipos),
# urkiola (ventana poligonal, 2 tipos, 400 puntos) y lansing (rectangulo, 6 especies).
# spatstat (GPL) solo se usa aqui para producir valores de referencia; su codigo no se porta.
#
# Como en la fase 2, algunas referencias se calculan exactas porque spatstat aproxima por defecto:
#  - Traslacion en ventanas poligonales: edge.Trans(exact = TRUE) en vez de la mascara de pixeles.
#  - g cruzada: sewpcf(fast = FALSE), la suma exacta del kernel, en vez de la FFT.
#  - Conexion de marcas: markconnect suaviza con density() (binning + FFT); aqui se suma el kernel
#    gaussiano exacto con el mismo ancho de banda (bw.nrd0 de las distancias de los pares).

suppressMessages({
  library(spatstat)
  library(jsonlite)
})

fix_dir <- file.path("tests", "PointPatterns.Tests", "Fixtures")
r_grid <- function(rmax, n = 257) seq(0, rmax * 0.99731, length.out = n)

window_json <- function(W) {
  if (W$type == "rectangle") {
    list(type = "rectangle", rings = list(list(x = W$xrange[c(1, 2, 2, 1)], y = W$yrange[c(1, 1, 2, 2)])))
  } else {
    list(type = "polygonal", rings = lapply(W$bdry, function(b) list(x = b$x, y = b$y)))
  }
}

# Traslacion exacta con cache: edge.Trans(exact = TRUE) intersecta poligonos por par (~20 ms en urkiola).
# Los pesos de todos los pares hasta la mayor distancia se calculan una vez por patron, y (i, j) y (j, i)
# comparten peso porque |W n (W + v)| = |W n (W - v)|.
.trans_cache <- new.env()
prepare_trans <- function(X, rmax) {
  W <- Window(X)
  n <- npoints(X)
  cp <- closepairs(X, rmax, what = "all")
  keep <- cp$i < cp$j
  w <- if (W$type == "rectangle") edge.Trans(dx = cp$dx[keep], dy = cp$dy[keep], W = W, paired = TRUE)
       else edge.Trans(dx = cp$dx[keep], dy = cp$dy[keep], W = W, paired = TRUE, exact = TRUE)
  key <- c((cp$i[keep] - 1) * n + cp$j[keep], (cp$j[keep] - 1) * n + cp$i[keep])
  assign("n", n, .trans_cache)
  assign("w", setNames(c(w, w), key), .trans_cache)
}
# gi, gj: indices de los puntos de cada par en el patron completo
exact_trans <- function(gi, gj) {
  n <- get("n", .trans_cache)
  unname(get("w", .trans_cache)[as.character((gi - 1) * n + gj)])
}

# K cruzada exacta con traslacion exacta en poligonos (Kmulti usa la mascara de pixeles)
k_multi <- function(X, I, J, r) {
  W <- Window(X)
  corr <- c("none", "border", "isotropic", "translate")
  K <- Kmulti(X, I, J, r = r, correction = corr)
  out <- list(r = r, theo = K$theo, un = K$un, border = K$border, iso = K$iso, trans = K$trans)
  if (W$type != "rectangle") {
    XI <- X[I]; XJ <- X[J]
    idx <- seq_len(npoints(X))
    cp <- crosspairs(XI, XJ, max(r), what = "all", iX = idx[I], iY = idx[J])
    w <- exact_trans(idx[I][cp$i], idx[J][cp$j])
    tr <- cumsum(whist(cp$d, breakpts.from.r(r)$val, w)) / (sum(I) * sum(J) / area(W))
    tr[r >= diameter(W) / 2] <- NA
    out$trans <- tr
  }
  out
}

# g cruzada exacta (pcfmulti con fast = FALSE y la traslacion exacta)
pcf_multi <- function(X, I, J, r) {
  W <- Window(X)
  nI <- sum(I); nJ <- sum(J); nIJ <- sum(I & J)
  lambdaJ <- nJ / area(W)
  h <- 0.15 / sqrt(lambdaJ)
  bw <- h / sqrt(5)
  idx <- seq_len(npoints(X))
  cp <- crosspairs(X[I], X[J], max(r) + h, what = "all", iX = idx[I], iY = idx[J])
  wiso <- edge.Ripley(ppp(cp$xi, cp$yi, window = W, check = FALSE), matrix(cp$d, ncol = 1))
  wtr <- exact_trans(idx[I][cp$i], idx[J][cp$j])
  den <- list(kernel = "epanechnikov", bw = bw, n = length(r), from = 0, to = max(r))
  la <- (nI * nJ - nIJ) / area(W)
  sew <- function(w) spatstat.explore:::sewpcf(cp$d, w, den, la, "r", fast = FALSE)$g
  gdef <- pcfmulti(X, I, J, r = r, correction = "isotropic")
  list(r = r, h = h, iso = sew(wiso), trans = sew(wtr), iso_default = gdef$iso)
}

g_multi <- function(X, I, J) {
  G <- Gmulti(X, I, J, correction = c("none", "rs", "km"))
  list(r = G$r, theo = G$theo, raw = G$raw, rs = G$rs, km = G$km)
}

# Conexion de marcas exacta: misma formula y ancho de banda que markconnect, sin FFT
markconnect_exact <- function(X, i, j, r) {
  W <- Window(X)
  m <- marks(X)
  cp <- closepairs(X, max(r), what = "all")
  d <- cp$d
  bw <- bw.nrd0(d)
  ff <- as.numeric(m[cp$i] == i & m[cp$j] == j)
  wiso <- edge.Ripley(ppp(cp$xi, cp$yi, window = W, check = FALSE), matrix(d, ncol = 1))
  wtr <- exact_trans(cp$i, cp$j)
  sm <- function(w) vapply(r, function(rr) sum(dnorm(rr - d, sd = bw) * w), 0)
  ratio <- function(w) sm(ff * w) / sm(w)
  pdef <- markconnect(X, i, j, r = r, correction = "isotropic")
  list(r = r, bw = bw, iso = ratio(wiso), trans = ratio(wtr), un = ratio(rep(1, length(d))),
       theo = mean(m == i) * mean(m == j), iso_default = pdef$iso)
}

fixture <- function(name, X, i, j) {
  W <- Window(X)
  m <- marks(X)
  I <- m == i; J <- m == j
  all <- rep(TRUE, npoints(X))
  res <- list(name = name, types = levels(m), i = i, j = j,
              window = window_json(W),
              points = list(x = X$x, y = X$y, marks = as.character(m)))

  lamJ <- sum(J) / area(W)
  res$rmax_k_cross <- rmax.rule("K", W, lamJ)
  res$rmax_g_cross <- rmax.rule("G", W, lamJ)
  res$rmax_k_dot <- rmax.rule("K", W, npoints(X) / area(W))

  rK <- r_grid(res$rmax_k_cross)
  rKd0 <- r_grid(res$rmax_k_dot)
  prepare_trans(X, max(rK, rKd0) + 0.15 / sqrt(sum(J) / area(W)) + 1e-9)
  res$kcross <- k_multi(X, I, J, rK)
  res$lcross_iso <- Lcross(X, i, j, r = rK, correction = "isotropic")$iso
  rKd <- r_grid(res$rmax_k_dot)
  res$kdot <- k_multi(X, I, all, rKd)
  res$pcfcross <- pcf_multi(X, I, J, rK)
  res$pcfdot <- pcf_multi(X, I, all, rKd)
  res$gcross <- g_multi(X, I, J)
  res$gdot <- g_multi(X, I, all)
  res$markconnect <- markconnect_exact(X, i, j, rKd)

  # Riesgo relativo, ancho de banda y segregacion ------------------------------------------------
  b <- bw.relrisk(X)
  sigma <- as.numeric(b)
  res$bw_relrisk <- list(sigma = sigma, h = attr(b, "h"), cv = attr(b, "cv"))
  P <- relrisk(X, sigma = sigma, at = "points", casecontrol = FALSE)
  res$relrisk_points <- list(sigma = sigma, probs = lapply(seq_len(ncol(P)), function(k) unname(P[, k])))
  pbar <- matrix(table(m) / npoints(X), nrow = npoints(X), ncol = nlevels(m), byrow = TRUE)
  set.seed(20261130)
  perms <- lapply(1:5, function(k) sample.int(npoints(X)))
  Tstat <- function(Y) sum((relrisk(Y, sigma = sigma, at = "points", casecontrol = FALSE) - pbar)^2)
  res$segregation <- list(sigma = sigma, statistic = Tstat(X),
                          perms = lapply(perms, function(p) p - 1L),
                          perm_statistic = vapply(perms, function(p) Tstat(X %mark% m[p]), 0))

  # Envolventes de etiquetado aleatorio con patrones fijos -------------------------------------
  nsim <- 19
  sims <- lapply(seq_len(2 * nsim), function(k) rlabel(X))
  rE <- rK
  envp <- envelope(X, Lcross, i = i, j = j, nsim = nsim, simulate = sims, r = rE,
                   correction = "isotropic", verbose = FALSE)
  envg <- envelope(X, Lcross, i = i, j = j, nsim = nsim, nsim2 = nsim, simulate = sims, r = rE,
                   correction = "isotropic", global = TRUE, verbose = FALSE)
  test <- function(fun, alt) {
    t <- fun(X, Lcross, i = i, j = j, nsim = nsim, simulate = sims[1:nsim], r = rE,
             correction = "isotropic", alternative = alt, verbose = FALSE)
    list(statistic = unname(t$statistic[[1]]), p = t$p.value)
  }
  res$envelope <- list(
    r = rE, nsim = nsim,
    sims = lapply(sims, function(Y) as.character(marks(Y))),
    obs = envp$obs, mmean = envp$mmean, lo = envp$lo, hi = envp$hi,
    global_mmean = envg$mmean, global_lo = envg$lo, global_hi = envg$hi,
    dclf = test(dclf.test, "two.sided"), mad = test(mad.test, "two.sided"),
    dclf_greater = test(dclf.test, "greater"), mad_less = test(mad.test, "less"))

  path <- file.path(fix_dir, paste0("marked_", name, ".json"))
  writeLines(toJSON(res, auto_unbox = TRUE, digits = NA, null = "null", na = "null", pretty = FALSE), path)
  cat("escrito", path, "\n")
}

# urkiola se submuestrea a 400 puntos: la traslacion exacta en su poligono (muchos vertices)
# cuesta una interseccion de poligonos por par y con los 1245 puntos tarda horas en R.
urkiola400 <- local({ set.seed(1); urkiola[sort(sample.int(npoints(urkiola), 400))] })

which <- commandArgs(TRUE)
todo <- list(amacrine = function() fixture("amacrine", amacrine, "off", "on"),
             urkiola = function() fixture("urkiola", urkiola400, "birch", "oak"),
             lansing = function() fixture("lansing", lansing, "hickory", "maple"))
for (nm in if (length(which)) which else names(todo)) todo[[nm]]()
