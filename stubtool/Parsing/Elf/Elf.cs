using ELFSharp.ELF;
using ELFSharp.ELF.Sections;
using ELFSharp.ELF.Segments;
using stubtool.Parsing.Elf;

namespace stubtool.Parsing
{
    internal class ElfParser
    {
        /// <summary>
        /// Elf file
        /// </summary>
        public IELF? Elf { get; set; } = null;

        /// <summary>
        /// Path of elf file
        /// </summary>
        public string ElfPath { get; set; } = string.Empty;

        /// <summary>
        /// Reader for elf
        /// </summary>
        public BinaryReader Reader { get; protected set; }

        public List<string> StringTable { get; protected set; } = new List<string>();
        
        public string FileName {get; protected set;} = string.Empty;

        public byte[] Fingerprint { get; protected set; } = new byte[0x18];

        public string ModuleName { get; protected set; } = string.Empty;

        public List<Elf64_Sym> Symbols { get; protected set; } = new List<Elf64_Sym>();

        /// <summary>
        /// Exported Libraries
        /// </summary>
        public List<SceExportLibrary> ExportLibraries { get; protected set; } = new List<SceExportLibrary>();
        
        /// <summary>
        /// Imported libraries
        /// </summary>
        public List<SceImportLibrary> ImportLibraries { get; protected set; } = new List<SceImportLibrary>();

#region Constants
        public const ushort c_ET_SCE_EXEC_ASLR = 0xFE10;
        public const ushort c_ET_SCE_DYNAMIC = 0xFE18;
        public const ushort c_ET_SCE_EXEC = 0xFE00;
        public const string c_EncodeSet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+-";
#endregion

        protected byte[] m_StringTableData;
        protected byte[] m_DynlibData;
        protected byte[] m_SymTableData;

        protected Dictionary<string, string> m_KnownNids = new Dictionary<string, string>();

        public struct DynlibIndex
        {
            public int Id;
            public int MajorVersion;
            public int MinorVersion;
            public int Offset;
        }

        protected List<DynlibIndex> DynlibImportLibraries = new List<DynlibIndex>();
        protected List<DynlibIndex> DynlibImportLibraryAttributes = new List<DynlibIndex>();
        protected List<DynlibIndex> DynlibNeededModules = new List<DynlibIndex>();
        protected List<DynlibIndex> DynlibExportLibraries = new List<DynlibIndex>();
        protected List<DynlibIndex> DynlibModuleAttributes = new List<DynlibIndex>();
        protected List<DynlibIndex> DynlibFingerprint = new List<DynlibIndex>();
        protected List<DynlibIndex> DynlibFilename = new List<DynlibIndex>();
        protected List<DynlibIndex> DynlibModuleInfo = new List<DynlibIndex>();
        protected List<DynlibIndex> DynlibExportLibraryAttributes = new List<DynlibIndex>();
        protected List<DynlibIndex> DynlibStubModuleName = new List<DynlibIndex>();

        /// <summary>
        /// Parser for orbis elfs, this wraps some additional functionality over the regular elf parser
        /// </summary>
        /// <param name="p_ElfPath">File path of the elf or prx in decrypted format</param>
        /// <param name="p_NidMapPath">File path of the nid map</param>
        public ElfParser(string p_ElfPath, string p_NidMapPath = "")
        {
            ElfPath = p_ElfPath;

            // Attempt to read the nid map
            if (!ParseNidMap(p_NidMapPath))
                Console.WriteLine("WARN: Proceeding without library map.");

            // Read the elf
            Elf = ELFReader.Load(p_ElfPath);

            // Check to see if the elf is valid
            if (!IsValid())
                return;

            // Open up a new binary reader to the raw elf path
            Reader = new BinaryReader(new FileStream(p_ElfPath, FileMode.Open, FileAccess.Read));

            // Parse the elf
            Parse();
        }

        /// <summary>
        /// Check to see if this a valid orbis elf or library
        /// </summary>
        /// <returns></returns>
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

        /// <summary>
        /// This function will import a nid map which is a text file in the format of
        /// NID NAME
        /// one per line
        /// </summary>
        /// <param name="p_NidMapPath">The file path of the nid map</param>
        /// <returns>True on success, false otherwise</returns>
        private bool ParseNidMap(string p_NidMapPath)
        {
            // Check to make sure our path is valid
            if (string.IsNullOrWhiteSpace(p_NidMapPath))
                return false;

            // Check to see if the file exists
            if (!File.Exists(p_NidMapPath))
                return false;

            // Read all of the entries as single lines
            var s_AllEntries = File.ReadAllLines(p_NidMapPath);

            // Iterate all of the lines we have read
            foreach (var s_Entry in s_AllEntries)
            {
                // Split the entires
                var s_Parts = s_Entry.Split(' ');

                // Validate that we have enough parts
                if (s_Parts.Length < 2)
                    continue;

                // Add to our list of known nids, <nid>, <name>
                m_KnownNids.Add(s_Parts[0], s_Parts[1]);
            }

            return true;
        }

