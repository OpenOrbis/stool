namespace stubtool.Parsing.Elf
{
    /// <summary>
    /// Symbol type - ELFNN_ST_TYPE - st_info
    /// </summary>
    public enum SymbolType
    {
        /// <summary>
        /// Unspecified type.
        /// </summary>
        STT_NOTYPE = 0,

        /// <summary>
        /// Data object.
        /// </summary>
        STT_OBJECT = 1,

        /// <summary>
        /// Function.
        /// </summary>
        STT_FUNC = 2,

        /// <summary>
        /// Section.
        /// </summary>
        STT_SECTION = 3,

        /// <summary>
        /// Source file.
        /// </summary>
        STT_FILE = 4,

        /// <summary>
        /// Uninitialized common block.
        /// </summary>
        STT_COMMMON = 5,

        /// <summary>
        /// TLS object.
        /// </summary>
        STT_TLS = 6,

        /// <summary>
        /// Unnamed
        /// </summary>
        STT_NUM = 7,

        /// <summary>
        /// Reserved range for operating system
        /// </summary>
        STT_LOOS = 10,

        /// <summary>
        /// specific semantics.
        /// </summary>
        STT_HIOS = 12,

        /// <summary>
        /// reserved range for processor
        /// </summary>
        STT_LOPROC = 13,

        /// <summary>
        /// specific semantics.
        /// </summary>
        STT_HIPROC = 15
    }
}
