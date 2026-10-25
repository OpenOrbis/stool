using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace stubtool.web.Editing;

public enum FieldKind
{
    /// <summary>Written on new objects but never shown (ex: the $type discriminator)</summary>
    Hidden,
    /// <summary>Shown but not editable (ex: HexId, which follows Id). Shows enum names when Options are set.</summary>
    ReadOnly,
    Text,
    MultilineText,
    /// <summary>Text with a button to compute the NID from the object's Name</summary>
    EncodedId,
    Bool,
    Integer,
    UnsignedInteger,
    Version,
    Enum,
    /// <summary>A list of objects edited inline (ex: function arguments)</summary>
    List,
    /// <summary>A large list of objects browsed in the navigator instead of inline (libraries, symbols)</summary>
    Children,
}

public sealed record EnumOption(string Label, int Value)
{
    public override string ToString() => $"{Label} ({Value})";
}

public sealed class FieldSchema
{
    public required string Name { get; init; }
    public required FieldKind Kind { get; init; }

    /// <summary>Creates the value for a new object, given the version to default to</summary>
    public required Func<string, JsonNode?> Default { get; init; }

    public IReadOnlyList<EnumOption> Options { get; init; } = [];

    /// <summary>Item schema for List and Children fields, resolved lazily so schemas can be recursive</summary>
    public Func<ObjectSchema>? Item { get; init; }
}

public sealed class ObjectSchema(string p_Name, IEnumerable<FieldSchema> p_Fields)
{
    public string Name { get; } = p_Name;
    public List<FieldSchema> Fields { get; } = [.. p_Fields];

    /// <summary>
    /// Creates a new object with every field at its default, in the same property order stubtool serializes
    /// </summary>
    public JsonObject CreateNew(string p_DefaultVersion = Schemas.c_DefaultVersion)
    {
        var s_Object = new JsonObject();
        foreach (var s_Field in Fields)
            s_Object[s_Field.Name] = s_Field.Default(p_DefaultVersion);
        return s_Object;
    }
}

/// <summary>
/// The editable shape of the stubtool json, mirroring stubtool/Stubs. Field order matches what System.Text.Json
/// writes for those types (derived type properties first, then base properties).
/// </summary>
public static partial class Schemas
{
    public const string c_DefaultVersion = "1.0.0";
    public const string c_DefaultComment = "Empty Comment";

    public static readonly ObjectSchema Argument = new("Argument",
    [
        Text("ValueType"),
        Text("Name"),
        MultilineText("Description"),
    ]);

    public static readonly ObjectSchema StructMember = new("Member",
    [
        Text("ValueType"),
        Text("Name"),
        MultilineText("Description"),
        Integer("ArraySize"),
        Integer("BitFieldSize"),
        Bool("IsPointer"),
    ]);

    public static readonly ObjectSchema Definition = new("Definition",
    [
        Text("Name"),
        MultilineText("Description"),
        Text("ValueType"),
        Enum<SharedObjectDefinitionType>("DefinitionType"),
        Bool("EmitTypedef"),
        List("Children", () => Definition!),
    ]);

    /// <summary>Symbol kinds that can be added, keyed by their $type discriminator</summary>
    public static readonly IReadOnlyDictionary<string, ObjectSchema> Symbols = new Dictionary<string, ObjectSchema>
    {
        ["symbol_function"] = Symbol("symbol_function", SharedObjectSymbolType.Function,
        [
            Text("ReturnValueType"),
            MultilineText("ReturnValueDescription"),
            List("Arguments", () => Argument),
        ]),
        ["symbol_data"] = Symbol("symbol_data", SharedObjectSymbolType.Data, [Text("ValueType")]),
        ["symbol_tls"] = Symbol("symbol_tls", SharedObjectSymbolType.Tls, []),
        ["symbol_struct"] = Symbol("symbol_struct", SharedObjectSymbolType.Struct,
        [
            Enum<StructType>("StructType"),
            List("Members", () => StructMember),
            Text("BaseStruct"),
            Bool("IsPacked"),
            Integer("Alignment"),
            Integer("Size"),
        ]),
    };

    /// <summary>Base symbols carry no derived fields, they only exist in older files</summary>
    private static readonly ObjectSchema s_BaseSymbol = Symbol("symbol_base", SharedObjectSymbolType.Unknown, [], "Symbol");

    public static readonly ObjectSchema Library = new("Library",
    [
        Text("Name"),
        Version("SemVer"),
        Bool("Exported"),
        Text("Brief"),
        MultilineText("Description"),
        Children("Symbols", () => s_BaseSymbol),
    ]);

