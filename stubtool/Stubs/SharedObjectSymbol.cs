using System.Management.Automation;
using System.Text.Json.Serialization;

namespace stubtool.Stubs
{
    /// <summary>
    /// Generic representation of an symbol
    /// </summary>
    [JsonDerivedType(typeof(SharedObjectSymbol), typeDiscriminator: "symbol_base")]
    [JsonDerivedType(typeof(SharedObjectSymbolData), typeDiscriminator: "symbol_data")]
    [JsonDerivedType(typeof(SharedObjectSymbolFunction), typeDiscriminator: "symbol_function")]
    [JsonDerivedType(typeof(SharedObjectSymbolTls), typeDiscriminator: "symbol_tls")]
    [JsonDerivedType(typeof(SharedObjectSymbolStruct), typeDiscriminator: "symbol_struct")]
    internal class SharedObjectSymbol
    {
        /// <summary>
        /// Id of this symbol
        /// </summary>
        public ulong Id { get; set; } = 0;

        /// <summary>
        /// Id as a hex string
        /// </summary>
        public string HexId => $"{Id:X}";

        /// <summary>
        /// Encoded name by id, can be overwritten
        /// </summary>
        public string EncodedId { get; set; } = string.Empty;

        /// <summary>
        /// Name of symbol
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Description of this symbol
        /// </summary>
        public string Description { get; set; } = c_DefaultComment;

        /// <summary>
        /// Symbol type
        /// </summary>
        public SharedObjectSymbolType SymbolType { get; set; } = SharedObjectSymbolType.Unknown;

        /// <summary>
        /// Minimum version for this symbol
        /// </summary>
        public SemanticVersion MinVer { get; set; } = c_DefaultVersion;

        /// <summary>
        /// Maximum version for this symbol
        /// </summary>
        public SemanticVersion MaxVer { get; set; } = c_DefaultVersion;

        // The default comment when one is not provided
        public const string c_DefaultComment = "Empty Comment";

        // The default minimum version when one is not provided
        private static SemanticVersion c_DefaultVersion = new SemanticVersion("1.0");

        public override string ToString()
        {
            return $"{Name} - [{MinVer} - {MaxVer}]";
        }
    }

    /// <summary>
    /// Representation of a function argument, this will be used to generate auto-documentation
    /// </summary>
    internal class SharedObjectSymbolFunctionArgument
    {
        /// <summary>
        /// The type of this argument (ex: uint32_t, std::string, struct SomeStruct)
        /// </summary>
        public string ValueType { get; set; } = string.Empty;

        /// <summary>
        /// The name of this argument (ex: myArg1, unknown0, file, etc)
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// The description to be used in auto-doc generation
        /// </summary>
        public string Description { get; set; } = string.Empty;
    }

    /// <summary>
    /// Generic representation of a function
    /// </summary>
    [JsonDerivedType(typeof(SharedObjectSymbolFunction), "symbol_function")]
    internal class SharedObjectSymbolFunction : SharedObjectSymbol
    {
        /// <summary>
        /// The return value type
        /// </summary>
        public string ReturnValueType { get; set; } = string.Empty;

        /// <summary>
        /// The return value results and what they mean (if the ReturnValueType is bool, ex: True on success, false otherwise)
        /// </summary>
        public string ReturnValueDescription { get; set; } = string.Empty;

        /// <summary>
        /// Arguments to this function
        /// </summary>
        public List<SharedObjectSymbolFunctionArgument> Arguments { get; set; } = new List<SharedObjectSymbolFunctionArgument>();
    }

    /// <summary>
    /// Generic representation of data
    /// </summary>
    [JsonDerivedType(typeof(SharedObjectSymbolData), "symbol_data")]
    internal class SharedObjectSymbolData : SharedObjectSymbol
    {
        /// <summary>
        /// The value type of this data
        /// </summary>
        public string ValueType { get; set; } = string.Empty;
    }

    [JsonDerivedType(typeof(SharedObjectSymbolTls), "symbol_tls")]
    internal class SharedObjectSymbolTls : SharedObjectSymbol
    {

    }

    /// <summary>
    /// Representation of a struct member
    /// </summary>
    internal class SharedObjectStructMember
    {
        /// <summary>
        /// The type of this member (ex: uint32_t, char*, struct SomeStruct)
        /// </summary>
        public string ValueType { get; set; } = string.Empty;

        /// <summary>
        /// The name of this member
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// The description of this member for documentation
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Array size if this is an array (0 for non-arrays)
        /// </summary>
        public int ArraySize { get; set; } = 0;

        /// <summary>
        /// Bit field size if this is a bit field (0 for non-bit fields)
        /// </summary>
        public int BitFieldSize { get; set; } = 0;

        /// <summary>
        /// Whether this member is a pointer
        /// </summary>
        public bool IsPointer { get; set; } = false;
    }

    /// <summary>
    /// Enum type for struct variations
    /// </summary>
    internal enum StructType
    {
        Struct,
        Union,
        Enum
    }

    /// <summary>
    /// Generic representation of a struct/union/enum
    /// </summary>
    [JsonDerivedType(typeof(SharedObjectSymbolStruct), "symbol_struct")]
    internal class SharedObjectSymbolStruct : SharedObjectSymbol
    {
        /// <summary>
        /// The type of structure (struct, union, or enum)
        /// </summary>
        public StructType StructType { get; set; } = StructType.Struct;

        /// <summary>
        /// Members of this struct/union
        /// </summary>
        public List<SharedObjectStructMember> Members { get; set; } = new List<SharedObjectStructMember>();

        /// <summary>
        /// Base struct if this inherits from another struct
        /// </summary>
        public string BaseStruct { get; set; } = string.Empty;

        /// <summary>
        /// Whether this struct is packed
        /// </summary>
        public bool IsPacked { get; set; } = false;

        /// <summary>
        /// Alignment requirement for this struct (0 for default)
        /// </summary>
        public int Alignment { get; set; } = 0;

        /// <summary>
        /// Size of the struct in bytes (if known)
        /// </summary>
        public int Size { get; set; } = 0;
    }
}
