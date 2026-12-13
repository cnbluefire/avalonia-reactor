using System.Threading;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Reactor.Core;
using AvaloniaMatrix = Avalonia.Matrix;
using AvaloniaRect = Avalonia.Rect;
using CorePoint = Reactor.Core.Point;
using CoreSize = Reactor.Core.Size;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 一个 Node 自身内容的不可变快照。
/// DrawList 里的坐标是建立快照时的根坐标；Origin 用来在重放时平移回该视觉对象的本地坐标。
/// MaskBitmap 为掩膜阴影的预生成位图（与 Bounds 同尺寸域），不为空时先于 List 内容画出。
/// </summary>
internal sealed class NodeDrawSnapshot
{
    public NodeDrawSnapshot(DrawList list, CorePoint origin, CoreSize size, Bitmap? maskBitmap = null)
    {
        List = list;
        Origin = origin;
        Bounds = new AvaloniaRect(0, 0, size.Width, size.Height);
        MaskBitmap = maskBitmap;
    }

    public DrawList List { get; }

    public CorePoint Origin { get; }

    public AvaloniaRect Bounds { get; }

    public Bitmap? MaskBitmap { get; }
}

/// <summary>
/// <see cref="CompositionCustomVisualHandler"/> 的 Node 实现。
///
/// 它只画传进来的快照，不读取 Node、不碰布局、不做命中。
/// 真正的 Node 状态在 UI 线程被转成 <see cref="NodeDrawSnapshot"/>；OnRender 可能在合成线程执行，
/// 因此这里只暴露一个原子替换的快照引用。
/// </summary>
internal sealed class NodeContentHandler : CompositionCustomVisualHandler
{
    /// <summary>
    /// 请求一次重绘。CompositionCustomVisualHandler.Invalidate 只能在合成器持有锁时调用，
    /// 不能从 UI 线程直接调用；因此 UI 线程先把快照写好，再发送这条消息，
    /// 由 <see cref="OnMessage"/> 在合成器锁内触发 Invalidate。
    /// </summary>
    public static readonly object InvalidateMessage = new();

    private readonly DrawReplay _replay = new();
    private NodeDrawSnapshot? _snapshot;

    public void SetSnapshot(NodeDrawSnapshot snapshot)
    {
        System.ArgumentNullException.ThrowIfNull(snapshot);
        Volatile.Write(ref _snapshot, snapshot);
    }

    /// <summary>当前快照（掩膜收集用；旧掩膜位图不主动释放——替换瞬间合成线程可能仍在绘制，靠 GC 回收原生侧）。</summary>
    internal NodeDrawSnapshot? CurrentSnapshot => Volatile.Read(ref _snapshot);

    public override void OnMessage(object message)
    {
        if (ReferenceEquals(message, InvalidateMessage))
            Invalidate();
    }

    public override AvaloniaRect GetRenderBounds() =>
        Volatile.Read(ref _snapshot)?.Bounds ?? default;

    public override void OnRender(ImmediateDrawingContext drawingContext)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        if (snapshot is null || (snapshot.List.Count == 0 && snapshot.MaskBitmap is null))
            return;

        using var context = ImmediateDrawingContextAdapter.Create(drawingContext);
        // 掩膜位图已在视觉本地坐标系（左上即本地原点），在 -Origin 平移之外直接绘制；
        // 其上叠加的矩形阴影列表仍按根坐标经平移回放（通常为空）。
        if (snapshot.MaskBitmap is { } mask)
            context.DrawImage(mask, new AvaloniaRect(0, 0, mask.PixelSize.Width, mask.PixelSize.Height));
        using (context.PushTransform(
                   AvaloniaMatrix.CreateTranslation(-snapshot.Origin.X, -snapshot.Origin.Y)))
        {
            _replay.Replay(context, snapshot.List);
        }
    }
}
