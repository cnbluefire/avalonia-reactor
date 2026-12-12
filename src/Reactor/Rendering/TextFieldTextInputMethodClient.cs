using System;
using Avalonia;
using Avalonia.Input.TextInput;
using Reactor.Core;
using AvaloniaRect = Avalonia.Rect;

namespace Reactor.Rendering.Avalonia;

/// <summary>
/// 文本框的 IME 客户端（对应 Avalonia TextBox 的 TextBoxTextInputMethodClient）：
/// 向平台输入法提供周围文本、选区与光标矩形，并接收组字文本转发给 <see cref="TextInputNode"/>；
/// 提交仍走既有 TextInput 插入路径，组字取消只清组字状态。
/// </summary>
internal sealed class TextFieldTextInputMethodClient(Visual textViewVisual, TextInputNode field) : TextInputMethodClient
{
    /// <summary>绑定的文本框节点。</summary>
    public TextInputNode Field { get; } = field ?? throw new ArgumentNullException(nameof(field));

    public override Visual TextViewVisual => textViewVisual;

    public override bool SupportsPreedit => true;

    public override bool SupportsSurroundingText => true;

    public override string SurroundingText => Field.SurroundingTextForIme;

    public override AvaloniaRect CursorRectangle
    {
        get
        {
            var rect = Field.GetCaretRectInRoot();
            return new AvaloniaRect(rect.X, rect.Y, rect.Width, rect.Height);
        }
    }

    public override TextSelection Selection
    {
        get => new(Field.SelectionStart, Field.SelectionEnd);
        set
        {
            Field.SetSelectionFromIme(value.Start, value.End);
            RaiseSelectionChanged();
            RaiseCursorRectangleChanged();
        }
    }

    public override void SetPreeditText(string? preeditText) => SetPreeditText(preeditText, null);

    public override void SetPreeditText(string? preeditText, int? cursorPos)
    {
        Field.SetPreeditText(preeditText, cursorPos);
        RaiseTextViewVisualChanged();
        RaiseCursorRectangleChanged();
    }

    public override void ExecuteContextMenuAction(ContextMenuAction action)
    {
        switch (action)
        {
            case ContextMenuAction.Copy:
                Field.CopySelection();
                break;
            case ContextMenuAction.Cut:
                Field.CutSelection();
                break;
            case ContextMenuAction.Paste:
                _ = Field.PasteAsync();
                break;
            case ContextMenuAction.SelectAll:
                Field.SetSelectionFromIme(0, Field.Value.Length);
                break;
        }
    }

    /// <summary>值/选区变化后通知平台刷新候选窗与周围文本（宿主在提交后调用）。</summary>
    internal void NotifyTextChanged()
    {
        RaiseSurroundingTextChanged();
        RaiseSelectionChanged();
        RaiseCursorRectangleChanged();
        RaiseTextViewVisualChanged();
    }
}
