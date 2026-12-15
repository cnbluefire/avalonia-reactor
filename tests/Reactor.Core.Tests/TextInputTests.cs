using System;
using System.Collections.Generic;
using System.Linq;
using Reactor.Core;
using Xunit;

namespace Reactor.Core.Tests;

/// <summary>纯文本输入（TextInputNode）契约：受控打字/删除/方向/选区替换、Home/End/Ctrl+A、点选拖选、占位符与禁用。</summary>
public sealed class TextInputTests
{
    private static (TextInputNode Node, FocusOwner Owner, Func<string?> Changed) Build(
        string initial = "", bool enabled = true, IClipboard? clipboard = null, bool password = false)
    {
        string? changed = null;
        TextInputNode node = null!;
        node = new TextInputNode(
            new FixedTextShaper(), initial,
            v =>
            {
                changed = v;
                node.Value = v;
            },
            enabled: enabled,
            password: password, textInsets: new Thickness(10, 5, 6, 6));
        node.ClipboardProvider = clipboard is null ? null : () => clipboard;
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var owner = new FocusOwner(node);
        var focusable = node.Modifiers.Find<Focusable>();
        Assert.NotNull(focusable);
        Assert.True(owner.RequestFocus(focusable!));
        return (node, owner, () => changed);
    }

    static bool Type(FocusOwner owner, string text) =>
        owner.DispatchKeyEvent(new KeyEvent(Key.Unknown, KeyEventType.KeyDown, KeyboardModifiers.None, text));

    static bool PressKey(FocusOwner owner, Key key, KeyboardModifiers modifiers = KeyboardModifiers.None, string? symbol = null) =>
        owner.DispatchKeyEvent(new KeyEvent(key, KeyEventType.KeyDown, modifiers, symbol: symbol));

