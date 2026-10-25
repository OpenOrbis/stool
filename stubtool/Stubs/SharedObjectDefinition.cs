using System.Collections.Generic;

namespace stubtool.Stubs
{
    /// <summary>
    /// In order to support structs, enums, classes in stub tool directly
    /// We have this class which just represents more or less "generate this shit in the headers"
    /// </summary>
    public class SharedObjectDefinition
    {
        /// <summary>
        /// The definition type
        /// </summary>
        public enum SharedObjectDefinitionType
        {
            /// <summary>
            /// This will define a general object
            /// </summary>
            General,

            /// <summary>
            /// This will define a typedef
            /// </summary>
            Typedef,
        }

        /// <summary>
        /// Name of this definition (if applicable)
        /// </summary>
        public string Name { get; set; } = string.Empty;
        
        /// <summary>
        /// Description of the definition
        /// </summary>
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// The value type, uint32_t, class, struct, enum
        /// </summary>
        public string ValueType { get; set; } = string.Empty;

        /// <summary>
        /// Type of definition
        /// 
        /// General = something to be generated (class, enum, struct, etc)
        /// Typedef = just a typedef (ie, typedef unsigned int uint32_t)
        /// </summary>
        public SharedObjectDefinitionType DefinitionType { get; set; }
        
        /// <summary>
        /// Should a typedef be emitted for this
        /// </summary>
        public bool EmitTypedef { get; set; }
        
        /// <summary>
        /// Children
        /// </summary>
        public List<SharedObjectDefinition> Children { get; set; } = new List<SharedObjectDefinition>();
    }
}