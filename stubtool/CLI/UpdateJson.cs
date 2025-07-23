using CommandLine;
using stubtool.Stubs;
using System.Management.Automation;
using System.Text.Json;

namespace stubtool.CLI
{
    /// <summary>
    /// These are the options that can be used to combine multiple json files
    /// </summary>
    [Verb("update-json", HelpText = "Updates and combines multiple json files")]
    internal class UpdateJsonOptions : CommonOptions
    {
        /// <summary>
        /// Should stubtool prompt the user on conflicts
        /// 
        /// If set to false, then it is automatically overwritten with the combining files definitions (not reccomended)
        /// </summary>
        [Option('p', "prompt", HelpText = "Prompt for conflicts (types, names, description; minver, unknown always get overwritten)?", Default = true)]
        public bool Prompt { get; set; } = true;

        /// <summary>
        /// The original input file to merge with
        /// </summary>
        [Option('i', "input", HelpText = "The original input file", Required = true)]
        public string OriginalFile { get; set; } = string.Empty;

        /// <summary>
        /// The combining file to be merged
        /// </summary>
        [Option('c', "combine", HelpText = "The combining input file", Required = true)]
        public string CombiningFile { get; set; } = string.Empty;

        /// <summary>
        /// The new combined output file
        /// </summary>
        [Option('o', "output", HelpText = "The output file", Required = true)]
        public string OutputFile {  get; set; } = string.Empty;
    }

    /// <summary>
    /// This class holds the functionality for combining 2 stool json firmware lists
    /// </summary>
    internal static class UpdateJsonCLI
    {
        /// <summary>
        /// This function runs the implementation for update-json
        /// </summary>
        /// <param name="p_Options">User configurable options</param>
        /// <returns>0 on success, negative number otherwise</returns>
        /// <exception cref="NotImplementedException">This will be removed at some point</exception>
        public static int Run(UpdateJsonOptions p_Options)
        {
            // Validate that the input file exists
            if (!File.Exists(p_Options.OriginalFile))
            {
                Console.WriteLine($"Original file ({p_Options.OriginalFile}) does not exist.");
                return -1;
            }

            // Validate that the combining file exists
            if (!File.Exists(p_Options.CombiningFile))
            {
                Console.WriteLine($"Combining file ({p_Options.CombiningFile}) does not exist.");
                return -2;
            }

            // Check to see if the output file already exists
            if (File.Exists(p_Options.OutputFile))
            {
                // Give a warning to the user that the file will be overwritten
                if (!p_Options.Quiet)
                    Console.WriteLine($"WARN: Output file ({p_Options.OutputFile}) will be overwritten!");
            }

            // Read out the original json file
            var s_OriginalModuleContents = File.ReadAllText(p_Options.OriginalFile);

            // Deserialize the original module
            var s_OriginalModule = JsonSerializer.Deserialize<SharedObjectModule[]>(s_OriginalModuleContents, Utils.SerializerOptions);
            if (s_OriginalModule is null)
            {
                Console.WriteLine($"Could not deserialize ({p_Options.OriginalFile}) json.");
                return -1;
            }

            // Read out the incoming json file
            var s_IncomingModuleContents = File.ReadAllText(p_Options.CombiningFile);

            // Read the incoming module
            var s_IncomingModule = JsonSerializer.Deserialize<SharedObjectModule[]>(s_IncomingModuleContents, Utils.SerializerOptions);
            if ( s_IncomingModule is null)
            {
                Console.WriteLine($"Could not deserialized ({p_Options.CombiningFile})");
                return -2;
            }

            // Compare the modules
            if (!CompareModules(s_OriginalModule[0], s_IncomingModule[0], out SharedObjectModule? s_MergedModule, p_Options))
            {
                Console.WriteLine("Comparison canceled.");
                return -3;
            }

            // Write the merged result to output file
            var s_SerializedModule = JsonSerializer.Serialize(new SharedObjectModule[] { s_MergedModule! }, Utils.SerializerOptions);
            File.WriteAllText(p_Options.OutputFile, s_SerializedModule);

            if (!p_Options.Quiet)
            {
                Console.WriteLine($"Successfully merged {s_OriginalModule[0].Libraries.Count} original libraries with {s_IncomingModule[0].Libraries.Count} incoming libraries.");
                Console.WriteLine($"Result: {s_MergedModule!.Libraries.Count} libraries with version range {s_MergedModule.MinVersion} - {s_MergedModule.MaxVersion}");
                Console.WriteLine($"Output written to: {p_Options.OutputFile}");
            }

            return 0;
        }

