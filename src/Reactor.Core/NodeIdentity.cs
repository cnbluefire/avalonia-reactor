namespace Reactor.Core;

/// <summary>
/// 节点的稳定身份路径（对应 Compose 的 group 身份 / SwiftUI 的结构身份）：
/// 由父身份与本段（Key 字符串或位置序号）组成，沿树逐级确定。
/// Key 段让身份跟随数据移动（重排保状态）；无 Key 时段即序号（位置语义，与 Compose 默认一致）。
/// </summary>
internal sealed class NodeIdentity
{
    private readonly int _hash;

    public NodeIdentity(NodeIdentity? parent, object segment)
    {
        Parent = parent;
        Segment = segment;
        _hash = HashCode.Combine(parent?.GetHashCode() ?? 0, segment);
    }

    public NodeIdentity? Parent { get; }

    /// <summary>本段：Key 时为字符串，位置时为序号（类型不同即可区分）。</summary>
    public object Segment { get; }

    public bool Equals(NodeIdentity? other) =>
        other is not null &&
        ReferenceEquals(this, other) ||
        (other is not null &&
         Equals(Parent, other.Parent) &&
         Segment.Equals(other.Segment));

    public override bool Equals(object? obj) => Equals(obj as NodeIdentity);

    public override int GetHashCode() => _hash;

    public override string ToString() => Parent is null ? $"/{Segment}" : $"{Parent}/{Segment}";
}
