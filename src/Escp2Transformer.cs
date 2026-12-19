using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

internal sealed class Escp2TransformResult
{
    public int InputBytes;
    public int OutputBytes;
    public int RemappedRasters;
    public int LightConverted;
    public int CalibratedRasters;
    public readonly Dictionary<byte, int> InputColors = new Dictionary<byte, int>();
    public readonly Dictionary<byte, int> OutputColors = new Dictionary<byte, int>();

    public override string ToString()
    {
        return string.Format(
            CultureInfo.InvariantCulture,
            "输入 {0} 字节，输出 {1} 字节；改写 {2} 个光栅（其中浅青/浅洋红转为青色/洋红 {3} 个）；密度补偿 {4} 个光栅（{5}）。\n输入墨道：{6}\n输出墨道：{7}",
            InputBytes,
            OutputBytes,
            RemappedRasters,
            LightConverted,
            CalibratedRasters,
            Calibration.Describe(),
            FormatColors(InputColors),
            FormatColors(OutputColors));
    }

    private static string FormatColors(Dictionary<byte, int> colors)
    {
        List<string> items = new List<string>();
        foreach (KeyValuePair<byte, int> pair in colors)
            items.Add(Escp2Transformer.ColorName(pair.Key) + "=" + pair.Value.ToString(CultureInfo.InvariantCulture));
        return string.Join("，", items.ToArray());
    }
}

internal static class Escp2Transformer
{
    private const byte Esc = 0x1b;
    private const byte RasterCommand = 0x69;
    private const byte Black = 0;
    private const byte Magenta = 1;
    private const byte Cyan = 2;
    private const byte Yellow = 4;
    private const byte LightMagenta = 17;
    private const byte LightCyan = 18;

    private sealed class Raster
    {
        public int Start;
        public int End;
        public int DataStart;
        public int DataLength;
        public byte Color;
        public byte Compression;
        public byte Bits;
        public int BytesPerRow;
        public int Lines;
    }

    public static Escp2TransformResult TransformFile(string inputPath, string outputPath)
    {
        byte[] input = File.ReadAllBytes(inputPath);
        Escp2TransformResult result;
        byte[] output = Transform(input, out result);
        File.WriteAllBytes(outputPath, output);
        return result;
    }

    public static byte[] Transform(byte[] input, out Escp2TransformResult result)
    {
        List<Raster> rasters = FindRasters(input);
        if (rasters.Count == 0)
            throw new InvalidDataException("没有找到 R330 ESC i 光栅墨道；为避免损坏喷头，数据不会转发。");

        result = new Escp2TransformResult
        {
            InputBytes = input.Length
        };

        MemoryStream output = new MemoryStream(input.Length);
        int cursor = 0;
        for (int index = 0; index < rasters.Count; index++)
        {
            Raster raster = rasters[index];
            AddColor(result.InputColors, raster.Color);
            Write(output, input, cursor, raster.Start - cursor);

            byte outputColor = RemapMainColor(raster.Color);
            if (raster.Color == LightCyan || raster.Color == LightMagenta)
                result.LightConverted++;
            double gain = Calibration.Gain(outputColor);

            bool rebuild = raster.Bits == 2 && Math.Abs(gain - 1.0) > 0.001;
            if (rebuild)
            {
                byte[] plane = DecodeRaster(input, raster);
                ApplyGain(plane, raster.BytesPerRow, raster.Lines, gain);
                byte[] encoded = EncodePackBits(plane);
                byte[] header = new byte[9];
                Buffer.BlockCopy(input, raster.Start, header, 0, header.Length);
                header[2] = outputColor;
                output.Write(header, 0, header.Length);
                output.Write(encoded, 0, encoded.Length);
                result.CalibratedRasters++;
                if (outputColor != raster.Color)
                    result.RemappedRasters++;
            }
            else if (outputColor != raster.Color)
            {
                byte[] header = new byte[9];
                Buffer.BlockCopy(input, raster.Start, header, 0, header.Length);
                header[2] = outputColor;
                output.Write(header, 0, header.Length);
                Write(output, input, raster.Start + 9, raster.End - raster.Start - 9);
                result.RemappedRasters++;
            }
            else
            {
                Write(output, input, raster.Start, raster.End - raster.Start);
            }

            AddColor(result.OutputColors, outputColor);
            cursor = raster.End;
        }
        Write(output, input, cursor, input.Length - cursor);
        result.OutputBytes = checked((int)output.Length);

        if (result.OutputColors.ContainsKey(Black) || result.OutputColors.ContainsKey(Yellow))
            throw new InvalidDataException("安全校验失败：输出仍包含原黑色或原黄色墨道。");
        if (GetCount(result.OutputColors, LightCyan) != GetCount(result.InputColors, Yellow) ||
            GetCount(result.OutputColors, LightMagenta) != GetCount(result.InputColors, Black))
            throw new InvalidDataException("安全校验失败：输出仍包含原浅青或浅洋红混色数据。");
        return output.ToArray();
    }