        private static bool CompareModules(SharedObjectModule p_OriginalModule, SharedObjectModule p_IncomingModule, out SharedObjectModule? p_MergedModule, UpdateJsonOptions p_Options)
        {
            // update-json -i "C:\Users\godiwik\source\repos\stubtool\stubtool\bin\Debug\net8.0\system672.json" -c "C:\Users\godiwik\source\repos\stubtool\stubtool\bin\Debug\net8.0\system1100.json" -o "C:\Users\godiwik\source\repos\stubtool\stubtool\bin\Debug\net8.0\merged.json"
            // update-json -i "C:\Users\godiwik\source\repos\stubtool\stubtool\bin\Debug\net8.0\libraries-672.json" -c "C:\Users\godiwik\source\repos\stubtool\stubtool\bin\Debug\net8.0\libraries-672.json2.json" -o "C:\Users\godiwik\source\repos\stubtool\stubtool\bin\Debug\net8.0\merged.json"
            p_MergedModule = null;

            // Compare the module names to ensure that this was the same module
            if (p_OriginalModule.Name != p_IncomingModule.Name)
            {
                Console.WriteLine($"Source Module ({p_OriginalModule.Name}) != Incoming Module ({p_IncomingModule}).");
                return false;
            }

            // Validate the file name
            if (p_OriginalModule.FileName != p_IncomingModule.FileName)
            {
                Console.WriteLine($"Source FileName ({p_OriginalModule.FileName}) != Incoming Module ({p_IncomingModule.FileName})");
                return false;
            }

            // Create a new merged module
            var s_MergedModule = new SharedObjectModule
            {
                FileName = p_IncomingModule.FileName,
                Name = p_IncomingModule.Name,
            };

            // Set the min version to the lowest version
            if (p_IncomingModule.MinVersion < p_OriginalModule.MinVersion)
                s_MergedModule.MinVersion = p_IncomingModule.MinVersion;
            else
                s_MergedModule.MinVersion = p_OriginalModule.MinVersion;

            // Set the maximum version to the highest version
            if (p_IncomingModule.MaxVersion > p_OriginalModule.MaxVersion)
                s_MergedModule.MaxVersion = p_IncomingModule.MaxVersion;
            else
                s_MergedModule.MaxVersion = p_OriginalModule.MaxVersion;


            // I'm tired and don't know what the fuck I'm doing
            // the long and short of what I want to do is
            // I want to get a difference between libraries/symbols that exist in one and not the other
            // as well as matched
            // go through all of the matched, and update the firmware versions if they differ
            // and then if their descriptions, types, arguments, etc differ then prompt
            // once the prompt has been answered then add it to our merged with the specified minmax firmwares
            // profit?
            var s_MatchedLibraries = new List<SharedObjectLibrary>();
            var s_NewLibraries = new List<SharedObjectLibrary>();
            var s_RemovedLibraries = new List<SharedObjectLibrary>();

            foreach (var s_Library in p_OriginalModule.Libraries)
            {
                var s_IncomingLibrary = p_IncomingModule.Libraries.FirstOrDefault(p_Library => p_Library.Name == s_Library.Name);
                if (s_IncomingLibrary is null)
                {
                    s_RemovedLibraries.Add(s_Library);
                    continue;
                }

                s_MatchedLibraries.Add(s_Library);
            }

            foreach (var s_Library in p_IncomingModule.Libraries)
            {
                var s_OriginalLibrary = p_OriginalModule.Libraries.FirstOrDefault(p_Library => p_Library.Name == s_Library.Name);
                if (s_OriginalLibrary is null)
                {
                    s_NewLibraries.Add(s_Library);
                    continue;
                }
            }

            // Process matched libraries - merge their symbols
            foreach (var s_OriginalLibrary in s_MatchedLibraries)
            {
                var s_IncomingLibrary = p_IncomingModule.Libraries.First(p_Library => p_Library.Name == s_OriginalLibrary.Name);
                var s_MergedLibrary = MergeLibraries(s_OriginalLibrary, s_IncomingLibrary);
                s_MergedModule.Libraries.Add(s_MergedLibrary);
            }

            // Add new libraries (only exist in incoming)
            foreach (var s_NewLibrary in s_NewLibraries)
            {
                s_MergedModule.Libraries.Add(s_NewLibrary);
            }

            // Add removed libraries (only exist in original) - keep them for backward compatibility
            foreach (var s_RemovedLibrary in s_RemovedLibraries)
            {
                s_MergedModule.Libraries.Add(s_RemovedLibrary);
            }

            p_MergedModule = s_MergedModule;
            return true;
        }

