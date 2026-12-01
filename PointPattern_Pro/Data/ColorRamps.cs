using ArcGIS.Core.CIM;
using ArcGIS.Desktop.Core;
using ArcGIS.Desktop.Mapping;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PointPattern_Pro.Data
{
    /// <summary>Rampas de color de los estilos del sistema de ArcGIS Pro. Llamar dentro de QueuedTask.Run.</summary>
    internal static class ColorRamps
    {
        public const string ColdToHot = "Cold to Hot Diverging";

        /// <summary>
        /// Busca una rampa por nombre en los estilos del proyecto (primero «ArcGIS Colors»). Si no está, devuelve una
        /// rampa equivalente escrita a mano (azul → amarillo claro → rojo) y deja un aviso en el registro.
        /// </summary>
        public static CIMColorRamp Find(string name, bool inverted = false)
        {
            CIMColorRamp ramp = null;
            try
            {
                var styles = Project.Current?.GetItems<StyleProjectItem>().ToList() ?? new List<StyleProjectItem>();
                foreach (var style in styles.OrderByDescending(s => string.Equals(s.Name, "ArcGIS Colors", StringComparison.OrdinalIgnoreCase)))
                {
                    var items = style.SearchColorRamps(name);
                    var item = items?.FirstOrDefault(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (item?.ColorRamp != null)
                    {
                        ramp = item.ColorRamp;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                ActionLog.Warning("Simbología", $"no se pudieron leer los estilos del proyecto: {ex.Message}");
            }
            if (ramp == null)
            {
                ActionLog.Warning("Simbología", $"no se encontró la rampa «{name}» en los estilos del proyecto (agregue el estilo «ArcGIS Colors»); se usa una rampa equivalente azul → amarillo → rojo");
                ramp = Fallback();
            }
            return inverted ? Invert(ramp) : ramp;
        }

        /// <summary>Equivalente de «Cold to Hot Diverging»: azul → amarillo claro → rojo.</summary>
        private static CIMColorRamp Fallback()
        {
            CIMLinearContinuousColorRamp Part(CIMColor a, CIMColor b) => new()
            {
                FromColor = a,
                ToColor = b,
                ColorSpace = new CIMICCColorSpace { URL = "Default RGB" },
            };
            var blue = CIMColor.CreateRGBColor(44, 123, 182);
            var mid = CIMColor.CreateRGBColor(255, 255, 191);
            var red = CIMColor.CreateRGBColor(215, 25, 28);
            return new CIMMultipartColorRamp
            {
                ColorRamps = new CIMColorRamp[] { Part(blue, mid), Part(mid, red) },
                Weights = new[] { 0.5, 0.5 },
                ColorSpace = new CIMICCColorSpace { URL = "Default RGB" },
            };
        }

        /// <summary>La misma rampa recorrida al revés.</summary>
        public static CIMColorRamp Invert(CIMColorRamp ramp)
        {
            switch (ramp)
            {
                case CIMMultipartColorRamp m:
                    return new CIMMultipartColorRamp
                    {
                        ColorRamps = (m.ColorRamps ?? Array.Empty<CIMColorRamp>()).Reverse().Select(Invert).ToArray(),
                        Weights = m.Weights?.Reverse().ToArray(),
                        ColorSpace = m.ColorSpace,
                    };
                case CIMLinearContinuousColorRamp l:
                    return new CIMLinearContinuousColorRamp { FromColor = l.ToColor, ToColor = l.FromColor, ColorSpace = l.ColorSpace };
                case CIMPolarContinuousColorRamp p:
                    return new CIMPolarContinuousColorRamp
                    {
                        FromColor = p.ToColor, ToColor = p.FromColor, ColorSpace = p.ColorSpace, PolarDirection = p.PolarDirection,
                    };
                case CIMFixedColorRamp f:
                    return new CIMFixedColorRamp { Colors = f.Colors?.Reverse().ToArray(), ColorSpace = f.ColorSpace };
                default:
                    return ramp;
            }
        }

        /// <summary>Aplica la rampa al colorizador de estiramiento de una capa ráster, conservando el tipo de estiramiento.</summary>
        public static void ApplyToRaster(RasterLayer layer, CIMColorRamp ramp)
        {
            try
            {
                if (layer.GetColorizer() is CIMRasterStretchColorizer stretch)
                {
                    stretch.ColorRamp = ramp;
                    layer.SetColorizer(stretch);
                }
                else ActionLog.Warning("Simbología", $"la capa «{layer.Name}» no usa un estiramiento: se deja su simbología");
            }
            catch (Exception ex)
            {
                ActionLog.Warning("Simbología", $"no se pudo aplicar la rampa a «{layer.Name}»: {ex.Message}");
            }
        }
    }
}
