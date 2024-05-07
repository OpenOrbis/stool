using ELFSharp.ELF;
using ELFSharp.ELF.Sections;
using ELFSharp.ELF.Segments;
using stubtool.Parsing.Elf;

namespace stubtool.Parsing
{
    internal class ElfParser
    {
        public IELF? Elf { get; set; } = null;

        public string ElfPath { get; set; } = string.Empty;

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

            //ulong s_FileNameOffset = 0;

            //ulong s_ProjectNameOffset = 0;

            // id, (minor, major, index (offset in the dynlib data after fingerprint))
            var s_ImportLibraries = new Dictionary<int, (int, int, int)>();
            var s_ImportLibraryAttributes = new Dictionary<int, (int, int, int)>();
            var s_NeededModules = new Dictionary<int, (int, int, int)>();
            var s_ExportLibraries = new Dictionary<int, (int, int, int)>();
            var s_ModuleAttributes = new Dictionary<int, (int, int, int)>();
            var s_Fingerprint = new Dictionary<int, (int, int, int)>();
            var s_FileName = new Dictionary<int, (int, int, int)>();
            var s_ModuleInfo = new Dictionary<int, (int, int, int)>();
            var s_ExportLibraryAttributes = new Dictionary<int, (int, int,int)>();
            var s_StubModuleName = new Dictionary<int, (int, int,int)>();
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
                            s_Fingerprint.Add(
                                (int)(l_Dyn.ValPtr >> 48), 
                                (
                                    (int)((l_Dyn.ValPtr >> 40) & 0xF),
                                    (int)((l_Dyn.ValPtr >> 32) & 0xF), 
                                    (int)(l_Dyn.ValPtr & 0xFFF)
                                ));
                            break;
                        case DynamicType.DT_SCE_FILENAME:
                            // s_FileNameOffset = l_Dyn.ValPtr;
                            s_FileName.Add(
                                (int)(l_Dyn.ValPtr >> 48), 
                                (
                                    (int)((l_Dyn.ValPtr >> 40) & 0xF),
                                    (int)((l_Dyn.ValPtr >> 32) & 0xF), 
                                    (int)(l_Dyn.ValPtr & 0xFFF)
                                ));
                            break;
                        case DynamicType.DT_SCE_MODULE_INFO:
                            s_ModuleInfo.Add(
                                (int)(l_Dyn.ValPtr >> 48), 
                                (
                                    (int)((l_Dyn.ValPtr >> 40) & 0xF),
                                    (int)((l_Dyn.ValPtr >> 32) & 0xF), 
                                    (int)(l_Dyn.ValPtr & 0xFFF)
                                ));
                            break;
                        case DynamicType.DT_SCE_NEEDED_MODULE:
                            s_NeededModules.Add(
                                (int)(l_Dyn.ValPtr >> 48), 
                                (
                                    (int)((l_Dyn.ValPtr >> 40) & 0xF),
                                    (int)((l_Dyn.ValPtr >> 32) & 0xF), 
                                    (int)(l_Dyn.ValPtr & 0xFFF)
                                ));
                            break;
                        case DynamicType.DT_SCE_MODULE_ATTR:
                            s_ModuleAttributes.Add(
                                (int)(l_Dyn.ValPtr >> 48), 
                                (
                                    (int)((l_Dyn.ValPtr >> 40) & 0xF),
                                    (int)((l_Dyn.ValPtr >> 32) & 0xF), 
                                    (int)(l_Dyn.ValPtr & 0xFFF)
                                ));
                            break;
                        case DynamicType.DT_SCE_EXPORT_LIB:
                            s_ExportLibraries.Add(
                                (int)(l_Dyn.ValPtr >> 48), 
                                (
                                    (int)((l_Dyn.ValPtr >> 40) & 0xF),
                                    (int)((l_Dyn.ValPtr >> 32) & 0xF), 
                                    (int)(l_Dyn.ValPtr & 0xFFF)
                                ));
                            break;
                        case DynamicType.DT_SCE_IMPORT_LIB:
                            s_ImportLibraries.Add(
                                (int)(l_Dyn.ValPtr >> 48), 
                                (
                                    (int)((l_Dyn.ValPtr >> 40) & 0xF),
                                    (int)((l_Dyn.ValPtr >> 32) & 0xF), 
                                    (int)(l_Dyn.ValPtr & 0xFFF)
                                ));
                            break;
                        case DynamicType.DT_SCE_EXPORT_LIB_ATTR:
                            s_ExportLibraryAttributes.Add(
                                (int)(l_Dyn.ValPtr >> 48), 
                                (
                                    (int)((l_Dyn.ValPtr >> 40) & 0xF),
                                    (int)((l_Dyn.ValPtr >> 32) & 0xF), 
                                    (int)(l_Dyn.ValPtr & 0xFFF)
                                ));
                            break;
                        case DynamicType.DT_SCE_IMPORT_LIB_ATTR:
                            s_ImportLibraryAttributes.Add(
                                (int)(l_Dyn.ValPtr >> 48), 
                                (
                                    (int)((l_Dyn.ValPtr >> 40) & 0xF),
                                    (int)((l_Dyn.ValPtr >> 32) & 0xF), 
                                    (int)(l_Dyn.ValPtr & 0xFFF)
                                ));
                            break;
                        case DynamicType.DT_SCE_STUB_MODULE_NAME:
                            s_StubModuleName.Add(
                                (int)(l_Dyn.ValPtr >> 48), 
                                (
                                    (int)((l_Dyn.ValPtr >> 40) & 0xF),
                                    (int)((l_Dyn.ValPtr >> 32) & 0xF), 
                                    (int)(l_Dyn.ValPtr & 0xFFF)
                                ));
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