        private static SharedObjectLibrary MergeLibraries(SharedObjectLibrary p_OriginalLibrary, SharedObjectLibrary p_IncomingLibrary)
        {
            var s_MergedLibrary = new SharedObjectLibrary
            {
                Name = p_OriginalLibrary.Name,
                // Use the newer version (incoming is typically newer)
                SemVer = p_IncomingLibrary.SemVer > p_OriginalLibrary.SemVer 
                    ? p_IncomingLibrary.SemVer : p_OriginalLibrary.SemVer,
                Exported = p_OriginalLibrary.Exported || p_IncomingLibrary.Exported,
                Brief = !string.IsNullOrEmpty(p_IncomingLibrary.Brief) ? p_IncomingLibrary.Brief : p_OriginalLibrary.Brief,
                Description = !string.IsNullOrEmpty(p_IncomingLibrary.Description) ? p_IncomingLibrary.Description : p_OriginalLibrary.Description
            };

            // Track symbols: matched, new from incoming, only in original
            var s_MatchedSymbols = new List<(SharedObjectSymbol Original, SharedObjectSymbol Incoming)>();
            var s_NewSymbols = new List<SharedObjectSymbol>();
            var s_OriginalOnlySymbols = new List<SharedObjectSymbol>();

            // Find matched and original-only symbols
            foreach (var s_OriginalSymbol in p_OriginalLibrary.Symbols)
            {
                var s_IncomingSymbol = p_IncomingLibrary.Symbols.FirstOrDefault(s => s.Id == s_OriginalSymbol.Id);
                if (s_IncomingSymbol != null)
                {
                    s_MatchedSymbols.Add((s_OriginalSymbol, s_IncomingSymbol));
                }
                else
                {
                    s_OriginalOnlySymbols.Add(s_OriginalSymbol);
                }
            }

            // Find new symbols (only in incoming)
            foreach (var s_IncomingSymbol in p_IncomingLibrary.Symbols)
            {
                var s_OriginalSymbol = p_OriginalLibrary.Symbols.FirstOrDefault(s => s.Id == s_IncomingSymbol.Id);
                if (s_OriginalSymbol == null)
                {
                    s_NewSymbols.Add(s_IncomingSymbol);
                }
            }

            // Merge matched symbols
            foreach (var (original, incoming) in s_MatchedSymbols)
            {
                var s_MergedSymbol = MergeSymbols(original, incoming);
                s_MergedLibrary.Symbols.Add(s_MergedSymbol);
            }

            // Add new symbols
            foreach (var s_NewSymbol in s_NewSymbols)
            {
                s_MergedLibrary.Symbols.Add(s_NewSymbol);
            }

            // Add original-only symbols
            foreach (var s_OriginalSymbol in s_OriginalOnlySymbols)
            {
                s_MergedLibrary.Symbols.Add(s_OriginalSymbol);
            }

            return s_MergedLibrary;
        }

