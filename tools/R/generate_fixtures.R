# Genera los resultados de referencia de spatstat que usan las pruebas de C#.
#
# Uso (desde la raiz del repositorio):
#   Rscript tools/R/generate_fixtures.R
#
# Escribe un JSON por dataset en tests/PointPatterns.Tests/Fixtures.
# spatstat (GPL) solo se usa aqui para producir valores de referencia;
# su codigo no se porta ni se distribuye con el add-in.

suppressMessages({
  library(spatstat)
  library(jsonlite)
})

out_dir <- file.path("tests", "PointPatterns.Tests", "Fixtures")
dir.create(out_dir, recursive = TRUE, showWarnings = FALSE)

window_json <- function(W) {
  W <- as.owin(W)
  if (W$type == "rectangle") {
    rings <- list(list(
      x = c(W$xrange[1], W$xrange[2], W$xrange[2], W$xrange[1]),
      y = c(W$yrange[1], W$yrange[1], W$yrange[2], W$yrange[2])))
  } else {
    rings <- lapply(W$bdry, function(b) list(x = b$x, y = b$y))
  }
  list(type = W$type, rings = rings, area = area(W), perimeter = perimeter(W),
       xrange = W$xrange, yrange = W$yrange)
}

# Correccion de borde de referencia para ventanas no rectangulares.
#
# En un poligono, spatstat calcula e(x) (masa del kernel dentro de W) con una convolucion FFT sobre una
# mascara de pixeles. Esa aproximacion se aleja del valor real: con la mascara de 128 pixeles por defecto
# el error ronda el 2 %, y con sigma grande (del orden del tamano de W) supera el 10 % aun con 1024 pixeles.
# Por eso la referencia calcula e(x) con integracion numerica adaptativa (integrate de R, QUADPACK):
# W se descompone en triangulos (x, a, b), uno por arista, y en polares centradas en x la masa gaussiana
# del triangulo es (1/2pi) * integral de 1 - exp(-r(phi)^2 / 2 sigma^2) en phi.
# El numerador sum_j k(x_i - x_j) es el de spatstat (exacto).
quadrature <- function(W) {
  lapply(as.owin(W)$bdry, function(b) list(x = b$x, y = b$y))
}

triangle_mass <- function(px, py, ax, ay, bx, by, s) {
  ux <- ax - px; uy <- ay - py; vx <- bx - px; vy <- by - py
  cr <- ux * vy - uy * vx
  delta <- atan2(cr, ux * vx + uy * vy)
  len <- sqrt((bx - ax)^2 + (by - ay)^2)
  d <- abs(cr) / len
  if (delta == 0 || d < 1e-300) return(0)
  nx <- -(by - ay) / len; ny <- (bx - ax) / len
  if (nx * ux + ny * uy < 0) { nx <- -nx; ny <- -ny }
  beta0 <- atan2(nx * uy - ny * ux, nx * ux + ny * uy)
  f <- function(phi) -expm1(-(d / cos(beta0 + sign(delta) * phi))^2 / (2 * s^2))
  sign(delta) * integrate(f, 0, abs(delta), rel.tol = 1e-12, abs.tol = 1e-15, subdivisions = 1000L)$value / (2 * pi)
}

edge_mass <- function(px, py, rings, s) {
  total <- 0; signed <- 0
  for (r in rings) {
    n <- length(r$x)
    for (i in seq_len(n)) {
      j <- if (i == 1) n else i - 1
      total <- total + triangle_mass(px, py, r$x[j], r$y[j], r$x[i], r$y[i], s)
      signed <- signed + (r$x[j] * r$y[i] - r$x[i] * r$y[j]) / 2
    }
  }
  sign(signed) * total
}

edge_reference <- function(X, s, quad) {
  e <- sapply(seq_len(npoints(X)), function(i) edge_mass(X$x[i], X$y[i], quad, s))
  K <- outer(X$x, X$x, function(a, b) dnorm(a - b, sd = s)) * outer(X$y, X$y, function(a, b) dnorm(a - b, sd = s))
  diag(K) <- 0
  list(uniform = as.numeric(K %*% rep(1, npoints(X))) / e,
       diggle = as.numeric(K %*% (1 / e)))
}

