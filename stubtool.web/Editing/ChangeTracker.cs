using System.Text.Json.Nodes;

namespace stubtool.web.Editing;

/// <summary>
/// A single edit to the document that can be undone independently of the others
/// </summary>
public abstract class Change
{
    /// <summary>Human readable path to what was changed (ex: libkernel › libkernel › sceKernelReadTsc)</summary>
    public required string Location { get; init; }

    public abstract string Summary { get; }

    public DateTimeOffset Time { get; } = DateTimeOffset.Now;

    /// <summary>The object or array this change modifies</summary>
    internal abstract JsonNode Anchor { get; }

    /// <summary>The subtree this change attached to the document, if any. Undoing the change detaches it.</summary>
    internal abstract JsonNode? Introduced { get; }

    internal abstract void Undo();

    protected static string Format(JsonNode? p_Value) => p_Value switch
    {
        null => "null",
        JsonArray s_Array => $"[{s_Array.Count} item(s)]",
        JsonObject => "{…}",
        _ => p_Value.ToJsonString() is { Length: > 80 } s_Json ? s_Json[..77] + "…\"" : p_Value.ToJsonString(),
    };
}

public sealed class FieldChange : Change
{
    public required JsonObject Target { get; init; }
    public required string Property { get; init; }
    public required bool HadProperty { get; init; }

    /// <summary>The original node, kept as-is so undoing restores the exact original text</summary>
    public required JsonNode? Original { get; init; }

    public required JsonNode? Current { get; set; }

    public override string Summary => HadProperty
        ? $"{Property}: {FormatValue(Original)} → {FormatValue(Current)}"
        : $"{Property}: (not set) → {FormatValue(Current)}";

    private string FormatValue(JsonNode? p_Value) =>
        p_Value is JsonValue s_Value && s_Value.TryGetValue<int>(out var s_Number) && Schemas.FormatEnum(Property, s_Number) is { } s_Name
            ? s_Name
            : Format(p_Value);

    internal override JsonNode Anchor => Target;
    internal override JsonNode? Introduced => Current;

    internal override void Undo()
    {
        if (HadProperty)
            Target[Property] = Original;
        else
            Target.Remove(Property);
    }
}

public sealed class ItemAddedChange : Change
{
    public required JsonArray Array { get; init; }
    public required JsonNode Item { get; init; }

    public override string Summary => $"Added {ChangeTracker.Describe(Item)}";

    internal override JsonNode Anchor => Array;
    internal override JsonNode? Introduced => Item;

    internal override void Undo() => Array.Remove(Item);
}

public sealed class ItemRemovedChange : Change
{
    public required JsonArray Array { get; init; }
    public required JsonNode Item { get; init; }
    public required int Index { get; init; }

    public override string Summary => $"Removed {ChangeTracker.Describe(Item)}";

    internal override JsonNode Anchor => Array;
    internal override JsonNode? Introduced => null;

    internal override void Undo() => Array.Insert(Math.Min(Index, Array.Count), Item);
}

/// <summary>
/// Applies edits to the document and records them so they can be reverted one at a time or all together.
///
/// Edits to the same field are merged into one change, and a field edited back to its original value drops its
/// change entirely. Reverting a change that added something also discards later changes made inside it.
/// </summary>
public sealed class ChangeTracker
{
    private readonly List<Change> m_Changes = [];

    public IReadOnlyList<Change> Changes => m_Changes;

    public event Action? Changed;

    public void SetField(JsonObject p_Target, string p_Property, JsonNode? p_Value)
    {
        var s_Existing = m_Changes.OfType<FieldChange>().FirstOrDefault(c => c.Target == p_Target && c.Property == p_Property);
        if (s_Existing is not null)
        {
            if (JsonNode.DeepEquals(s_Existing.Current, p_Value))
                return;

            DropChangesWithin(s_Existing.Current);

            if (s_Existing.HadProperty && JsonNode.DeepEquals(s_Existing.Original, p_Value))
            {
                // Back to where it started, put the original node back so it is written out untouched
                s_Existing.Undo();
                m_Changes.Remove(s_Existing);
            }
            else
            {
                p_Target[p_Property] = p_Value;
                s_Existing.Current = p_Value;
            }
        }
        else
        {
            var s_HadProperty = p_Target.TryGetPropertyValue(p_Property, out var s_Original);
            if (s_HadProperty && JsonNode.DeepEquals(s_Original, p_Value))
                return;

            // Replacing the property detaches the original node, which the change keeps for undo
            p_Target[p_Property] = p_Value;
            m_Changes.Add(new FieldChange
            {
                Location = Describe(p_Target),
                Target = p_Target,
                Property = p_Property,
                HadProperty = s_HadProperty,
                Original = s_Original,
                Current = p_Value,
            });
        }

        SyncDerivedFields(p_Target, p_Property);
        Changed?.Invoke();
    }

