using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Point = Reactor.Core.Point;
using Size = Reactor.Core.Size;
using Reactor.Gallery;
using Xunit;

namespace Reactor.Declarative.Tests;

/// <summary>Gallery 外壳逻辑折磨测试（纯逻辑面 + 真实字体量测）：
/// 帧循环按生产宿主同构驱动——输入事件先合并处理、Render 优先级的重组随后执行、/layout 趟
/// 在趟内循环至稳定（对应 Avalonia LayoutManager 的 ExecuteLayoutPass），并断言单趟量测循环
/// 次数不超过 Avalonia 队列上限 10（超限后 Avalonia 丢弃入队且后续失效空转，布局永久停摆）。
/// 每步停稳后整树审计：已排列父节点下不得有未排列/量测失效节点。</summary>
public sealed class GalleryTortureTests
{
    // 字体量测引导见 Reactor.Testing.FontTestBootstrap（全进程共享单次）。

    sealed class Shell : IDisposable
    {
        readonly ComponentEngine _engine;
        readonly ManualRecomposerScheduler _scheduler = new();
        readonly PointerInputEventProcessor _processor = new();
        readonly Node _root;
        double _w = 1100, _h = 750;
        bool _layoutQueued = true;
        bool _measuring;
        string? _stack;
        readonly List<string> _trace = new();
        Node? _watched;
        readonly HashSet<Node> _hooked = new();

        bool _inPlace;

        void OnNodeInvalidated(Node node, InvalidationPhase phase)
        {
            if (phase == InvalidationPhase.Measure && _inPlace && _stack is null && node is ContainerNode)
                _stack = Describe(node) + "\n" + Environment.StackTrace;
        }

        public int MaxCyclesPerPass { get; private set; }
        public string MaxCyclesStage { get; private set; } = "";

        public Shell()
        {
            FontTestBootstrap.Ensure();
            _engine = new ComponentEngine(
                new GalleryComponent(_ => { }), new AvaloniaTextShaper(), scheduler: _scheduler);
            _engine.Mount();
            _root = _engine.Root!;
            _engine.Committed += _ => _layoutQueued = true;
            _root.Invalidated += (_, phase) =>
            {
                // 与 Avalonia LayoutManager 同构：量测执行期内的失效入队是空操作
                // （控件正在量测、IsMeasureValid 已为假），只统计排列期与趟外失效。
                if (phase is InvalidationPhase.Measure or InvalidationPhase.Arrange && !_measuring)
                    _layoutQueued = true;
            };
            Settle("mount");
        }

        public void Dispose() => _engine.Dispose();

