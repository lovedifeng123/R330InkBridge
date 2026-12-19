using System;
using System.IO;
using System.ServiceProcess;
using System.Text;
using System.Threading;

internal sealed class BridgeWorker
{
    private readonly string capturePath;
    private readonly string targetPrinter;
    private readonly string logPath;
    private readonly object logLock = new object();
    private long previousLength = -1;
    private DateTime previousWrite = DateTime.MinValue;
    private bool announced;
    private string lastClaimError;
    private string lastStabilityState;

    public BridgeWorker(string capturePath, string targetPrinter, string logPath)
    {
        this.capturePath = capturePath;
        this.targetPrinter = targetPrinter;
        this.logPath = logPath;
    }

    public void Run(CancellationToken cancellation)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(capturePath));
        Directory.CreateDirectory(Path.GetDirectoryName(logPath));
        Log("接管服务已启动。目标队列：" + targetPrinter + "；捕获文件：" + capturePath);

        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                ProcessOne(cancellation);
            }
            catch (Exception ex)
            {
                Log("后台处理错误：" + ex);
            }

            cancellation.WaitHandle.WaitOne(500);
        }
        Log("接管服务已停止。");
    }

    private void ProcessOne(CancellationToken cancellation)
    {
        if (!File.Exists(capturePath))
        {
            announced = false;
            return;
        }
        if (!announced)
        {
            Log("检测到捕获文件：" + capturePath);
            announced = true;
        }
        if (!IsCompletedFile())
            return;

        string jobId = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        string jobsDirectory = Path.GetDirectoryName(capturePath);
        string pendingPath = Path.Combine(jobsDirectory, jobId + ".input.prn");
        string mappedPath = Path.Combine(jobsDirectory, jobId + ".mapped.prn");

        try
        {
            File.Move(capturePath, pendingPath);
        }
        catch (IOException ex)
        {
            LogClaimError(ex);
            return;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogClaimError(ex);
            return;
        }

        try
        {
            Escp2TransformResult result = Escp2Transformer.TransformFile(pendingPath, mappedPath);
            cancellation.ThrowIfCancellationRequested();
            RawPrinter.Send(targetPrinter, File.ReadAllBytes(mappedPath), "R330 CMYK Bridge " + jobId);
            File.Delete(pendingPath);
            File.Delete(mappedPath);
            Log("任务 " + jobId + " 已转发。" + result.ToString().Replace("\n", "；"));
        }
        catch (Exception ex)
        {
            string failedDirectory = Path.Combine(jobsDirectory, "failed");
            Directory.CreateDirectory(failedDirectory);
            MoveIfExists(pendingPath, Path.Combine(failedDirectory, jobId + ".input.prn"));
            MoveIfExists(mappedPath, Path.Combine(failedDirectory, jobId + ".mapped.prn"));
            Log("任务 " + jobId + " 已安全停止，未继续发送未转换数据。错误：" + ex.Message);
        }
    }

    private void LogClaimError(Exception ex)
    {
        string message = ex.GetType().Name + ": " + ex.Message;
        if (message != lastClaimError)
        {
            lastClaimError = message;
            Log("暂时无法领取捕获文件：" + message);
        }
    }

    private bool IsCompletedFile()
    {
        FileInfo info = new FileInfo(capturePath);
        long oldLength = previousLength;
        DateTime oldWrite = previousWrite;
        bool stable = info.Length > 0 && info.Length == oldLength && info.LastWriteTime == oldWrite &&
                      DateTime.Now - info.LastWriteTime > TimeSpan.FromSeconds(1);
        previousLength = info.Length;
        previousWrite = info.LastWriteTime;
        if (!stable)
        {
            string state = info.Length + "|" + oldLength + "|" + info.LastWriteTime.Ticks + "|" + oldWrite.Ticks;
            if (state != lastStabilityState)
            {
                lastStabilityState = state;
                Log("等待捕获文件稳定。当前长度=" + info.Length + "，上次长度=" + oldLength + "，当前写入=" + info.LastWriteTime.Ticks + "，上次写入=" + oldWrite.Ticks);
            }
            return false;
        }

        try
        {
            using (FileStream stream = new FileStream(capturePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                if (stream.Length != info.Length)
                {
                    Log("捕获文件长度仍在变化。");
                    return false;
                }
                return true;
            }
        }
        catch (IOException ex)
        {
            LogClaimError(ex);
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogClaimError(ex);
            return false;
        }
    }

    private static void MoveIfExists(string source, string destination)
    {
        if (File.Exists(source))
        {
            if (File.Exists(destination))
                File.Delete(destination);
            File.Move(source, destination);
        }
    }

    private void Log(string message)
    {
        string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message;
        lock (logLock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(logPath));
            File.AppendAllText(logPath, line + Environment.NewLine, Encoding.UTF8);
        }
        if (Environment.UserInteractive)
            Console.WriteLine(line);
    }
}

internal sealed class BridgeService : ServiceBase
{
    private readonly BridgeWorker worker;
    private CancellationTokenSource cancellation;
    private Thread thread;

    public BridgeService(string capturePath, string targetPrinter, string logPath)
    {
        ServiceName = "R330InkBridge";
        CanStop = true;
        worker = new BridgeWorker(capturePath, targetPrinter, logPath);
    }

    protected override void OnStart(string[] args)
    {
        cancellation = new CancellationTokenSource();
        thread = new Thread(delegate() { worker.Run(cancellation.Token); });
        thread.IsBackground = true;
        thread.Name = "R330 InkBridge Worker";
        thread.Start();
    }

    protected override void OnStop()
    {
        cancellation.Cancel();
        if (thread != null && !thread.Join(TimeSpan.FromSeconds(15)))
            thread.Abort();
    }
}
