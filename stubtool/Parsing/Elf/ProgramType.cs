namespace stubtool.Parsing.Elf
{
    enum ProgramType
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
}