        /// <summary>一趟布局：Measure+Place 循环至趟内失效排空（Avalonia ExecuteLayoutPass 同构）。</summary>
        void LayoutPass(string stage)
        {
            List<string> CollectSources()
            {
                var invalid = new List<string>();
                void Collect(Node node)
                {
                    foreach (var child in node.Children)
                        Collect(child);

                    // 源头：自身失效但无子节点失效（祖先只是冒泡链）。
                    if (!node.IsMeasureValid && node.Children.All(c => c.IsMeasureValid))
                        invalid.Add(Describe(node) + $" meas={node.MeasuredSize.Width:F0}x{node.MeasuredSize.Height:F0}");
                }

                Collect(_root);
                return invalid;
            }

            List<Node> CollectSourceNodes()
            {
                var nodes = new List<Node>();
                void Collect(Node node)
                {
                    foreach (var child in node.Children)
                        Collect(child);

                    if (!node.IsMeasureValid && node.Children.All(c => c.IsMeasureValid))
                        nodes.Add(node);
                }

                Collect(_root);
                return nodes;
            }

            IEnumerable<Node> WalkAll()
            {
                yield return _root;
                foreach (var child in _root.Children)
                {
                    yield return child;
                    foreach (var descendant in WalkAll(child))
                        yield return descendant;
                }

                static IEnumerable<Node> WalkAll(Node node)
                {
                    foreach (var child in node.Children)
                    {
                        yield return child;
                        foreach (var descendant in WalkAll(child))
                            yield return descendant;
                    }
                }
            }

            _layoutQueued = false;
            _stack = null;
            _watched = null;
            _trace.Clear();
            var cycles = 0;
            while (true)
            {
                cycles++;
                // 与生产 MeasureOverride 对齐：先把画布尺寸喂给树根（内嵌切片根坐标依赖它）。
                _root.SetTreeViewportSize(new Size(_w, _h));
                _measuring = true;
                try { _root.Measure(Constraints.Loose(_w, _h), new MeasureContext()); }
                finally { _measuring = false; }
                var afterMeasure = CollectSources();
                if (_watched is not null && _trace.Count < 24)
                    _trace.Add($"c{cycles} afterMeasure valid={_watched.IsMeasureValid}");
                _inPlace = true;
                try { _root.Place(Point.Zero, new PlacementContext()); }
                finally { _inPlace = false; }
                if (_watched is not null && _trace.Count < 24)
                    _trace.Add($"c{cycles} afterPlace valid={_watched.IsMeasureValid}");
                if (!_layoutQueued)
                    break;

                _layoutQueued = false;
                if (_watched is null)
                {
                    var sources = CollectSourceNodes();
                    if (sources.Count > 0)
                    {
                        _watched = sources[0];
                        foreach (var n in WalkAll())
                        {
                            if (n is ContainerNode && _hooked.Add(n))
                                n.Invalidated += OnNodeInvalidated;
                        }
                    }
                }

                if (cycles >= 25)
                {
                    var afterPlace = CollectSources();
                    var chain = new List<string>();
                    for (Node? n = _watched; n is not null; n = n.Parent)
                        chain.Add(n.GetType().Name);
                    Assert.Fail(
                        $"布局趟不收敛 stage={stage} cycles>{cycles}\n量测后失效源({afterMeasure.Count}):\n" +
                        string.Join("\n", afterMeasure.Take(10)) +
                        $"\n排列后失效源({afterPlace.Count}):\n" +
                        string.Join("\n", afterPlace.Take(10)) +
                        $"\n源头父链: {string.Join(" <- ", chain)}\n源头跟踪:\n" +
                        string.Join("\n", _trace) +
                        "\n源头节点被失效栈:\n" + _stack);
                }
            }

            if (cycles > MaxCyclesPerPass)
            {
                MaxCyclesPerPass = cycles;
                MaxCyclesStage = stage;
            }

            Assert.True(cycles <= 10,
                $"单趟量测循环超 Avalonia 队列上限: stage={stage} cycles={cycles}（超限入队被丢弃且后续失效空转，布局停摆）");
        }

        /// <summary>跑调度器与布局至静止；超帧数判活锁。</summary>
        public void Settle(string stage, int maxFrames = 80)
        {
            for (var frame = 0; frame < maxFrames; frame++)
            {
                var did = false;
                var guard = 0;
                while (_scheduler.HasPending && guard++ < 50)
                {
                    _scheduler.RunFrame();
                    did = true;
                }

                if (_layoutQueued)
                {
                    LayoutPass(stage);
                    did = true;
                }

                if (!did)
                    return;
            }

            Assert.Fail($"未在 {maxFrames} 帧内停稳 stage={stage} pending={_scheduler.HasPending} layoutQueued={_layoutQueued}");
        }

        /// <summary>仅跑布局趟（模拟重组前先布局的帧序：悬停失效先行、松手切页随后）。</summary>
        public void LayoutOnly(string stage)
        {
            if (_layoutQueued)
                LayoutPass(stage);
        }

        void Send(PointerEventType type, Point point, Point scrollDelta = default)
        {
            _processor.Process(_root, new PointerEvent(
                type,
                new[]
                {
                    new PointerInputChange(
                        1, point, point,
                        pressed: type == PointerEventType.Press,
                        previousPressed: type == PointerEventType.Release,
                        scrollDelta: scrollDelta),
                }));
        }

        public TextNode? FindText(string value)
        {
            TextNode? Walk(Node node)
            {
                if (node is TextNode text && text.Text == value)
                    return text;

                foreach (var child in node.Children)
                {
                    var found = Walk(child);
                    if (found is not null)
                        return found;
                }

                return null;
            }

            return Walk(_root);
        }

