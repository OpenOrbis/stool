using System.Text.Json.Serialization;

namespace stubtool.Parsing.LibDoc
{
    /// <summary>
    /// The representation of idc's ps4libdoc main json
    /// </summary>
    internal class Doc
    {
        /// <summary>
        /// Name of this shared object
        /// </summary>
        [JsonPropertyName("shared_object_name")]
        public string SharedObjectName { get; set; } = string.Empty;

        /// <summary>
        /// The list of shared object names (or shared objects that are imported into this library)
        /// </summary>
        [JsonPropertyName("shared_object_names")]
        public List<string> SharedObjectNames { get; set; } = new List<string>();

        /// <summary>
        /// The list of modules in this sprx
        /// </summary>
        [JsonPropertyName("modules")]
        public List<Module> Modules { get; set; } = new List<Module>();

    }
}