    public static string ColorName(byte color)
    {
        switch (color)
        {
            case Black: return "K(坏头，已停用)";
            case Magenta: return "M(洋红)";
            case Cyan: return "C(青)";
            case Yellow: return "Y(坏头，已停用)";
            case LightMagenta: return "LM(现黑)";
            case LightCyan: return "LC(现黄)";
            default: return color.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static bool IsKnownColor(byte color)
    {
        return color == Black || color == Magenta || color == Cyan || color == Yellow || color == LightMagenta || color == LightCyan;
    }

    private static byte RemapMainColor(byte color)
    {
        if (color == Yellow)
            return LightCyan;
        if (color == Black)
            return LightMagenta;
        if (color == LightCyan)
            return Cyan;
        if (color == LightMagenta)
            return Magenta;
        return color;
    }

    private static List<Raster> FindRasters(byte[] data)
    {
        List<Raster> rasters = new List<Raster>();
        int position = 0;
        while (position + 9 <= data.Length)
        {
            Raster raster;
            if (TryReadRaster(data, position, out raster))
            {
                rasters.Add(raster);
                position = raster.End;
            }
            else
            {
                if (position + 2 < data.Length && data[position] == Esc && data[position + 1] == RasterCommand && IsKnownColor(data[position + 2]))
                    throw new InvalidDataException("发现无法安全解析的 ESC i 墨道，位置 0x" + position.ToString("X", CultureInfo.InvariantCulture) + "；任务不会转发。");
                if (position + 1 < data.Length && data[position] == Esc && (data[position + 1] == 0x2e || data[position + 1] == 0x72))
                    throw new NotSupportedException("发现当前不支持的旧式墨道命令；任务不会转发。");
                position++;
            }
        }
        return rasters;
    }

    private static bool TryReadRaster(byte[] data, int start, out Raster raster)
    {
        raster = null;
        if (start < 0 || start + 9 > data.Length || data[start] != Esc || data[start + 1] != RasterCommand)
            return false;

        byte color = data[start + 2];
        if (!IsKnownColor(color))
            return false;

        byte compression = data[start + 3];
        byte bits = data[start + 4];
        int bytesPerRow = data[start + 5] | (data[start + 6] << 8);
        int lines = data[start + 7] | (data[start + 8] << 8);
        if ((compression != 0 && compression != 1) || (bits != 1 && bits != 2) || bytesPerRow <= 0 || lines <= 0)
            return false;

        int decodedLength;
        try
        {
            decodedLength = checked(bytesPerRow * lines);
        }
        catch (OverflowException)
        {
            return false;
        }
        if (decodedLength <= 0 || decodedLength > 512 * 1024 * 1024)
            return false;

        int dataLength;
        if (compression == 0)
        {
            dataLength = decodedLength;
        }
        else if (!MeasurePackBits(data, start + 9, decodedLength, out dataLength))
        {
            return false;
        }

        long end = (long)start + 9 + dataLength;
        if (end > data.Length)
            return false;

        raster = new Raster
        {
            Start = start,
            End = (int)end,
            DataStart = start + 9,
            DataLength = dataLength,
            Color = color,
            Compression = compression,
            Bits = bits,
            BytesPerRow = bytesPerRow,
            Lines = lines
        };
        return true;
    }

    private static bool MeasurePackBits(byte[] data, int start, int expectedLength, out int consumed)
    {
        consumed = 0;
        int position = start;
        int decoded = 0;
        while (decoded < expectedLength)
        {
            if (position >= data.Length)
                return false;
            int count = data[position++];
            int length;
            int payload;
            if (count <= 128)
            {
                length = count + 1;
                payload = length;
            }
            else
            {
                length = 257 - count;
                payload = 1;
            }

            if (decoded + length > expectedLength || position + payload > data.Length)
                return false;
            decoded += length;
            position += payload;
        }
        consumed = position - start;
        return true;
    }

    private static readonly int[] Bayer8 =
    {
         0, 32,  8, 40,  2, 34, 10, 42,
        48, 16, 56, 24, 50, 18, 58, 26,
        12, 44,  4, 36, 14, 46,  6, 38,
        60, 28, 52, 20, 62, 30, 54, 22,
         3, 35, 11, 43,  1, 33,  9, 41,
        51, 19, 59, 27, 49, 17, 57, 25,
        15, 47,  7, 39, 13, 45,  5, 37,
        63, 31, 55, 23, 61, 29, 53, 21
    };

    private static void ApplyGain(byte[] plane, int bytesPerRow, int lines, double gain)
    {
        int position = 0;
        for (int y = 0; y < lines; y++)
        {
            for (int b = 0; b < bytesPerRow; b++)
            {
                int packed = 0;
                for (int k = 0; k < 4; k++)
                {
                    int shift = 6 - k * 2;
                    int level = (plane[position] >> shift) & 3;
                    double desired = level * gain;
                    if (desired > 3.0)
                        desired = 3.0;
                    int baseLevel = (int)desired;
                    double fraction = desired - baseLevel;
                    int x = b * 4 + k;
                    double threshold = (Bayer8[(y & 7) * 8 + (x & 7)] + 0.5) / 64.0;
                    int outputLevel = baseLevel + (fraction > threshold ? 1 : 0);
                    if (outputLevel > 3)
                        outputLevel = 3;
                    packed |= outputLevel << shift;
                }
                plane[position] = (byte)packed;
                position++;
            }
        }
    }

    private static byte[] EncodePackBits(byte[] data)
    {
        MemoryStream encoded = new MemoryStream(data.Length / 2 + 64);
        int i = 0;
        while (i < data.Length)
        {
            int run = CountRun(data, i, 128);
            if (run >= 3)
            {
                encoded.WriteByte((byte)(257 - run));
                encoded.WriteByte(data[i]);
                i += run;
                continue;
            }

            int start = i;
            int literal = 0;
            while (i < data.Length && literal < 128)
            {
                run = CountRun(data, i, Math.Min(128, data.Length - i));
                if (run >= 3)
                    break;
                int take = Math.Min(run, 128 - literal);
                i += take;
                literal += take;
            }
            if (literal == 0)
                continue;
            encoded.WriteByte((byte)(literal - 1));
            encoded.Write(data, start, literal);
        }
        return encoded.ToArray();
    }

    private static int CountRun(byte[] data, int start, int maximum)
    {
        int length = 1;
        while (length < maximum && start + length < data.Length && data[start + length] == data[start])
            length++;
        return length;
    }

    private static void Write(Stream output, byte[] data, int start, int length)
    {
        if (length > 0)
            output.Write(data, start, length);
    }

    public static string Analyze(byte[] data)
    {
        List<Raster> rasters = FindRasters(data);
        if (rasters.Count == 0)
            return "未找到 ESC i 光栅墨道。";

        Dictionary<byte, long[]> levels = new Dictionary<byte, long[]>();
        Dictionary<byte, int> rasterCount = new Dictionary<byte, int>();
        Dictionary<byte, HashSet<string>> shapes = new Dictionary<byte, HashSet<string>>();
        Dictionary<byte, string> samples = new Dictionary<byte, string>();
        Dictionary<byte, string> valueSets = new Dictionary<byte, string>();
        foreach (Raster raster in rasters)
        {
            AddColor(rasterCount, raster.Color);
            if (!levels.ContainsKey(raster.Color))
                levels[raster.Color] = new long[4];
            if (!shapes.ContainsKey(raster.Color))
                shapes[raster.Color] = new HashSet<string>();
            shapes[raster.Color].Add("bits=" + raster.Bits + ",compress=" + raster.Compression +
                                     ",row=" + raster.BytesPerRow + ",lines=" + raster.Lines);

            byte[] plane = DecodeRaster(data, raster);
            if (!samples.ContainsKey(raster.Color))
            {
                StringBuilder hex = new StringBuilder();
                for (int i = 0; i < Math.Min(48, plane.Length); i++)
                    hex.Append(plane[i].ToString("X2", CultureInfo.InvariantCulture)).Append(' ');
                samples[raster.Color] = hex.ToString();

                SortedSet<int> unique = new SortedSet<int>();
                for (int i = 0; i < Math.Min(20000, plane.Length); i++)
                    unique.Add(plane[i]);
                valueSets[raster.Color] = "去重字节值 " + unique.Count + " 个：" +
                    string.Join(",", new List<int>(unique).ConvertAll(v => v.ToString("X2", CultureInfo.InvariantCulture)).ToArray());
            }
            long[] histogram = levels[raster.Color];
            if (raster.Bits == 2)
            {
                for (int i = 0; i < plane.Length; i++)
                {
                    histogram[(plane[i] >> 6) & 3]++;
                    histogram[(plane[i] >> 4) & 3]++;
                    histogram[(plane[i] >> 2) & 3]++;
                    histogram[plane[i] & 3]++;
                }
            }
            else
            {
                for (int i = 0; i < plane.Length; i++)
                {
                    for (int bit = 7; bit >= 0; bit--)
                    {
                        int value = (plane[i] >> bit) & 1;
                        histogram[value]++;
                    }
                }
            }
        }

        StringBuilder text = new StringBuilder();
        text.AppendLine("文件字节：" + data.Length.ToString(CultureInfo.InvariantCulture));
        text.AppendLine("光栅总数：" + rasters.Count.ToString(CultureInfo.InvariantCulture));
        byte[] order = { Black, Cyan, Magenta, Yellow, LightCyan, LightMagenta };
        foreach (byte color in order)
        {
            if (!rasterCount.ContainsKey(color))
                continue;
            long[] histogram = levels[color];
            long total = 0;
            foreach (long value in histogram)
                total += value;
            text.AppendLine(ColorName(color) + "：光栅 " + rasterCount[color].ToString(CultureInfo.InvariantCulture) +
                           "，墨点等级占比 0/1/2/3 = " +
                           Percent(histogram[0], total) + "/" + Percent(histogram[1], total) + "/" +
                           Percent(histogram[2], total) + "/" + Percent(histogram[3], total));
            text.AppendLine("    规格：" + string.Join("；", new List<string>(shapes[color]).ToArray()));
            text.AppendLine("    样本：" + samples[color]);
            text.AppendLine("    " + valueSets[color]);
        }
        return text.ToString();
    }

    private static string Percent(long value, long total)
    {
        if (total <= 0)
            return "-";
        return (value * 100.0 / total).ToString("0.0", CultureInfo.InvariantCulture) + "%";
    }

    private static byte[] DecodeRaster(byte[] data, Raster raster)
    {
        int length = checked(raster.BytesPerRow * raster.Lines);
        if (raster.Compression == 0)
        {
            byte[] raw = new byte[length];
            Buffer.BlockCopy(data, raster.DataStart, raw, 0, length);
            return raw;
        }

        byte[] decoded = new byte[length];
        int input = raster.DataStart;
        int output = 0;
        while (output < length)
        {
            int count = data[input++];
            if (count <= 128)
            {
                int literal = count + 1;
                Buffer.BlockCopy(data, input, decoded, output, literal);
                input += literal;
                output += literal;
            }
            else
            {
                int repeat = 257 - count;
                byte value = data[input++];
                for (int i = 0; i < repeat; i++)
                    decoded[output++] = value;
            }
        }
        return decoded;
    }

    private static int GetCount(Dictionary<byte, int> colors, byte color)
    {
        int count;
        colors.TryGetValue(color, out count);
        return count;
    }

    private static void AddColor(Dictionary<byte, int> colors, byte color)
    {
        int count;
        colors.TryGetValue(color, out count);
        colors[color] = count + 1;
    }
}
