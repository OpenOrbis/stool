using CommandLine;
using stubtool.Parsing;
using stubtool.Stubs;
using System.Text.Json;
using static System.Runtime.InteropServices.JavaScript.JSType;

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
        /// Output json file
        /// </summary>
        [Option('o', "output", Required = true, HelpText = "Output json file path")]
        public string OutputDirectory { get; set; } = string.Empty;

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
            ".prx",
            ".decrypted"
        };

#if DEBUG
        public static void RunTests(ParseBinariesOptions p_Options)
        {
            var s_Contents = File.ReadAllText(p_Options.OutputDirectory);

            var s_Objects = JsonSerializer.Deserialize<SharedObjectModule[]>(s_Contents, Utils.SerializerOptions);

            var s_Output2 = JsonSerializer.Serialize<SharedObjectModule[]>(s_Objects, Utils.SerializerOptions);

            File.WriteAllText(p_Options.OutputDirectory + "2.json", s_Output2);
        }
#endif

        /// <summary>
        /// Entry point for the parse-binaries command
        /// </summary>
        /// <param name="p_Options">Parsed options</param>
        /// <returns>0 on success, error otherwise</returns>
        public static int Run(ParseBinariesOptions p_Options)
        {
            //RunTests(p_Options);
            //return 0;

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

            var s_FirmwareVersion = new System.Management.Automation.SemanticVersion(p_Options.Version);

            // Get all files in the directory
            var s_AllFilesList = Directory.GetFiles(p_Options.InputDirectory, "*.*", SearchOption.AllDirectories).ToList();

            // Get all files with specified extensions
            var s_FilesList = s_AllFilesList.Where(p_FilePath => c_Extensions.Contains(Path.GetExtension(p_FilePath), StringComparer.OrdinalIgnoreCase));

            var s_Parsers = new List<ElfParser>();

            // Iterate over all of the files
            foreach (var s_FilePath in s_FilesList)
            {
                // TODO: Remove when we want all binaries
                //if (!s_FilePath.Contains("libSceMarlin"))
                //    continue;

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

            // Hold all of our modules
            var s_Modules = new List<SharedObjectModule>();

            foreach (var s_Parser in s_Parsers)
            {
                // Create a new stool representation of SharedObjectModule
                var s_SharedObjectModule = new SharedObjectModule
                {
                    MinVersion = new System.Management.Automation.SemanticVersion(p_Options.Version),
                    MaxVersion = new System.Management.Automation.SemanticVersion(p_Options.Version),
                    Name = s_Parser.ModuleName,
                    FileName = Path.GetFileNameWithoutExtension(s_Parser.FileName) ?? s_Parser.ModuleName
                };

                // Iterate over all of the symbols
                foreach (var s_Symbol in s_Parser.Symbols)
                {
                    Console.WriteLine(s_Symbol.NameString);
                    if (s_Symbol.SymType == Parsing.Elf.SymbolType.STT_NOTYPE ||
                        s_Symbol.SymType == Parsing.Elf.SymbolType.STT_SECTION ||
                        s_Symbol.SymType == (Parsing.Elf.SymbolType)0xB /* module_start */)
                        continue;

                    // Get the exported module
                    var s_ExportedModule = s_Parser.ExportLibraries.FirstOrDefault(p_ExportLibrary => p_ExportLibrary.Id == s_Symbol.LibraryId);
                    
                    // Validate the exported module
                    if (s_ExportedModule is null)
                    {
                        // Check to see if this symbol came from an import library
                        var s_ImportLibrary = s_Parser.ImportLibraries.FirstOrDefault(p_ImportLibrary => p_ImportLibrary.Id == s_Symbol.LibraryId);
                        if (s_ImportLibrary is null)
                        {
                            // ngl, I don't think this should happen, but we will echo out a error just in case
                            if (!p_Options.Quiet)
                                Console.WriteLine($"ERROR: was not able to find symbol (nid: {s_Symbol.NidString}, name: {s_Symbol.NameString}) export library ({s_Parser.FileName}).");
                        }
                        continue;
                    }

                    // See if this library has already been added
                    var s_SharedObjectLibrary = s_SharedObjectModule.Libraries.FirstOrDefault(p_Library => p_Library.Name == s_ExportedModule.Name);
                    if (s_SharedObjectLibrary is null)
                    {
                        // If not create a new library
                        s_SharedObjectLibrary = new SharedObjectLibrary
                        {
                            Exported = true,
                            SemVer = s_FirmwareVersion,
                            Name = s_ExportedModule.Name,
                            Brief = $"{s_ExportedModule.Name} v {s_FirmwareVersion} on {DateTime.Now}",
                        };

                        // Add the library to our list
                        s_SharedObjectModule.Libraries.Add(s_SharedObjectLibrary);
                    }

                    // Depending on the symbol type we will create function or data
                    switch (s_Symbol.SymType)
                    {
                        // Handle functions
                        case Parsing.Elf.SymbolType.STT_FUNC:
                            s_SharedObjectLibrary.Symbols.Add(new SharedObjectSymbolFunction
                            {
                                EncodedId = s_Symbol.NidString,
                                MinVer = s_FirmwareVersion,
                                MaxVer = s_FirmwareVersion,
                                Name = (string.IsNullOrWhiteSpace(s_Symbol.NameString) ? $"oofunc_{s_ExportedModule.Name}_{Utils.StringToHex(s_Symbol.NidString)}" : s_Symbol.NameString),
                                ReturnValueType = "void",
                                SymbolType = SharedObjectSymbolType.Function,
                            });
                            break;

                        // Handle data
                        case Parsing.Elf.SymbolType.STT_OBJECT:
                            // TODO: See if we can get the symbol size here
                            s_SharedObjectLibrary.Symbols.Add(new SharedObjectSymbolData
                            {
                                EncodedId = s_Symbol.NidString,
                                MinVer = s_FirmwareVersion,
                                MaxVer = s_FirmwareVersion,
                                Name = (string.IsNullOrWhiteSpace(s_Symbol.NameString) ? $"oofunc_{s_ExportedModule.Name}_{Utils.StringToHex(s_Symbol.NidString)}" : s_Symbol.NameString),
                                SymbolType = SharedObjectSymbolType.Data,
                                ValueType = "char",
                                Description = (s_Symbol.Size != 0 ? $"Size: {s_Symbol.Size}" : string.Empty)
                            });
                            break;
                        case Parsing.Elf.SymbolType.STT_TLS:
                            // TODO: idk wtf to do with this shit lmao
                            s_SharedObjectLibrary.Symbols.Add(new SharedObjectSymbolTls
                            {
                                EncodedId = s_Symbol.NidString,
                                MinVer = s_FirmwareVersion,
                                MaxVer = s_FirmwareVersion,
                                Name = (string.IsNullOrWhiteSpace(s_Symbol.NameString) ? $"oofunc_{s_ExportedModule.Name}_{Utils.StringToHex(s_Symbol.NidString)}" : s_Symbol.NameString),
                                SymbolType = SharedObjectSymbolType.Tls,
                                Description = (s_Symbol.Size != 0 ? $"Size: {s_Symbol.Size}" : string.Empty)
                            });
                            break;
                        default:
                            throw new NotImplementedException("some other kind of type found.");
                    }
                }

                s_Modules.Add(s_SharedObjectModule);
            }

            var s_SerializedObjects = JsonSerializer.Serialize<SharedObjectModule[]>(s_Modules.ToArray(), Utils.SerializerOptions);

            File.WriteAllText(p_Options.OutputDirectory, s_SerializedObjects);

            return 0;
        }
    }
}