using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace DesktopHabitats
{
    internal enum Habitat
    {
        Riverscape,
        Reefscape
    }

    internal static class Habitats
    {
        public static readonly Habitat[] All = new Habitat[] { Habitat.Riverscape, Habitat.Reefscape };

        public static string Key(Habitat habitat)
        {
            return habitat == Habitat.Reefscape ? "reefscape" : "riverscape";
        }

        public static string Title(Habitat habitat)
        {
            return habitat == Habitat.Reefscape ? "Reefscape" : "Riverscape";
        }

        public static string Page(Habitat habitat)
        {
            return "/scenes/" + Key(habitat) + "/wallpaper.html";
        }

        public static Color Background(Habitat habitat)
        {
            return habitat == Habitat.Reefscape
                ? Color.FromArgb(11, 24, 37)
                : Color.FromArgb(8, 14, 12);
        }

        public static Habitat Parse(string value)
        {
            return string.Equals(value, "reefscape", StringComparison.OrdinalIgnoreCase)
                ? Habitat.Reefscape
                : Habitat.Riverscape;
        }
    }

    internal static class AppPaths
    {
        public static string DataDirectory
        {
            get
            {
                string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(root) && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("APPDATA")))
                    root = Environment.GetEnvironmentVariable("APPDATA");
                if (string.IsNullOrEmpty(root))
                    root = Path.GetTempPath();
                return Path.Combine(root, "Desktop Habitats");
            }
        }

        public static string SettingsFile
        {
            get { return Path.Combine(DataDirectory, "settings.json"); }
        }

        public static string LogFile
        {
            get { return Path.Combine(DataDirectory, "desktop-habitats.log"); }
        }

        public static string WebViewDataDirectory
        {
            get { return Path.Combine(DataDirectory, "WebView2"); }
        }

        public static string StillPicture
        {
            get
            {
                string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                if (string.IsNullOrEmpty(pictures))
                    pictures = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return Path.Combine(pictures, "Desktop Habitats.png");
            }
        }
    }

    internal static class Log
    {
        private static readonly object Gate = new object();

        public static void Write(string message)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine;
            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(AppPaths.DataDirectory);
                    File.AppendAllText(AppPaths.LogFile, line, Encoding.UTF8);
                }
                catch
                {
                }
            }
        }
    }

    internal sealed class AppSettings
    {
        public Habitat Habitat = Habitat.Riverscape;
        public bool? Paused;

        public static AppSettings Load()
        {
            AppSettings settings = new AppSettings();
            try
            {
                if (File.Exists(AppPaths.SettingsFile))
                {
                    string text = File.ReadAllText(AppPaths.SettingsFile, Encoding.UTF8);
                    Match habitat = Regex.Match(text, "\"habitat\"\\s*:\\s*\"([a-zA-Z]+)\"");
                    if (habitat.Success)
                        settings.Habitat = Habitats.Parse(habitat.Groups[1].Value);
                    Match paused = Regex.Match(text, "\"paused\"\\s*:\\s*(true|false|null)");
                    if (paused.Success && paused.Groups[1].Value != "null")
                        settings.Paused = paused.Groups[1].Value == "true";
                }
            }
            catch (Exception error)
            {
                Log.Write("settings read failed: " + error.Message);
            }
            return settings;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDirectory);
                string paused = Paused.HasValue ? (Paused.Value ? "true" : "false") : "null";
                string json = "{\"habitat\":\"" + Habitats.Key(Habitat) + "\",\"paused\":" + paused + "}" + Environment.NewLine;
                File.WriteAllText(AppPaths.SettingsFile, json, new UTF8Encoding(false));
            }
            catch (Exception error)
            {
                Log.Write("settings write failed: " + error.Message);
            }
        }
    }
}
