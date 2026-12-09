using System;
using System.IO;

namespace StrixLcd
{
    // Where the config and the log live. Per user normally. In --headless mode (the SYSTEM logon-less task)
    // they live in %ProgramData%\strix-lcd, so every account sees the same config and log.
    static class AppPaths
    {
        public static bool Shared;

        public static string ConfigFile
        {
            get
            {
                Environment.SpecialFolder root = Shared ? Environment.SpecialFolder.CommonApplicationData : Environment.SpecialFolder.ApplicationData;
                return Path.Combine(Environment.GetFolderPath(root), "strix-lcd", "config.json");
            }
        }

        public static string LogFile
        {
            get
            {
                Environment.SpecialFolder root = Shared ? Environment.SpecialFolder.CommonApplicationData : Environment.SpecialFolder.LocalApplicationData;
                return Path.Combine(Environment.GetFolderPath(root), "strix-lcd", "strix-lcd.log");
            }
        }
    }
}
