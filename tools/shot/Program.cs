using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Shot;

/// <summary>
/// 真实抓屏工具：启动目标程序，等待界面稳定后用 CopyFromScreen 截取窗口矩形。
/// 相比 Form.DrawToBitmap，它能正确捕获 WndProc 自绘的控件
/// （DrawToBitmap 走 WM_PRINT，不经过 WM_PAINT 分支）。
/// 用法: shot &lt;exe&gt; &lt;out.png&gt; [waitMs]
/// </summary>
internal static class Program
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int cmd);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    private const int SW_RESTORE = 9;

    private static int Main(string[] args)
    {
        // 必须声明 DPI 感知：否则进程运行在 DPI 虚拟化下，
        // GetWindowRect / CopyFromScreen 拿到的是缩放后的坐标（125% 缩放下只有 0.8 倍），
        // 截出来的图会被裁掉右下角。
        SetProcessDPIAware();

        if (args.Length < 2)
        {
            Console.WriteLine("usage: shot <exe> <out.png> [waitMs]");
            return 1;
        }

        var exe = Path.GetFullPath(args[0]);
        var outPng = Path.GetFullPath(args[1]);
        var waitMs = args.Length > 2 && int.TryParse(args[2], out var w) ? w : 5000;

        if (!File.Exists(exe))
        {
            Console.WriteLine($"exe not found: {exe}");
            return 2;
        }

        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        });

        if (proc is null)
        {
            Console.WriteLine("failed to start process");
            return 3;
        }

        try
        {
            // 等窗口句柄就绪
            var deadline = Environment.TickCount64 + waitMs;
            while (Environment.TickCount64 < deadline)
            {
                proc.Refresh();
                if (proc.HasExited)
                {
                    Console.WriteLine("target exited early");
                    return 4;
                }
                if (proc.MainWindowHandle != IntPtr.Zero) break;
                Thread.Sleep(120);
            }

            // 再等界面数据加载与布局稳定
            Thread.Sleep(2200);

            proc.Refresh();
            var hwnd = proc.MainWindowHandle;
            if (hwnd == IntPtr.Zero)
            {
                Console.WriteLine("no main window");
                return 5;
            }

            ShowWindow(hwnd, SW_RESTORE);
            SetForegroundWindow(hwnd);
            Thread.Sleep(700);

            if (!GetWindowRect(hwnd, out var r))
            {
                Console.WriteLine("GetWindowRect failed");
                return 6;
            }

            var width = r.Right - r.Left;
            var height = r.Bottom - r.Top;
            if (width <= 0 || height <= 0)
            {
                Console.WriteLine($"bad rect {width}x{height}");
                return 7;
            }

            using var bmp = new Bitmap(width, height);

            // 可选：把鼠标移到窗口内的相对位置，用于捕捉 hover 状态
            // 用法: shot app.exe out.png 5000 --hover 0.05,0.93
            var hoverArg = Array.FindIndex(args, a => a.Equals("--hover", StringComparison.OrdinalIgnoreCase));
            if (hoverArg >= 0 && hoverArg + 1 < args.Length)
            {
                var parts = args[hoverArg + 1].Split(',');
                if (parts.Length == 2
                    && double.TryParse(parts[0], out var rx)
                    && double.TryParse(parts[1], out var ry))
                {
                    SetCursorPos(r.Left + (int)(width * rx), r.Top + (int)(height * ry));
                    Thread.Sleep(900);   // 等 hover 重绘完成
                }
            }

            using (var g = Graphics.FromImage(bmp))
                g.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(width, height));

            bmp.Save(outPng, ImageFormat.Png);
            Console.WriteLine($"saved {outPng}  {width}x{height}");
            return 0;
        }
        finally
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.CloseMainWindow();
                    if (!proc.WaitForExit(1500)) proc.Kill();
                }
            }
            catch
            {
                // 收尾失败不影响截图结果
            }
        }
    }
}
