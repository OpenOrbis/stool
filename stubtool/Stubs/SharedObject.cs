namespace stubtool.Stubs
{
    /// <summary>
    /// Generic representation of a shared object
    /// </summary>
    internal class SharedObject
    {
        /// <summary>
        /// Full filename (ex: libkernel.sprx)
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// These are shared objects that are imported in this module
        /// </summary>
        public List<string> SharedObjectNames { get; set; } = new List<string>();

        /// <summary>
        /// List of modules in this shared object
        /// </summary>
        public List<SharedObjectModule> Modules { get; set; } = new List<SharedObjectModule>();
    }
}
