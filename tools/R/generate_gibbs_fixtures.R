# Genera los resultados de referencia de la fase 5 (modelos de Gibbs y de Cox).
#
# Uso (desde la raiz del repositorio):
#   Rscript tools/R/generate_gibbs_fixtures.R [cells] [redwood] [amacrine]
#
# Escribe tests/PointPatterns.Tests/Fixtures/gibbs_<nombre>.json.
#  - Gibbs (ppm): coeficientes, covarianza (vcov de Coeurjolly-Rubak), log-pseudoverosimilitud, AIC de Takeuchi,
#    distancia de borde y perfil de r (profilepl).
#  - Cox (kppm, contraste minimo): funcion observada, parametros, valor del contraste y curva ajustada. Se
#    ajusta con una tolerancia muy chica para que la referencia sea el minimo del contraste.
#  - bei: kppm con tendencia (bei ~ elev + grad): K inhomogenea con la intensidad del Poisson, coeficientes de la
#    tendencia y media de mu sobre la ventana. Los puntos y las covariables salen de models_bei.json.
# spatstat (GPL) solo se usa aqui para producir valores de referencia; su codigo no se porta.

suppressMessages({
  library(spatstat)
  library(jsonlite)
})

fix_dir <- file.path("tests", "PointPatterns.Tests", "Fixtures")
GC <- list(epsilon = 1e-14, maxit = 200)
CTRL <- list(reltol = 1e-14, maxit = 20000)

window_json <- function(W) {
  if (W$type == "rectangle") {
    list(type = "rectangle", rings = list(list(x = W$xrange[c(1, 2, 2, 1)], y = W$yrange[c(1, 1, 2, 2)])))
  } else {
    list(type = "polygonal", rings = lapply(W$bdry, function(b) list(x = b$x, y = b$y)))
  }
}

gibbs_json <- function(fit) {
  co <- coef(fit)
  V <- vcov(fit)
  list(names = I(names(co)), coef = I(unname(co)), se = I(unname(sqrt(diag(V)))),
       vcov = unname(lapply(seq_len(nrow(V)), function(i) I(unname(V[i, ])))),
       logpl = as.numeric(logLik(fit, warn = FALSE)), aic = AIC(fit), rbord = fit$rbord,
       hc = if (!is.null(fit$interaction$par$hc)) fit$interaction$par$hc else NULL,
       hradii = if (!is.null(fit$interaction$par$hradii)) unname(lapply(seq_len(nrow(fit$interaction$par$hradii)),
                  function(i) I(unname(fit$interaction$par$hradii[i, ])))) else NULL)
}

cox_json <- function(fit, stat) {
  mc <- fit$Fit$mcfit
  fv <- as.data.frame(mc$fit)
  # Con tendencia, mu es una imagen: en modelpar queda en null y se exporta su media aparte (mu_mean).
  list(statistic = stat, par = as.list(mc$par), modelpar = as.list(mc$modelpar),
       value = mc$opt$value, rmin = mc$ctrl$rmin, rmax = mc$ctrl$rmax,
       r = fv$r, obs = fv[[3]], fit = fv$fit, lambda = intensity(fit$X),
       mu_mean = if (is.im(fit$mu)) mean(fit$mu) else fit$mu)
}

points_json <- function(X) list(x = X$x, y = X$y)

write_fixture <- function(res, name) {
  path <- file.path(fix_dir, paste0("gibbs_", name, ".json"))
  writeLines(toJSON(res, auto_unbox = TRUE, digits = NA, null = "null", na = "null", pretty = FALSE), path)
  cat("escrito", path, "\n")
}

gen_cells <- function() {
  X <- cells
  rs <- seq(0.05, 0.15, by = 0.01)
  pr <- profilepl(data.frame(r = rs), Strauss, X ~ 1, gcontrol = GC)
  list(points = points_json(X), window = window_json(Window(X)),
       models = list(
         strauss = gibbs_json(ppm(X ~ 1, Strauss(0.1), gcontrol = GC)),
         strauss_x = gibbs_json(ppm(X ~ x, Strauss(0.1), gcontrol = GC)),
         hardcore = gibbs_json(ppm(X ~ 1, Hardcore(), gcontrol = GC)),
         strausshard = gibbs_json(ppm(X ~ 1, StraussHard(0.1, 0.05), gcontrol = GC)),
         strauss_small = gibbs_json(ppm(X ~ 1, Strauss(0.07), gcontrol = GC))),
       profile = list(r = rs, logpl = pr$prof, best = pr$param$r[which.max(pr$prof)],
                      fit = gibbs_json(pr$fit)))
}

gen_redwood <- function() {
  X <- redwood
  list(points = points_json(X), window = window_json(Window(X)),
       models = list(geyer = gibbs_json(ppm(X ~ 1, Geyer(0.05, 2), gcontrol = GC))),
       cox = list(
         thomas_K = cox_json(kppm(X ~ 1, "Thomas", control = CTRL), "K"),
         matclust_K = cox_json(kppm(X ~ 1, "MatClust", control = CTRL), "K"),
         lgcp_K = cox_json(kppm(X ~ 1, "LGCP", control = CTRL), "K"),
         thomas_pcf = cox_json(kppm(X ~ 1, "Thomas", statistic = "pcf", control = CTRL), "pcf")))
}

gen_bei <- function() {
  X <- bei
  fit <- function(cl) kppm(X ~ elev + grad, cl, data = bei.extra, control = CTRL, gcontrol = GC)
  th <- fit("Thomas")
  list(trend = list(names = I(names(coef(th))), coef = I(unname(coef(th)))),
       cox = list(
         thomas_K = cox_json(th, "K"),
         matclust_K = cox_json(fit("MatClust"), "K"),
         lgcp_K = cox_json(fit("LGCP"), "K")))
}

gen_amacrine <- function() {
  X <- amacrine
  list(points = points_json(X), marks = as.character(marks(X)), types = levels(marks(X)), window = window_json(Window(X)),
       models = list(
         multistrauss = gibbs_json(ppm(X ~ marks, MultiStrauss(matrix(0.04, 2, 2)), gcontrol = GC)),
         multihard = gibbs_json(ppm(X ~ marks, MultiHard(), gcontrol = GC))))
}

args <- commandArgs(trailingOnly = TRUE)
if (length(args) == 0) args <- c("cells", "redwood", "amacrine")
for (a in args) {
  res <- switch(a, cells = gen_cells(), redwood = gen_redwood(), amacrine = gen_amacrine(), bei = gen_bei(), stop("dataset desconocido: ", a))
  write_fixture(res, a)
}
