using System;
using System.Collections.Generic;

namespace Reactor.Declarative;

/// <summary>
/// 可替换的视觉控件注册槽位（注册表按槽位寻址，与元素种类无关）。
/// 能力控件（布局、滚动、虚拟化、浮层、文本编辑等）不在此列：它们是内建实现，不开放替换。
/// </summary>
public enum ControlSlot
{
    Switch,
    Checkbox,
    RadioButton,
    Slider,
    RangeSlider,
    LinearProgress,
    CircularProgress,
    Button,
    Tab,
    TabRow,
    DropdownMenuItem,
    Scrollbar,
    ComboBox,
}

/// <summary>
/// 视觉控件注册表：槽位 → 组件工厂。默认注册表装着内置实现；
/// 换肤即注册另一套工厂（可只覆盖部分槽位，其余回落内置），在宿主创建时传入（见 ReactorHost/ComponentEngine）。
/// 入口函数（Slider(...) 等）按槽位取工厂、按调用位置槽位记实例，故替换实现不改任何调用点。
/// 只公开视觉控件（外观可换的部件）；能力控件（布局/滚动/虚拟化等）保持内建、不进注册表。
/// </summary>
public sealed class ControlRegistry
{
    private readonly Dictionary<ControlSlot, Func<Component>> _factories = new();

    public ControlRegistry()
    {
        Register(ControlSlot.Switch, () => new ToggleComponent());
        Register(ControlSlot.Checkbox, () => new ToggleComponent());
        Register(ControlSlot.RadioButton, () => new ToggleComponent());
        Register(ControlSlot.Slider, () => new SliderComponent());
        Register(ControlSlot.RangeSlider, () => new RangeSliderComponent());
        Register(ControlSlot.LinearProgress, () => new ProgressComponent());
        Register(ControlSlot.CircularProgress, () => new ProgressComponent());
        Register(ControlSlot.Button, () => new ButtonComponent());
        Register(ControlSlot.Tab, () => new TabComponent());
        Register(ControlSlot.TabRow, () => new TabRowComponent());
        Register(ControlSlot.DropdownMenuItem, () => new DropdownMenuItemComponent());
        Register(ControlSlot.Scrollbar, () => new ScrollbarComponent());
        Register(ControlSlot.ComboBox, () => new ComboBoxComponent());
    }

    /// <summary>注册（或覆盖）某槽位的组件工厂，返回自身便于链式注册整套换肤。</summary>
    public ControlRegistry Register(ControlSlot slot, Func<Component> factory)
    {
        _factories[slot] = factory ?? throw new ArgumentNullException(nameof(factory));
        return this;
    }

    internal Component Create(ControlSlot slot) =>
        _factories.TryGetValue(slot, out var factory)
            ? factory()
            : throw new InvalidOperationException($"控件注册表缺少槽位 {slot} 的工厂。");
}
