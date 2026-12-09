using System;
using System.IO;
using System.Text;

#pragma warning disable 0649 // ToConsole / Disabled are only set by the console and test builds

namespace StrixLcd
{
    // Minimal logger: a rotating file in %LOCALAPPDATA%\strix-lcd, plus the console when one is attached.
    // A Windows tray app has no stderr, so the file is the equivalent of "journalctl --user -u strix-lcd".
    static class Log
    {
        const long MaxBytes = 512 * 1024;
        static readonly object Gate = new object();
        static string file;

        public static bool ToConsole;
        public static bool Disabled; // the self-test must not write to the real log

        public static string FilePath
        {
            get
            {
                if (file == null) file = AppPaths.LogFile; // AppPaths.Shared is set before the first log line
                return file;
            }
        }

        public static void Info(string domain, string message) { Write("INFO", domain, message); }
        public static void Warn(string domain, string message) { Write("WARN", domain, message); }
        public static void Error(string domain, string message) { Write("ERROR", domain, message); }

        static void Write(string level, string domain, string message)
        {
            if (Disabled) return;
            string line = string.Format("{0:yyyy-MM-dd HH:mm:ss} [{1}] [{2}] {3}", DateTime.Now, level, domain, message);
            lock (Gate)
            {
                if (ToConsole) Console.Error.WriteLine(line);
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    Rotate();
                    File.AppendAllText(FilePath, line + Environment.NewLine, new UTF8Encoding(false));
                }
                catch (Exception)
                {
                    // Logging must never take the daemon down.
                }
            }
        }

        static void Rotate()
        {
            FileInfo info = new FileInfo(FilePath);
            if (!info.Exists || info.Length < MaxBytes) return;

            string old = FilePath + ".old";
            if (File.Exists(old)) File.Delete(old);
            File.Move(FilePath, old);
        }
    }
}
