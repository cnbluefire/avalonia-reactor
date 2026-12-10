using System.Threading.Tasks;
using Avalonia.Input.Platform;
using CoreClipboard = Reactor.Core.IClipboard;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// Core <see cref="CoreClipboard"/> 在 Avalonia 后端的实现：转发平台剪贴板的文本读写
/// （<see cref="ClipboardExtensions.TryGetTextAsync"/> / <see cref="ClipboardExtensions.SetTextAsync"/>）。
/// </summary>
public sealed class AvaloniaClipboard(IClipboard clipboard) : CoreClipboard
{
    /// <summary>被包装的 Avalonia 平台剪贴板。</summary>
    public IClipboard PlatformClipboard { get; } = clipboard;

    public Task<string?> GetTextAsync() => PlatformClipboard.TryGetTextAsync();

    public Task SetTextAsync(string text) => PlatformClipboard.SetTextAsync(text);
}
