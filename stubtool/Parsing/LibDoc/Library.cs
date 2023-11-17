using System.Text.Json.Serialization;

namespace stubtool.Parsing.LibDoc
{
    /// <summary>
    /// This is the representation of idc's ps4libdoc library json
    /// </summary>
    internal class Library
    {
        /// <summary>
        /// Name of the library
        /// </summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Version of the library
        /// </summary>
        [JsonPropertyName("version")]
        public int Version { get; set; } = 0;

        /// <summary>
        /// Is this library exported, or just referenced?
        /// </summary>
        [JsonPropertyName("is_export")]
        public bool Exported { get; set; } = false;

        /// <summary>
        /// List of symbols in this library
        /// </summary>
        [JsonPropertyName("symbols")]
        public List<Symbol> Symbols { get; set; } = new List<Symbol>();

        /// <summary>
        /// This overrides the default implementation for debugging purposes
        /// </summary>
        /// <returns>version, exported, name, symbol count</returns>
        public override string ToString()
        {
            return $"{Version} {(Exported ? "EXPORT" : "")} {Name} S: {Symbols.Count}";
        }

    }
}