        private DynlibIndex ParseValue(ulong p_ValuePtr)
        {
            return new DynlibIndex
            {
                Id = (int)(p_ValuePtr >> 48),
                MinorVersion = (int)((p_ValuePtr >> 40) & 0xF),
                MajorVersion = (int)((p_ValuePtr >> 32) & 0xF),
                Offset = (int)(p_ValuePtr & 0xFFF)
            };
        }

        /// <summary>
        /// Parses the dynamic segment for all required information
        /// </summary>
        /// <param name="p_Dynamic">Dynamic segment</param>
        private void ParseDynamic(ISegment p_Dynamic)
        {
            ulong s_StringTableOffset = 0;
            ulong s_StringTableSize = 0;

            ulong s_SymTableOffset = 0;
            ulong s_SymTableSize = 0;

            var s_Hash = (ulong)0;
            var s_HashTableSize = (ulong)0;
            var s_Got = (ulong)0;

            // This is the offset after the fingerprint (0x18)
            var s_DynlibDataStart = (long)0;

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
                        case DynamicType.DT_SCE_FINGERPRINT:
                            DynlibFingerprint.Add(ParseValue(l_Dyn.ValPtr));
                            break;
                        case DynamicType.DT_SCE_FILENAME:
                            DynlibFilename.Add(ParseValue(l_Dyn.ValPtr));
                            break;
                        case DynamicType.DT_SCE_MODULE_INFO:
                            DynlibModuleInfo.Add(ParseValue(l_Dyn.ValPtr));
                            break;
                        case DynamicType.DT_SCE_NEEDED_MODULE:
                            DynlibNeededModules.Add(ParseValue(l_Dyn.ValPtr));
                            break;
                        case DynamicType.DT_SCE_MODULE_ATTR:
                            DynlibModuleAttributes.Add(ParseValue(l_Dyn.ValPtr));
                            break;
                        case DynamicType.DT_SCE_EXPORT_LIB:
                            DynlibExportLibraries.Add(ParseValue(l_Dyn.ValPtr));
                            break;
                        case DynamicType.DT_SCE_IMPORT_LIB:
                            DynlibImportLibraries.Add(ParseValue(l_Dyn.ValPtr));
                            break;
                        case DynamicType.DT_SCE_EXPORT_LIB_ATTR:
                            DynlibExportLibraryAttributes.Add(ParseValue(l_Dyn.ValPtr));
                            break;
                        case DynamicType.DT_SCE_IMPORT_LIB_ATTR:
                            DynlibImportLibraryAttributes.Add(ParseValue(l_Dyn.ValPtr));
                            break;
                        case DynamicType.DT_SCE_STUB_MODULE_NAME:
                            DynlibStubModuleName.Add(ParseValue(l_Dyn.ValPtr));
                            break;
                        case DynamicType.DT_SCE_STUB_MODULE_VER:
                            break;
                        case DynamicType.DT_SCE_HASH:
                            s_Hash = l_Dyn.ValPtr;
                            break;
                        case DynamicType.DT_SCE_HASHSZ:
                            s_HashTableSize = l_Dyn.ValPtr;
                            break;
                        case DynamicType.DT_SCE_PLTGOT:
                            s_Got = l_Dyn.ValPtr;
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
                        default:
                            continue;
                    }
                } while (true);
            }

            // Open a new reader to dynlib data
            using var s_DynlibReader = new BinaryReader(new MemoryStream(m_DynlibData));

            // Validate that we have any fingerprint data
            if (DynlibFingerprint.Count > 0)
            {
                // Get the offset in dynlib data
                var s_FingerprintOffset = DynlibFingerprint.First().Offset;

                // Bounds check the fingerprint offset
                if (s_FingerprintOffset >= m_DynlibData.Length)
                    throw new Exception("fingerprint offset is out of bounds.");
                
                // Go to the offset of the fingerprint
                s_DynlibReader.Seek(s_FingerprintOffset, SeekOrigin.Begin);

                // Read the fingerprint out
                Fingerprint = s_DynlibReader.ReadBytes(0x18);

                s_DynlibDataStart = s_DynlibReader.BaseStream.Position;
            }
            
            // Validate that we have any filename data
            if (DynlibFilename.Count > 0)
            {
                // Get file name offset
                var s_FileNameOffset = DynlibFilename.First().Offset;
                
                // Bounds check
                if (s_FileNameOffset >= m_DynlibData.Length)
                    throw new Exception("filename offset is out of bounds.");
                
                // Seek to position
                s_DynlibReader.Seek(s_FileNameOffset + s_DynlibDataStart, SeekOrigin.Begin);

                // Read out the filename
                FileName = s_DynlibReader.ReadNullTerminatedString();
            }

            // Validate and parse exports
            foreach (var l_ExportLibrary in DynlibExportLibraries)
            {
                var s_Offset = l_ExportLibrary.Offset;

                if (s_Offset >= m_DynlibData.Length)
                    throw new Exception("export library offset is out of bounds.");
                
                // Seek to position
                s_DynlibReader.Seek(s_DynlibDataStart + s_Offset, SeekOrigin.Begin);

                // Read out the name
                var s_Name = s_DynlibReader.ReadNullTerminatedString();

                // Create a new representation
                var s_ExportLibrary = new SceExportLibrary
                {
                    Id = l_ExportLibrary.Id,
                    Minor = l_ExportLibrary.MinorVersion,
                    Major = l_ExportLibrary.MajorVersion,
                    Index = l_ExportLibrary.Offset,
                    Name = s_Name
                };

                ExportLibraries.Add(s_ExportLibrary);
            }

            foreach (var l_ExportLibraryAttribute in DynlibExportLibraryAttributes)
            {
                var s_Id = l_ExportLibraryAttribute.Id;

                var s_Value = l_ExportLibraryAttribute.Offset;

                var s_Found = ExportLibraries.FirstOrDefault(p_ExportLibrary => p_ExportLibrary.Id == s_Id);
                if (s_Found == null)
                    throw new Exception("could not find export library for this attribute.");
                
                s_Found.Attribute = (SceLibraryAttribute)s_Value;
            }

            foreach (var l_ImportLibrary in DynlibImportLibraries)
            {
                var s_Offset = l_ImportLibrary.Offset;

                if (s_Offset >= m_DynlibData.Length)
                    throw new Exception("export library offset is out of bounds.");
                
                // Seek to position
                s_DynlibReader.Seek(s_DynlibDataStart + s_Offset, SeekOrigin.Begin);

                // Read out the name
                var s_Name = s_DynlibReader.ReadNullTerminatedString();

                // Create a new representation
                var s_ImportLibrary = new SceImportLibrary
                {
                    Id = l_ImportLibrary.Id,
                    Minor = l_ImportLibrary.MinorVersion,
                    Major = l_ImportLibrary.MajorVersion,
                    Index = l_ImportLibrary.Offset,
                    Name = s_Name
                };

                ImportLibraries.Add(s_ImportLibrary);
            }

            foreach (var l_ImportLibraryAttribute in DynlibImportLibraryAttributes)
            {
                var s_Id = l_ImportLibraryAttribute.Id;

                var s_Value = l_ImportLibraryAttribute.Offset;

                var s_Found = ImportLibraries.FirstOrDefault(p_ExportLibrary => p_ExportLibrary.Id == s_Id);
                if (s_Found == null)
                    throw new Exception("could not find export library for this attribute.");
                
                s_Found.Attribute = (SceLibraryAttribute)s_Value;
            }

            foreach (var l_ModuleInfo in DynlibModuleInfo)
            {
                var s_Offset = l_ModuleInfo.Offset;

                if (s_Offset >= m_DynlibData.Length)
                    throw new Exception("export library offset is out of bounds.");
                
                // Seek to position
                s_DynlibReader.Seek(s_DynlibDataStart + s_Offset, SeekOrigin.Begin);

                // Read out the name
                var s_Name = s_DynlibReader.ReadNullTerminatedString();

                ModuleName = s_Name;
            }

            foreach (var l_NeededModule in DynlibNeededModules)
            {
                var s_Id = l_NeededModule.Id;
                var s_Offset = l_NeededModule.Offset;

                if (s_Offset >= m_DynlibData.Length)
                    throw new Exception("export library offset is out of bounds.");
                
                // Seek to position
                s_DynlibReader.Seek(s_DynlibDataStart + s_Offset, SeekOrigin.Begin);

                // Read out the name
                var s_Name = s_DynlibReader.ReadNullTerminatedString();

                var s_Import = ImportLibraries.FirstOrDefault(p_ImportLibrary => p_ImportLibrary.Name == s_Name);
                if (s_Import == null)
                    throw new Exception("could not find needed import.");
                
                s_Import.Needed = true;
            }


            // Parse out the string table
            if (s_StringTableOffset != 0 && s_StringTableSize != 0)
            {
                s_DynlibReader.Seek((long)s_StringTableOffset, SeekOrigin.Begin);

                m_StringTableData = s_DynlibReader.ReadBytes((int)s_StringTableSize);
            }

            using var s_StringTableReader = new BinaryReader(new MemoryStream(m_StringTableData));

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

                        s_StringTableReader.Seek(l_Symbol.NidIndex, SeekOrigin.Begin);
                        l_Symbol.NidString = s_StringTableReader.ReadNullTerminatedString();
                        l_Symbol.NameString = GetNameFromNid(l_Symbol.NidString);
                        

                        Symbols.Add(l_Symbol);
                    }
                }
            }

            
        }

        private string GetNameFromNid(string p_Nid)
        {
            var s_Index = p_Nid.IndexOf('#');
            if (s_Index != -1)
                p_Nid = p_Nid.Substring(0, s_Index);

            if (!m_KnownNids.TryGetValue(p_Nid, out string? s_Name))
                return string.Empty;

            return s_Name ?? string.Empty;
        }

        private void ParseDynlib(ISegment p_Segment)
        {
            m_DynlibData = p_Segment.GetFileContents();
        }

        private void Parse()
        {
            if (Elf is null)
                return;


            // Hold our param data
            byte[] s_ParamData;

            // Attempt to get the sceprocparam
            ISegment? s_Params = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)ProgramType.PT_SCE_PROCPARAM);

            // If this isn't a proc, but a prx try and get the module params
            if (s_Params == null)
                s_Params = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)ProgramType.PT_SCE_MODULE_PARAM);

            // Check to see if we have *any* params
            if (s_Params == null)
            {
                Console.WriteLine("Could not find proc or module params.");
                return;
            }

            // Get the data of the params
            s_ParamData = s_Params.GetFileContents();

            // Get the read only relocations
            var s_Relro = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)ProgramType.PT_SCE_RELRO);

            // Get the dynamic segment
            var s_Dynamic = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == SegmentType.Dynamic);
            if (s_Dynamic is null)
                return;

            // Get the dynlib segment
            var s_Dynlib = Elf.Segments.FirstOrDefault(p_Segment => p_Segment.Type == (SegmentType)ProgramType.PT_SCE_DYNLIBDATA);
            if (s_Dynlib is null)
                return;

            // TODO: This should probably be done in reverse order.
            // Reason being, looking at SocraticBliss loader
            // It seems to parse out the dynamic, and... welll...

            /*
             *         elif self.TAG in [Dynamic.DT_SCE_NEEDED_MODULE, Dynamic.DT_SCE_IMPORT_LIB,
                          Dynamic.DT_SCE_IMPORT_LIB_ATTR, Dynamic.DT_SCE_EXPORT_LIB,
                          Dynamic.DT_SCE_EXPORT_LIB_ATTR, Dynamic.DT_SCE_MODULE_INFO,
                          Dynamic.DT_SCE_MODULE_ATTR, Dynamic.DT_SCE_FINGERPRINT,
                          Dynamic.DT_SCE_ORIGINAL_FILENAME]:
            self.ID             = self.VALUE >> 48
            self.VERSION_MINOR  = (self.VALUE >> 40) & 0xF
            self.VERSION_MAJOR  = (self.VALUE >> 32) & 0xF
            self.INDEX          = self.VALUE & 0xFFF

            if self.TAG in [Dynamic.DT_SCE_NEEDED_MODULE, Dynamic.DT_SCE_MODULE_INFO]:
                modules[self.INDEX] = 0
                return '%s | MID:%#x Version:%i.%i | %#x' % \
                       (self.tag(), self.ID, self.VERSION_MAJOR, self.VERSION_MINOR, self.INDEX)
            elif self.TAG in [Dynamic.DT_SCE_IMPORT_LIB, Dynamic.DT_SCE_EXPORT_LIB]:
                libraries[self.INDEX] = self.ID
                return '%s | LID:%#x Version:%i | %#x' % \
                       (self.tag(), self.ID, self.VERSION_MAJOR, self.INDEX)
            elif self.TAG == Dynamic.DT_SCE_MODULE_ATTR:
                return '%s | %s' % (self.tag(), self.mod_attribute())
            elif self.TAG in [Dynamic.DT_SCE_IMPORT_LIB_ATTR, Dynamic.DT_SCE_EXPORT_LIB_ATTR]:
                return '%s | LID:%#x Attributes:%s' % \
                       (self.tag(), self.ID, self.lib_attribute())
            elif self.TAG == Dynamic.DT_SCE_FINGERPRINT:
                Dynamic.FINGERPRINT = self.VALUE
            elif self.TAG == Dynamic.DT_SCE_ORIGINAL_FILENAME:
                stubs[self.INDEX] = 0

            */
            // Parse all of the dynlib
            ParseDynlib(s_Dynlib);

            // Parse the dynamics
            ParseDynamic(s_Dynamic);

            






        }
    }
}