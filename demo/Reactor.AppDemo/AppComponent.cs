using System;
using System.Linq;
using Reactor.Core;
using Reactor.Declarative;

namespace Reactor.AppDemo;

/// <summary>
/// 示例应用：登录页（受控输入/密码/错误提示/Enter 提交）→ 主页（搜索过滤虚拟列表 + 选中详情 + 登出）。
/// 全部界面由本框架组件构成，用来串联验证各子系统的实际协作（开发期冒烟场景）。
/// </summary>
public sealed class AppComponent : Component
{
    private static readonly Color Foreground = Color.Hex(0xE8E8E8);
    private static readonly Color Dim = Color.Hex(0x9A9A9A);
    private static readonly Color Card = Color.Hex(0x252526);
    private static readonly Color Accent = Color.Hex(0x0078D4);
    private static readonly Color DisabledButton = Color.Hex(0x3F3F46);
    private static readonly Color Danger = Color.FromRgb(0xE8, 0x6B, 0x6B);

    private static readonly string[] AllItems =
        Enumerable.Range(0, 200).Select(i => $"条目 {i + 1:D3}").ToArray();

    private readonly LazyListState _listState = new();

    public override Element Render()
    {
        var (user, setUser) = UseState("");
        var (pass, setPass) = UseState("");
        var (error, setError) = UseState("");
        var (loggedIn, setLoggedIn) = UseState(false);
        var (search, setSearch) = UseState("");
        var (selected, setSelected) = UseState<string?>(null);

        void TryLogin()
        {
            if (user == "admin" && pass == "1234")
            {
                setError("");
                setLoggedIn(true);
            }
            else
            {
                setError("用户名或密码错误");
            }
        }

        return loggedIn
            ? MainPage(user, search, setSearch, selected, setSelected, () =>
            {
                setLoggedIn(false);
                setPass("");
                setError("");
            })
            : LoginPage(user, setUser, pass, setPass, error, TryLogin);
    }

    private static Element LoginPage(
        string user, Action<string> setUser,
        string pass, Action<string> setPass,
        string error, Action tryLogin)
    {
        var canSubmit = user.Length > 0 && pass.Length > 0;
        return new ContainerElement
        {
            Layout = LayoutKind.Column,
            Spacing = 14,
            Modifier = Pad(24),
            Children = new Element[]
            {
                Text("登录", 24, Foreground),
                Text("演示账号：admin / 1234（密码框按 Enter 提交）", 12, Dim),
                new TextFieldElement
                {
                    Value = user,
                    OnValueChange = setUser,
                    Placeholder = "用户名",
                    Modifier = FieldBox(),
                },
                new TextFieldElement
                {
                    Value = pass,
                    OnValueChange = setPass,
                    Placeholder = "密码",
                    Password = true,
                    OnDone = tryLogin,
                    Modifier = FieldBox(),
                },
                error.Length > 0
                    ? Text(error, 13, Danger)
                    : new ContainerElement(),
                new ContainerElement
                {
                    Layout = LayoutKind.Box,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Modifier = new ClickableElement(tryLogin) { Enabled = canSubmit }
                        .Then(Background(canSubmit ? Accent : DisabledButton))
                        .Then(Pad(10, 18)),
                    Children = new Element[]
                    {
                        Text("登录", 14, ThemeAmbient.Peek.TextOnAccentFillColorPrimary),
                    },
                },
            },
        };
    }

    private Element MainPage(
        string user,
        string search, Action<string> setSearch,
        string? selected, Action<string?> setSelected,
        Action logout)
    {
        var filtered = AllItems
            .Where(item => search.Length == 0 || item.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        return new ContainerElement
        {
            Layout = LayoutKind.Column,
            Spacing = 12,
            Modifier = Pad(16),
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.Row,
                    Spacing = 16,
                    Children = new Element[]
                    {
                        Text($"欢迎，{user}", 16, Foreground),
                        new ContainerElement
                        {
                            Layout = LayoutKind.Box,
                            Modifier = new ClickableElement(logout)
                                .Then(Background(DisabledButton))
                                .Then(Pad(6, 12)),
                            Children = new Element[] { Text("登出", 13, Foreground) },
                        },
                    },
                },
                new TextFieldElement
                {
                    Value = search,
                    OnValueChange = v =>
                    {
                        setSearch(v);
                        setSelected(null);
                    },
                    Placeholder = "搜索条目…",
                    Modifier = FieldBox(),
                },
                Text(
                    selected is null
                        ? $"共 {filtered.Length} 项（点行查看详情）"
                        : $"共 {filtered.Length} 项 · 已选：{selected}",
                    12, Dim),
                new ContainerElement
                {
                    Layout = LayoutKind.Row,
                    Spacing = 4,
                    Children = new Element[]
                    {
                        new ContainerElement
                        {
                            Layout = LayoutKind.Box,
                            Modifier = new SizeElement(400, 300).Then(Clip(8)).Then(Background(Card)),
                            Children = new Element[]
                            {
                                new LazyListElement
                                {
                                    State = _listState,
                                    ItemCount = () => filtered.Length,
                                    ItemFactory = i => Row(filtered[i], filtered[i] == selected, () => setSelected(filtered[i])),
                                    KeySelector = i => filtered[i],
                                },
                            },
                        },
                        new ScrollbarElement { State = _listState, Visibility = ScrollbarVisibility.Auto },
                    },
                },
                Text(selected is null ? "尚未选中条目" : $"详情：{selected}（第 {Array.IndexOf(AllItems, selected) + 1} 条）", 13, Dim),
            },
        };
    }

    private static Element Row(string text, bool isSelected, Action onClick) =>
        new ContainerElement
        {
            Layout = LayoutKind.Box,
            Modifier = new ClickableElement(onClick)
                .Then(Background(isSelected ? Accent : Card))
                .Then(Pad(8)),
            Children = new Element[] { Text(text, 13, Foreground) },
        };

    private static Modifier FieldBox() =>
        new SizeElement(320, 34).Then(Clip(6)).Then(Background(Card));

    private static Modifier Background(Color color) => new BackgroundElement(color);

    private static Modifier Clip(double radius) => new ClipElement(radius: CornerRadius.All(radius));

    private static Modifier Pad(double all) => new PaddingElement(Thickness.All(all));

    private static Modifier Pad(double vertical, double horizontal) =>
        new PaddingElement(new Thickness(horizontal, vertical, horizontal, vertical));

    private static Element Text(string value, double size, Color color) =>
        new TextElement
        {
            Text = value,
            Style = TextStyle.Default with { FontSize = size, Color = color },
        };
}
