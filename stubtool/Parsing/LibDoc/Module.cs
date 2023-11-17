using System.Text.Json.Serialization;

namespace stubtool.Parsing.LibDoc
{
    /// <summary>
    /// The representation of idc's ps4libdoc module jsoon
    /// </summary>
    internal class Module
    {
        /// <summary>
        /// Name of the module
        /// </summary>
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Major version of module
        /// </summary>
        [JsonPropertyName("version_major")]
        public int Major { get; set; } = 0;

        /// <summary>
        /// Minor version of module
        /// </summary>
        [JsonPropertyName("version_minor")]
        public int Minor { get; set; } = 0;

        /// <summary>
        /// List of libraries in this module
        /// </summary>
        [JsonPropertyName("libraries")]
        public List<Library> Libraries { get; set; } = new List<Library>();

        /// <summary>
        /// This overrides the default implementation for debugging purposes
        /// </summary>
        /// <returns>major.minor, name, library count</returns>
        public override string ToString()
        {
            return $"{Major}.{Minor} {Name} L:{Libraries.Count}";
        }
    }
}