    public void AddItem(JsonArray p_Array, JsonNode p_Item)
    {
        p_Array.Add(p_Item);
        m_Changes.Add(new ItemAddedChange { Location = Describe(p_Array), Array = p_Array, Item = p_Item });
        Changed?.Invoke();
    }

    public void RemoveItem(JsonArray p_Array, JsonNode p_Item)
    {
        var s_Added = m_Changes.OfType<ItemAddedChange>().FirstOrDefault(c => c.Item == p_Item);
        if (s_Added is not null)
        {
            // Removing something added in this session just cancels the add
            Revert(s_Added);
            return;
        }

        var s_Index = p_Array.IndexOf(p_Item);
        if (s_Index < 0)
            return;

        // Describe before removing, the path is lost once the item is detached
        var s_Location = Describe(p_Array);
        p_Array.RemoveAt(s_Index);
        m_Changes.Add(new ItemRemovedChange { Location = s_Location, Array = p_Array, Item = p_Item, Index = s_Index });
        Changed?.Invoke();
    }

    public void Revert(Change p_Change)
    {
        if (!m_Changes.Remove(p_Change))
            return;

        p_Change.Undo();
        DropChangesWithin(p_Change.Introduced);

        if (p_Change is FieldChange s_FieldChange)
            SyncDerivedFields(s_FieldChange.Target, s_FieldChange.Property);

        Changed?.Invoke();
    }

    public void RevertAll()
    {
        // Undo newest first so every change sees the document as it was when it was made
        for (var i = m_Changes.Count - 1; i >= 0; i--)
        {
            m_Changes[i].Undo();
            if (m_Changes[i] is FieldChange s_FieldChange)
                SyncDerivedFields(s_FieldChange.Target, s_FieldChange.Property);
        }

        m_Changes.Clear();
        Changed?.Invoke();
    }

    /// <summary>
    /// Builds a readable path for a node from the Name of each object above it
    /// </summary>
    public static string Describe(JsonNode p_Node)
    {
        var s_Segments = new List<string>();
        for (var s_Node = p_Node; s_Node?.Parent is not null; s_Node = s_Node.Parent)
        {
            if (s_Node is JsonArray)
            {
                // Arrays are named by their property, unless the object holding them already names the path
                if (s_Node == p_Node)
                    s_Segments.Add(s_Node.GetPropertyName());
                continue;
            }

            if (s_Node is not JsonObject s_Object || s_Node.Parent is not JsonArray s_Parent)
                continue;

            var s_Name = s_Object["Name"] is JsonValue s_Value && s_Value.TryGetValue<string>(out var s_String) && s_String.Length > 0
                ? s_String
                : null;

            // Unnamed items in inline lists (ex: arguments) are shown as Arguments[1]
            s_Segments.Add(s_Name ?? (s_Parent.Parent is null ? $"[{s_Node.GetElementIndex()}]" : $"{s_Parent.GetPropertyName()}[{s_Node.GetElementIndex()}]"));
        }

        s_Segments.Reverse();
        return s_Segments.Count == 0 ? "(root)" : string.Join(" › ", s_Segments);
    }

    /// <summary>
    /// Returns true if the node is still part of the document under the given root
    /// </summary>
    public static bool IsAttached(JsonNode p_Node, JsonNode p_Root)
    {
        for (JsonNode? s_Node = p_Node; s_Node is not null; s_Node = s_Node.Parent)
            if (s_Node == p_Root)
                return true;
        return false;
    }

    private void DropChangesWithin(JsonNode? p_Root)
    {
        if (p_Root is null)
            return;

        m_Changes.RemoveAll(c => IsAttached(c.Anchor, p_Root));
    }

    /// <summary>
    /// HexId is a computed property in stubtool, keep it in step with Id
    /// </summary>
    private static void SyncDerivedFields(JsonObject p_Target, string p_Property)
    {
        if (p_Property != "Id" || !p_Target.ContainsKey("HexId"))
            return;

        if (p_Target["Id"] is JsonValue s_Id && s_Id.TryGetValue<ulong>(out var s_Value))
            p_Target["HexId"] = $"{s_Value:X}";
    }
}
