using Xunit;

namespace Reactor.Rendering.Avalonia.Tests;

/// <summary>
/// Rendering 测试串行集合：全部用例归入本集合顺序执行（不并行）。
/// 组合器触碰用例再经 TestComposition.Run marshaling 到专用 UI 线程执行，
/// 与平台初始化/组合器创建同线程，消除分发所有权竞态（见 TestComposition 注释）。
/// </summary>
[CollectionDefinition("RenderingSerial", DisableParallelization = true)]
public sealed class RenderingSerialCollection : ICollectionFixture<RenderingSerialFixture>
{
}

/// <summary>集合夹具（仅占位）：初始化由 TestComposition 专用线程在首次触碰时完成。</summary>
public sealed class RenderingSerialFixture
{
}
