namespace stubtool.Parsing.Elf
{
    /// <summary>
    /// Symbol visibility - ELFNN_ST_VISIBILITY - st_other
    /// </summary>
    public enum SymbolVisibility
    {
        /// <summary>
        /// Default visibility (see binding).
        /// </summary>
        STV_DEFAULT = 0,

        /// <summary>
        /// Special meaning in relocatable objects.
        /// </summary>
        STV_INTERNAL = 1,

        /// <summary>
        /// Not visible.
        /// </summary>
        STV_HIDDEN = 2,

        /// <summary>
        /// Visible but not preemptible.
        /// </summary>
        STV_PROTECTED = 3,

        /// <summary>
        /// 
        /// </summary>
        STV_EXPORTED = 4,

        /// <summary>
        /// 
        /// </summary>
        STV_SINGLETON = 5,

        /// <summary>
        /// 
        /// </summary>
        STV_ELIMINATE = 6
    }
}
