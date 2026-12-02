using System.Text;

namespace AceCleaner.Core;

public static class Log
{
    private static readonly object Gate = new();
    private static string _dir = "";
    private static string _file = "";
    private static bool _ready;

    public static string LogDirectory => _dir;
    public static string LogFile => _file;

    /// <summary>供 UI 订阅的实时日志事件（在后台线程触发，订阅方需自行 Invoke）。</summary>
    public static event Action<string>? OnLog;

    public static void Init()
    {
        try
        {
            _dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "AceCleaner", "logs");
            Directory.CreateDirectory(_dir);
            _file = Path.Combine(_dir, $"acecleaner-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            _ready = true;
        }
        catch
        {
            _ready = false;
        }
    }

    public static void Write(string level, string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level,-5}] {message}";

        OnLog?.Invoke(line);

        if (!_ready) return;
        lock (Gate)
        {
            try
            {
                File.AppendAllText(_file, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // 日志写失败不影响主流程
            }
        }
    }

    public static void Info(string m) => Write("INFO", m);
    public static void Warn(string m) => Write("WARN", m);
    public static void Error(string m) => Write("ERROR", m);
    public static void Ok(string m) => Write("OK", m);
}
