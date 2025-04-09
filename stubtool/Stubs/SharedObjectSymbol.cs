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
}
