using System.Runtime.CompilerServices;

// 单库合并后仅向各测试程序集与仓库内 Demo 开放 internal（原三工程各自的 InternalsVisibleTo 网在此收敛为一份）。
[assembly: InternalsVisibleTo("Reactor.Demo")]
[assembly: InternalsVisibleTo("Reactor.Gallery")]
[assembly: InternalsVisibleTo("Reactor.Testing")]
[assembly: InternalsVisibleTo("Reactor.Core.Tests")]
[assembly: InternalsVisibleTo("Reactor.Declarative.Tests")]
[assembly: InternalsVisibleTo("Reactor.Rendering.Avalonia.Tests")]
[assembly: InternalsVisibleTo("Reactor.Rendering.Avalonia.PixelTests")]
