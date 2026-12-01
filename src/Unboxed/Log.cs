using System;
using System.IO;
using System.Text;

namespace Unboxed
{
    /// <summary>Writes to %ProgramData%\Unboxed\logs and forwards each line to the UI / console.</summary>
    public static class Log
    {
        private static readonly object Sync = new object();
        private static string _file;

        public static event Action<string> LineWritten;

        public static string FilePath { get { return _file; } }

        public static string DataFolder
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "Unboxed");
            }
        }

        public static void Init()
        {
            try
            {
                var dir = Path.Combine(DataFolder, "logs");
                Directory.CreateDirectory(dir);
                _file = Path.Combine(dir, "log-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            }
            catch
            {
                _file = Path.Combine(Path.GetTempPath(), "Unboxed-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            }
        }

        public static void Info(string message) { Write("INFO ", message); }
        public static void Warn(string message) { Write("WARN ", message); }
        public static void Error(string message) { Write("ERROR", message); }

        private static void Write(string level, string message)
        {
            var line = DateTime.Now.ToString("HH:mm:ss") + " " + level + " " + message;
            lock (Sync)
            {
                if (_file != null)
                {
                    try { File.AppendAllText(_file, line + Environment.NewLine, Encoding.UTF8); }
                    catch { /* logging must never crash the app */ }
                }
            }
            var handler = LineWritten;
            if (handler != null)
            {
                try { handler(line); } catch { }
            }
        }
    }
}
