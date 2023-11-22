using System.Management.Automation;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace stubtool.Parsing
{
    /// <summary>
    /// This handles the serialization and deserialization of SemanticVersion
    /// </summary>
    public class SemanticVersionConverter : JsonConverter<SemanticVersion>
    {
        /// <summary>
        /// Deserializes a SemanticVersion
        /// </summary>
        /// <param name="p_Reader">Reader</param>
        /// <param name="p_TypeToConvert">The type to convert</param>
        /// <param name="p_Options">Options</param>
        /// <returns></returns>
        public override SemanticVersion? Read(ref Utf8JsonReader p_Reader, Type p_TypeToConvert, JsonSerializerOptions p_Options) => SemanticVersion.Parse(p_Reader.GetString()!);

        /// <summary>
        /// Serializes a SemanticVersion
        /// </summary>
        /// <param name="p_Writer">Writer</param>
        /// <param name="p_Value">Value type</param>
        /// <param name="p_Options">Options</param>
        public override void Write(Utf8JsonWriter p_Writer, SemanticVersion p_Value, JsonSerializerOptions p_Options) => p_Writer.WriteStringValue(p_Value.ToString());
    }
}