fixture <- function(name, X, sigmas, quadrats = list(c(3, 3), c(4, 2))) {
  W <- Window(X)
  isrect <- W$type == "rectangle"
  quad <- if (isrect) NULL else quadrature(W)
  res <- list(
    name = name,
    window = window_json(W),
    points = list(x = X$x, y = X$y),
    n = npoints(X),
    intensity = intensity(X),
    nndist = nndist(X)
  )

  # Clark-Evans
  ce <- list(naive = clarkevans(X, correction = "none"))
  t0 <- clarkevans.test(X, correction = "none", alternative = "two.sided")
  ce$p_naive <- t0$p.value
  ce$p_naive_clustered <- clarkevans.test(X, correction = "none", alternative = "clustered")$p.value
  ce$p_naive_regular <- clarkevans.test(X, correction = "none", alternative = "regular")$p.value
  if (isrect) {
    ce$donnelly <- clarkevans(X, correction = "Donnelly")
    ce$p_donnelly <- clarkevans.test(X, correction = "Donnelly")$p.value
  }
  res$clarkevans <- ce

  # Test de cuadrantes (chi-cuadrado de Pearson)
  res$quadrat <- lapply(quadrats, function(q) {
    qt <- quadrat.test(X, nx = q[1], ny = q[2])
    list(nx = q[1], ny = q[2],
         observed = as.numeric(qt$observed), expected = as.numeric(qt$expected),
         X2 = unname(qt$statistic), df = unname(qt$parameter), p = qt$p.value)
  })

  # Kernel en los puntos
  res$kernel <- list()
  for (s in sigmas) {
    for (k in c("gaussian", "quartic")) {
      entry <- list(
        kernel = k, sigma = s,
        noedge = as.numeric(density(X, sigma = s, kernel = k, at = "points", edge = FALSE, leaveoneout = FALSE)),
        noedge_loo = as.numeric(density(X, sigma = s, kernel = k, at = "points", edge = FALSE, leaveoneout = TRUE)))
      if (k == "gaussian") {
        if (isrect) {
          entry$edge_loo <- as.numeric(density(X, sigma = s, at = "points", edge = TRUE, leaveoneout = TRUE))
          entry$edge_diggle_loo <- as.numeric(density(X, sigma = s, at = "points", edge = TRUE, diggle = TRUE, leaveoneout = TRUE))
        } else {
          ref <- edge_reference(X, s, quad)
          entry$edge_loo <- ref$uniform
          entry$edge_diggle_loo <- ref$diggle
        }
      }
      res$kernel[[length(res$kernel) + 1]] <- entry
    }
  }

  # Kernel en la grilla (spatstat discretiza los puntos en pixeles: comparacion aproximada)
  s <- sigmas[1]
  img0 <- density(X, sigma = s, edge = FALSE, dimyx = c(64, 64))
  img1 <- density(X, sigma = s, edge = TRUE, dimyx = c(64, 64))
  res$pixels <- list(sigma = s, xcol = img0$xcol, yrow = img0$yrow,
                     noedge = as.numeric(t(img0$v)), edge = as.numeric(t(img1$v)))

  # Anchos de banda
  bp <- bw.ppl(X, ns = 16)
  h <- as.numeric(attr(bp, "h"))
  cv <- as.numeric(attr(bp, "cv"))
  if (!isrect) {
    # Mismos candidatos que spatstat; criterio recalculado con la cuadratura de referencia.
    cv <- sapply(h, function(s) sum(log(edge_reference(X, s, quad)$uniform)))
  }
  res$bandwidth <- list(
    scott = as.numeric(bw.scott(X)),
    scott_iso = as.numeric(bw.scott(X, isotropic = TRUE)),
    ppl = h[which.max(cv)],
    ppl_sigma = h,
    ppl_cv = cv)

  path <- file.path(out_dir, paste0(name, ".json"))
  writeLines(toJSON(res, auto_unbox = TRUE, digits = NA, null = "null", na = "null", pretty = FALSE), path)
  cat("escrito", path, "\n")
}

fixture("cells", cells, sigmas = c(0.1, 0.05))
fixture("redwood", redwood, sigmas = c(0.1, 0.05))
fixture("japanesepines", japanesepines, sigmas = c(0.1, 0.05))
set.seed(20261127)
fixture("letterR_uniform", runifpoint(80, letterR), sigmas = c(0.3, 0.15))
