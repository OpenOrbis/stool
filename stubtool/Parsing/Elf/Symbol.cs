namespace stubtool.Parsing.Elf
{
    internal class Symbol
    {
        public string Name { get; set; }
        public dynamic Bind { get; set; }
        public dynamic Type { get; set; }
    }
}