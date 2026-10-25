namespace stubtool.web.Editing;

// Mirrors of the enums stubtool writes to the json (as numbers). Names and values must stay in step with
// stubtool/Stubs, the editor shows these names so they read the same as the stubtool source.

/// <summary>
/// Mirrors stubtool.Stubs.SharedObjectSymbolType (stubtool/Stubs/SharedObjectSymbolType.cs)
/// </summary>
public enum SharedObjectSymbolType
{
    Unknown = 0,
    Function,
    Data,
    Tls,
    Struct,
    Typedef,
}

/// <summary>
/// Mirrors stubtool.Stubs.StructType (stubtool/Stubs/SharedObjectSymbol.cs)
/// </summary>
public enum StructType
{
    Struct,
    Union,
    Enum,
}

/// <summary>
/// Mirrors stubtool.Stubs.SharedObjectDefinition.SharedObjectDefinitionType (stubtool/Stubs/SharedObjectDefinition.cs)
/// </summary>
public enum SharedObjectDefinitionType
{
    General,
    Typedef,
}