        static Point CenterOf(Node node) =>
            new(node.Position.X + node.ArrangedSize.Width / 2, node.Position.Y + node.ArrangedSize.Height / 2);

        /// <summary>合并式点击：Move/Press/Release 一口气发出，帧间隙不跑调度（真实鼠标时序）。</summary>
        public void ClickTextCoalesced(string label)
        {
            var node = Assert.IsType<TextNode>(FindText(label));
            var point = CenterOf(node);
            Send(PointerEventType.Move, point);
            Send(PointerEventType.Press, point);
            Send(PointerEventType.Release, point);
        }

        public void ClickText(string label, string stage)
        {
            ClickTextCoalesced(label);
            Settle(stage);
        }

        public void HoverText(string label)
        {
            var node = Assert.IsType<TextNode>(FindText(label));
            Send(PointerEventType.Move, CenterOf(node));
        }

        public void Wheel(Point point, Point delta, string stage)
        {
            Send(PointerEventType.Scroll, point, delta);
            Settle(stage);
        }

        public void Resize(double w, double h, string stage)
        {
            _w = w;
            _h = h;
            _layoutQueued = true;
            Settle(stage);
        }

        /// <summary>点标题栏最右图标按钮（主题切换）：标题行内按 X 序最后一个图标即主题钮。</summary>
        public void ClickThemeButton(string stage)
        {
            var icons = new List<VectorImageNode>();
            void Walk(Node node)
            {
                if (node is VectorImageNode icon && icon.IsPlaced && icon.Position.Y < 48)
                    icons.Add(icon);

                foreach (var child in node.Children)
                    Walk(child);
            }

            Walk(_root);
            var theme = icons.OrderBy(i => i.Position.X).LastOrDefault();
            Assert.NotNull(theme);
            var point = CenterOf(theme!);
            Send(PointerEventType.Move, point);
            Send(PointerEventType.Press, point);
            Send(PointerEventType.Release, point);
            Settle(stage);
        }

        /// <summary>点标题栏最左图标按钮（返回）：标题行内按 X 序第一个图标即返回钮。</summary>
        public void ClickBackButton(string stage)
        {
            var icons = new List<VectorImageNode>();
            void Walk(Node node)
            {
                if (node is VectorImageNode icon && icon.IsPlaced && icon.Position.Y < 48)
                    icons.Add(icon);

                foreach (var child in node.Children)
                    Walk(child);
            }

            Walk(_root);
            var back = icons.OrderBy(i => i.Position.X).FirstOrDefault();
            Assert.NotNull(back);
            var point = CenterOf(back!);
            Send(PointerEventType.Move, point);
            Send(PointerEventType.Press, point);
            Send(PointerEventType.Release, point);
            Settle(stage);
        }

        static string Describe(Node node) =>
            node is TextNode text
                ? $"{node.GetType().Name} '{text.Text}' pos={node.Position.X:F0},{node.Position.Y:F0} arr={node.ArrangedSize.Width:F0}x{node.ArrangedSize.Height:F0}"
                : $"{node.GetType().Name} pos={node.Position.X:F0},{node.Position.Y:F0} arr={node.ArrangedSize.Width:F0}x{node.ArrangedSize.Height:F0}";

        /// <summary>整树审计：父已排列则子不得未排列；停稳后全树量测须有效。</summary>
        public void Audit(string stage)
        {
            var offenders = new List<string>();
            void Walk(Node node, Node? parent)
            {
                if (parent is { IsPlaced: true } && !node.IsPlaced)
                    offenders.Add($"未排列: {Describe(node)}");
                if (!node.IsMeasureValid)
                    offenders.Add($"量测失效残留: {Describe(node)}");

                foreach (var child in node.Children)
                    Walk(child, node);
            }

            Walk(_root, null);
            Assert.True(offenders.Count == 0,
                $"{stage} 整树审计失败（{offenders.Count}）:\n" + string.Join("\n", offenders.Take(15)));
        }

