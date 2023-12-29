namespace stubtool.Parsing.Elf
{
        /// <summary>
        /// Dynamic header types
        /// </summary>
        enum DynamicType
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
}