using stubtool.Parsing.Elf;

namespace stubtool.Parsing
{
    /// <summary>
    /// Structure representing an imported library
    /// </summary>
    internal class SceImportLibrary
    {
        /// <summary>
        /// Library ID
        /// </summary>
        public int Id {get;set;}

        /// <summary>
        /// Major version
        /// NOTE: This seems to not match FW version
        /// </summary>
        public int Major {get;set;}

        /// <summary>
        /// Minor version
        /// NOTE: This seems to not match FW version
        /// </summary>
        public int Minor {get;set;}

        /// <summary>
        /// Library index
        /// </summary>
        public int Index {get;set;}

        /// <summary>
        /// Library name
        /// </summary>
        public string Name {get;set;} = string.Empty;

        /// <summary>
        /// Library attribute
        /// </summary>
        public SceLibraryAttribute Attribute {get;set;} = SceLibraryAttribute.None;
        
        /// <summary>
        /// Is library needed
        /// </summary>
        public bool Needed {get;set;} = false;

        public override string ToString()
        {
            return $"{Name} Idx: {Index}, Id: {Id}, Needed: {Needed}, Attribute: {Attribute}";
        }
    }
}