    public static readonly ObjectSchema Module = new("Module",
    [
        Text("Name"),
        Text("FileName"),
        Version("MinVersion"),
        Version("MaxVersion"),
        Children("Libraries", () => Library),
        List("Definitions", () => Definition),
    ]);

    public static ObjectSchema ForSymbol(JsonObject p_Symbol) =>
        p_Symbol["$type"]?.GetValue<string>() is { } s_Type && Symbols.TryGetValue(s_Type, out var s_Schema)
            ? s_Schema
            : s_BaseSymbol;

    /// <summary>
    /// Enum fields by property name, used to show names instead of numbers in change summaries
    /// </summary>
    private static readonly Dictionary<string, IReadOnlyList<EnumOption>> s_EnumFields = new()
    {
        ["SymbolType"] = EnumOptions<SharedObjectSymbolType>(),
        ["StructType"] = EnumOptions<StructType>(),
        ["DefinitionType"] = EnumOptions<SharedObjectDefinitionType>(),
    };

    /// <summary>
    /// Formats a number stored in an enum property as "Name (value)", or returns null if the property isn't an enum
    /// </summary>
    public static string? FormatEnum(string p_Property, int p_Value) =>
        s_EnumFields.TryGetValue(p_Property, out var s_Options)
            ? s_Options.FirstOrDefault(o => o.Value == p_Value)?.ToString() ?? $"Unknown ({p_Value})"
            : null;

    public static bool IsValidVersion(string p_Version) => VersionRegex().IsMatch(p_Version);

    [GeneratedRegex(@"^\d+\.\d+(\.\d+)?(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$")]
    private static partial Regex VersionRegex();

    // Symbol kinds are named after their SharedObjectSymbolType so they read the same as stubtool
    private static ObjectSchema Symbol(string p_Type, SharedObjectSymbolType p_SymbolType, FieldSchema[] p_DerivedFields, string? p_Name = null) => new(p_Name ?? p_SymbolType.ToString(),
    [
        new FieldSchema { Name = "$type", Kind = FieldKind.Hidden, Default = _ => p_Type },
        .. p_DerivedFields,
        new FieldSchema { Name = "Id", Kind = FieldKind.UnsignedInteger, Default = _ => 0UL },
        new FieldSchema { Name = "HexId", Kind = FieldKind.ReadOnly, Default = _ => "0" },
        new FieldSchema { Name = "EncodedId", Kind = FieldKind.EncodedId, Default = _ => "" },
        Text("Name"),
        MultilineText("Description", c_DefaultComment),
        // Fixed by the $type discriminator, so not editable
        new FieldSchema { Name = "SymbolType", Kind = FieldKind.ReadOnly, Options = EnumOptions<SharedObjectSymbolType>(), Default = _ => (int)p_SymbolType },
        Version("MinVer"),
        Version("MaxVer"),
    ]);

    private static FieldSchema Text(string p_Name) => new() { Name = p_Name, Kind = FieldKind.Text, Default = _ => "" };
    private static FieldSchema MultilineText(string p_Name, string p_Default = "") => new() { Name = p_Name, Kind = FieldKind.MultilineText, Default = _ => p_Default };
    private static FieldSchema Bool(string p_Name) => new() { Name = p_Name, Kind = FieldKind.Bool, Default = _ => false };
    private static FieldSchema Integer(string p_Name) => new() { Name = p_Name, Kind = FieldKind.Integer, Default = _ => 0 };
    private static FieldSchema Version(string p_Name) => new() { Name = p_Name, Kind = FieldKind.Version, Default = s_Version => s_Version };
    private static FieldSchema Enum<TEnum>(string p_Name) where TEnum : struct, System.Enum
    {
        var s_Options = EnumOptions<TEnum>();
        return new() { Name = p_Name, Kind = FieldKind.Enum, Options = s_Options, Default = _ => s_Options[0].Value };
    }

    private static IReadOnlyList<EnumOption> EnumOptions<TEnum>() where TEnum : struct, System.Enum =>
        [.. System.Enum.GetValues<TEnum>().Select(e => new EnumOption(e.ToString(), Convert.ToInt32(e)))];
    private static FieldSchema List(string p_Name, Func<ObjectSchema> p_Item) => new() { Name = p_Name, Kind = FieldKind.List, Item = p_Item, Default = _ => new JsonArray() };
    private static FieldSchema Children(string p_Name, Func<ObjectSchema> p_Item) => new() { Name = p_Name, Kind = FieldKind.Children, Item = p_Item, Default = _ => new JsonArray() };
}
