using CommandLine;
using stubtool.Stubs;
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

            // Load the original
            var s_OriginalSharedObjects = JsonSerializer.Deserialize<SharedObjectModule[]>(File.ReadAllText(p_Options.OriginalFile), Utils.SerializerOptions);
            if (s_OriginalSharedObjects is null)
            {
                Console.WriteLine($"Could not deserialize original file ({p_Options.OriginalFile}), invalid format.");
                return -3;
            }

            // Create a new shared objects list
            var s_NewSharedObjects = s_OriginalSharedObjects.ToList();

            // Load the combining file
            var s_CombiningSharedObjects = JsonSerializer.Deserialize<SharedObjectModule[]>(File.ReadAllText(p_Options.CombiningFile), Utils.SerializerOptions);
            if (s_CombiningSharedObjects is null)
            {
                Console.WriteLine($"Could not deserialize combining file ({p_Options.CombiningFile}), invalid format.");
                return -4;
            }
            
            // NOTE: FUCK, I didn't take in account version information. Goddamnit, I need to write comparitors and some other shit.
            var s_CommonSharedObjects = s_OriginalSharedObjects.Select(p_OrignalObject => p_OrignalObject.Name).Intersect(s_CombiningSharedObjects.Select(p_CombineObject => p_CombineObject.Name)).ToList();

            // Get all removals of modules
            var s_RemovalsFromCombine = s_OriginalSharedObjects.Select(p_OriginalObject => p_OriginalObject.Name).Except(s_CombiningSharedObjects.Select(p_CombineObject => p_CombineObject.Name)).ToList();
            foreach (var l_Removal in s_RemovalsFromCombine)
            {
                if (p_Options.Prompt)
                    Console.WriteLine($"Module {l_Removal} has been removed");
                
                
            }

            var s_AdditionsToCombine = s_CombiningSharedObjects.Select(p_CombineObject => p_CombineObject.Name).Except(s_OriginalSharedObjects.Select(p_OriginalObject => p_OriginalObject.Name)).ToList();

            // Iterate over all of the input shared objectss
            for (var l_CombinedSharedObjectIndex = 0; l_CombinedSharedObjectIndex < s_CombiningSharedObjects.Length; ++l_CombinedSharedObjectIndex)
            {
                // Get the current shared object in the combined shared object list
                var l_CombinedSharedObject = s_CombiningSharedObjects[l_CombinedSharedObjectIndex];

                // Check to see if this shared object was found in the previous
                var l_OriginalSharedObject = s_OriginalSharedObjects.FirstOrDefault(p_OriginalSharedObject => string.Compare(p_OriginalSharedObject.Name, l_CombinedSharedObject.Name, true) == 0);
                if (l_OriginalSharedObject is null)
                {
                    if (!p_Options.Quiet)
                        Console.WriteLine($"New shared object ({l_CombinedSharedObject.Name}) found!");

                    throw new NotImplementedException("Adding new modules has not been implemented yet");
                }

                // TODO: FIX THIS SHIT
                throw new NotImplementedException();
                
                // This isn't needed for this tool, just a nice to have
                if (!p_Options.Quiet)
                {
                    // Check to see if any of the new shared object's names are not found in the original
                    // TODO: Fix this
                    //if (l_CombinedSharedObject.Libraries.Any(p_Library => !l_OriginalSharedObject.SharedObjectNames.Contains(p_Name)))
                    //    Console.WriteLine($"NOTE: Combining shared object ({l_CombinedSharedObject.Name}) has additional shared object names.");
                    throw new NotImplementedException();
                }


                //foreach (var l_CombinedModule in l_CombinedSharedObject)
                //{
                //    var l_OriginalModule = l_OriginalSharedObject.Modules.FirstOrDefault(p_OrigModule => p_OrigModule.Name == l_CombinedModule.Name);
                //    if (l_OriginalModule is null)
                //    {
                //        if (!p_Options.Quiet)
                //            Console.WriteLine($"Could not find {l_CombinedModule.Name} in original set.");

                //        continue;
                //    }

                //    // Update all of the versions to whichever is lowest
                //    if (l_CombinedModule.Version > l_OriginalModule.Version)
                //    {
                //        if (!p_Options.Quiet)
                //            Console.WriteLine($"Updating lowest fw of {l_CombinedModule.Name} to {l_OriginalModule.Version}");
                        
                //        l_CombinedModule.Version = l_OriginalModule.Version;
                //    }

                //    // First we will compare each of the similar libraries
                //    foreach (var l_CombinedLibrary in l_CombinedModule.Libraries)
                //    {
                //        var l_OriginalLibrary = l_OriginalModule.Libraries.FirstOrDefault(p_Library => p_Library.Name == l_CombinedLibrary.Name);
                //        if (l_OriginalLibrary is null)
                //        {
                //            if (!p_Options.Quiet)
                //                Console.WriteLine($"Library {l_CombinedLibrary.Name} not found in original.");
                            
                //            continue;
                //        }

                //        // Update the lowest version
                //        if (l_OriginalLibrary.SemVer < l_CombinedLibrary.SemVer)
                //        {
                //            if (!p_Options.Quiet)
                //                Console.WriteLine($"Library {l_CombinedLibrary.Name} version {l_CombinedLibrary.SemVer} < {l_OriginalLibrary.SemVer} updating lowest fw.");
                            
                //            l_CombinedLibrary.SemVer = l_OriginalLibrary.SemVer;
                //        }

                //        if (l_CombinedLibrary.Exported != l_OriginalLibrary.Exported)
                //        {
                //            if (l_OriginalLibrary.Exported)
                //                l_CombinedLibrary.Exported = true;
                //        }

                //        foreach (var l_CombinedSymbol in l_CombinedLibrary.Symbols)
                //        {
                //            var l_OriginalSymbol = l_OriginalLibrary.Symbols.FirstOrDefault(p_Symbol => p_Symbol.Name == l_CombinedSymbol.Name);
                //            if (l_OriginalSymbol is null)
                //                continue;
                            
                //            switch (l_CombinedSymbol)
                //            {
                //            case SharedObjectSymbolFunction p_Function:
                //                break;
                //            case SharedObjectSymbolData p_Data:
                //                break;
                //            }
                //        }
                //    }
                //}
            }
            return 0;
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
