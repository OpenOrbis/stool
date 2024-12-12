using CommandLine;
using stubtool.Parsing;

namespace stubtool.CLI
{
    /// <summary>
    /// Options for parsing binaries
    /// </summary>
    [Verb("parse-binaries", HelpText = "Parses binaries to generate.")]
    internal class ParseBinariesOptions : CommonOptions
    {
        /// <summary>
        /// The input directory to parse binaries
        /// </summary>
        [Option('i', "input", Required = true, HelpText = "Input directory where all binaries are")]
        public string InputDirectory { get; set; } = string.Empty;

        /// <summary>
        /// The semver version number (ex: 9.00, 5.05, 1.76)
        /// </summary>
        [Option('v', "version", Required = true, HelpText = "Firmware version in semver format (ex: 9.00)", Default = "0.00")]
        public string Version { get; set; } = string.Empty;

        /// <summary>
        /// Specified 
        /// </summary>
        [Option('l', "libraryNames", HelpText = "Map between nid and name, formatted <nid> <name> one per line (ex: aerolib.csv)")]
        public string LibraryNamesFile { get; set; } = string.Empty;
    }

    /// <summary>
    /// CLI interface for parse-binaries commands
    /// </summary>
    internal static class ParseBinariesCLI
    {
        // List of extensions to look for
        public static List<string> c_Extensions = new List<string>()
        {
            ".sdll",
            ".dll",
            ".sprx",
            ".prx"
        };

        /// <summary>
        /// Entry point for the parse-binaries command
        /// </summary>
        /// <param name="p_Options">Parsed options</param>
        /// <returns>0 on success, error otherwise</returns>
        public static int Run(ParseBinariesOptions p_Options)
        {
            // Validate that we have an input directory
            if (string.IsNullOrWhiteSpace(p_Options.InputDirectory))
            {
                Console.WriteLine("Invalid input directory.");
                return -1;
            }

            // Validate that the directory exists
            if (!Directory.Exists(p_Options.InputDirectory))
            {
                Console.WriteLine($"Input directory ({p_Options.InputDirectory}) does not exist.");
                return -2;
            }

            // Check that we have a valid library path value
            if (!string.IsNullOrWhiteSpace (p_Options.LibraryNamesFile))
            {
                // Check to make sure the csv exists
                if (!File.Exists(p_Options.LibraryNamesFile))
                {
                    Console.WriteLine($"Map file ({p_Options.LibraryNamesFile}) does not exist.");
                    return -3;
                }
            }

            // Get all files in the directory
            var s_AllFilesList = Directory.GetFiles(p_Options.InputDirectory, "*.*", SearchOption.AllDirectories).ToList();

            // Get all files with specified extensions
            var s_FilesList = s_AllFilesList.Where(p_FilePath => p_FilePath.ToLower().EndsWith(".sdll") || p_FilePath.ToLower().EndsWith(".dll") || p_FilePath.ToLower().EndsWith(".sprx") || p_FilePath.ToLower().EndsWith(".prx"));

            var s_Parsers = new List<ElfParser>();

            // Iterate over all of the files
            foreach (var s_FilePath in s_FilesList)
            {
                // TODO: Remove when we want all binaries
                if (!s_FilePath.Contains("libSceBgft"))
                    continue;

                // Create a new parser
                var s_Parser = new ElfParser(s_FilePath, p_Options.LibraryNamesFile);

                // Validate that this a valid orbis binary
                if (!s_Parser.IsValid())
                {
                    if (!p_Options.Quiet)
                        Console.WriteLine($"SKIPPING: Elf ({s_FilePath}) is not a valid orbis binary.");

                    continue;
                }

                if (!p_Options.Quiet)
                    Console.WriteLine($"Parsed ({s_Parser.FileName})");

                // Add the parsed elf
                s_Parsers.Add(s_Parser);
            }
            return 0;
        }
    }
}