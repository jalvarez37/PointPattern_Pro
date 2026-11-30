using ArcGIS.Desktop.Core;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace PointPattern_Pro.Data
{
    /// <summary>
    /// Registro de acciones del add-in en un archivo de texto, PointPattern_Pro.log, en la carpeta del proyecto
    /// (la carpeta de inicio del .aprx). Sin proyecto abierto, va a %LOCALAPPDATA%\PointPattern_Pro.
    /// Cada línea: fecha y hora | nivel | acción | detalle. El archivo se acumula; al pasar de 5 MB se renombra
    /// a PointPattern_Pro.1.log y se empieza otro.
    /// </summary>
    internal static class ActionLog
    {
        public const string FileName = "PointPattern_Pro.log";
        private const long MaxBytes = 5 * 1024 * 1024;
        private static readonly object Gate = new();

        public static string PathForCurrentProject
        {
            get
            {
                string folder = null;
                try { folder = Project.Current?.HomeFolderPath; } catch (Exception) { /* sin proyecto */ }
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                    folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PointPattern_Pro");
                return System.IO.Path.Combine(folder, FileName);
            }
        }

        public static void Info(string action, string detail = null) => Write("INFO", action, detail);
        public static void Warning(string action, string detail = null) => Write("AVISO", action, detail);
        public static void Error(string action, Exception ex) => Write("ERROR", action, ex?.GetType().Name + ": " + ex?.Message);

        private static void Write(string level, string action, string detail)
        {
            try
            {
                string path = PathForCurrentProject;
                string line = string.Join(" | ",
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    level, action, (detail ?? "").Replace("\r", " ").Replace("\n", " ")) + Environment.NewLine;
                lock (Gate)
                {
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > MaxBytes)
                    {
                        string old = System.IO.Path.ChangeExtension(path, ".1.log");
                        File.Copy(path, old, overwrite: true);
                        File.Delete(path);
                    }
                    File.AppendAllText(path, line, new UTF8Encoding(false));
                }
            }
            catch (Exception)
            {
                // El registro nunca debe interrumpir un análisis.
            }
        }

        /// <summary>Abre el registro con el editor de texto predeterminado.</summary>
        public static void Open()
        {
            string path = PathForCurrentProject;
            if (!File.Exists(path)) Info("Registro creado", path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
    }
}
