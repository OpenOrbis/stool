using System.Management.Automation;

namespace stubtool.Stubs
{
    /// <summary>
    /// Generic representation of a shared object module (sprx/dll)
    /// </summary>
    internal class SharedObjectModule
    {
        /// <summary>
        /// Name of this module
        /// </summary>
        public string Name { get; set; } = string.Empty;

        public string FileName { get; set; } = string.Empty;

        /// <summary>
        /// Minimum version of this module
        /// </summary>
        public SemanticVersion MinVersion { get; set; } = c_DefaultModuleVersion;

        /// <summary>
        /// Maximum version of this module
        /// </summary>
        public SemanticVersion MaxVersion { get; set; } = c_DefaultModuleVersion;

        /// <summary>
        /// The number of libraries (so/a) that are in this module (sprx)
        /// </summary>
        public List<SharedObjectLibrary> Libraries { get; set; } = [];
        
        /// <summary>
        /// Additional definitions (optional)
        /// </summary>
        public List<SharedObjectDefinition> Definitions { get; set; } = [];
        
        // Default module version
        static SemanticVersion c_DefaultModuleVersion = SemanticVersion.Parse("1.00");

        public override string ToString()
        {
            return $"{FileName} ({Name}) v{MinVersion}-v{MaxVersion} ({Libraries.Count}) libraries ({Libraries.Sum(p_Library => p_Library.Symbols.LongCount())}) symbols ";
        }
    }
}
