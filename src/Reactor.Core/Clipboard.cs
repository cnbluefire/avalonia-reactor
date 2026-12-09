using System.Threading.Tasks;

namespace Reactor.Core;

/// <summary>
/// 平台剪贴板文本接缝（对应 Compose 的 ClipboardManager 文本面）：
/// 宿主在顶层就绪时按需解析提供（见渲染层的 AvaloniaClipboard 包装），
/// 引擎/工厂注入 <see cref="System.Func{TResult}"/> 以便在窗口显示前也能先建树、后解析；
/// 无提供者时剪贴板快捷键为无操作（仍消费）。异步是因为真实平台剪贴板读写是异步的。
/// </summary>
public interface IClipboard
{
    /// <summary>读取剪贴板文本（无文本时返回 null）。</summary>
    Task<string?> GetTextAsync();

    /// <summary>写入剪贴板文本。</summary>
    Task SetTextAsync(string text);
}