        public void AssertTextPlaced(string label, string stage)
        {
            var node = Assert.IsType<TextNode>(FindText(label));
            Assert.True(node.IsPlaced, $"{stage}: '{label}' 未排列");
            Assert.True(node.ArrangedSize.Width > 0, $"{stage}: '{label}' 宽度为零");
        }

        /// <summary>两级导航：点分类（导航项或主页卡）进分类页，再点控件（导航子项或分类卡）进单控件页。</summary>
        public void GoCategory(string categoryLabel, string stage) => ClickText(categoryLabel, stage);

        /// <summary>在全部同名文本中取最靠右者（内容区卡片标题在窗格标签之右；
        /// 窗格行可能被推离窗格视口、离屏点按落空，卡片恒在内容区首屏）。</summary>
        public TextNode? FindTextPreferContent(string value)
        {
            TextNode? best = null;
            void Walk(Node node)
            {
                if (node is TextNode text && text.Text == value && text.IsPlaced &&
                    (best is null || text.Position.X > best.Position.X))
                    best = text;

                foreach (var child in node.Children)
                    Walk(child);
            }

            Walk(_root);
            return best;
        }

        public void ClickTextPreferContent(string label, string stage)
        {
            var node = Assert.IsType<TextNode>(FindTextPreferContent(label));
            var point = CenterOf(node);
            Send(PointerEventType.Move, point);
            Send(PointerEventType.Press, point);
            Send(PointerEventType.Release, point);
            Settle(stage);
        }

        public void GoControl(string categoryLabel, string controlLabel, string stage)
        {
            // 经主页卡片进分类（窗格展开多个子项后后续分类行可能被推离窗格视口，
            // 离屏坐标点按会落到别行上；主页卡片恒在内容区首屏）。
            ClickText("主页", stage + "-home");
            ClickTextPreferContent(categoryLabel, stage + "-cat");
            ClickTextPreferContent(controlLabel, stage + "-ctrl");
        }

        /// <summary>Button 单控件页断言（两级重构后原 Basics 三件套各居一页；计数回页重挂归零）。</summary>
        public void AssertBasics(string stage)
        {
            AssertTextPlaced("点我 +1 (0)", stage);
        }

        public void AssertTogglePage(string stage)
        {
            var toggle = Assert.IsType<TextNode>(FindText("已关"));
            Assert.True(toggle.IsPlaced, $"{stage}: ToggleButton 未排列");
            Assert.True(toggle.Parent!.ArrangedSize.Width < 400,
                $"{stage}: ToggleButton 父容器宽={toggle.Parent!.ArrangedSize.Width}");
            AssertTextPlaced("连发 0", stage);
        }
    }

    [Fact]
    public void Collections_Switch_PassCycles_Within_Avalonia_Cap()
    {
        using var shell = new Shell();
        shell.Audit("mount");

        // 悬停先行一趟布局（主页上为导航项），再松手切入 Collections 分类页；
        // 帧序「布局在前、重组在后」是生产 Render 优先级竞争的真实形态。
        shell.HoverText("集合");
        shell.LayoutOnly("hover-layout");
        shell.ClickTextCoalesced("集合");
        shell.Settle("into-collections-cat");
        shell.Audit("collections-cat");
        shell.ClickText("LazyList（虚拟列表）", "into-lazylist");
        shell.Audit("collections");
        Assert.NotNull(shell.FindText("虚拟行 1"));

        // 从 Collections 切回：悬停触发旧页再布局（内嵌切片逐轮收敛），随后切页——
        // 单趟循环若超 10，Avalonia 队列丢弃入队、后续切页失效空转（实机控件消失链）。
        shell.HoverText("基础输入");
        shell.LayoutOnly("hover-layout-collections");
        shell.Audit("collections-after-hover-layout");
        shell.ClickTextCoalesced("基础输入");
        shell.Settle("back-to-basics-cat");
        shell.Audit("basics-cat-returned");
        shell.ClickText("Button", "back-to-button");
        shell.Audit("basics-returned");
        shell.AssertBasics("basics-returned");
    }