    [Fact]
    public void Typing_Inserts_At_Caret_And_Reports_Change()
    {
        var (node, owner, changed) = Build();

        Assert.True(Type(owner, "hello"));
        Assert.Equal("hello", changed());
        Assert.Equal("hello", node.Value);
        Assert.Equal(5, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Backspace));
        Assert.Equal("hell", node.Value);
        Assert.Equal(4, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Left));
        Assert.Equal(3, node.CaretOffset);

        Assert.True(Type(owner, "X"));
        Assert.Equal("helXl", node.Value);
        Assert.Equal(4, node.CaretOffset);
    }

    [Fact]
    public void Shift_Selection_Is_Replaced_By_Typing()
    {
        var (node, owner, _) = Build("hello");

        Assert.True(PressKey(owner, Key.End));
        Assert.True(PressKey(owner, Key.Left, KeyboardModifiers.Shift));
        Assert.Equal(4, node.SelectionStart);
        Assert.Equal(5, node.SelectionEnd);

        Assert.True(Type(owner, "Y"));
        Assert.Equal("hellY", node.Value);
        Assert.Equal(5, node.CaretOffset);
        Assert.Equal(5, node.SelectionStart);
    }

    [Fact]
    public void Home_End_And_CtrlA()
    {
        var (node, owner, _) = Build("hello");

        Assert.True(PressKey(owner, Key.Home));
        Assert.Equal(0, node.CaretOffset);

        Assert.True(PressKey(owner, Key.End));
        Assert.Equal(5, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Unknown, KeyboardModifiers.Ctrl, symbol: "a"));
        Assert.Equal(0, node.SelectionStart);
        Assert.Equal(5, node.SelectionEnd);

        Assert.True(PressKey(owner, Key.Delete));
        Assert.Equal("", node.Value);
    }

    [Fact]
    public void Pointer_Selects_And_Drag_Extends()
    {
        var (node, _, _) = Build("hello");
        var processor = new PointerInputEventProcessor();

        void Send(PointerEventType type, double x, double y) =>
            processor.Process(node, new PointerEvent(type, new[]
            {
                new PointerInputChange(
                    1, new Point(x, y), new Point(x, y),
                    pressed: type == PointerEventType.Press,
                    previousPressed: type != PointerEventType.Press),
            }));

        // 左内边距 8、字符宽 8：x=24 → 第 2 个字符后（偏移 2）。
        Send(PointerEventType.Press, 24, 10);
        Assert.Equal(2, node.CaretOffset);

        Send(PointerEventType.Move, 48, 10);
        Assert.Equal(2, node.SelectionStart);
        Assert.Equal(5, node.SelectionEnd);
    }

    [Fact]
    public void Empty_PureInput_Measures_To_Empty_Text()
    {
        var (node, _, _) = Build();

        // 纯输入无占位符/最小高（归 TextBox 样式壳）：空文本宽 = 构造内边距和，高 = 行高+上下内边距。
        Assert.Equal(16, node.MeasuredSize.Width);
        Assert.Equal(27, node.MeasuredSize.Height);
    }

    /// <summary>单行节点被拉高于内容时光标纵向居中（空文本亦然；TextBox 壳恢复 Stretch 后由节点内部居中）。</summary>
    [Fact]
    public void SingleLine_Caret_Is_Vertically_Centered_When_Taller()
    {
        var (node, _, _) = Build();
        node.Measure(Constraints.Tight(200, 60), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var caret = node.Children.First();
        // 内容高 60-11=49、行高 16：光标 Y ≈ 5+(49-16)/2 = 21.5（顶对齐时为 5）。
        Assert.True(caret.Position.Y > 12, $"caret Y={caret.Position.Y}");
    }

    [Fact]
    public void Disabled_Ignores_Keyboard_And_Pointer()
    {
        var (node, owner, changed) = Build("hi", enabled: false);

        Assert.False(Type(owner, "x"));
        Assert.Equal("hi", node.Value);
        Assert.Null(changed());
    }

    [Fact]
    public void Value_Clamps_Caret_On_External_Shrink()
    {
        var (node, owner, _) = Build("hello");
        Assert.True(PressKey(owner, Key.End));
        Assert.Equal(5, node.CaretOffset);

        node.Value = "hi";
        Assert.Equal(2, node.CaretOffset);
        Assert.Equal(2, node.SelectionStart);
    }

    [Fact]
    public void Multiline_Wraps_And_Measures_Total_Height()
    {
        var (node, _, _) = BuildMultiline("0123456789ABCDEFGHIJ");

        // 宽 56（内宽 40、每行 5 字）：20 字 = 4 行 × 16 + 上下内边距 11（WinUI 10,5,6,6）。
        Assert.Equal(75, node.MeasuredSize.Height);
        Assert.Equal(56, node.MeasuredSize.Width);
    }

    [Fact]
    public void Multiline_Enter_Inserts_Newline_SingleLine_Ignores()
    {
        var (node, owner, _) = BuildMultiline("ab");
        Assert.True(PressKey(owner, Key.End));
        Assert.True(PressKey(owner, Key.Enter));
        Assert.Equal("ab\n", node.Value);
        Assert.Equal(3, node.CaretOffset);

        var (single, singleOwner, _) = Build("ab");
        Assert.True(PressKey(singleOwner, Key.End));
        Assert.False(PressKey(singleOwner, Key.Enter));
        Assert.Equal("ab", single.Value);
    }

    [Fact]
    public void Multiline_Up_Down_And_Line_Home_End()
    {
        var (node, owner, _) = BuildMultiline("aaaaabbbbbccccc");

        // End 到当前行尾（多行语义），再向下逐行移动。
        Assert.True(PressKey(owner, Key.End));
        Assert.Equal(5, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Down));
        Assert.Equal(10, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Down));
        Assert.Equal(15, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Up));
        Assert.Equal(10, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Up));
        Assert.Equal(5, node.CaretOffset);

        // 偏移 5 同属行0尾/行1首（换行界）：Home 到该行首不动；Left 回行0 后 Home 到行首 0。
        Assert.True(PressKey(owner, Key.Home));
        Assert.Equal(5, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Left));
        Assert.Equal(4, node.CaretOffset);

        Assert.True(PressKey(owner, Key.Home));
        Assert.Equal(0, node.CaretOffset);

        Assert.True(PressKey(owner, Key.End));
        Assert.Equal(5, node.CaretOffset);
    }

    [Fact]
    public void Unfocused_Caret_Props_Are_Hidden()
    {
        var node = new TextInputNode(new FixedTextShaper(), "hello");
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var caret = Assert.Single(node.Children);
        Assert.Equal(0, caret.VisualProperties!.Opacity, 3);
    }

    [Fact]
    public void Caret_Is_Independent_Child_At_Caret_Rect()
    {
        var (node, _, _) = Build("hello");
        node.FocusAndPlaceCaretAtEnd();
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        // 光标是独立子节点（组合闪烁承载）：本地原点落在查询光标矩形左上角，宽 1.5。
        var caret = Assert.Single(node.Children);
        Assert.Equal(1.5, caret.MeasuredSize.Width, 3);
        var rect = node.GetCaretRectInRoot();
        var caretRoot = caret.Coordinates.LocalToWindow(Point.Zero);
        Assert.Equal(rect.X, caretRoot.X, 3);
        Assert.Equal(rect.Y, caretRoot.Y, 3);
    }

    [Fact]
    public void Multiline_Caret_Scrolls_Internally_To_Stay_Visible()
    {
        var (node, owner, _) = BuildMultiline("aaaaabbbbbccccc", height: 40);
        Assert.True(PressKey(owner, Key.End));
        Assert.True(PressKey(owner, Key.Down));
        Assert.True(PressKey(owner, Key.Down));
        Assert.Equal(15, node.CaretOffset);

        // 重新测量后内部纵滚把光标行（32..48）滚进高 29 的视口（40 − 上下内边距 11）：滚动 19，文本原点 Y = 上内边距 5 − 19 = −14。
        node.Measure(Constraints.Tight(56, 40), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var list = new DrawList();
        node.Draw(list, new DrawContext());
        var textOp = list.Ops.OfType<DrawTextOp>().Single();
        Assert.Equal(-14, textOp.Origin.Y);
    }

    [Fact]
    public void Multiline_Pointer_Selects_On_Second_Line()
    {
        var (node, _, _) = BuildMultiline("aaaaabbbbbccccc");
        var processor = new PointerInputEventProcessor();

        // 第二行点在第 2 字处：内边距 (10,5) + 行内 (16,8) → offset 5+2=7。
        processor.Process(node, new PointerEvent(
            PointerEventType.Press,
            new[]
            {
                new PointerInputChange(1, new Point(24, 28), new Point(24, 28), pressed: true, previousPressed: false),
            }));

        Assert.Equal(7, node.CaretOffset);
    }

    [Fact]
    public void Semantics_SetText_Writes_Value_And_Moves_Caret_To_End()
    {
        var (node, _, _) = Build("hi");
        var semantics = node.Modifiers.Find<Semantics>();
        Assert.NotNull(semantics);
        Assert.Equal("hi", semantics!.EditableText);
        Assert.NotNull(semantics.SetText);

        Assert.True(semantics.SetText!("新值"));
        Assert.Equal("新值", node.Value);
        Assert.Equal(2, node.CaretOffset);
        Assert.Equal("新值", semantics.EditableText);
    }

    [Fact]
    public void Semantics_SetText_With_Rejecting_Parent_Keeps_Caret_In_Range_Until_Echo()
    {
        // 回归：SetText 先推进光标再回调时，父级未回写（拒绝/异步）期间绘制会越界抛错。
        string? reported = null;
        var node = new TextInputNode(
            new FixedTextShaper(), "abcd", v => reported = v);
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));

        var semantics = node.Modifiers.Find<Semantics>()!;
        Assert.True(semantics.SetText!("abcdef"));
        Assert.Equal("abcdef", reported);
        Assert.True(node.CaretOffset <= node.Value.Length);

        var list = new DrawList();
        node.Draw(list, new DrawContext());

        node.Value = "abcdef";
        Assert.Equal(6, node.CaretOffset);
    }

    [Fact]
    public void Typing_With_Async_Echo_Does_Not_Advance_Caret_Past_Value()
    {
        string? reported = null;
        var node = new TextInputNode(
            new FixedTextShaper(), "abcd", v => reported = v);
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        node.FocusAndPlaceCaretAtEnd();

        Assert.True(Type(owner, "x"));
        Assert.Equal("abcdx", reported);
        Assert.Equal(4, node.CaretOffset);

        node.Value = "abcdx";
        Assert.Equal(5, node.CaretOffset);
    }

    [Fact]
    public void Disabled_Removes_SetText_Action()
    {
        var (node, owner, changed) = Build("hi", enabled: false);
        var semantics = node.Modifiers.Find<Semantics>();

        Assert.Equal("hi", semantics!.EditableText);
        Assert.Null(semantics.SetText);

        Assert.False(Type(owner, "x"));
        Assert.Equal("hi", node.Value);
        Assert.Null(changed());
    }

    [Fact]
    public void Copy_And_Cut_Use_Clipboard()
    {
        var fake = new FakeClipboard();
        var (node, owner, _) = Build("hello", clipboard: fake);

        Assert.True(PressKey(owner, Key.End));
        Assert.True(PressKey(owner, Key.Left, KeyboardModifiers.Shift));
        Assert.True(PressKey(owner, Key.Left, KeyboardModifiers.Shift));

        Assert.True(PressKey(owner, Key.Unknown, KeyboardModifiers.Ctrl, symbol: "c"));
        Assert.Equal("lo", fake.Text);
        Assert.Equal("hello", node.Value);

        Assert.True(PressKey(owner, Key.Unknown, KeyboardModifiers.Ctrl, symbol: "x"));
        Assert.Equal("lo", fake.Text);
        Assert.Equal("hel", node.Value);
        Assert.Equal(3, node.CaretOffset);
    }

    [Fact]
    public void Paste_Inserts_Clipboard_Text()
    {
        var fake = new FakeClipboard { Text = "XYZ" };
        var (node, owner, _) = Build("hello", clipboard: fake);

        Assert.True(PressKey(owner, Key.Unknown, KeyboardModifiers.Ctrl, symbol: "v"));
        Assert.Equal("XYZhello", node.Value);
        Assert.Equal(3, node.CaretOffset);
    }

    [Fact]
    public void Clipboard_Without_Provider_Is_NoOp_But_Consumed()
    {
        var (node, owner, _) = Build("hello");
        Assert.True(PressKey(owner, Key.End));
        Assert.True(PressKey(owner, Key.Left, KeyboardModifiers.Shift));

        Assert.True(PressKey(owner, Key.Unknown, KeyboardModifiers.Ctrl, symbol: "c"));
        Assert.Equal("hello", node.Value);
    }

    [Fact]
    public void DoubleClick_Selects_Word_TripleClick_Selects_Paragraph()
    {
        var (node, _, _) = Build("hello world");
        var processor = new PointerInputEventProcessor();

        void Press(double x, long ts) =>
            processor.Process(node, new PointerEvent(
                PointerEventType.Press,
                new[]
                {
                    new PointerInputChange(
                        1, new Point(x, 10), new Point(x, 10),
                        pressed: true, previousPressed: false, timestampNanos: ts),
                }));

        // 第 2 个单词中部（x=56 → offset 6）：首击定光标、次击选词、三击选整行（单行即全文）。
        Press(56, 1_000_000);
        Assert.Equal(6, node.CaretOffset);

        Press(56, 101_000_000);
        Assert.Equal(6, node.SelectionStart);
        Assert.Equal(11, node.SelectionEnd);

        Press(56, 201_000_000);
        Assert.Equal(0, node.SelectionStart);
        Assert.Equal(11, node.SelectionEnd);
    }

    [Fact]
    public void TripleClick_WrappedParagraph_SelectsWholeParagraph()
    {
        // 多行模式 + 软换行：三击落在第一段任一视觉行都应选整段（硬换行之间），不是只选该视觉行。
        var (node, _, _) = BuildMultiline("alpha beta\ngamma delta");
        var processor = new PointerInputEventProcessor();

        void Press(long ts) =>
            processor.Process(node, new PointerEvent(
                PointerEventType.Press,
                new[]
                {
                    new PointerInputChange(
                        1, new Point(20, 10), new Point(20, 10),
                        pressed: true, previousPressed: false, timestampNanos: ts),
                }));

        Press(1_000_000_000);
        Press(1_100_000_000);
        Press(1_200_000_000);

        Assert.Equal(0, node.SelectionStart);
        Assert.Equal("alpha beta\n".Length, node.SelectionEnd);
    }

    /// <summary>双击选词后不松手拖拽：选区应按词扩展（到落点所在词的词尾），不是按 char。
    /// 松手后的新单击拖拽回落 char 粒度。</summary>
    [Fact]
    public void DoubleClickHold_Drag_ExtendsByWord_ThenReleaseResetsToChar()
    {
        var (node, _, _) = Build("hello world gamma");
        var processor = new PointerInputEventProcessor();

        void Send(PointerEventType type, double x, long ts, bool pressed, bool prev) =>
            processor.Process(node, new PointerEvent(
                type,
                new[]
                {
                    new PointerInputChange(
                        1, new Point(x, 10), new Point(x, 10),
                        pressed: pressed, previousPressed: prev, timestampNanos: ts),
                }));

        // 双击 "world"（offset 6..11，x=58）后不松手拖入 "gamma"（落点 x=122 → offset 14）：
        // 按词扩展到 gamma 词尾 17；按 char 则只到 14。
        Send(PointerEventType.Press, 58, 1_000_000, true, false);
        Send(PointerEventType.Press, 58, 101_000_000, true, false);
        Assert.Equal(6, node.SelectionStart);
        Assert.Equal(11, node.SelectionEnd);
        Send(PointerEventType.Move, 122, 116_000_000, true, true);
        Assert.Equal(6, node.SelectionStart);
        Assert.Equal(17, node.SelectionEnd);

        // 松手后单击（位置距上次按下 >16px 且链复位）拖拽：回落 char 粒度（26→offset 2，42→offset 4）。
        Send(PointerEventType.Release, 122, 200_000_000, false, true);
        Send(PointerEventType.Press, 26, 300_000_000, true, false);
        Send(PointerEventType.Move, 42, 316_000_000, true, true);
        Assert.Equal(2, node.SelectionStart);
        Assert.Equal(4, node.SelectionEnd);
    }

    /// <summary>双击选词后不松手向左拖：选区应按词向左扩展并保留完整初始词（"hello world"），不是按 char。</summary>
    [Fact]
    public void DoubleClickHold_DragBackward_ExtendsByWord()
    {
        var (node, _, _) = Build("hello world gamma");
        var processor = new PointerInputEventProcessor();

        void Send(PointerEventType type, double x, long ts, bool pressed, bool prev) =>
            processor.Process(node, new PointerEvent(
                type,
                new[]
                {
                    new PointerInputChange(
                        1, new Point(x, 10), new Point(x, 10),
                        pressed: pressed, previousPressed: prev, timestampNanos: ts),
                }));

        Send(PointerEventType.Press, 58, 1_000_000, true, false);
        Send(PointerEventType.Press, 58, 101_000_000, true, false);
        // 拖入 "hello"（x=26 → offset 2）：按词向左扩展应选满 "hello world" [0,11)；按 char 则 [2,11)。
        Send(PointerEventType.Move, 26, 116_000_000, true, true);
        Assert.Equal(0, node.SelectionStart);
        Assert.Equal(11, node.SelectionEnd);
    }

    /// <summary>三击选段后不松手拖拽：选区应按段（硬换行分隔）扩展——拖入第二段中间时整词第二段一并选入。</summary>
    [Fact]
    public void TripleClickHold_Drag_ExtendsByParagraph()
    {
        string? changed = null;
        TextInputNode node = null!;
        node = new TextInputNode(
            new WrapShaper(), "alpha beta\ngamma delta\nepsilon zeta",
            v =>
            {
                changed = v;
                node.Value = v;
            },
            singleLine: false, textInsets: new Thickness(10, 5, 6, 6));
        node.Measure(Constraints.Loose(200, 200), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));

        var processor = new PointerInputEventProcessor();
        void Send(PointerEventType type, double x, double y, long ts, bool pressed, bool prev) =>
            processor.Process(node, new PointerEvent(
                type,
                new[]
                {
                    new PointerInputChange(
                        1, new Point(x, y), new Point(x, y),
                        pressed: pressed, previousPressed: prev, timestampNanos: ts),
                }));

        // 三击第一段（y=10 第一行）后不松手拖入第二段（y=26 第二行）：
        // 按段扩展应选满前两段 [0,23)；按 char 则只到落点 offset（第二段内）。
        Send(PointerEventType.Press, 20, 10, 1_000_000, true, false);
        Send(PointerEventType.Press, 20, 10, 101_000_000, true, false);
        Send(PointerEventType.Press, 20, 10, 201_000_000, true, false);
        Assert.Equal(0, node.SelectionStart);
        Assert.Equal("alpha beta\n".Length, node.SelectionEnd);
        Send(PointerEventType.Move, 20, 26, 216_000_000, true, true);
        Assert.Equal(0, node.SelectionStart);
        Assert.Equal("alpha beta\ngamma delta\n".Length, node.SelectionEnd);
    }

    [Fact]
    public void Slow_Second_Click_Degenerates_To_Caret()
    {
        var (node, _, _) = Build("hello world");
        var processor = new PointerInputEventProcessor();

        void Press(double x, long ts) =>
            processor.Process(node, new PointerEvent(
                PointerEventType.Press,
                new[]
                {
                    new PointerInputChange(
                        1, new Point(x, 10), new Point(x, 10),
                        pressed: true, previousPressed: false, timestampNanos: ts),
                }));

        Press(56, 1_000_000);
        Press(56, 601_000_000);

        Assert.Equal(6, node.CaretOffset);
        Assert.Equal(6, node.SelectionStart);
        Assert.Equal(6, node.SelectionEnd);
    }

    [Fact]
    public void Password_Masks_Display_And_Semantics_But_Edits_Real_Text()
    {
        var (node, owner, _) = Build("secret", password: true);
        var semantics = node.Modifiers.Find<Semantics>();

        Assert.Equal("••••••", semantics!.EditableText);
        Assert.Equal("••••••", semantics.Configuration.Get(SemanticsProperties.Text));
        Assert.Equal(64, node.MeasuredSize.Width);

        Assert.True(PressKey(owner, Key.End));
        Assert.True(Type(owner, "x"));
        Assert.Equal("secretx", node.Value);
        Assert.Equal("•••••••", semantics.EditableText);
    }

    [Fact]
    public void Password_Blocks_Copy_And_Cut_But_Allows_Paste()
    {
        var fake = new FakeClipboard { Text = "ZZ" };
        var (node, owner, _) = Build("secret", clipboard: fake, password: true);
        Assert.True(PressKey(owner, Key.End));
        Assert.True(PressKey(owner, Key.Left, KeyboardModifiers.Shift));

        Assert.True(PressKey(owner, Key.Unknown, KeyboardModifiers.Ctrl, symbol: "c"));
        Assert.Equal("ZZ", fake.Text);

        Assert.True(PressKey(owner, Key.Unknown, KeyboardModifiers.Ctrl, symbol: "x"));
        Assert.Equal("secret", node.Value);

        Assert.True(PressKey(owner, Key.Unknown, KeyboardModifiers.Ctrl, symbol: "v"));
        Assert.Equal("secreZZ", node.Value);
    }

    [Fact]
    public void Preedit_Draws_Underlined_Composed_Text()
    {
        var (node, owner, _) = Build("hello");
        Assert.True(PressKey(owner, Key.End));

        node.SetPreeditText("X", 0);
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var list = new DrawList();
        node.Draw(list, new DrawContext());
        // 边框描边（高=节点高）与组字下划线（高 1）并存，按高 1 挑下划线那条。
        var stroke = list.Ops.OfType<StrokeRoundedRectOp>().Single(s => s.Rect.Height == 1);
        // 组字段在 caret 5 处：x=左内边距 10 + 40 = 50、宽 8（一个 X）。
        Assert.Equal(50, stroke.Rect.X);
        Assert.Equal(8, stroke.Rect.Width);
        Assert.True(node.IsComposing);
    }

    [Fact]
    public void Preedit_Commit_Inserts_And_Clears()
    {
        var (node, owner, _) = Build("hello");
        Assert.True(PressKey(owner, Key.End));
        node.SetPreeditText("X", 1);

        Assert.True(Type(owner, "X"));
        Assert.Equal("helloX", node.Value);
        Assert.False(node.IsComposing);
    }

    [Fact]
    public void Preedit_Cancel_Restores_Original_Display()
    {
        var (node, owner, _) = Build("hello");
        Assert.True(PressKey(owner, Key.End));

        node.SetPreeditText("XYZ", 1);
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        Assert.Equal(80, node.MeasuredSize.Width);

        node.SetPreeditText(null, null);
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        Assert.Equal(56, node.MeasuredSize.Width);
        Assert.Equal("hello", node.Value);
    }

    [Fact]
    public void Enter_Invokes_OnDone_Only_When_Set()
    {
        var (node, owner, _) = Build("hi");
        Assert.False(PressKey(owner, Key.Enter));

        var done = false;
        node.OnDone = () => done = true;
        Assert.True(PressKey(owner, Key.Enter));
        Assert.True(done);
        Assert.Equal("hi", node.Value);
    }

    static (TextInputNode Node, FocusOwner Owner, Func<string?> Changed) BuildMultiline(string initial, double height = 200)
    {
        string? changed = null;
        TextInputNode node = null!;
        node = new TextInputNode(
            new WrapShaper(), initial,
            v =>
            {
                changed = v;
                node.Value = v;
            },
            singleLine: false, textInsets: new Thickness(10, 5, 6, 6));
        node.Measure(Constraints.Loose(56, height), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var owner = new FocusOwner(node);
        var focusable = node.Modifiers.Find<Focusable>();
        Assert.NotNull(focusable);
        Assert.True(owner.RequestFocus(focusable!));
        return (node, owner, () => changed);
    }

    [Fact]
    public void Multiline_ArrangeNarrower_RelayoutsAtSlotWidth()
    {
        TextInputNode node = null!;
        node = new TextInputNode(
            new WrapShaper(), "abcdefghijklmnopqrst",
            v => node.Value = v,
            singleLine: false, textInsets: new Thickness(10, 5, 6, 6));
        node.Measure(Constraints.Loose(200, 200), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        node.FocusAndPlaceCaretAtEnd();

        var wide = node.GetCaretRectInRoot();
        Assert.Equal(0, wide.Y - 5 - node.Position.Y);

        // 排列到窄槽（内宽 40、每行 5 字）：须按槽宽重排版，光标落到第 4 行。
        node.ArrangeAt(0, 0, new Size(56, 200));
        var narrow = node.GetCaretRectInRoot();
        Assert.True(narrow.Y > wide.Y + 40, $"caret Y should move to a wrapped line, was {narrow.Y} vs {wide.Y}");
    }

    [Fact]
    public void SingleLine_ArrangeNarrower_ScrollsHorizontallyToKeepCaretVisible()
    {
        TextInputNode node = null!;
        node = new TextInputNode(
            new WrapShaper(), "abcdefghijklmnopqrst",
            v => node.Value = v,
            textInsets: new Thickness(10, 5, 6, 6));
        node.Measure(Constraints.Loose(200, 100), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        node.FocusAndPlaceCaretAtEnd();

        var wide = node.GetCaretRectInRoot();
        Assert.True(wide.X > 100, $"caret at end of 20 chars should be far right, was {wide.X}");

        // 排列到窄槽（内宽 40）：单行不重排版换行，横滚须保证光标在视口内。
        node.ArrangeAt(0, 0, new Size(56, 32));
        var narrow = node.GetCaretRectInRoot();
        Assert.True(narrow.X <= 10 + 40, $"caret should be within the arranged viewport, was {narrow.X}");
        Assert.True(narrow.X > wide.X - 200 && narrow.X < wide.X, $"hscroll should shift caret left, wide={wide.X} narrow={narrow.X}");
    }

    static (TextInputNode Node, FocusOwner Owner) BuildSized(
        string initial, bool singleLine, Size tight, ScrollState? scrollState = null)
    {
        TextInputNode node = null!;
        node = new TextInputNode(
            new WrapShaper(), initial,
            v => node.Value = v,
            enabled: true, singleLine: singleLine, textInsets: new Thickness(10, 5, 6, 6),
            scrollState: scrollState);
        node.Measure(Constraints.Tight(tight.Width, tight.Height), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var owner = new FocusOwner(node);
        var focusable = node.Modifiers.Find<Focusable>();
        Assert.NotNull(focusable);
        Assert.True(owner.RequestFocus(focusable!));

        // 聚焦置跟随旗：一轮量测+摆放提交消费掉，后续断言隔离于其外。
        node.Measure(Constraints.Tight(tight.Width, tight.Height), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        return (node, owner);
    }

    static PointerInputChange SendWheel(PointerInputEventProcessor processor, Node root, Point delta)
    {
        var change = new PointerInputChange(
            7, new Point(20, 10), new Point(20, 10),
            pressed: false, previousPressed: false, scrollDelta: delta);
        processor.Process(root, new PointerEvent(PointerEventType.Scroll, new[] { change }));
        return change;
    }

    [Fact]
    public void SingleLine_WheelScrollsHorizontally_AndCaretMovementRestoresViewport()
    {
        var (node, owner) = BuildSized(new string('a', 40), singleLine: true, new Size(96, 32));
        var processor = new PointerInputEventProcessor();

        // 竖滚轮一格驱动横向 +64（单行只横滚）；实际滚动才消费。
        var change = SendWheel(processor, node, new Point(0, -1));
        Assert.True(change.IsConsumed);
        Assert.Equal(64, node.ActiveScrollX);

        // 再量测/摆放不与滚轮争夺：光标在 0 处停留视口外也不被拉回。
        node.Measure(Constraints.Tight(96, 32), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        Assert.Equal(64, node.ActiveScrollX);

        // 光标移动（End）：必须滚进视口——贴右缘即最大偏移 320−80=240。
        Assert.True(PressKey(owner, Key.End));
        node.Measure(Constraints.Tight(96, 32), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        Assert.Equal(240, node.ActiveScrollX);

        // 到界再滚不消费（事件留给外层容器），偏移不动。
        var atEnd = SendWheel(processor, node, new Point(0, -1));
        Assert.False(atEnd.IsConsumed);
        Assert.Equal(240, node.ActiveScrollX);
    }

    [Fact]
    public void MultiLine_WheelScrollsVertically_Only_AndTypingRestoresViewport()
    {
        var (node, owner) = BuildSized(new string('b', 100), singleLine: false, new Size(200, 60));
        var processor = new PointerInputEventProcessor();

        // 一格 +64 钳到最大偏移（5 行高 80 − 内高 49 = 31）；已到界不再消费。
        var change = SendWheel(processor, node, new Point(0, -1));
        Assert.True(change.IsConsumed);
        Assert.Equal(31, node.ActiveScrollY);
        Assert.False(SendWheel(processor, node, new Point(0, -1)).IsConsumed);

        // 滚回顶部（光标在文末、视口外停留），输入字符使光标移动 → 跟随滚回（末行入视口 = 31）。
        // 多行 End 键只到行尾、到文末用 FocusAndPlaceCaretAtEnd。
        node.FocusAndPlaceCaretAtEnd();
        node.Measure(Constraints.Tight(200, 60), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        Assert.Equal(31, node.ActiveScrollY);
        SendWheel(processor, node, new Point(0, 1));
        Assert.Equal(0, node.ActiveScrollY);

        Assert.True(Type(owner, "x"));
        node.Measure(Constraints.Tight(200, 60), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        Assert.Equal(31, node.ActiveScrollY);
    }

    [Fact]
    public void ExternalScrollState_SyncsMaxOffsetAndHitInverse()
    {
        var state = new ScrollState();
        var (node, _) = BuildSized(new string('a', 40), singleLine: true, new Size(96, 32), state);

        // 量测同步 MaxValue = 内容宽 320 − 内宽 80。
        Assert.Equal(240, state.MaxValue);

        // 外部直写偏移即生效，且摆放不拉回（光标跟随旗已提交）。
        state.ScrollTo(80);
        node.Measure(Constraints.Tight(96, 32), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        Assert.Equal(80, node.ActiveScrollX);
        Assert.Equal(80, state.Offset);

        // 命中反算带偏移：视口内 18px 处 → 文本坐标 18−10+80=88 → 第 11 字附近。
        var processor = new PointerInputEventProcessor();
        processor.Process(node, new PointerEvent(PointerEventType.Press, new[]
        {
            new PointerInputChange(1, new Point(18, 10), new Point(18, 10), pressed: true, previousPressed: false),
        }));
        Assert.InRange(node.CaretOffset, 10, 12);
        processor.Process(node, new PointerEvent(PointerEventType.Release, new[]
        {
            new PointerInputChange(1, new Point(18, 10), new Point(18, 10), pressed: false, previousPressed: true),
        }));

        // 滚轮写回同一状态（80+64）。
        Assert.True(SendWheel(processor, node, new Point(0, -1)).IsConsumed);
        Assert.Equal(144, state.Offset);
    }

    /// <summary>回归：中段连续回车后光标须滚进视口——光标子节点（非仅偏移值）也要在节点边界内。</summary>
    [Fact]
    public void MultiLine_CaretChild_StaysInViewport_AfterMidDocumentReturns()
    {
        var (node, owner) = BuildSized(new string('b', 100), singleLine: false, new Size(200, 60));

        for (var i = 0; i < 5; i++)
            Assert.True(PressKey(owner, Key.Enter));

        node.Measure(Constraints.Tight(200, 60), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());

        var caretRect = node.GetCaretRectInRoot();
        Assert.True(
            caretRect.Y >= node.Position.Y && caretRect.Bottom <= node.Position.Y + node.Size.Height + 0.5,
            $"caret rect {caretRect} outside node bounds Y={node.Position.Y} H={node.Size.Height}");

        var caretChild = node.Children[0];
        Assert.True(
            caretChild.Position.Y >= node.Position.Y &&
            caretChild.Position.Y + caretChild.Size.Height <= node.Position.Y + node.Size.Height + 0.5,
            $"caret child Y={caretChild.Position.Y} H={caretChild.Size.Height} outside node H={node.Size.Height}");
    }

    /// <summary>回归：量测视口（紧宽）与排列视口（拉伸宽）不一致时，量测趟试算不得把偏移写偏——
    /// 点击右侧后文本不应左移、选区不应出现（真机 Gallery 320 紧宽量测 + 624 拉伸排列复现）。</summary>
    [Fact]
    public void TrialMeasure_DoesNotScroll_WhenArrangeViewportWider()
    {
        string? changed = null;
        TextInputNode node = null!;
        node = new TextInputNode(
            new WrapShaper(), new string('a', 100),
            v =>
            {
                changed = v;
                node.Value = v;
            },
            enabled: true, singleLine: true, textInsets: new Thickness(10, 5, 6, 6));
        node.Measure(Constraints.Tight(96, 32), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        var owner = new FocusOwner(node);
        Assert.True(owner.RequestFocus(node.Modifiers.Find<Focusable>()!));
        node.Measure(Constraints.Tight(96, 32), new MeasureContext());
        node.Place(Point.Zero, new PlacementContext());
        Assert.Equal(0, node.ActiveScrollX);

        // 排列到宽槽（400）后点击右侧（x=390 → 偏移 (390−10)/8 ≈ 47，光标在宽视口内、无需滚动）。
        node.ArrangeAt(0, 0, new Size(400, 32));
        node.OnPointerPress(new Point(390, 10));
        Assert.Equal(48, node.CaretOffset);

        // 下一趟量测仍是紧宽（96）：试算不得滚动；再排列到宽槽后偏移仍须为 0、无选区。
        node.Measure(Constraints.Tight(96, 32), new MeasureContext());
        node.ArrangeAt(0, 0, new Size(400, 32));

        Assert.Equal(0, node.ActiveScrollX);
        Assert.Equal(node.SelectionStart, node.SelectionEnd);
        Assert.Equal(48, node.CaretOffset);
    }

    /// <summary>回归：拖选拖出右缘后视口须自动滚动跟随（静止指针跨布局趟续推），直到光标入视口/到文末。</summary>
    [Fact]
    public void DragBeyondEdge_AutoScrollsViewportFollowCaret()
    {
        var (node, owner) = BuildSized(new string('a', 100), singleLine: true, new Size(96, 32));
        var processor = new PointerInputEventProcessor();

        void Send(PointerEventType type, double x, double y) =>
            processor.Process(node, new PointerEvent(type, new[]
            {
                new PointerInputChange(
                    1, new Point(x, y), new Point(x, y),
                    pressed: type == PointerEventType.Press,
                    previousPressed: type == PointerEventType.Release),
            }));

        Send(PointerEventType.Press, 50, 10);
        // 拖出右缘（节点宽 96 之外）：经处理器捕获路径派发 Move，后续不再发指针事件，仅靠布局趟续推。
        Send(PointerEventType.Move, 200, 10);

        for (var i = 0; i < 40 && node.ActiveScrollX < 720; i++)
        {
            node.Measure(Constraints.Tight(96, 32), new MeasureContext());
            node.Place(Point.Zero, new PlacementContext());
        }

        // 文本宽 800、内宽 80：最大偏移 720，光标到文末且在视口内。
        Assert.Equal(720, node.ActiveScrollX);
        Assert.Equal(100, node.CaretOffset);

        var caretRect = node.GetCaretRectInRoot();
        Assert.True(
            caretRect.X >= node.Position.X && caretRect.Right <= node.Position.X + node.Size.Width,
            $"caret {caretRect} outside viewport");
    }

    /// <summary>回归：右键不修改光标位置——区内区外都不动光标/选区、不启动拖拽（仅聚焦；菜单唤起归 ContextMenu）。</summary>
    [Fact]
    public void SecondaryPress_NeverMovesCaretOrSelection()
    {
        var (node, _, _) = Build("hello world");
        node.SelectAll();
        var processor = new PointerInputEventProcessor();

        void Secondary(PointerEventType type, double x) =>
            processor.Process(node, new PointerEvent(
                type,
                new[]
                {
                    new PointerInputChange(
                        1, new Point(x, 10), new Point(x, 10),
                        pressed: type == PointerEventType.Press, previousPressed: type == PointerEventType.Release),
                },
                PointerButtons.Secondary));

        // 选区内右键（x=24 → 偏移 2）：选区与光标原样保留。
        Secondary(PointerEventType.Press, 24);
        Assert.Equal(0, node.SelectionStart);
        Assert.Equal(11, node.SelectionEnd);
        Assert.Equal(11, node.CaretOffset);

        // 右键按下后拖动：不启动拖拽选区（选区仍原样）。
        Secondary(PointerEventType.Move, 90);
        Assert.Equal(0, node.SelectionStart);
        Assert.Equal(11, node.SelectionEnd);

        // 区外右键：部分选区 [2,5] 之外落点（x=90）同样不动光标与选区。
        node.SetSelectionFromIme(2, 5);
        Secondary(PointerEventType.Press, 90);
        Assert.Equal(2, node.SelectionStart);
        Assert.Equal(5, node.SelectionEnd);
        Assert.Equal(5, node.CaretOffset);
    }

    [Fact]
    public void SelectAll_Method_SelectsEverything()
    {
        var (node, _, _) = Build("hello");
        node.SelectAll();
        Assert.Equal(0, node.SelectionStart);
        Assert.Equal(5, node.SelectionEnd);
        Assert.Equal(5, node.CaretOffset);
    }

    /// <summary>内存剪贴板替身（同步完成任务，与真实平台的已完成快照同路）。</summary>
    private sealed class FakeClipboard : IClipboard
    {
        public string? Text { get; set; }

        public System.Threading.Tasks.Task<string?> GetTextAsync() =>
            System.Threading.Tasks.Task.FromResult(Text);

        public System.Threading.Tasks.Task SetTextAsync(string text)
        {
            Text = text;
            return System.Threading.Tasks.Task.CompletedTask;
        }
    }

    /// <summary>按字符宽 8 换行的测试整形器（行界/偏移查询齐备）。</summary>
    private sealed class WrapShaper : AvaloniaTextShaper
    {
        public override ITextLayout Create(string text, TextStyle style, double maxWidth) =>
            new WrapLayout(text, maxWidth);

        public override ITextLayout Create(
            string text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            Create(text, style, maxWidth);

        public override ITextLayout Create(AnnotatedString text, TextStyle style, double maxWidth) =>
            throw new NotSupportedException("WrapShaper 不支持带 span 的文本。");

        public override ITextLayout Create(
            AnnotatedString text, TextStyle style, double maxWidth, LayoutDirection layoutDirection) =>
            throw new NotSupportedException("WrapShaper 不支持带 span 的文本。");
    }

    private sealed class WrapLayout : ITextLayout, ITextLayoutQuery
    {
        private const double CharWidth = 8;
        private const double LineHeight = 16;

        private readonly List<(int Start, int Length)> _lines = [];
        private readonly string _text;

        internal WrapLayout(string text, double maxWidth)
        {
            _text = text;
            var perLine = double.IsInfinity(maxWidth)
                ? int.MaxValue
                : Math.Max(1, (int)Math.Floor(maxWidth / CharWidth));
            var paraStart = 0;
            for (var i = 0; i <= text.Length; i++)
            {
                if (i == text.Length || text[i] == '\n')
                {
                    var remaining = i - paraStart;
                    if (remaining == 0)
                    {
                        _lines.Add((paraStart, 0));
                    }
                    else
                    {
                        for (var offset = 0; offset < remaining; offset += perLine)
                            _lines.Add((paraStart + offset, Math.Min(perLine, remaining - offset)));
                    }

                    paraStart = i + 1;
                }
            }

            Size = new Size(
                _lines.Count == 0 ? 0 : _lines.Max(l => l.Length) * CharWidth,
                Math.Max(1, _lines.Count) * LineHeight);
        }

        public Size Size { get; }

        public double Baseline => LineHeight * 0.75;

        public void Draw(ITextDrawingContext context, Point origin, Color color)
        {
        }

        public int LineCount => Math.Max(1, _lines.Count);

        (int Start, int Length) Line(int index) =>
            _lines.Count == 0 ? (0, 0) : _lines[Math.Clamp(index, 0, _lines.Count - 1)];

        public int GetLineStart(int lineIndex) => Line(lineIndex).Start;

        public int GetLineEnd(int lineIndex, bool visibleEnd = false) =>
            Line(lineIndex).Start + Line(lineIndex).Length;

        public double GetLineTop(int lineIndex) => Math.Clamp(lineIndex, 0, LineCount - 1) * LineHeight;

        public double GetLineBottom(int lineIndex) => GetLineTop(lineIndex) + LineHeight;

        public double GetLineBaseline(int lineIndex) => GetLineTop(lineIndex) + Baseline;

        public double GetLineLeft(int lineIndex) => 0;

        public double GetLineRight(int lineIndex) => Line(lineIndex).Length * CharWidth;

        public int GetLineForOffset(int offset)
        {
            for (var i = 0; i < _lines.Count; i++)
            {
                var endExclusive = _lines[i].Start + _lines[i].Length +
                    (i + 1 < _lines.Count && _lines[i + 1].Start > _lines[i].Start + _lines[i].Length ? 1 : 0);
                if (offset < endExclusive)
                    return i;
            }

            return LineCount - 1;
        }

        public int GetLineForVerticalPosition(double vertical) =>
            Math.Clamp((int)Math.Floor(vertical / LineHeight), 0, LineCount - 1);

        public double GetHorizontalPosition(int offset, bool usePrimaryDirection = true)
        {
            var line = Line(GetLineForOffset(offset));
            return Math.Max(0, offset - line.Start) * CharWidth;
        }

        public int GetOffsetForPosition(Point position)
        {
            var line = Line(GetLineForVerticalPosition(position.Y));
            var within = (int)Math.Floor(position.X / CharWidth + 0.5);
            return Math.Clamp(line.Start + within, line.Start, line.Start + line.Length);
        }

        public Rect GetBoundingBox(int offset) =>
            new(GetHorizontalPosition(offset), GetLineForOffset(offset) * LineHeight, CharWidth, LineHeight);

        public Rect GetCursorRect(int offset) =>
            new(GetHorizontalPosition(offset), GetLineForOffset(offset) * LineHeight, 0, LineHeight);
    }
}
