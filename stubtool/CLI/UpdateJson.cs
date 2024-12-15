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
            if (!CompareModules(s_OriginalModule[0], s_IncomingModule[0], out SharedObjectModule? s_MergedModule))
            {
                Console.WriteLine("Comparison canceled.");
                return -3;
            }

            return 0;
        }

        private static bool CompareModules(SharedObjectModule p_OriginalModule, SharedObjectModule p_IncomingModule, out SharedObjectModule? p_MergedModule)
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

            return true;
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
