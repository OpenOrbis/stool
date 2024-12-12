using System.Management.Automation;

namespace stubtool.Stubs
{
    /// <summary>
    /// Generic representation of an object library (a/so)
    /// </summary>
    internal class SharedObjectLibrary
    {
        /// <summary>
        /// Name of this library
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Version of this library
        /// </summary>
        public SemanticVersion SemVer { get; set; } = c_DefaultLibraryVersion;
        
        /// <summary>
        /// If this library is being exported (or imported)
        /// </summary>
        public bool Exported { get; set; } = false;

        /// <summary>
        /// Brief description of this file
        /// </summary>
        public string Brief { get; set; } = string.Empty;

        /// <summary>
        /// Long formed description
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// The list of symbols in this library
        /// </summary>
        public List<SharedObjectSymbol> Symbols { get; set; } = new List<SharedObjectSymbol>();

        // The default library version
        protected static SemanticVersion c_DefaultLibraryVersion = SemanticVersion.Parse("1.00");

        public override string ToString()
        {
            return $"{Name}";
        }
    }
}
