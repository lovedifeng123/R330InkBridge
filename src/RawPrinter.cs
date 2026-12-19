using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

internal static class RawPrinter
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class DocInfo1
    {
        public string DocName;
        public string OutputFile;
        public string DataType;
    }

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool OpenPrinter(string printerName, out IntPtr printer, IntPtr printerDefaults);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int StartDocPrinter(IntPtr printer, int level, DocInfo1 document);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr printer);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr printer, IntPtr bytes, int count, out int written);

    public static void Send(string printerName, byte[] data, string documentName)
    {
        IntPtr printer;
        if (!OpenPrinter(printerName, out printer, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法打开实体打印队列：" + printerName);

        bool documentStarted = false;
        bool pageStarted = false;
        try
        {
            DocInfo1 document = new DocInfo1
            {
                DocName = documentName,
                OutputFile = null,
                DataType = "RAW"
            };
            if (StartDocPrinter(printer, 1, document) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法创建 RAW 打印任务。");
            documentStarted = true;

            if (!StartPagePrinter(printer))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法开始 RAW 打印页。");
            pageStarted = true;

            GCHandle handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                int written;
                if (!WritePrinter(printer, handle.AddrOfPinnedObject(), data.Length, out written))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "写入实体打印队列失败。");
                if (written != data.Length)
                    throw new IOException("RAW 数据只写入了 " + written + " / " + data.Length + " 字节。");
            }
            finally
            {
                handle.Free();
            }
        }
        finally
        {
            if (pageStarted)
                EndPagePrinter(printer);
            if (documentStarted)
                EndDocPrinter(printer);
            ClosePrinter(printer);
        }
    }
}
