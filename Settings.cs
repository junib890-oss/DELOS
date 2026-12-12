using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Web.Script.Serialization;

namespace Delos
{
    public sealed class ProfileConfig
    {
        public string Name = "PowerShell";
        public string Guid = "{00000000-0000-0000-0000-000000000000}";
        public string Commandline = "powershell.exe";
        public string StartingDirectory = "%USERPROFILE%";
        public string ColorScheme = "";
        public string FontFace = "";
        public int FontSize = 0;
        public string TabTitle = "";

        public ProfileConfig() { }
        public ProfileConfig(string name, string guid, string cmd)
        {
            Name = name; Guid = guid; Commandline = cmd;
        }
    }

    public sealed class ColorSchemeConfig
    {
        public string Background = "#0A0714";
        public string Foreground = "#E8E3F8";
        public string CursorColor = "#7DF9FF";
        public string SelectionBackground = "#5B3BA8";
        public string Black = "#1B1530";
        public string Red = "#FF6188";
        public string Green = "#5EEAD4";
        public string Yellow = "#FFD98E";
        public string Blue = "#7AA2FF";
        public string Purple = "#C08BFF";
        public string Cyan = "#67E8F9";
        public string White = "#D8D2EC";
        public string BrightBlack = "#4A4166";
        public string BrightRed = "#FF8FB0";
        public string BrightGreen = "#8CF5E3";
        public string BrightYellow = "#FFE9B8";
        public string BrightBlue = "#A9C2FF";
        public string BrightPurple = "#DDB8FF";
        public string BrightCyan = "#A5F3FC";
        public string BrightWhite = "#FFFFFF";
    }

    public sealed class SettingsConfig
    {
        public string DefaultProfile = "{9A7B2F1C-DELOS-POWERSHELL-0001}";
        public double Opacity = 0.97;
        public int Scrollback = 10000;
        public string FontFace = "Cascadia Mono";
        public int FontSize = 13;
        public bool CursorBlink = true;
        public string CursorShape = "bar";
        public bool ConfirmClose = true;
        public List<ProfileConfig> Profiles;
        public ColorSchemeConfig ColorScheme;
    }

    public sealed class Palette
    {
        public Color[] Ansi = new Color[16];
        public Color Background;
        public Color Foreground;
        public Color Cursor;
        public Color CursorText;
        public Color Selection;

        public static Palette FromConfig(ColorSchemeConfig c)
        {
            Palette p = new Palette();
            p.Background = Parse(c.Background, Color.FromArgb(10, 7, 20));
            p.Foreground = Parse(c.Foreground, Color.FromArgb(232, 227, 248));
            p.Cursor = Parse(c.CursorColor, Color.FromArgb(125, 249, 255));
            p.Selection = Parse(c.SelectionBackground, Color.FromArgb(91, 59, 168));
            p.CursorText = p.Background;
            p.Ansi[0] = Parse(c.Black, Color.Black);
            p.Ansi[1] = Parse(c.Red, Color.Red);
            p.Ansi[2] = Parse(c.Green, Color.Green);
            p.Ansi[3] = Parse(c.Yellow, Color.Yellow);
            p.Ansi[4] = Parse(c.Blue, Color.Blue);
            p.Ansi[5] = Parse(c.Purple, Color.Magenta);
            p.Ansi[6] = Parse(c.Cyan, Color.Cyan);
            p.Ansi[7] = Parse(c.White, Color.White);
            p.Ansi[8] = Parse(c.BrightBlack, Color.Gray);
            p.Ansi[9] = Parse(c.BrightRed, Color.LightSalmon);
            p.Ansi[10] = Parse(c.BrightGreen, Color.LightGreen);
            p.Ansi[11] = Parse(c.BrightYellow, Color.LightYellow);
            p.Ansi[12] = Parse(c.BrightBlue, Color.LightSkyBlue);
            p.Ansi[13] = Parse(c.BrightPurple, Color.Violet);
            p.Ansi[14] = Parse(c.BrightCyan, Color.PaleTurquoise);
            p.Ansi[15] = Parse(c.BrightWhite, Color.White);
            return p;
        }

