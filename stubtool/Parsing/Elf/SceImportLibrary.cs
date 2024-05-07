using stubtool.Parsing.Elf;

namespace stubtool.Parsing
{
    internal class SceImportLibrary
    {
        public int Id {get;set;}
        public int Major {get;set;}
        public int Minor {get;set;}
        public int Index {get;set;}
        public string Name {get;set;} = string.Empty;
        public SceLibraryAttribute Attribute {get;set;} = SceLibraryAttribute.None;
        public bool Needed {get;set;} = false;
    }
}