using CommandLine;
using stubtool.Parsing;

namespace stubtool.CLI
{
    [Verb("parse-binaries", HelpText = "Parses binaries to generate.")]
    internal class ParseBinariesOptions : CommonOptions
    {
        [Option('i', "input", Required = true, HelpText = "Input directory where all binaries are")]
        public string InputDirectory { get; set; } = string.Empty;

        [Option('l', "libraryNames", HelpText = "CSV between nid and name (ex: aerosoul.csv)")]
        public string LibraryNamesCsv { get; set; } = string.Empty;
    }

    internal static class ParseBinariesCLI
    {
        public static List<string> c_Extensions = new List<string>()
        {
            ".sdll",
            ".dll",
            ".sprx",
            ".prx"
        };

        public static int Run(ParseBinariesOptions p_Options)
        {
            
            var s_AllFilesList = Directory.GetFiles(p_Options.InputDirectory, "*.*", SearchOption.AllDirectories).ToList();
            var s_FilesList = s_AllFilesList.Where(p_FilePath => p_FilePath.ToLower().EndsWith(".sdll") || p_FilePath.ToLower().EndsWith(".dll") || p_FilePath.ToLower().EndsWith(".sprx") || p_FilePath.ToLower().EndsWith(".prx"));

            var s_Parser = new ElfParser(s_FilesList.First(p_FilePath => p_FilePath.Contains("libSceBgft")), p_Options.LibraryNamesCsv);
            return 0;
        }
    }
}