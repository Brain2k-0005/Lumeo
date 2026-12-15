namespace Lumeo;

/// <summary>
/// One node of an <see cref="OrgChart{TItem}"/> hierarchy: the item to show, its child nodes and
/// whether those children are currently hidden. The chart flips <see cref="IsCollapsed"/> on the
/// node itself when the user toggles it, so state survives re-renders for as long as the same node
/// objects are passed in.
/// </summary>
/// <typeparam name="TItem">The type of the data item shown on the node's card.</typeparam>
public class OrgNode<TItem>
{
    /// <summary>Creates a node.</summary>
    /// <param name="data">The item shown on the node's card.</param>
    /// <param name="children">Child nodes, or <c>null</c> for a leaf.</param>
    /// <param name="isCollapsed">Whether the children start hidden.</param>
    public OrgNode(TItem data, IReadOnlyList<OrgNode<TItem>>? children = null, bool isCollapsed = false)
    {
        Data = data;
        Children = children;
        IsCollapsed = isCollapsed;
    }

    /// <summary>The data item for this node.</summary>
    public TItem Data { get; set; }

    /// <summary>Child nodes; <c>null</c> or empty for a leaf.</summary>
    public IReadOnlyList<OrgNode<TItem>>? Children { get; set; }

    /// <summary>Whether the children are hidden. Set by the chart when the node is toggled.</summary>
    public bool IsCollapsed { get; set; }

    /// <summary>Whether this node has at least one child.</summary>
    public bool HasChildren => Children is { Count: > 0 };

    /// <summary>
    /// Builds a node tree from plain data: <paramref name="childrenSelector"/> is asked for the
    /// children of every item, starting at <paramref name="root"/>. A reference-type item that
    /// reappears below itself (a cycle) is skipped at the repeat.
    /// </summary>
    public static OrgNode<TItem> Build(TItem root, Func<TItem, IEnumerable<TItem>?> childrenSelector)
    {
        ArgumentNullException.ThrowIfNull(childrenSelector);
        return BuildCore(root, childrenSelector, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    private static OrgNode<TItem> BuildCore(TItem item, Func<TItem, IEnumerable<TItem>?> select, HashSet<object> path)
    {
        var tracked = item is not null && !item.GetType().IsValueType;
        if (tracked) path.Add(item!);
        List<OrgNode<TItem>>? kids = null;
        foreach (var child in select(item) ?? Enumerable.Empty<TItem>())
        {
            if (child is not null && !child.GetType().IsValueType && path.Contains(child)) continue;
            (kids ??= new()).Add(BuildCore(child, select, path));
        }
        if (tracked) path.Remove(item!);
        return new OrgNode<TItem>(item, kids);
    }
}
