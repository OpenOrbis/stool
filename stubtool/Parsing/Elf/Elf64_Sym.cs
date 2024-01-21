namespace stubtool.Parsing.Elf
{
    internal class Elf64_Sym
    {
        /// <summary>
        /// String table index of name.
        /// </summary>
        public uint Name { get; set; }

        public string NameString { get; set; } = string.Empty;

        /// <summary>
        /// Type and binding information.
        /// </summary>
        public byte Info { get; set; }

        /// <summary>
        /// Reserved (not used).
        /// </summary>
        public byte Other { get; set; }

        /// <summary>
        /// Section index of symbol.
        /// </summary>
        public ushort SectionIndex { get; set; }

        /// <summary>
        /// Symbol value.
        /// </summary>
        public ulong Value { get; set; }

        /// <summary>
        /// Size of associated object.
        /// </summary>
        public ulong Size { get; set; }

        public const int c_Elf64_SymSize = 24;

        public Elf64_Sym(BinaryReader p_Reader)
        {
            Name = p_Reader.ReadUInt32();
            Info = p_Reader.ReadByte();
            Other = p_Reader.ReadByte();
            SectionIndex = p_Reader.ReadUInt16();
            Value = p_Reader.ReadUInt64();
            Size = p_Reader.ReadUInt64();
        }
    }
}
