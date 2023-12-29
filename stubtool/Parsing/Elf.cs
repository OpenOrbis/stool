using ELFSharp.ELF;
using ELFSharp.ELF.Sections;
using ELFSharp.ELF.Segments;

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

    internal class ElfParser
    {
        public IELF? Elf { get; set; } = null;

        public const ushort c_ET_SCE_EXEC_ASLR = 0xFE10;
        public const ushort c_ET_SCE_DYNAMIC = 0xFE18;
        public const ushort c_ET_SCE_EXEC = 0xFE00;

        enum PT
        {
            PT_LOAD = 0x1,
            PT_DYNAMIC = 0x2,
            PT_INTERP = 0x3,
            PT_TLS = 0x7,
            PT_GNU_EH_FRAME = 0x6474E550,
            PT_GNU_STACK = 0x6474E551,
            PT_SCE_RELA = 0x60000000,
            PT_SCE_DYNLIBDATA = 0x61000000,
            PT_SCE_PROCPARAM = 0x61000001,
            PT_SCE_MODULE_PARAM = 0x61000002,
            PT_SCE_RELRO = 0x61000010,
            PT_SCE_COMMENT = 0x6FFFFF00,
            PT_SCE_VERSION = 0x6FFFFF01,
            PF_EXEC = 0x1,
            PF_WRITE = 0x2,
            PF_READ = 0x4,
            PF_READ_EXEC = PF_READ | PF_EXEC,
            PF_READ_WRITE = PF_READ | PF_WRITE
        }

        /// <summary>
        /// Dynamic header types
        /// </summary>
        enum DT
        {
            DT_SCE_FINGERPRINT =	0x61000007,
            DT_SCE_FILENAME =	0x61000009,
            DT_SCE_MODULE_INFO =	0x6100000D,
            DT_SCE_NEEDED_MODULE =	0x6100000F,
            DT_SCE_MODULE_ATTR =	0x61000011,
            DT_SCE_EXPORT_LIB =	0x61000013,
            DT_SCE_IMPORT_LIB =	0x61000015,
            DT_SCE_EXPORT_LIB_ATTR =	0x61000017,
            DT_SCE_IMPORT_LIB_ATTR =	0x61000019,
            DT_SCE_STUB_MODULE_NAME =	0x6100001D,
            DT_SCE_STUB_MODULE_VER =	0x6100001F,
            DT_SCE_STUB_LIBRARY_NAME =	0x61000021,
            DT_SCE_STUB_LIBRARY_VER =	0x61000023,
            
            /// <summary>
            /// Offset of the hash table. Similar to ELF hash tables, just has a custom tag.
            /// </summary>
            DT_SCE_HASH =	0x61000025,

            /// <summary>
            /// Offset of the global offset table.
            /// </summary>
            DT_SCE_PLTGOT =	0x61000027,

            /// <summary>
            /// Offset of the table containing jump slots.
            /// </summary>
            DT_SCE_JMPREL =	0x61000029,

            /// <summary>
            /// The type of relocations in the relocation table. 
            /// This should be set to DT_RELA.
            /// </summary>
            DT_SCE_PLTREL =	0x6100002B,

            /// <summary>
            /// Size of the global offset table.
            /// </summary>
            DT_SCE_PLTRELSZ =	0x6100002D,

            /// <summary>
            /// Offset of the relocation table. 
            /// </summary>
            DT_SCE_RELA =	0x6100002F,

            /// <summary>
            /// Size of the relocation table.
            /// </summary>
            DT_SCE_RELASZ =	0x61000031,

            /// <summary>
            /// The size of relocation table entries. This will always be 0x18.
            /// </summary>
            DT_SCE_RELAENT =	0x61000033,

            /// <summary>
            /// Offset of the string table. 
            /// </summary>
            DT_SCE_STRTAB =	0x61000035,

            /// <summary>
            /// Size of the string table.
            /// </summary>
            DT_SCE_STRSZ =	0x61000037,

            /// <summary>
            /// Offset of the symbol table.
            /// </summary>
            DT_SCE_SYMTAB =	0x61000039,

            /// <summary>
            /// The size of symbol table entries. This will always be 0x18.
            /// </summary>
            DT_SCE_SYMENT =	0x6100003B,

            /// <summary>
            /// Size of the hash table.
            /// </summary>
            DT_SCE_HASHSZ =	0x6100003D,

            /// <summary>
            /// Size of the symbol table.
            /// </summary>
            DT_SCE_SYMTABSZ =	0x6100003F
        }
        public ElfParser(string p_ElfFile)
        {
            Elf = ELFReader.Load(p_ElfFile);

            if (!IsValid())
                return;
            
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

        private void Parse()
        {
            if (Elf is null)
                return;
            
            
            var s_ProcParam = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)PT.PT_SCE_PROCPARAM);
            //var s_ProcParamData = s_ProcParam.GetFileContents();

            var s_ModuleParam = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)PT.PT_SCE_MODULE_PARAM );
            var s_ProcParamData = s_ModuleParam.GetFileContents();
            var s_Relro = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)PT.PT_SCE_RELRO);
            var s_Dynamic = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == SegmentType.Dynamic);
            if (s_Dynamic is null)
                return;
            var s_Dynlib = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)PT.PT_SCE_DYNLIBDATA);
            
            
        }
    }
}