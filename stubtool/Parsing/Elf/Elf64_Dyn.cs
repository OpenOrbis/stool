namespace stubtool.Parsing.Elf
{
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
}