            //File.WriteAllBytes("dynlib_data.bin", m_DynlibData);
            //File.WriteAllBytes("string_table.bin", m_StringTableData);

            // Open a new reader to dynlib data
            using var s_DynlibReader = new BinaryReader(new MemoryStream(m_DynlibData));

            // Validate that we have any fingerprint data
            if (s_Fingerprint.Count > 0)
            {
                // Get the offset in dynlib data
                var s_FingerprintOffset = s_Fingerprint.Values.First().Item3;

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
            if (s_FileName.Count > 0)
            {
                // Get file name offset
                var s_FileNameOffset = s_FileName.Values.First().Item3;
                
                // Bounds check
                if (s_FileNameOffset >= m_DynlibData.Length)
                    throw new Exception("filename offset is out of bounds.");
                
                // Seek to position
                s_DynlibReader.Seek(s_FileNameOffset + s_DynlibDataStart, SeekOrigin.Begin);

                // Read out the filename
                FileName = s_DynlibReader.ReadNullTerminatedString();
            }

            // Validate and parse exports
            foreach (var l_ExportLibrary in s_ExportLibraries)
            {
                var s_Offset = l_ExportLibrary.Value.Item3;

                if (s_Offset >= m_DynlibData.Length)
                    throw new Exception("export library offset is out of bounds.");
                
                // Seek to position
                s_DynlibReader.Seek(s_DynlibDataStart + s_Offset, SeekOrigin.Begin);

                // Read out the name
                var s_Name = s_DynlibReader.ReadNullTerminatedString();

                // Create a new representation
                var s_ExportLibrary = new SceExportLibrary
                {
                    Id = l_ExportLibrary.Key,
                    Minor = l_ExportLibrary.Value.Item1,
                    Major = l_ExportLibrary.Value.Item2,
                    Index = l_ExportLibrary.Value.Item3,
                    Name = s_Name
                };

                ExportLibraries.Add(s_ExportLibrary);
            }

            foreach (var l_ExportLibraryAttribute in s_ExportLibraryAttributes)
            {
                var s_Id = l_ExportLibraryAttribute.Key;

                var s_Value = l_ExportLibraryAttribute.Value.Item3;

                var s_Found = ExportLibraries.FirstOrDefault(p_ExportLibrary => p_ExportLibrary.Id == s_Id);
                if (s_Found == null)
                    throw new Exception("could not find export library for this attribute.");
                
                s_Found.Attribute = (SceLibraryAttribute)s_Value;
            }

            foreach (var l_ImportLibrary in s_ImportLibraries)
            {
                var s_Offset = l_ImportLibrary.Value.Item3;

                if (s_Offset >= m_DynlibData.Length)
                    throw new Exception("export library offset is out of bounds.");
                
                // Seek to position
                s_DynlibReader.Seek(s_DynlibDataStart + s_Offset, SeekOrigin.Begin);

                // Read out the name
                var s_Name = s_DynlibReader.ReadNullTerminatedString();

                // Create a new representation
                var s_ImportLibrary = new SceImportLibrary
                {
                    Id = l_ImportLibrary.Key,
                    Minor = l_ImportLibrary.Value.Item1,
                    Major = l_ImportLibrary.Value.Item2,
                    Index = l_ImportLibrary.Value.Item3,
                    Name = s_Name
                };

                ImportLibraries.Add(s_ImportLibrary);
            }

            foreach (var l_ImportLibraryAttribute in s_ImportLibraryAttributes)
            {
                var s_Id = l_ImportLibraryAttribute.Key;

                var s_Value = l_ImportLibraryAttribute.Value.Item3;

                var s_Found = ImportLibraries.FirstOrDefault(p_ExportLibrary => p_ExportLibrary.Id == s_Id);
                if (s_Found == null)
                    throw new Exception("could not find export library for this attribute.");
                
                s_Found.Attribute = (SceLibraryAttribute)s_Value;
            }

            foreach (var l_ModuleInfo in s_ModuleInfo)
            {
                var s_Offset = l_ModuleInfo.Value.Item3;

                if (s_Offset >= m_DynlibData.Length)
                    throw new Exception("export library offset is out of bounds.");
                
                // Seek to position
                s_DynlibReader.Seek(s_DynlibDataStart + s_Offset, SeekOrigin.Begin);

                // Read out the name
                var s_Name = s_DynlibReader.ReadNullTerminatedString();

                ModuleName = s_Name;
            }

            foreach (var l_NeededModule in s_NeededModules)
            {
                var s_Id = l_NeededModule.Key;
                var s_Offset = l_NeededModule.Value.Item3;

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

                        s_StringTableReader.Seek(l_Symbol.Name, SeekOrigin.Begin);
                        l_Symbol.NameString = s_StringTableReader.ReadNullTerminatedString();

                        Symbols.Add(l_Symbol);
                    }
                }
            }

            
        }

        private void ParseDynlib(ISegment p_Segment)
        {
            m_DynlibData = p_Segment.GetFileContents();

            // Open a new reader to our dynlib data
            using var s_Reader = new BinaryReader(new MemoryStream(m_DynlibData));

            // Check to see if we have enough to read the fingerprint
            if (s_Reader.BaseStream.Length < 24)
            {
                Console.WriteLine("Could not read dynlib data, no fingerprint exists.");
                return;
            }

            // Read out the fingerprint
            var s_Fingerprint = s_Reader.ReadBytes(24);

            // Read the first null module entry
            s_Reader.ReadByte();

            var s_List = new List<string>();
            var s_List2 = new List<string>();
            for (; ; )
            {
                var s_Name = s_Reader.ReadNullTerminatedString();
                if (string.IsNullOrWhiteSpace(s_Name))
                    break;

                s_List.Add(s_Name);

                if (s_Name.Contains('#'))
                {
                    // Add for tracking later, TODO: Remove
                    s_List2.Add(s_Name);

                    // Split all of the parts of the name
                    var s_Parts = s_Name.Split('#', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

                    // Validate that we have at least 3 parts, the nid, module id, library id
                    if (s_Parts.Length < 3)
                    {
                        Console.WriteLine($"Could not parse {s_Name}.");
                        continue;
                    }

                    // Get the NID
                    var s_Nid = s_Parts[0];

                    // Attempt to get the matching name if it's already known
                    m_KnownNids.TryGetValue(s_Nid, out string? s_NidName);

                    // Get the module id
                    var s_ModuleId = c_EncodeSet.IndexOf(s_Parts[1]);

                    // Get the library id
                    var s_LibraryId = c_EncodeSet.IndexOf(s_Parts[2]);

                    // Hold our demangled name if known
                    var s_DemangledName = string.Empty;

                    if (!string.IsNullOrWhiteSpace(s_NidName))
                        s_DemangledName = CxxDemangler.CxxDemangler.Demangle(s_NidName);


                    Console.WriteLine($"Module: {s_ModuleId}, Library: {s_LibraryId}, Nid: {s_Nid}, Demangled: {s_DemangledName}");
                }
            }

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