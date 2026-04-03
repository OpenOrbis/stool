using System.Collections.Immutable;
using System.Data;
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

            CombineModuleArrays(s_OriginalModule, s_IncomingModule, out var p_MergedModules, p_Options);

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

        private static void CombineModuleArrays(SharedObjectModule[] p_OriginalModules,
            SharedObjectModule[] p_IncomingModules, out List<SharedObjectModule> p_MergedModules,
            UpdateJsonOptions p_Options)
        {
            p_MergedModules = [];

            // Each JSON has the original file names that exist
            var s_OriginalFileNames = p_OriginalModules.Select(p_OriginalModule => p_OriginalModule.FileName).ToArray();
            var s_IncomingFileNames = p_IncomingModules.Select(p_IncomingModule => p_IncomingModule.FileName).ToArray();

            // Get the modules with the same file name
            var s_MatchingFileNames =
                s_OriginalFileNames.Intersect(s_IncomingFileNames, StringComparer.OrdinalIgnoreCase).ToArray();

            // Get the original only file names
            var s_OriginalOnlyFileNames =
                s_OriginalFileNames.Except(s_IncomingFileNames, StringComparer.OrdinalIgnoreCase).ToArray();

            // Get the incoming only file names
            var s_IncomingOnlyFileNames =
                s_IncomingFileNames.Except(s_OriginalFileNames, StringComparer.OrdinalIgnoreCase).ToArray();

            // Add the differences between the two files
            p_MergedModules.AddRange(p_IncomingModules.Where(p_Module =>
                s_IncomingOnlyFileNames.Contains(p_Module.FileName, StringComparer.OrdinalIgnoreCase)));
            
            p_MergedModules.AddRange(p_OriginalModules.Where(p_Module =>
                s_OriginalOnlyFileNames.Contains(p_Module.FileName, StringComparer.OrdinalIgnoreCase)));
            
            // Now we handle the matching names
            foreach (var s_MatchedFileName in s_MatchingFileNames)
            {
                var s_OriginalModule = p_OriginalModules.Where(p_Module =>
                        string.Compare(p_Module.FileName, s_MatchedFileName, StringComparison.OrdinalIgnoreCase) == 0)
                    .ToArray();
                
                if (s_OriginalModule.Length != 1)
                    throw new DuplicateNameException("Multiple original modules found.");

                var s_IncomingModule = p_IncomingModules.Where(p_Module =>
                        string.Compare(p_Module.FileName, s_MatchedFileName, StringComparison.OrdinalIgnoreCase) == 0)
                    .ToArray();

                if (s_IncomingModule.Length != 1)
                    throw new DuplicateNameException("Multiple incoming modules found.");

                if (!CompareModules(s_OriginalModule[0], s_IncomingModule[0], out var s_MergedModule, p_Options))
                {
                    Console.WriteLine($"{s_MatchedFileName} module not successfully merged.");
                    continue;
                }

                if (s_MergedModule is null)
                    continue;
                
                p_MergedModules.Add(s_MergedModule);
            }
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
                // Set the min version to the lowest version
                MinVersion = p_IncomingModule.MinVersion < p_OriginalModule.MinVersion ? p_IncomingModule.MinVersion : p_OriginalModule.MinVersion,
                // Set the maximum version to the highest version
                MaxVersion = p_IncomingModule.MaxVersion > p_OriginalModule.MaxVersion ? p_IncomingModule.MaxVersion : p_OriginalModule.MaxVersion
            };

            var s_OriginalLibraryNames = p_OriginalModule.Libraries.Select(p_Library => p_Library.Name).ToArray();
            var s_IncomingLibraryNames = p_IncomingModule.Libraries.Select(p_Library => p_Library.Name).ToArray();
            
            var s_MatchingLibraryNames = s_OriginalLibraryNames.Intersect(s_IncomingLibraryNames, StringComparer.OrdinalIgnoreCase).ToArray();
            var s_OriginalOnlyLibraryNames = s_OriginalLibraryNames.Except(s_IncomingLibraryNames, StringComparer.OrdinalIgnoreCase).ToArray();
            var s_IncomingOnlyLibraryNames = s_IncomingLibraryNames.Except(s_OriginalLibraryNames).ToArray();
            
            // Add the differences between the two files
            s_MergedModule.Libraries.AddRange(p_IncomingModule.Libraries.Where(p_Library =>
                s_IncomingOnlyLibraryNames.Contains(p_Library.Name, StringComparer.OrdinalIgnoreCase)));
            
            s_MergedModule.Libraries.AddRange(p_OriginalModule.Libraries.Where(p_Library =>
                s_OriginalOnlyLibraryNames.Contains(p_Library.Name, StringComparer.OrdinalIgnoreCase)));

            // Go over all matched library names
            foreach (var s_MatchedLibraryName in s_MatchingLibraryNames)
            {
                var s_OriginalLibraries = p_OriginalModule.Libraries.Where(p_Library =>
                        string.Compare(p_Library.Name, s_MatchedLibraryName, StringComparison.OrdinalIgnoreCase) == 0)
                    .ToArray();
                
                if (s_OriginalLibraries.Length != 1)
                    throw new DuplicateNameException("Multiple original libraries found.");

                var s_IncomingLibraries = p_IncomingModule.Libraries.Where(p_Library =>
                        string.Compare(p_Library.Name, s_MatchedLibraryName, StringComparison.OrdinalIgnoreCase) == 0)
                    .ToArray();
                
                if (s_IncomingLibraries.Length != 1)
                    throw new  DuplicateNameException("Multiple incoming libraries found.");
                
                var s_MergedLibrary = MergeLibraries(s_OriginalLibraries[0], s_IncomingLibraries[0], p_Options);
                
                s_MergedModule.Libraries.Add(s_MergedLibrary);
            }
            
            p_MergedModule = s_MergedModule;
            return true;
        }

        private static bool Prompt<T>(string p_Name, string p_FieldName, T p_Original, T p_Incoming, out T p_Output)
        {
            // Eh, will this crash? The world may never know
            p_Output = default(T)!;
            
            for (;;)
            {
                Console.WriteLine($"[CONFLICT] {p_Name} {p_FieldName}.");
                Console.WriteLine($"[CONFLICT] Original: \"{p_Original}\"");
                Console.WriteLine($"[CONFLICT] Incoming: \"{p_Incoming}\"");

                Console.WriteLine();
                Console.WriteLine("1.) Original (default), 2.) Incoming, 3.) Custom, 4.) Blank");
            
                var s_Choice = Console.ReadLine();

                switch (s_Choice)
                {
                    case "1":
                        p_Output = p_Original;
                        break;
                    case "2":
                        p_Output = p_Incoming;
                        break;
                    case "3":
                        Console.WriteLine($"Enter a new {p_FieldName}:");
                        //p_Output = Console.ReadLine() ?? string.Empty;
                        break;
                    case "4":
                        p_Output = default(T)!;
                        break;
                    default:
                        continue;
                }

                return true;
            }
        }

        private static SharedObjectLibrary MergeLibraries(SharedObjectLibrary p_OriginalLibrary, SharedObjectLibrary p_IncomingLibrary, UpdateJsonOptions p_Options)
        {
            // The library name should be identical between the two
            var s_LibraryName = p_OriginalLibrary.Name;
            
            // Start with the original library semver
            SemanticVersion s_SemVer = new SemanticVersion(p_OriginalLibrary.SemVer);
            
            // If the incoming library semver was newer, set it
            // TODO: Should we break this up to min/max?
            if (p_OriginalLibrary.SemVer != p_IncomingLibrary.SemVer)
                s_SemVer = p_IncomingLibrary.SemVer > p_OriginalLibrary.SemVer
                ? p_IncomingLibrary.SemVer
                : p_OriginalLibrary.SemVer;
            
            // TODO: Do the thing
            var s_Brief = p_OriginalLibrary.Brief;
            if (p_OriginalLibrary.Brief != p_IncomingLibrary.Brief)
            {
                if (p_Options.Prompt)
                    Prompt(s_LibraryName, nameof(p_OriginalLibrary.Brief), p_OriginalLibrary.Name, p_IncomingLibrary.Name, out  s_Brief);
            }

            var s_Exported = p_OriginalLibrary.Exported;
            if (p_OriginalLibrary.Exported != p_IncomingLibrary.Exported)
            {
                if (p_Options.Prompt)
                    Prompt(s_LibraryName, nameof(p_OriginalLibrary.Exported), p_OriginalLibrary.Exported, p_IncomingLibrary.Exported, out s_Exported);
            }

            var s_Description = p_OriginalLibrary.Description;
            if (p_OriginalLibrary.Description != p_IncomingLibrary.Description)
            {
                if (p_Options.Prompt)
                    Prompt(s_LibraryName, nameof(p_OriginalLibrary.Description), p_OriginalLibrary.Description, p_IncomingLibrary.Description, out s_Description);
            }
            
            var s_MergedLibrary = new SharedObjectLibrary
            {
                Name = s_LibraryName,
                // Use the newer version (incoming is typically newer)
                SemVer = s_SemVer,
                Exported = s_Exported,
                Brief = s_Brief ?? string.Empty,
                Description = s_Description ?? string.Empty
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

        private static SharedObjectSymbolFunction? MergeFunction(SharedObjectSymbolFunction p_Original,
            SharedObjectSymbolFunction p_Incoming)
        {
            var s_MergedFunction = new SharedObjectSymbolFunction();
            
            // Merge all the base class stuff
            if (!MergeObjectSymbol(p_Original, p_Incoming, s_MergedFunction))
            {
                // TODO: More descriptive error message
                Console.WriteLine("");
                return null;
            }

            if (p_Original.ReturnValueType != p_Incoming.ReturnValueType)
            {
                if (Prompt($"{p_Original.EncodedId}'s {nameof(p_Original.ReturnValueType)}",
                        nameof(p_Incoming.ReturnValueType), p_Original.ReturnValueType, p_Incoming.ReturnValueType,
                        out var s_Merged))
                    s_MergedFunction.ReturnValueType = s_Merged;
            }
            else
            {
                s_MergedFunction.ReturnValueType = p_Incoming.ReturnValueType;
            }

            if (p_Original.ReturnValueDescription != p_Incoming.ReturnValueDescription)
            {
                if (Prompt($"{p_Original.EncodedId}'s {nameof(p_Original.ReturnValueDescription)}", nameof(p_Incoming.ReturnValueDescription), p_Original.ReturnValueDescription, p_Incoming.ReturnValueDescription, out var s_Merged))
                    s_MergedFunction.ReturnValueDescription = s_Merged;
            }
            else
            {
                s_MergedFunction.ReturnValueDescription = p_Incoming.ReturnValueDescription;
            }

            // Check the arguments count
            if (p_Original.Arguments.Count != p_Incoming.Arguments.Count)
            {
                // Log that we are in a situation
                Console.WriteLine($"Incoming args count {p_Original.Arguments.Count} != Incoming args count {p_Incoming.Arguments.Count}");
                
                // If the original doesn't have any arguments and incoming does set the incoming as default (should we do this or prompt?)
                if (p_Original.Arguments.Count == 0 && p_Incoming.Arguments.Count != 0)
                    s_MergedFunction.Arguments = p_Incoming.Arguments;
                else if (p_Original.Arguments.Count != 0 && p_Incoming.Arguments.Count == 0) // Handle the inverse
                    s_MergedFunction.Arguments = p_Original.Arguments;
            }
            else if (p_Original.Arguments.Count != 0 && p_Original.Arguments.Count == p_Incoming.Arguments.Count)
            {
                // Handle the case where we have mis-matching arguments, but the same count

                for (var l_ArgIndex = 0; l_ArgIndex < p_Original.Arguments.Count; ++l_ArgIndex)
                {
                    var s_OriginalArgument = p_Original.Arguments[l_ArgIndex];
                    var s_IncomingArgument = p_Incoming.Arguments[l_ArgIndex];
                    var s_MergedArgument = new SharedObjectSymbolFunctionArgument();

                    if (s_OriginalArgument.ValueType != s_IncomingArgument.ValueType)
                    {
                        if (!Prompt(s_OriginalArgument.Name, nameof(s_OriginalArgument.ValueType), s_OriginalArgument.ValueType,
                                s_IncomingArgument.ValueType, out var s_Merged))
                            s_MergedArgument.ValueType = s_Merged;
                    }
                    else
                    {
                        s_MergedArgument.ValueType =  s_OriginalArgument.ValueType;
                    }

                    if (s_OriginalArgument.Name != s_IncomingArgument.Name)
                    {
                        if (!Prompt(s_OriginalArgument.Name, nameof(s_OriginalArgument.Name), s_OriginalArgument.Name, s_IncomingArgument.Name, out var s_Merged))
                            s_MergedArgument.Name = s_Merged;
                    }
                    else
                    {
                        s_MergedArgument.Name = s_OriginalArgument.Name;
                    }

                    if (s_OriginalArgument.Description != s_IncomingArgument.Description)
                    {
                        if (!Prompt(s_OriginalArgument.Name, nameof(s_OriginalArgument.Description), s_OriginalArgument.Description, s_IncomingArgument.Description, out var s_Merged))
                            s_MergedArgument.Description = s_Merged;
                    }
                    else
                    {
                        s_MergedArgument.Description = s_OriginalArgument.Description;
                    }
                    
                    s_MergedFunction.Arguments.Add(s_MergedArgument);
                }
            }
            
            return s_MergedFunction;
        }

        private static bool MergeObjectSymbol(SharedObjectSymbol p_Original,
            SharedObjectSymbol p_Incoming, SharedObjectSymbol p_MergedFunction)
        {
            if (p_Original.GetType() != p_Incoming.GetType())
            {
                // TODO: More descriptive information
                Console.WriteLine("Type mismatch.");
                return false;
            }

            if (p_Original.Id != p_Incoming.Id)
            {
                if (Prompt($"{p_Original.EncodedId}'s {nameof(p_Original.Id)}", nameof(p_Incoming.Id), p_Original.Id, p_Incoming.Id, out var s_MergedId))
                    p_MergedFunction.Id = s_MergedId;
            }
            else
            {
                p_MergedFunction.Id =  p_Original.Id;
            }
            
            if (p_Original.EncodedId != p_Incoming.EncodedId)
            {
                if (Prompt($"{p_Original.EncodedId}'s {nameof(p_Original.EncodedId)}", nameof(p_Incoming.EncodedId), p_Original.EncodedId, p_Incoming.EncodedId, out var s_Merged))
                    p_MergedFunction.EncodedId = s_Merged;
            }
            else
            {
                p_MergedFunction.EncodedId = p_Original.EncodedId;
            }
            
            if (p_Original.Name != p_Incoming.Name)
            {
                if (Prompt($"{p_Original.EncodedId}'s {nameof(p_Original.Name)}", nameof(p_Incoming.Name), p_Original.Name, p_Incoming.Name, out var s_MergedName))
                    p_MergedFunction.Name = s_MergedName;
            }
            else
            {
                p_MergedFunction.Name = p_Original.Name;
            }
            
            if (p_Original.Description != p_Incoming.Description)
            {
                if (Prompt($"{p_Original.EncodedId}'s {nameof(p_Original.Description)}", nameof(p_Incoming.Description), p_Original.Description, p_Incoming.Description, out var s_Merged))
                    p_MergedFunction.Description = s_Merged;
            }
            else
            {
                p_MergedFunction.Description = p_Incoming.Description;
            }
            
            if (p_Original.SymbolType != p_Incoming.SymbolType)
            {
                if (Prompt($"{p_Original.EncodedId}'s {nameof(p_Original.SymbolType)}", nameof(p_Incoming.SymbolType), p_Original.SymbolType, p_Incoming.SymbolType, out var s_Merged))
                    p_MergedFunction.SymbolType = s_Merged;
            }
            else
            {
                p_MergedFunction.SymbolType = p_Incoming.SymbolType;
            }
            
            if (p_Original.MinVer != p_Incoming.MinVer)
            {
                if (Prompt($"{p_Original.EncodedId}'s {nameof(p_Original.MinVer)}", nameof(p_Incoming.MinVer), p_Original.MinVer, p_Incoming.MinVer, out var s_Merged))
                    p_MergedFunction.MinVer = s_Merged;
            }
            else
            {
                p_MergedFunction.MinVer = p_Incoming.MinVer;
            }
            
            if (p_Original.MaxVer != p_Incoming.MaxVer)
            {
                if (Prompt($"{p_Original.EncodedId}'s {nameof(p_Original.MaxVer)}", nameof(p_Incoming.MaxVer), p_Original.MaxVer, p_Incoming.MaxVer, out var s_Merged))
                    p_MergedFunction.MaxVer = s_Merged;
            }
            else
            {
                p_MergedFunction.MaxVer = p_Incoming.MaxVer;
            }

            return true;
        }

        private static SharedObjectSymbol MergeSymbols(SharedObjectSymbol p_OriginalSymbol, SharedObjectSymbol p_IncomingSymbol)
        {
            // TODO: Call Merge Symbol
            // MergeObjectSymbol(p_OriginalSymbol, p_IncomingSymbol, p_IncomingSymbol);
            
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
