namespace stubtool.Parsing.Elf
{
    /// <summary>
    ///  Symbol Binding - ELF64_ST_BIND - st_info
    /// </summary>
    public enum SymbolBinding
    {
        /// <summary>
        /// Local Symbol
        /// </summary>
        STB_LOCAL = 0,

        /// <summary>
        /// Global Symbol
        /// </summary>
        STB_GLOBAL = 1,

        /// <summary>
        /// Like global - Lower Precedence
        /// </summary>
        STB_WEAK = 2,

        /// <summary>
        /// Reserved range for operating system
        /// </summary>
        STB_LOOS = 10,

        /// <summary>
        /// Specific semantics
        /// </summary>
        STB_HIOS = 12,

        /// <summary>
        /// Reserved range for processor
        /// </summary>
        STB_LOPROC = 13,

        /// <summary>
        /// Specific semanics
        /// </summary>
        STB_HIPROC = 15,
    }
}
