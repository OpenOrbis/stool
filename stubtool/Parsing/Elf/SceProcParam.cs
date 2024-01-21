namespace stubtool.Parsing.Elf
{
    internal class SceProcParam
    {
        /// <summary>
        /// Size of segment
        /// </summary>
        public ulong Size { get; set; }

        /// <summary>
        /// Always 'ORBI'
        /// </summary>
        public uint Magic { get; set; }

        /// <summary>
        /// The number of entries
        /// </summary>
        public uint EntryCount { get; set; }

        /// <summary>
        /// SDK version
        /// </summary>
        public uint SdkVersion { get; set; }

        /// <summary>
        /// Unknown data
        /// </summary>
        public byte[] Unknown { get; set; } = new byte[36];

        /// <summary>
        /// List of entries (unused currently)
        /// </summary>
        public List<object> Entries { get; set; } = new List<object>();

        /// <summary>
        /// Constructor for SceProcParam for reading from a BinaryReader
        /// </summary>
        /// <param name="p_Reader">BinaryReader opened and at the position of the SceProcParam</param>
        public SceProcParam(BinaryReader p_Reader)
        {
            Size = p_Reader.ReadUInt64();
            Magic = p_Reader.ReadUInt32();
            EntryCount = p_Reader.ReadUInt32();
            SdkVersion = p_Reader.ReadUInt32();
            Unknown = p_Reader.ReadBytes(36);
        }
    }
}
