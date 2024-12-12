namespace stubtool.Parsing.Elf
{
    internal class Elf64_Sym
    {
        
        /// <summary>
        /// String table index of name.
        /// </summary>
        public uint NidIndex { get; set; }

        /// <summary>
        /// Name read out as a string
        /// </summary>
        public string NidString { get; set; } = string.Empty;

        /// <summary>
        /// Human readable name (if C++, it's mangled)
        /// </summary>
        public string NameString {  get; set; } = string.Empty;

        /// <summary>
        /// Type and binding information.
        /// </summary>
        public byte Info { get; set; }

        /// <summary>
        /// Symbol binding
        /// </summary>
        public SymbolBinding SymBind => (SymbolBinding)(Info >> 4);
        
        /// <summary>
        /// Symbol Type
        /// </summary>
        public SymbolType SymType => (SymbolType)(Info & 0xF);


        /// <summary>
        /// Reserved (not used).
        /// </summary>
        public byte Other { get; set; }

        /// <summary>
        /// Symbol visibility
        /// </summary>
        public SymbolVisibility Visibility => (SymbolVisibility)(Other & 0x3);
        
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

        /// <summary>
        /// Library Id in the ElfParser
        /// </summary>
        public int LibraryId { get; set; } = -1;

        /// <summary>
        /// ModuleId in the ElfParser
        /// </summary>
        public int ModuleId { get; set; } = -1;

        public const int c_Elf64_SymSize = 24;

        public Elf64_Sym(BinaryReader p_Reader)
        {
            NidIndex = p_Reader.ReadUInt32();
            Info = p_Reader.ReadByte();
            Other = p_Reader.ReadByte();
            SectionIndex = p_Reader.ReadUInt16();
            Value = p_Reader.ReadUInt64();
            Size = p_Reader.ReadUInt64();
        }

        public override string ToString()
        {
            return $"NID: {NidString}, N: {NameString} T: {SymType}, B: {SymBind} SI: {SectionIndex}, SZ: {Size}";
        }
    }
}