        public Color Indexed(int i)
        {
            if (i < 0) i = 0;
            if (i < 16) return Ansi[i];
            if (i < 232)
            {
                int n = i - 16;
                int r = n / 36, gg = (n / 6) % 6, b = n % 6;
                return Color.FromArgb(r == 0 ? 0 : 55 + r * 40, gg == 0 ? 0 : 55 + gg * 40, b == 0 ? 0 : 55 + b * 40);
            }
            int v = 8 + (i - 232) * 10;
            if (v > 255) v = 255;
            return Color.FromArgb(v, v, v);
        }

        public static Color Parse(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex)) return fallback;
            try
            {
                string s = hex.Trim();
                if (s.StartsWith("#")) s = s.Substring(1);
                if (s.Length == 8)
                {
                    return Color.FromArgb(
                        Convert.ToInt32(s.Substring(0, 2), 16),
                        Convert.ToInt32(s.Substring(2, 2), 16),
                        Convert.ToInt32(s.Substring(4, 2), 16),
                        Convert.ToInt32(s.Substring(6, 2), 16));
                }
                if (s.Length == 6)
                {
                    return Color.FromArgb(
                        Convert.ToInt32(s.Substring(0, 2), 16),
                        Convert.ToInt32(s.Substring(2, 2), 16),
                        Convert.ToInt32(s.Substring(4, 2), 16));
                }
            }
            catch { }
            return fallback;
        }
    }

    public static class SettingsStore
    {
        public static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DELOS"); }
        }

        public static string FilePath { get { return Path.Combine(Dir, "settings.json"); } }

        public static SettingsConfig Load()
        {
            SettingsConfig cfg = null;
            try
            {
                if (File.Exists(FilePath))
                {
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    cfg = ser.Deserialize<SettingsConfig>(File.ReadAllText(FilePath));
                }
            }
            catch { cfg = null; }

            if (cfg == null) cfg = new SettingsConfig();
            if (cfg.Profiles == null || cfg.Profiles.Count == 0) cfg.Profiles = DefaultProfiles();
            if (cfg.ColorScheme == null) cfg.ColorScheme = new ColorSchemeConfig();
            if (cfg.FontSize < 6 || cfg.FontSize > 40) cfg.FontSize = 13;
            if (cfg.Scrollback < 500 || cfg.Scrollback > 200000) cfg.Scrollback = 10000;
            if (cfg.Opacity < 0.5 || cfg.Opacity > 1.0) cfg.Opacity = 0.97;
            if (string.IsNullOrEmpty(cfg.DefaultProfile)) cfg.DefaultProfile = cfg.Profiles[0].Guid;
            if (!File.Exists(FilePath)) Save(cfg);
            return cfg;
        }

        public static void Save(SettingsConfig cfg)
        {
            try
            {
                if (!Directory.Exists(Dir)) Directory.CreateDirectory(Dir);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = int.MaxValue;
                File.WriteAllText(FilePath, ser.Serialize(cfg));
            }
            catch { }
        }

        public static List<ProfileConfig> DefaultProfiles()
        {
            List<ProfileConfig> list = new List<ProfileConfig>();
            ProfileConfig ps = new ProfileConfig("Windows PowerShell", "{9A7B2F1C-DELOS-POWERSHELL-0001}",
                "%SystemRoot%\\System32\\WindowsPowerShell\\v1.0\\powershell.exe");
            ps.ColorScheme = "Delos Galaxy";
            list.Add(ps);
            ProfileConfig cmd = new ProfileConfig("Command Prompt", "{9A7B2F1C-DELOS-CMD-0002}",
                "%SystemRoot%\\System32\\cmd.exe");
            list.Add(cmd);
            try
            {
                string pwsh = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PowerShell\\7\\pwsh.exe");
                if (File.Exists(pwsh))
                    list.Add(new ProfileConfig("PowerShell 7", "{9A7B2F1C-DELOS-PWSH-0003}", pwsh));
            }
            catch { }
            return list;
        }

        public static string Expand(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("%USERPROFILE%", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            return Environment.ExpandEnvironmentVariables(s);
        }
    }
}