    [Fact]
    public void Rapid_Alternating_Switches_Audit_Clean_Each_Step()
    {
        using var shell = new Shell();
        for (var i = 0; i < 3; i++)
        {
            shell.GoControl("集合", "LazyList（虚拟列表）", $"alt{i}-collections");
            shell.Audit($"alt{i}-collections");
            AssertTextOnCollections();

            shell.GoControl("基础输入", "Button", $"alt{i}-basics");
            shell.Audit($"alt{i}-basics");
            shell.AssertBasics($"alt{i}-basics");

            shell.ClickText("ToggleButton / RepeatButton", $"alt{i}-toggle");
            shell.Audit($"alt{i}-toggle");
            shell.AssertTogglePage($"alt{i}-toggle");

            shell.GoControl("布局与媒体", "Card", $"alt{i}-layout");
            shell.Audit($"alt{i}-layout");

            shell.GoControl("基础输入", "Button", $"alt{i}-basics2");
            shell.Audit($"alt{i}-basics2");
            shell.AssertBasics($"alt{i}-basics2");
        }

        void AssertTextOnCollections() => shell.AssertTextPlaced("虚拟行 1", "collections");
    }

    [Fact]
    public void Focused_Page_Control_Then_Switches_Audit_Clean()
    {
        using var shell = new Shell();
        // 先进 Button 页并点页内按钮建立焦点，再来回切页——焦点所有者指向已销毁子树时的审计。
        shell.GoControl("基础输入", "Button", "focus-enter");
        shell.ClickText("点我 +1 (0)", "focus-click");
        shell.GoControl("集合", "LazyList（虚拟列表）", "focus-to-collections");
        shell.Audit("focus-collections");
        shell.GoControl("基础输入", "Button", "focus-back");
        shell.Audit("focus-back");
        shell.AssertBasics("focus-back");

        // 若焦点在切页后残留在旧节点上，此处再点页内控件应能正常激活并停稳。
        shell.ClickText("点我 +1 (0)", "focus-reclick");
        shell.Audit("focus-reclick");
    }

    [Fact]
    public void Wheel_Scroll_Then_Switches_Audit_Clean()
    {
        using var shell = new Shell();
        shell.GoControl("集合", "LazyList（虚拟列表）", "wheel-collections");
        shell.Audit("wheel-collections");

        // 内容区滚轮多下（折磨内嵌切片随偏移逐轮重算）。
        var point = new Point(700, 400);
        for (var i = 0; i < 3; i++)
            shell.Wheel(point, new Point(0, -3), $"wheel-{i}");

        shell.Audit("wheel-scrolled");
        shell.GoControl("基础输入", "Button", "wheel-back");
        shell.Audit("wheel-back");
        shell.AssertBasics("wheel-back");
        shell.GoControl("集合", "LazyList（虚拟列表）", "wheel-return");
        shell.Audit("wheel-return");
    }

    [Fact]
    public void Resize_And_Theme_Between_Switches_Audit_Clean()
    {
        using var shell = new Shell();
        shell.GoControl("集合", "LazyList（虚拟列表）", "resize-collections");
        shell.Resize(1024, 700, "resize-small");
        shell.Audit("resize-small");
        shell.Resize(1100, 750, "resize-back");
        shell.Audit("resize-back");

        // 主题翻转（标题栏主题钮；页脚不再放主题项，左下角为设置）后切页。
        shell.ClickThemeButton("theme-flip");
        shell.Audit("theme-flipped");
        shell.GoControl("基础输入", "Button", "theme-back");
        shell.Audit("theme-back");
        shell.AssertBasics("theme-back");
    }

    [Fact]
    public void Back_Button_And_Repeated_Same_Item_Audit_Clean()
    {
        using var shell = new Shell();
        shell.GoCategory("集合", "back-to-collections");

        // 重复点当前选中项（无页面变化的 invoke）不应破坏停稳与审计。
        shell.ClickText("集合", "back-same-again");
        shell.Audit("back-same-again");

        // 返回：分类页回主页；再进 Button 页断言完好。
        shell.ClickBackButton("back-click");
        shell.Audit("back-click");
        shell.AssertTextPlaced("Avalonia Reactor Gallery", "back-home");
        shell.GoControl("基础输入", "Button", "back-to-button");
        shell.Audit("back-to-button");
        shell.AssertBasics("back-to-button");
    }
}
