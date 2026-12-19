using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;

internal static class R330InkBridge
{
    private const int TestPageCount = 1;

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "test-print")
            {
                PrintTestPage(args[1]);
                return 0;
            }

            if (args.Length == 2 && args[0] == "inspect")
            {
                Inspect(args[1]);
                return 0;
            }

            if (args.Length == 3 && args[0] == "remap")
            {
                Escp2TransformResult result = Escp2Transformer.TransformFile(args[1], args[2]);
                Console.WriteLine(result.ToString());
                return 0;
            }

            if (args.Length > 0 && (args[0] == "run" || args[0] == "service") && (args.Length == 1 || args.Length == 4))
            {
                string capturePath = args.Length == 4 ? args[1] : DefaultDataPath("jobs\\capture.prn");
                string targetPrinter = args.Length == 4 ? args[2] : "Epson Stylus Photo R330";
                string logPath = args.Length == 4 ? args[3] : DefaultDataPath("bridge.log");
                return RunBridge(args[0] == "service", capturePath, targetPrinter, logPath);
            }

            if (args.Length >= 2 && args[0] == "gain")
            {
                WriteGain(args);
                return 0;
            }

            if (args.Length == 2 && args[0] == "planes")
            {
                Console.WriteLine(Escp2Transformer.Analyze(File.ReadAllBytes(args[1])));
                return 0;
            }

            Console.Error.WriteLine("用法：R330InkBridge.exe test-print <队列名>");
            Console.Error.WriteLine("      R330InkBridge.exe inspect <PRN文件>");
            Console.Error.WriteLine("      R330InkBridge.exe remap <输入PRN> <输出PRN>");
            Console.Error.WriteLine("      R330InkBridge.exe planes <PRN文件>");
            Console.Error.WriteLine("      R330InkBridge.exe run [捕获文件 实体队列 日志文件]");
            Console.Error.WriteLine("      R330InkBridge.exe service [捕获文件 实体队列 日志文件]");
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static int RunBridge(bool asService, string capturePath, string targetPrinter, string logPath)
    {
        bool created;
        string mutexName = "Global\\R330InkBridge-" + capturePath.ToUpperInvariant().GetHashCode().ToString("X8");
        using (Mutex mutex = new Mutex(true, mutexName, out created))
        {
            if (!created)
            {
                Console.Error.WriteLine("R330 接管服务已经在运行。");
                return 3;
            }

            if (asService)
            {
                ServiceBase.Run(new BridgeService(capturePath, targetPrinter, logPath));
                return 0;
            }

            using (CancellationTokenSource cancellation = new CancellationTokenSource())
            {
                Console.CancelKeyPress += delegate(object sender, ConsoleCancelEventArgs e)
                {
                    e.Cancel = true;
                    cancellation.Cancel();
                };
                Console.WriteLine("按 Ctrl+C 停止接管。捕获文件：" + capturePath);
                new BridgeWorker(capturePath, targetPrinter, logPath).Run(cancellation.Token);
            }
            return 0;
        }
    }

    private static string DefaultDataPath(string relativePath)
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "R330InkBridge", relativePath);
    }

    private static void WriteGain(string[] args)
    {
        string path = Calibration.DefaultPath;
        Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(path))
        {
            foreach (string line in File.ReadAllLines(path))
            {
                int split = line.IndexOf('=');
                if (split > 0)
                    values[line.Substring(0, split).Trim()] = line.Substring(split + 1).Trim();
            }
        }
        foreach (string key in new[] { "cyan", "magenta", "yellow", "black" })
        {
            if (!values.ContainsKey(key))
                values[key] = "1.00";
        }

        for (int i = 1; i < args.Length; i++)
        {
            string item = args[i];
            int split = item.IndexOf('=');
            if (split <= 0)
                throw new ArgumentException("参数格式应为 通道=数值，例如 cyan=0.95");
            string key = item.Substring(0, split).Trim();
            string text = item.Substring(split + 1).Trim();
            if (!values.ContainsKey(key))
                throw new ArgumentException("未知通道：" + key);
            double parsed = double.Parse(text, CultureInfo.InvariantCulture);
            if (parsed < 0.50 || parsed > 1.50)
                throw new ArgumentException("补偿系数必须在 0.50 到 1.50 之间：" + key);
            values[key] = parsed.ToString("0.00", CultureInfo.InvariantCulture);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path));
        List<string> output = new List<string> { "# R330 四通道密度补偿，1.00 为原始墨量，越小越淡，越大越浓" };
        foreach (string key in new[] { "cyan", "magenta", "yellow", "black" })
            output.Add(key + "=" + values[key]);
        File.WriteAllLines(path, output.ToArray());
        Console.WriteLine("已写入：" + path);
        Console.WriteLine(Calibration.Describe());
    }

    private static void PrintTestPage(string queueName)
    {
        using (PrintDocument document = new PrintDocument())
        {
            document.PrinterSettings.PrinterName = queueName;
            if (!document.PrinterSettings.IsValid)
                throw new InvalidOperationException("打印队列不可用：" + queueName);

            document.DocumentName = "R330 InkBridge Channel Test";
            document.PrinterSettings.DefaultPageSettings.Color = true;
            document.PrintPage += delegate(object sender, PrintPageEventArgs e)
            {
                DrawTestPage(e.Graphics, e.PageBounds);
                e.HasMorePages = false;
            };
            document.Print();
        }

        Console.WriteLine("测试页已提交到 " + queueName);
    }

    private static void DrawTestPage(Graphics graphics, Rectangle bounds)
    {
        graphics.Clear(Color.White);
        using (Font titleFont = new Font("Arial", 16, FontStyle.Bold))
        using (Font labelFont = new Font("Arial", 10))
        using (Brush textBrush = new SolidBrush(Color.Black))
        {
            graphics.DrawString("R330 channel test - DO NOT SEND TO HARDWARE", titleFont, textBrush, bounds.Left + 30, bounds.Top + 25);

            Color[] colors =
            {
                Color.Cyan,
                Color.Magenta,
                Color.Yellow,
                Color.Black,
                Color.FromArgb(128, 255, 255),
                Color.FromArgb(255, 128, 255),
                Color.Red,
                Color.Lime,
                Color.Blue,
                Color.FromArgb(128, 128, 128)
            };
            string[] labels = { "C", "M", "Y", "K", "Light C", "Light M", "R", "G", "B", "Gray" };

            int x = bounds.Left + 30;
            int y = bounds.Top + 80;
            int width = Math.Max(60, (bounds.Width - 80) / colors.Length);
            int height = 150;
            for (int i = 0; i < colors.Length; i++)
            {
                using (Brush brush = new SolidBrush(colors[i]))
                    graphics.FillRectangle(brush, x + i * width, y, width - 4, height);
                graphics.DrawString(labels[i], labelFont, textBrush, x + i * width, y + height + 8);
            }

            int gradientY = y + height + 50;
            int gradientWidth = Math.Max(100, bounds.Width - 60);
            for (int i = 0; i < gradientWidth; i++)
            {
                int value = 255 - (i * 255 / Math.Max(1, gradientWidth - 1));
                using (Pen pen = new Pen(Color.FromArgb(value, value, value)))
                    graphics.DrawLine(pen, bounds.Left + 30 + i, gradientY, bounds.Left + 30 + i, gradientY + 80);
            }
        }
    }

    private static void Inspect(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        Console.WriteLine("文件：" + path);
        Console.WriteLine("长度：" + data.Length.ToString(CultureInfo.InvariantCulture) + " 字节");
        Console.WriteLine("前 512 字节：");
        WriteHex(data, 0, Math.Min(512, data.Length));

        Console.WriteLine();
        Console.WriteLine("控制序列（最多 300 条）：");
        int count = 0;
        for (int i = 0; i < data.Length && count < 300; i++)
        {
            if (data[i] != 0x1b && data[i] != 0x00)
                continue;

            if (data[i] == 0x00)
            {
                if (i + 4 < data.Length && data[i + 1] == 0x00 && data[i + 2] == 0x00 && data[i + 3] == 0x1b)
                    continue;
                if (i != 0)
                    continue;
            }

            int length = Math.Min(40, data.Length - i);
            Console.Write("0x" + i.ToString("X8", CultureInfo.InvariantCulture) + ": ");
            WriteHexInline(data, i, length);
            Console.WriteLine("  " + PrintableAscii(data, i, length));
            count++;
        }

        Console.WriteLine();
        Console.WriteLine("ASCII 字符串：");
        int shown = 0;
        int start = -1;
        for (int i = 0; i <= data.Length && shown < 100; i++)
        {
            bool printable = i < data.Length && data[i] >= 32 && data[i] <= 126;
            if (printable && start < 0)
                start = i;
            if (!printable && start >= 0)
            {
                if (i - start >= 4)
                {
                    Console.WriteLine("0x" + start.ToString("X8", CultureInfo.InvariantCulture) + ": " + Encoding.ASCII.GetString(data, start, i - start));
                    shown++;
                }
                start = -1;
            }
        }
    }

    private static void WriteHex(byte[] data, int offset, int length)
    {
        for (int row = 0; row < length; row += 16)
        {
            int count = Math.Min(16, length - row);
            Console.Write((offset + row).ToString("X8", CultureInfo.InvariantCulture) + "  ");
            WriteHexInline(data, offset + row, count);
            Console.WriteLine("  " + PrintableAscii(data, offset + row, count));
        }
    }

    private static void WriteHexInline(byte[] data, int offset, int length)
    {
        for (int i = 0; i < length; i++)
            Console.Write(data[offset + i].ToString("X2", CultureInfo.InvariantCulture) + " ");
    }

    private static string PrintableAscii(byte[] data, int offset, int length)
    {
        StringBuilder text = new StringBuilder(length);
        for (int i = 0; i < length; i++)
        {
            byte value = data[offset + i];
            text.Append(value >= 32 && value <= 126 ? (char)value : '.');
        }
        return text.ToString();
    }
}
