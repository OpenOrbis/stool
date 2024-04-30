namespace stubtool.Parsing.Elf
{
    /// <summary>
    /// Dynmaic segment flag information for SceLibraryAttribute
    /// </summary>
    [Flags]
    public enum SceLibraryAttribute
    {
        /// <summary>
        /// Invalid SceLibraryAttribute
        /// </summary>
        None = 0x0,

        /// <summary>
        /// AUTO_EXPORT
        /// </summary>
        AutoExport = 0x1,

        /// <summary>
        /// WEAK_EXPORT
        /// </summary>
        WeakExport = 0x2,

        /// <summary>
        /// LOOSE_IMPORT
        /// </summary>
        LooseImport = 0x8,

        /// <summary>
        /// AUTO_EXPORT | LOOSE_IMPORT
        /// </summary>
        AutoExportLooseImport = 0x9,

        /// <summary>
        /// WEAK_EXPORT | LOOSE_IMPORT
        /// </summary>
        WeakExportLooseImport = 0x10
    }
}