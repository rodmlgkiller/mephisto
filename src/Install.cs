using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Mephisto
{
    // Mephisto.exe needs the folder "assets" next to it. Opened from inside the ZIP (browser, Explorer, WinRAR...) often only
    // the exe is copied to a temporary folder: no templates, and the presets and settings would be lost with that folder.
    public static class Install
    {
        // Names of the templates this build was made with (build.bat embeds the list); empty in other builds.
        public static List<string> Expected()
        {
            var names = new List<string>();
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("templates.lst"))
            {
                if (s == null) return names;
                using (var r = new StreamReader(s))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                        if (line.Trim().Length > 0) names.Add(line.Trim());
                }
            }
            return names;
        }

        public static List<string> Missing() { return Expected().Where(n => !Assets.Has(n)).ToList(); }

        static bool InTempFolder
        {
            get
            {
                string app = Paths.App + "\\";
                if (app.IndexOf("\\AppData\\Local\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                try { return app.StartsWith(Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
                catch { return false; }
            }
        }

        // What to tell the user when the program opens, or null. fatal: it cannot work at all.
        public static string Problem(out bool fatal)
        {
            fatal = false;
            string howTo = "1. Clic derecho en el ZIP → «Extraer todo…»\n" +
                "2. Entra en la carpeta extraída y abre ahí Mephisto.exe, sin sacarlo de ella.\n\nCarpeta desde la que se ha abierto:\n" + Paths.App;
            if (!Assets.Names.Any())
            {
                fatal = true;
                return "Falta la carpeta «assets», que tiene que estar junto a Mephisto.exe. Sin ella no puede reconocer el juego.\n\n" +
                    "Lo más probable es que hayas abierto Mephisto.exe desde dentro del ZIP, sin descomprimirlo:\n\n" + howTo;
            }
            var missing = Missing();
            if (missing.Count > 0)
                return "En la carpeta «assets» faltan " + missing.Count + " imágenes que usa esta versión (" + Program.Version + "): " +
                    string.Join(", ", missing.Take(4)) + (missing.Count > 4 ? "…" : "") + "\n\n" +
                    "Pasa si el ZIP no se descomprimió entero, o si se copió solo el Mephisto.exe nuevo sobre una versión anterior. " +
                    "Mephisto fallará cuando las necesite: descomprime el ZIP entero en una carpeta nueva. Para conservar lo tuyo, " +
                    "copia ahí la carpeta «presets» y el archivo «settings.json» de la anterior.\n\nCarpeta: " + Paths.App;
            if (InTempFolder)
                return "Mephisto se ha abierto desde una carpeta temporal, seguramente desde dentro del ZIP. Funciona, pero tus presets y " +
                    "ajustes se borrarán con esa carpeta:\n\n" + howTo;
            return null;
        }
    }
}
