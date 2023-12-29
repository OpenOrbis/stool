using ELFSharp.ELF;
using ELFSharp.ELF.Sections;
using ELFSharp.ELF.Segments;
using stubtool.Parsing.Elf;

namespace stubtool.Parsing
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

        public uint EntryCount { get; set; }
        public uint SdkVersion { get; set; }
        public byte[] Unknown { get; set; } = new byte[36];
        public List<object> Entries { get; set; } = new List<object>();

        public SceProcParam(BinaryReader p_Reader)
        {
            Size = p_Reader.ReadUInt64();
            Magic = p_Reader.ReadUInt32();
            EntryCount = p_Reader.ReadUInt32();
            SdkVersion = p_Reader.ReadUInt32();
            Unknown = p_Reader.ReadBytes(36);

        }
    }

    internal class Elf64_Dyn
    {
        public long Tag { get; set; }
        public ulong ValPtr { get; set; }

        public const int c_Elf64_DynSize = 16;

        public Elf64_Dyn(BinaryReader p_Reader)
        {
            Tag = p_Reader.ReadInt64();
            ValPtr = p_Reader.ReadUInt64();
        }
    }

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

    internal class ElfParser
    {
        public IELF? Elf { get; set; } = null;

        public BinaryReader Reader { get; protected set; }

        public List<string> StringTable { get; protected set; } = new List<string>();

        public byte[] Fingerprint { get; protected set; } = new byte[0x18];

        public const ushort c_ET_SCE_EXEC_ASLR = 0xFE10;
        public const ushort c_ET_SCE_DYNAMIC = 0xFE18;
        public const ushort c_ET_SCE_EXEC = 0xFE00;


        protected byte[] m_StringTableData;
        protected byte[] m_DynlibData;
        protected byte[] m_SymTableData;

        public ElfParser(string p_ElfFile)
        {
            Elf = ELFReader.Load(p_ElfFile);

            if (!IsValid())
                return;
            
            Reader = new BinaryReader(new FileStream(p_ElfFile, FileMode.Open, FileAccess.Read));

            Parse();
        }

        bool IsValid()
        {
            if (Elf is null)
                return false;

            // Check to see if the executable is 64b
            if (Elf?.Class != Class.Bit64)
                return false;

            // OrbisOS uses LE
            if (Elf?.Endianess != ELFSharp.Endianess.LittleEndian)
                return false;
            
            // Check for x86_64
            if (Elf?.Machine != Machine.AMD64)
                return false;
            

            if (Elf?.Type != (FileType)c_ET_SCE_EXEC_ASLR &&
                Elf.Type != (FileType)c_ET_SCE_DYNAMIC)
                return false;

            return true;
        }

        private void ParseDynamic(ISegment p_Dynamic)
        {
            ulong s_StringTableOffset = 0;
            ulong s_StringTableSize = 0;

            ulong s_SymTableOffset = 0;
            ulong s_SymTableSize = 0;

            ulong s_FileNameOffset = 0;

            ulong s_ProjectNameOffset = 0;

            using (var s_DynamicReader = new BinaryReader(new MemoryStream(p_Dynamic.GetFileContents())))
            {
                do
                {
                    if (s_DynamicReader.BaseStream.Position + Elf64_Dyn.c_Elf64_DynSize >= s_DynamicReader.BaseStream.Length)
                        break;
                    
                    var l_Dyn = new Elf64_Dyn(s_DynamicReader);
                    var l_Tag = (DynamicType)l_Dyn.Tag;
                    switch (l_Tag)
                    {
                    case 0: // DT_NULL
                        break;
                    case DynamicType.DT_SCE_IMPORT_LIB:
                        break;
                    case DynamicType.DT_SCE_IMPORT_LIB_ATTR:
                        break;
                    case DynamicType.DT_SCE_STRTAB:
                        s_StringTableOffset = l_Dyn.ValPtr;
                        break;
                    case DynamicType.DT_SCE_STRSZ:
                        s_StringTableSize = l_Dyn.ValPtr;
                        break;
                    case DynamicType.DT_SCE_SYMTAB:
                        s_SymTableOffset = l_Dyn.ValPtr;
                        break;
                    case DynamicType.DT_SCE_SYMTABSZ:
                        s_SymTableSize = l_Dyn.ValPtr;
                        break;
                    case DynamicType.DT_SCE_FILENAME:
                        s_FileNameOffset = l_Dyn.ValPtr;
                        break;
                    case DynamicType.DT_SCE_MODULE_INFO:
                        s_ProjectNameOffset = l_Dyn.ValPtr;
                        break;
                    default:
                        continue;
                    }
                } while(true);
            }

            using var s_DynlibReader = new BinaryReader(new MemoryStream(m_DynlibData));
            Fingerprint = s_DynlibReader.ReadBytes(0x18);

            // Parse out the string table
            if (s_StringTableOffset != 0 && s_StringTableSize != 0)
            {
                s_DynlibReader.Seek((long)s_StringTableOffset, SeekOrigin.Begin);

                m_StringTableData = s_DynlibReader.ReadBytes((int)s_StringTableSize);
            }

            using var s_StringTableReader = new BinaryReader(new MemoryStream(m_StringTableData));

            
            var s_Symbols = new List<Elf64_Sym>();
            if (s_SymTableOffset != 0 && s_SymTableSize != 0)
            {
                s_DynlibReader.Seek((long)s_SymTableOffset, SeekOrigin.Begin);
                m_SymTableData = s_DynlibReader.ReadBytes((int)s_SymTableSize);

                var s_SymbolCount = s_SymTableSize / Elf64_Sym.c_Elf64_SymSize;

                using (var s_SymTabReader = new BinaryReader(new MemoryStream(m_SymTableData)))
                {
                    for (ulong l_SymbolIndex = 0; l_SymbolIndex < s_SymbolCount; ++l_SymbolIndex)
                    {
                        var l_Symbol = new Elf64_Sym(s_SymTabReader);

                        s_StringTableReader.Seek(l_Symbol.Name, SeekOrigin.Begin);
                        l_Symbol.NameString = s_StringTableReader.ReadNullTerminatedString();

                        s_Symbols.Add(l_Symbol);
                    }
                }
            }
        }

        private void ParseDynlib(ISegment p_Segment)
        {
            m_DynlibData = p_Segment.GetFileContents();
        }

        private void Parse()
        {
            if (Elf is null)
                return;
            
            
            var s_ProcParam = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)ProgramType.PT_SCE_PROCPARAM);
            //var s_ProcParamData = s_ProcParam.GetFileContents();

            var s_ModuleParam = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)ProgramType.PT_SCE_MODULE_PARAM );
            var s_ProcParamData = s_ModuleParam.GetFileContents();
            var s_Relro = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)ProgramType.PT_SCE_RELRO);
            var s_Dynamic = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == SegmentType.Dynamic);
            if (s_Dynamic is null)
                return;
            var s_Dynlib = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)ProgramType.PT_SCE_DYNLIBDATA);
            if (s_Dynlib is null)
                return;
            
            ParseDynlib(s_Dynlib);

            ParseDynamic(s_Dynamic);

            

            
        }
    }
}