using System;
using System.Globalization;
using System.IO;

internal static class Calibration
{
    private static readonly object Sync = new object();
    private static DateTime loadedStamp = DateTime.MinValue;
    private static double cyan = 1.0;
    private static double magenta = 1.0;
    private static double yellow = 1.0;
    private static double black = 1.0;

    public static string DefaultPath
    {
        get
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "R330InkBridge",
                "calibration.ini");
        }
    }

    public static double Gain(byte outputColor)
    {
        lock (Sync)
        {
            ReloadIfChanged();
            switch (outputColor)
            {
                case 2: return cyan;
                case 1: return magenta;
                case 18: return yellow;
                case 17: return black;
                default: return 1.0;
            }
        }
    }

    public static string Describe()
    {
        lock (Sync)
        {
            ReloadIfChanged();
            return "密度补偿 C=" + cyan.ToString("0.00", CultureInfo.InvariantCulture) +
                   "，M=" + magenta.ToString("0.00", CultureInfo.InvariantCulture) +
                   "，Y=" + yellow.ToString("0.00", CultureInfo.InvariantCulture) +
                   "，K=" + black.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }

    public static bool AnyActive()
    {
        lock (Sync)
        {
            ReloadIfChanged();
            return Math.Abs(cyan - 1.0) > 0.001 || Math.Abs(magenta - 1.0) > 0.001 ||
                   Math.Abs(yellow - 1.0) > 0.001 || Math.Abs(black - 1.0) > 0.001;
        }
    }

    private static void ReloadIfChanged()
    {
        string path = DefaultPath;
        DateTime stamp;
        try
        {
            stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
        }
        catch (IOException)
        {
            return;
        }
        if (stamp == loadedStamp)
            return;

        loadedStamp = stamp;
        cyan = magenta = yellow = black = 1.0;
        if (stamp == DateTime.MinValue)
            return;

        foreach (string rawLine in File.ReadAllLines(path))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";"))
                continue;
            int split = line.IndexOf('=');
            if (split <= 0)
                continue;
            string key = line.Substring(0, split).Trim();
            string value = line.Substring(split + 1).Trim();
            double parsed;
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                continue;
            if (parsed < 0.50 || parsed > 1.50)
                continue;
            switch (key.ToLowerInvariant())
            {
                case "cyan": cyan = parsed; break;
                case "magenta": magenta = parsed; break;
                case "yellow": yellow = parsed; break;
                case "black": black = parsed; break;
            }
        }
    }
}
