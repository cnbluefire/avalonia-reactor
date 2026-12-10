using System;
using System.Diagnostics;
using System.Linq;

/// <summary>
/// 本地验收用进程健康检查：枚举同名进程并报告 Responding 与主窗口标题。
/// 仅供 <c>--health</c> 命令行分支调用，不参与产品路径；
/// Demo 与 AppDemo 以链接方式共用此文件（无命名空间，避免类型冲突）。
/// </summary>
internal static class ReactorHealth
{
    public static int Run(string processName)
    {
        var processes = Process.GetProcessesByName(processName);
        if (processes.Length == 0)
        {
            Console.WriteLine($"{processName}: 未运行");
            return 1;
        }

        var allResponding = true;
        foreach (var process in processes.OrderBy(p => p.Id))
        {
            var responding = Safe(() => process.Responding, true);
            var title = Safe(() => process.MainWindowTitle, "");
            var started = Safe(() => process.StartTime.ToString("HH:mm:ss"), "?");
            if (!responding)
                allResponding = false;

            Console.WriteLine(
                $"{processName} pid={process.Id} responding={responding} title='{title}' started={started}");
        }

        Console.WriteLine(allResponding
            ? $"{processName}: 健康（{processes.Length} 个进程全部响应）"
            : $"{processName}: 异常（存在无响应进程）");
        return allResponding ? 0 : 2;
    }

    static T Safe<T>(Func<T> query, T fallback)
    {
        try
        {
            return query();
        }
        catch (InvalidOperationException)
        {
            return fallback;
        }
    }
}
