namespace stubtool.Stubs
{
    /// <summary>
    /// The different data types that can be represented in type
    /// </summary>
    internal enum SharedObjectSymbolType
    {
        /// <summary>
        /// This is the default type, unused in generation
        /// </summary>
        Unknown = 0,

        /// <summary>
        /// The current symbol is a function type
        /// </summary>
        Function,

        /// <summary>
        /// The current symbol is a data type
        /// </summary>
        Data,

        /// <summary>
        /// The current symbol is a TLS type
        /// </summary>
        Tls,

        /// <summary>
        /// Total count of SharedObjectType
        /// </summary>
        COUNT
    }
}
