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
        /// Version of this module
        /// </summary>
        public SemanticVersion Version { get; set; } = c_DefaultModuleVersion;

        /// <summary>
        /// The number of libraries (so/a) that are in this module (sprx)
        /// </summary>
        public List<SharedObjectLibrary> Libraries { get; set; } = new List<SharedObjectLibrary>();
        
        // Default module version
        static SemanticVersion c_DefaultModuleVersion = SemanticVersion.Parse("1.00");

        public override string ToString()
        {
            return $"{FileName} ({Name}) v{Version} ({Libraries.Count}) libraries ({Libraries.Sum(p_Library => p_Library.Symbols.LongCount())}) symbols ";
        }
    }
}
