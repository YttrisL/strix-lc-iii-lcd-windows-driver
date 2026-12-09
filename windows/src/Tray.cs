using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace StrixLcd
{
    // System tray icon: status tooltip, quick access to the config and the log, and Exit.
    static class Tray
    {
        const int MaxTooltip = 63;

        public static void Run(Daemon daemon)
        {
            Application.EnableVisualStyles();

            using (NotifyIcon icon = new NotifyIcon())
            using (ContextMenuStrip menu = new ContextMenuStrip())
            using (Timer refresh = new Timer())
            {
                menu.Items.Add("Open config", null, delegate { OpenConfig(); });
                menu.Items.Add("Open log", null, delegate { OpenFile(Log.FilePath); });
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("Exit", null, delegate { Application.ExitThread(); });

                icon.Icon = MakeIcon();
                icon.ContextMenuStrip = menu;
                icon.Text = Tooltip(daemon);
                icon.Visible = true;

                refresh.Interval = 2000;
                refresh.Tick += delegate { icon.Text = Tooltip(daemon); };
                refresh.Start();

                SystemEvents.SessionEnding += delegate { Application.ExitThread(); };

                Application.Run();
                refresh.Stop();
                icon.Visible = false;
            }
        }

        static string Tooltip(Daemon daemon)
        {
            string text = "Strix LCD: " + daemon.Status;
            return text.Length <= MaxTooltip ? text : text.Substring(0, MaxTooltip);
        }

        static void OpenConfig()
        {
            string path = ConfigFile.FilePath;
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, ConfigFile.Sample);
            }
            OpenFile(path);
        }

        static void OpenFile(string path)
        {
            if (!File.Exists(path))
            {
                MessageBox.Show(path + " does not exist yet.", "strix-lcd");
                return;
            }
            Process.Start("notepad.exe", "\"" + path + "\"");
        }

        static Icon MakeIcon()
        {
            using (Bitmap bitmap = new Bitmap(32, 32))
            using (Graphics canvas = Graphics.FromImage(bitmap))
            {
                canvas.SmoothingMode = SmoothingMode.AntiAlias;
                canvas.Clear(Color.Transparent);
                using (Brush disc = new SolidBrush(Color.FromArgb(32, 36, 44))) canvas.FillEllipse(disc, 1, 1, 29, 29);
                using (Pen ring = new Pen(Color.FromArgb(0, 190, 255), 3)) canvas.DrawEllipse(ring, 3, 3, 25, 25);
                using (Brush core = new SolidBrush(Color.FromArgb(0, 190, 255))) canvas.FillEllipse(core, 11, 11, 10, 10);
                return Icon.FromHandle(bitmap.GetHicon()); // one icon for the whole process lifetime
            }
        }
    }
}
