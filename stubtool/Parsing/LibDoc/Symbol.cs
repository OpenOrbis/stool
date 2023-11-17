using System.Text.Json.Serialization;

namespace stubtool.Parsing.LibDoc
{
    /// <summary>
    /// This class repsents idc's ps4libdoc symbol json
    /// </summary>
    internal class Symbol
    {
        /// <summary>
        /// Id of this symbol
        /// </summary>
        [JsonPropertyName("id")]
        public ulong Id { get; set; } = 0;

        /// <summary>
        /// Hex id of this symbol
        /// </summary>
        [JsonPropertyName("hex_id")]
        public string HexId { get; set; } = string.Empty;

        /// <summary>
        /// The encoded nid of this symbol
        /// </summary>
        [JsonPropertyName("encoded_id")]
        public string NID { get; set; } = string.Empty;

        /// <summary>
        /// Name of this symbol
        /// </summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// This overrides the default implementation making debugging easier
        /// </summary>
        /// <returns>Name, EncodedId, HexId, Id as a string</returns>
        public override string ToString()
        {
            return $"{Name} {NID} 0x{HexId} {Id}";
        }

    }
}