        private static SharedObjectSymbol MergeSymbols(SharedObjectSymbol p_OriginalSymbol, SharedObjectSymbol p_IncomingSymbol)
        {
            // Create a copy of the incoming symbol as base (newer data preferred)
            SharedObjectSymbol s_MergedSymbol = p_IncomingSymbol.SymbolType switch
            {
                SharedObjectSymbolType.Function => new SharedObjectSymbolFunction
                {
                    Id = p_IncomingSymbol.Id,
                    EncodedId = p_IncomingSymbol.EncodedId,
                    Name = p_IncomingSymbol.Name,
                    Description = p_IncomingSymbol.Description,
                    SymbolType = p_IncomingSymbol.SymbolType,
                    ReturnValueType = ((SharedObjectSymbolFunction)p_IncomingSymbol).ReturnValueType,
                    ReturnValueDescription = ((SharedObjectSymbolFunction)p_IncomingSymbol).ReturnValueDescription,
                    Arguments = ((SharedObjectSymbolFunction)p_IncomingSymbol).Arguments
                },
                SharedObjectSymbolType.Data => new SharedObjectSymbolData
                {
                    Id = p_IncomingSymbol.Id,
                    EncodedId = p_IncomingSymbol.EncodedId,
                    Name = p_IncomingSymbol.Name,
                    Description = p_IncomingSymbol.Description,
                    SymbolType = p_IncomingSymbol.SymbolType,
                    ValueType = ((SharedObjectSymbolData)p_IncomingSymbol).ValueType
                },
                SharedObjectSymbolType.Struct => new SharedObjectSymbolStruct
                {
                    Id = p_IncomingSymbol.Id,
                    EncodedId = p_IncomingSymbol.EncodedId,
                    Name = p_IncomingSymbol.Name,
                    Description = p_IncomingSymbol.Description,
                    SymbolType = p_IncomingSymbol.SymbolType,
                    StructType = ((SharedObjectSymbolStruct)p_IncomingSymbol).StructType,
                    Members = ((SharedObjectSymbolStruct)p_IncomingSymbol).Members,
                    BaseStruct = ((SharedObjectSymbolStruct)p_IncomingSymbol).BaseStruct,
                    IsPacked = ((SharedObjectSymbolStruct)p_IncomingSymbol).IsPacked,
                    Alignment = ((SharedObjectSymbolStruct)p_IncomingSymbol).Alignment,
                    Size = ((SharedObjectSymbolStruct)p_IncomingSymbol).Size
                },
                SharedObjectSymbolType.Tls => new SharedObjectSymbolTls
                {
                    Id = p_IncomingSymbol.Id,
                    EncodedId = p_IncomingSymbol.EncodedId,
                    Name = p_IncomingSymbol.Name,
                    Description = p_IncomingSymbol.Description,
                    SymbolType = p_IncomingSymbol.SymbolType
                },
                _ => new SharedObjectSymbol
                {
                    Id = p_IncomingSymbol.Id,
                    EncodedId = p_IncomingSymbol.EncodedId,
                    Name = p_IncomingSymbol.Name,
                    Description = p_IncomingSymbol.Description,
                    SymbolType = p_IncomingSymbol.SymbolType
                }
            };

            // Expand version range to cover both symbols
            s_MergedSymbol.MinVer = p_OriginalSymbol.MinVer < p_IncomingSymbol.MinVer 
                ? p_OriginalSymbol.MinVer : p_IncomingSymbol.MinVer;
            s_MergedSymbol.MaxVer = p_OriginalSymbol.MaxVer > p_IncomingSymbol.MaxVer 
                ? p_OriginalSymbol.MaxVer : p_IncomingSymbol.MaxVer;

            // Prefer non-default values from original if incoming has defaults
            if (IsSymbolDefault(p_IncomingSymbol) && !IsSymbolDefault(p_OriginalSymbol))
            {
                s_MergedSymbol.Description = p_OriginalSymbol.Description;
                s_MergedSymbol.SymbolType = p_OriginalSymbol.SymbolType;
                
                // Copy type-specific data from original if it's more complete
                if (s_MergedSymbol is SharedObjectSymbolFunction mergedFunc && p_OriginalSymbol is SharedObjectSymbolFunction origFunc)
                {
                    if (string.IsNullOrEmpty(mergedFunc.ReturnValueType) && !string.IsNullOrEmpty(origFunc.ReturnValueType))
                        mergedFunc.ReturnValueType = origFunc.ReturnValueType;
                    if (string.IsNullOrEmpty(mergedFunc.ReturnValueDescription) && !string.IsNullOrEmpty(origFunc.ReturnValueDescription))
                        mergedFunc.ReturnValueDescription = origFunc.ReturnValueDescription;
                    if (!mergedFunc.Arguments.Any() && origFunc.Arguments.Any())
                        mergedFunc.Arguments = origFunc.Arguments;
                }
                else if (s_MergedSymbol is SharedObjectSymbolData mergedData && p_OriginalSymbol is SharedObjectSymbolData origData)
                {
                    if (string.IsNullOrEmpty(mergedData.ValueType) && !string.IsNullOrEmpty(origData.ValueType))
                        mergedData.ValueType = origData.ValueType;
                }
            }

            return s_MergedSymbol;
        }

        private static bool IsSymbolDefault(SharedObjectSymbol p_Symbol)
        {
            if (p_Symbol.Description != SharedObjectSymbol.c_DefaultComment &&
                p_Symbol.SymbolType != SharedObjectSymbolType.Unknown)
                return false;

            switch (p_Symbol)
            {
                case SharedObjectSymbolFunction p_Function:
                    if (p_Function.Arguments.Any() &&
                        p_Function.ReturnValueType != string.Empty &&
                        p_Function.ReturnValueDescription != string.Empty)
                        return false;
                    break;
                case SharedObjectSymbolData p_Data:
                    if (p_Data.ValueType != string.Empty)
                        return false;
                    break;
            }

            return true;
        }
    }
}
