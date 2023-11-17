using CommandLine;
using stubtool.Parsing.LibDoc;
using stubtool.Stubs;
using System.Management.Automation;
using System.Text.Json;

namespace stubtool.CLI
{
    /// <summary>
    /// These are the options that can be used to parse ps4libdoc
    /// </summary>
    [Verb("parse-json", HelpText = "Parses ps4libdoc documentation")]

    internal class ParseJsonOptions : CommonOptions
    {
        /// <summary>
        /// Input folder directory to parse .json files from
        /// </summary>
        [Option('i', "input", Required = true, HelpText = "Input directory to parse ps4libdoc .json files from")]
        public string Input { get; set; } = string.Empty;

        /// <summary>
        /// The semver version number (ex: 9.00, 5.05, 1.76)
        /// </summary>

        [Option('v', "version", HelpText = "Firmware version in semver format (ex: 9.00)", Default = "0.00")]
        public string Version { get; set; } = string.Empty;
    }

    /// <summary>
    /// The class that holds functionality for parsing a single ps4libdoc firmware set
    /// </summary>
    internal static class ParseJsonCLI
    {
        /// <summary>
        /// This function runs the implementation for parse-json
        /// </summary>
        /// <param name="p_Options">User configurable options</param>
        /// <returns>0 on success, negative number on error</returns>
        public static int Run(ParseJsonOptions p_Options)
        {
            // Validate that we have a input path
            if (string.IsNullOrWhiteSpace(p_Options.Input))
            {
                Console.WriteLine("Invalid input directory specified, it cannot be empty.");
                return -1;
            }

            // Validate that input path exists
            if (!Directory.Exists(p_Options.Input))
            {
                Console.WriteLine($"Input path '{p_Options.Input}' does not exist.");
                return -2;
            }

            // Validate the semver format
            if (!Utils.IsValidVersionFormat(p_Options.Version))
            {
                Console.WriteLine($"Version '{p_Options.Version}' is not a valid version format.");
                return -3;
            }

            // Try and parse the version information that is provided
            if (!SemanticVersion.TryParse(p_Options.Version, out var s_FirmwareVersion))
            {
                Console.WriteLine($"Could not parse '{p_Options.Version}' as a valid semver.");
                return -4;
            }

            // Search the directory for all .json files
            var s_JsonFilesList = Directory.GetFiles(p_Options.Input, "*.json", SearchOption.AllDirectories);

            // Some verbose logging on how many json files we have discovered
            if (!p_Options.Quiet)
                Console.WriteLine($"Discovered {s_JsonFilesList.Length} json files.");

            // Hold our updated intermediate format
            var s_SharedObjects = new List<SharedObject>();

            // Iterate through all of the ps4libdoc json files
            foreach (var l_JsonPath in s_JsonFilesList)
            {
                // Read all of the file contents of the json file
                var l_JsonContents = File.ReadAllText(l_JsonPath);

                // Deserialize the json into the classes
                var l_LibDoc = JsonSerializer.Deserialize<Doc>(l_JsonContents);

                // If there was an parsing error, or invalid json skip generation
                if (l_LibDoc == null)
                {
                    Console.WriteLine($"Could not parse '{l_JsonPath}' is it a valid ps4libdoc file or format?");
                    continue;
                }

                // Parse all of the ps4libdoc and convert to our intermediate format

                // Extra verbose output
                if (!p_Options.Quiet)
                {
                    Console.WriteLine("Shared Object Names:");
                    foreach (var l_ObjectName in l_LibDoc.SharedObjectNames)
                        Console.WriteLine($"\t{l_ObjectName}");
                }

                // Create a new shared object representation
                var l_SharedObject = new SharedObject
                {
                    SharedObjectNames = l_LibDoc.SharedObjectNames,
                    Name = Path.GetFileNameWithoutExtension(l_JsonPath),
                };

                // Iterate through each of the modules
                foreach (var l_Module in l_LibDoc.Modules)
                {
                    // Extra verbose output displaying the module and libraries
                    if (!p_Options.Quiet)
                    {
                        Console.WriteLine($"Module: {l_Module.Name} ({l_Module.Major}.{l_Module.Minor})");
                        Console.WriteLine("Libraries:");
                    }

                    // Create a new module to hold all of our libraries
                    var l_SharedObjectModule = new SharedObjectModule
                    {
                        Name = l_Module.Name,
                        // TODO: Determine if this is actually useful information
                        // or should we fill this in with the parse firmware information
                        // Version = s_FirmwareVersion
                        Version = new SemanticVersion(l_Module.Major, l_Module.Minor)
                    };

                    // Iterate each of the libraries
                    foreach (var l_Library in l_Module.Libraries)
                    {
                        // Extra verbose output displaying all symbols
                        if (!p_Options.Quiet)
                        {
                            Console.WriteLine($"{l_Library.Name} ({l_Library.Version}) {(l_Library.Exported ? "EXPORT" : "IMPORT")}");
                            Console.WriteLine("Symbols:");
                        }

                        // Create a new shared object library
                        var l_SharedObjectLibrary = new SharedObjectLibrary
                        {
                            Name = l_Library.Name,
                            Exported = l_Library.Exported,
                            // TODO: Determine if this has any valid information, or if we should
                            // use the firmawre version instead
                            // SemVer = s_FirmwareVersion,
                            SemVer = new SemanticVersion(l_Library.Version),
                        };

                        // Iterate each of the symbols
                        foreach (var l_Symbol in l_Library.Symbols)
                        {
                            // Extra verbose output displaying the symbol name and nid
                            if (!p_Options.Quiet)
                                Console.WriteLine($"{l_Symbol.Name} : {l_Symbol.NID}");

                            // TODO: Connect to ghidra/ida and figure out what address this is in or not
                            // For the above TODO, we will add a different command for "add additional information" step
                            // To not bloat this specific function

                            var s_SymbolName = (string.IsNullOrWhiteSpace(l_Symbol.Name) ? $"unknown_{l_Symbol.HexId}" : l_Symbol.Name);

                            // Create a new unknown symbol, this can be updated in the future with more information
                            var l_SharedObjectSymbol = new SharedObjectSymbol
                            {
                                Name = s_SymbolName,
                                EncodedId = l_Symbol.NID,
                                Id = l_Symbol.Id,
                                MinVer = s_FirmwareVersion,
                                SymbolType = SharedObjectSymbolType.Unknown,
                            };

                            // Add this symbol to this library
                            l_SharedObjectLibrary.Symbols.Add(l_SharedObjectSymbol);
                        }

                        // Add this library to our module library
                        l_SharedObjectModule.Libraries.Add(l_SharedObjectLibrary);
                    }

                    // Add this module to our shared object
                    l_SharedObject.Modules.Add(l_SharedObjectModule);
                }

                // Add this shared object to our list
                s_SharedObjects.Add(l_SharedObject);
            }

            if (!p_Options.Quiet)
                Console.WriteLine("Finished parsing all json, starting serialization.");

            // Write out all of our updated json documents
            var s_OutputJsonData = JsonSerializer.Serialize(s_SharedObjects, 
                new JsonSerializerOptions 
                {  
                    WriteIndented = true,
                }
            );

            // Create our output file location
            var s_OutputFilePath = $"orbis-{s_FirmwareVersion}.json";

            // Write all of the data
            File.WriteAllText(s_OutputFilePath, s_OutputJsonData);

            if (!p_Options.Quiet)
                Console.WriteLine($"Finished, file written to {s_OutputFilePath}!");
            return 0;
        }
    }
}
