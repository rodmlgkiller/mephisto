using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Mephisto
{
    public static class Paths
    {
        static string app;

        // Folder of the exe (assets live here). The data folder falls back to %LOCALAPPDATA% if it is not writable.
        public static string App
        {
            get
            {
                if (app == null)
                {
                    app = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
                    // tools\mcli.exe uses the assets of the main folder
                    string parent = Path.GetDirectoryName(app);
                    if (!Directory.Exists(Path.Combine(app, "assets")) && parent != null && Directory.Exists(Path.Combine(parent, "assets")))
                        app = parent;
                }
                return app;
            }
        }

        static string data;
        public static string Data
        {
            get
            {
                if (data != null) return data;
                string d = App;
                try
                {
                    string probe = Path.Combine(d, ".write_test");
                    File.WriteAllText(probe, "x");
                    File.Delete(probe);
                }
                catch
                {
                    d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mephisto");
                }
                data = d;
                return data;
            }
        }

        public static string Dir(string name)
        {
            string p = Path.Combine(Data, name);
            if (!Directory.Exists(p)) Directory.CreateDirectory(p);
            return p;
        }

        public static string Presets { get { return Dir("presets"); } }
        public static string Logs { get { return Dir("logs"); } }
        public static string Debug { get { return Dir("debug"); } }
        public static string Settings { get { return Path.Combine(Data, "settings.json"); } }
    }

    public static class Log
    {
        static readonly object gate = new object();
        static string file;
        public static event Action<string> Line;

        public static void Info(string msg) { Write("INFO", msg); }
        public static void Warn(string msg) { Write("WARN", msg); }
        public static void Error(string msg) { Write("ERROR", msg); }

        public static void Write(string level, string msg)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + " " + (level == "INFO" ? "" : level + " ") + msg;
            lock (gate)
            {
                try
                {
                    if (file == null) file = Path.Combine(Paths.Logs, "mephisto_" + DateTime.Now.ToString("yyyy-MM-dd") + ".log");
                    File.AppendAllText(file, line + Environment.NewLine, Encoding.UTF8);
                }
                catch { }
            }
            var h = Line;
            if (h != null) { try { h(line); } catch { } }
            if (Program.ConsoleMode) Console.WriteLine(line);
        }
    }

    public static class Json
    {
        static JavaScriptSerializer Ser()
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = 16 * 1024 * 1024;
            return s;
        }

        public static string Serialize(object o) { return Pretty(Ser().Serialize(o)); }
        public static T Deserialize<T>(string text) { return Ser().Deserialize<T>(text); }
        public static object Parse(string text) { return Ser().DeserializeObject(text); }

        // Indents the compact output of JavaScriptSerializer so preset files are readable/editable.
        public static string Pretty(string json)
        {
            var sb = new StringBuilder();
            int indent = 0;
            bool str = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (str)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < json.Length) { sb.Append(json[++i]); continue; }
                    if (c == '"') str = false;
                    continue;
                }
                switch (c)
                {
                    case '"': str = true; sb.Append(c); break;
                    case '{':
                    case '[':
                        sb.Append(c);
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) { sb.Append(json[++i]); break; }
                        indent++; sb.Append('\n').Append(' ', indent * 2); break;
                    case '}':
                    case ']':
                        indent--; sb.Append('\n').Append(' ', indent * 2).Append(c); break;
                    case ',': sb.Append(c).Append('\n').Append(' ', indent * 2); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }

    // Stop request raised inside bot code when the user stops the run.
    public class StopException : Exception
    {
        public StopException(string msg) : base(msg) { }
    }
}
