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
    private static readonly Color Danger = Color.FromRgb(0xE8, 0x6B, 0x6B);

    private static readonly string[] AllItems =
        Enumerable.Range(0, 200).Select(i => $"条目 {i + 1:D3}").ToArray();

    private readonly LazyListState _listState = new();
    private readonly ButtonComponent _loginButton = new();
    private readonly ButtonComponent _logoutButton = new();
    private readonly ScrollbarComponent _listScrollbar = new();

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

    private Element LoginPage(
        string user, Action<string> setUser,
        string pass, Action<string> setPass,
        string error, Action tryLogin)
    {
        var canSubmit = user.Length > 0 && pass.Length > 0;
        return new ContainerElement
        {
            Layout = LayoutKind.Column,
            Spacing = 14,
            Children = new Element[]
            {
                Text("登录", 24, Foreground),
                Text("演示账号：admin / 1234（密码框按 Enter 提交）", 12, Dim),
                new TextFieldElement
                {
                    Value = user,
                    OnValueChange = setUser,
                    Placeholder = "用户名",
                }.Size(320, 34).Clip(6).Background(Card),
                new TextFieldElement
                {
                    Value = pass,
                    OnValueChange = setPass,
                    Placeholder = "密码",
                    Password = true,
                    OnDone = tryLogin,
                }.Size(320, 34).Clip(6).Background(Card),
                error.Length > 0
                    ? Text(error, 13, Danger)
                    : new ContainerElement(),
                new ComponentElement<ButtonProps>(_loginButton, new ButtonProps(
                    ButtonVariant.Filled, tryLogin, canSubmit, false,
                    new Element[]
                    {
                        Text("登录", 14, ThemeAmbient.Peek.TextOnAccentFillColorPrimary),
                    })),
            },
        }.Padding(24);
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
            Children = new Element[]
            {
                new ContainerElement
                {
                    Layout = LayoutKind.Row,
                    Spacing = 16,
                    Children = new Element[]
                    {
                        Text($"欢迎，{user}", 16, Foreground),
                        new ComponentElement<ButtonProps>(_logoutButton, new ButtonProps(
                            ButtonVariant.Outlined, logout, true, false,
                            new Element[] { Text("登出", 13, Foreground) })),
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
                }.Size(320, 34).Clip(6).Background(Card),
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
                        }.Size(400, 300).Clip(8).Background(Card),
                        new ComponentElement<ScrollbarProps>(_listScrollbar,
                            new ScrollbarProps(_listState, Visibility: ScrollbarVisibility.Auto)),
                    },
                },
                Text(selected is null ? "尚未选中条目" : $"详情：{selected}（第 {Array.IndexOf(AllItems, selected) + 1} 条）", 13, Dim),
            },
        }.Padding(16);
    }

    private static Element Row(string text, bool isSelected, Action onClick) =>
        new ContainerElement
        {
            Layout = LayoutKind.Box,
            Children = new Element[] { Text(text, 13, Foreground) },
        }.Clickable(onClick).Background(isSelected ? Accent : Card).Padding(8);

    private static Element Text(string value, double size, Color color) =>
        new TextElement
        {
            Text = value,
            Style = TextStyle.Default with { FontSize = size, Color = color },
        };
}
