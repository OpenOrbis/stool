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
        /// Disables conflict prompting so conflicts are auto-resolved with the combining file's value.
        ///
        /// This exists because CommandLineParser treats boolean options as presence-only switches, so
        /// "--prompt false"/"--prompt=false" can never actually turn Prompt off - passing any value after
        /// --prompt (or omitting it) always leaves Prompt at its Default of true. Pass --yes instead to get
        /// non-interactive/scripted runs to resolve conflicts automatically rather than hang reading stdin.
        /// </summary>
        [Option('y', "yes", Default = false, HelpText = "Auto-resolve conflicts with the combining file's value instead of prompting (for non-interactive/scripted runs).")]
        public bool Yes { get; set; }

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
        public static int Run(UpdateJsonOptions p_Options)
        {
            if (p_Options.Yes)
                p_Options.Prompt = false;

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

            // Reject duplicate module filenames within a single input up front, rather than letting
            // CombineModuleArrays hit an ambiguous match and crash with an unhandled exception.
            if (ReportDuplicateFileNames(s_OriginalModule, p_Options.OriginalFile))
                return -3;

            if (ReportDuplicateFileNames(s_IncomingModule, p_Options.CombiningFile))
                return -4;

            List<SharedObjectModule> s_MergedModules;

            try
            {
                CombineModuleArrays(s_OriginalModule, s_IncomingModule, out s_MergedModules, p_Options);
            }
            catch (MergeAbortedException p_Exception)
            {
                Console.WriteLine($"Merge aborted: {p_Exception.Message}");
                return -5;
            }

            // Write the merged result to output file
            var s_SerializedModule = JsonSerializer.Serialize(s_MergedModules, Utils.SerializerOptions);
            File.WriteAllText(p_Options.OutputFile, s_SerializedModule);

            if (!p_Options.Quiet)
            {
                var s_OriginalLibraryCount = s_OriginalModule.Sum(p_Module => p_Module.Libraries.Count);
                var s_IncomingLibraryCount = s_IncomingModule.Sum(p_Module => p_Module.Libraries.Count);
                var s_MergedLibraryCount = s_MergedModules.Sum(p_Module => p_Module.Libraries.Count);

                Console.WriteLine($"Successfully merged {s_OriginalModule.Length} original module(s) ({s_OriginalLibraryCount} libraries) with {s_IncomingModule.Length} incoming module(s) ({s_IncomingLibraryCount} libraries).");
                Console.WriteLine($"Result: {s_MergedModules.Count} module(s), {s_MergedLibraryCount} libraries.");
                Console.WriteLine($"Output written to: {p_Options.OutputFile}");
            }

            return 0;
        }

        /// <summary>
        /// Thrown to unwind out of a merge in progress when source data fails a validation check
        /// (eg. a symbol missing its EncodedId) and the user chose not to proceed past it. Caught in
        /// <see cref="Run"/> and reported as a clean message rather than an unhandled stack trace.
        /// </summary>
        private sealed class MergeAbortedException(string p_Message) : Exception(p_Message);

        /// <summary>
        /// Checks for module entries sharing a filename within a single input array. Duplicate filenames make
        /// matching a module between the two inputs ambiguous, so they're rejected up front with a clear
        /// message naming the file and the repeated filename(s), instead of crashing later in CombineModuleArrays.
        /// </summary>
        /// <returns>true (and prints an error) if any duplicates were found</returns>
        private static bool ReportDuplicateFileNames(SharedObjectModule[] p_Modules, string p_SourceFile)
        {
            var s_Duplicates = p_Modules
                .GroupBy(p_Module => p_Module.FileName, StringComparer.OrdinalIgnoreCase)
                .Where(p_Group => p_Group.Count() > 1)
                .Select(p_Group => p_Group.Key)
                .ToArray();

            if (s_Duplicates.Length == 0)
                return false;

            Console.WriteLine($"{p_SourceFile} has duplicate module filename(s): {string.Join(", ", s_Duplicates)}. Remove or rename the duplicates before merging.");
            return true;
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
            p_MergedModule = null;

            // Compare the module names to ensure that this was the same module
            if (string.Compare(p_OriginalModule.Name, p_IncomingModule.Name, StringComparison.OrdinalIgnoreCase) != 0)
            {
                Console.WriteLine($"Source Module ({p_OriginalModule.Name}) != Incoming Module ({p_IncomingModule.Name})");
                return false;
            }

            // Validate the file name
            if (string.Compare(p_OriginalModule.FileName, p_IncomingModule.FileName, StringComparison.OrdinalIgnoreCase) != 0)
            {
                Console.WriteLine($"Source FileName ({p_OriginalModule.FileName}) != Incoming FileName ({p_IncomingModule.FileName})");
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
            var s_IncomingOnlyLibraryNames = s_IncomingLibraryNames.Except(s_OriginalLibraryNames, StringComparer.OrdinalIgnoreCase).ToArray();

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
                    {
                        Console.WriteLine($"Enter a new {p_FieldName}:");
                        var s_Input = Console.ReadLine() ?? string.Empty;

                        try
                        {
                            if (typeof(T) == typeof(string))
                                p_Output = (T)(object)s_Input;
                            else if (typeof(T) == typeof(SemanticVersion))
                                p_Output = (T)(object)new SemanticVersion(s_Input);
                            else if (typeof(T).IsEnum)
                                p_Output = (T)Enum.Parse(typeof(T), s_Input, true);
                            else
                                p_Output = (T)Convert.ChangeType(s_Input, typeof(T));
                        }
                        catch (Exception p_Exception)
                        {
                            Console.WriteLine($"[ERROR] Could not parse \"{s_Input}\" as {typeof(T).Name}: {p_Exception.Message}");
                            continue;
                        }

                        break;
                    }
                    case "4":
                        p_Output = default(T)!;
                        break;
                    default:
                        continue;
                }

                return true;
            }
        }

        /// <summary>
        /// Resolves a conflicting field. If the values match, or prompting is disabled, the incoming
        /// (combining file's) value automatically wins. Otherwise the user is prompted to pick.
        /// </summary>
        private static T ResolveField<T>(string p_Name, string p_FieldName, T p_Original, T p_Incoming, UpdateJsonOptions p_Options)
        {
            if (EqualityComparer<T>.Default.Equals(p_Original, p_Incoming))
                return p_Incoming;

            if (!p_Options.Prompt)
                return p_Incoming;

            Prompt(p_Name, p_FieldName, p_Original, p_Incoming, out var s_Result);
            return s_Result;
        }

        /// <summary>
        /// Same as <see cref="ResolveField{T}"/>, but treats an empty string on either side as "unset" so a
        /// placeholder never wins over real data and never triggers a prompt.
        /// </summary>
        private static string ResolveStringField(string p_Name, string p_FieldName, string p_Original, string p_Incoming, UpdateJsonOptions p_Options)
        {
            if (p_Original == p_Incoming)
                return p_Incoming;

            if (string.IsNullOrEmpty(p_Incoming) && !string.IsNullOrEmpty(p_Original))
                return p_Original;

            if (string.IsNullOrEmpty(p_Original) && !string.IsNullOrEmpty(p_Incoming))
                return p_Incoming;

            return ResolveField(p_Name, p_FieldName, p_Original, p_Incoming, p_Options);
        }

        private static string ResolveDescription(string p_Name, string p_Original, string p_Incoming, UpdateJsonOptions p_Options)
        {
            if (p_Original == p_Incoming)
                return p_Incoming;

            var s_OriginalIsDefault = p_Original == SharedObjectSymbol.c_DefaultComment;
            var s_IncomingIsDefault = p_Incoming == SharedObjectSymbol.c_DefaultComment;

            // A placeholder description never wins over real data, and never triggers a prompt
            if (s_IncomingIsDefault && !s_OriginalIsDefault)
                return p_Original;

            if (s_OriginalIsDefault && !s_IncomingIsDefault)
                return p_Incoming;

            return ResolveField(p_Name, nameof(SharedObjectSymbol.Description), p_Original, p_Incoming, p_Options);
        }

        private static SharedObjectSymbolType ResolveSymbolType(string p_Name, SharedObjectSymbolType p_Original, SharedObjectSymbolType p_Incoming, UpdateJsonOptions p_Options)
        {
            if (p_Original == p_Incoming)
                return p_Incoming;

            // Unknown is the unclassified default, it never wins over a real classification and never prompts
            if (p_Incoming == SharedObjectSymbolType.Unknown && p_Original != SharedObjectSymbolType.Unknown)
                return p_Original;

            if (p_Original == SharedObjectSymbolType.Unknown && p_Incoming != SharedObjectSymbolType.Unknown)
                return p_Incoming;

            return ResolveField(p_Name, nameof(SharedObjectSymbol.SymbolType), p_Original, p_Incoming, p_Options);
        }

        /// <summary>
        /// Flags symbols with no EncodedId set - almost certainly a mistake in the source data, since it's
        /// what every merge key (and most downstream tooling) relies on. With prompting enabled, the user is
        /// asked per symbol whether to abort or skip (exclude it from matching, keep it in the output,
        /// and log a warning); without prompting (eg. --yes, or non-interactive), it's always a hard error,
        /// since silently guessing on missing data isn't acceptable.
        /// </summary>
        /// <returns>The subset of <paramref name="p_Symbols"/> the user chose to skip</returns>
        private static HashSet<SharedObjectSymbol> HandleMissingEncodedIds(string p_LibraryName, List<SharedObjectSymbol> p_Symbols, UpdateJsonOptions p_Options)
        {
            var s_Skipped = new HashSet<SharedObjectSymbol>();

            foreach (var s_Symbol in p_Symbols)
            {
                if (!string.IsNullOrEmpty(s_Symbol.EncodedId))
                    continue;

                if (!p_Options.Prompt)
                    throw new MergeAbortedException($"{p_LibraryName}: symbol \"{s_Symbol.Name}\" is missing its EncodedId. Fix the source data, or re-run with prompting enabled to choose how to handle it.");

                Console.WriteLine($"[CONFLICT] {p_LibraryName}: symbol \"{s_Symbol.Name}\" is missing its EncodedId.");
                Console.WriteLine("1.) Abort merge (default), 2.) Skip this entry (exclude it from matching and warn)");
                var s_Choice = Console.ReadLine();

                if (s_Choice != "2")
                    throw new MergeAbortedException($"{p_LibraryName}: symbol \"{s_Symbol.Name}\" is missing its EncodedId.");

                Console.WriteLine($"[WARN] {p_LibraryName}: skipping symbol \"{s_Symbol.Name}\" - missing EncodedId, excluded from matching.");
                s_Skipped.Add(s_Symbol);
            }

            return s_Skipped;
        }

        private static SharedObjectLibrary MergeLibraries(SharedObjectLibrary p_OriginalLibrary, SharedObjectLibrary p_IncomingLibrary, UpdateJsonOptions p_Options)
        {
            // The library name should be identical between the two
            var s_LibraryName = p_OriginalLibrary.Name;

            // Use the newer library semver
            var s_SemVer = p_IncomingLibrary.SemVer > p_OriginalLibrary.SemVer
                ? p_IncomingLibrary.SemVer
                : p_OriginalLibrary.SemVer;

            var s_Brief = ResolveStringField(s_LibraryName, nameof(p_OriginalLibrary.Brief), p_OriginalLibrary.Brief, p_IncomingLibrary.Brief, p_Options);
            var s_Exported = ResolveField(s_LibraryName, nameof(p_OriginalLibrary.Exported), p_OriginalLibrary.Exported, p_IncomingLibrary.Exported, p_Options);
            var s_Description = ResolveStringField(s_LibraryName, nameof(p_OriginalLibrary.Description), p_OriginalLibrary.Description, p_IncomingLibrary.Description, p_Options);

            var s_MergedLibrary = new SharedObjectLibrary
            {
                Name = s_LibraryName,
                SemVer = s_SemVer,
                Exported = s_Exported,
                Brief = s_Brief,
                Description = s_Description
            };

            // A symbol missing its EncodedId can't be safely matched: an empty key would collide with
            // every other symbol missing one in the other library, pairing up unrelated symbols (the
            // same corruption the original Id-based matching had). Route those symbols away from
            // matching entirely instead of letting them collide.
            var s_OriginalSkipped = HandleMissingEncodedIds(s_LibraryName, p_OriginalLibrary.Symbols, p_Options);
            var s_IncomingSkipped = HandleMissingEncodedIds(s_LibraryName, p_IncomingLibrary.Symbols, p_Options);

            // Track symbols: matched, new from incoming, only in original
            var s_MatchedSymbols = new List<(SharedObjectSymbol Original, SharedObjectSymbol Incoming)>();
            var s_NewSymbols = new List<SharedObjectSymbol>();
            var s_OriginalOnlySymbols = new List<SharedObjectSymbol>();

            // Find matched and original-only symbols
            foreach (var s_OriginalSymbol in p_OriginalLibrary.Symbols)
            {
                if (s_OriginalSkipped.Contains(s_OriginalSymbol))
                {
                    s_OriginalOnlySymbols.Add(s_OriginalSymbol);
                    continue;
                }

                var s_IncomingSymbol = p_IncomingLibrary.Symbols.FirstOrDefault(s =>
                    !s_IncomingSkipped.Contains(s) && s.EncodedId == s_OriginalSymbol.EncodedId);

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
                if (s_IncomingSkipped.Contains(s_IncomingSymbol))
                {
                    s_NewSymbols.Add(s_IncomingSymbol);
                    continue;
                }

                var s_OriginalSymbol = p_OriginalLibrary.Symbols.FirstOrDefault(s =>
                    !s_OriginalSkipped.Contains(s) && s.EncodedId == s_IncomingSymbol.EncodedId);

                if (s_OriginalSymbol == null)
                {
                    s_NewSymbols.Add(s_IncomingSymbol);
                }
            }

            // Merge matched symbols
            foreach (var (original, incoming) in s_MatchedSymbols)
            {
                var s_MergedSymbol = MergeSymbols(original, incoming, p_Options);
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

        /// <summary>
        /// Merges the base <see cref="SharedObjectSymbol"/> fields shared by every symbol kind.
        /// Id is the key the two symbols were matched on, so it can never conflict.
        /// </summary>
        private static void MergeCommonFields(SharedObjectSymbol p_Original, SharedObjectSymbol p_Incoming, SharedObjectSymbol p_Merged, UpdateJsonOptions p_Options)
        {
            p_Merged.Id = p_Original.Id;
            p_Merged.EncodedId = ResolveStringField(p_Original.EncodedId, nameof(p_Original.EncodedId), p_Original.EncodedId, p_Incoming.EncodedId, p_Options);
            p_Merged.Name = ResolveStringField(p_Original.EncodedId, nameof(p_Original.Name), p_Original.Name, p_Incoming.Name, p_Options);
            p_Merged.Description = ResolveDescription(p_Original.EncodedId, p_Original.Description, p_Incoming.Description, p_Options);
            p_Merged.SymbolType = ResolveSymbolType(p_Original.EncodedId, p_Original.SymbolType, p_Incoming.SymbolType, p_Options);
        }

        private static SharedObjectSymbolFunction MergeFunction(SharedObjectSymbolFunction p_Original, SharedObjectSymbolFunction p_Incoming, UpdateJsonOptions p_Options)
        {
            var s_MergedFunction = new SharedObjectSymbolFunction();
            MergeCommonFields(p_Original, p_Incoming, s_MergedFunction, p_Options);

            s_MergedFunction.ReturnValueType = ResolveStringField(p_Original.EncodedId, nameof(p_Original.ReturnValueType), p_Original.ReturnValueType, p_Incoming.ReturnValueType, p_Options);
            s_MergedFunction.ReturnValueDescription = ResolveStringField(p_Original.EncodedId, nameof(p_Original.ReturnValueDescription), p_Original.ReturnValueDescription, p_Incoming.ReturnValueDescription, p_Options);

            // Check the arguments count
            if (p_Original.Arguments.Count != p_Incoming.Arguments.Count)
            {
                Console.WriteLine($"[CONFLICT] {p_Original.EncodedId}: argument count mismatch ({p_Original.Arguments.Count} original vs {p_Incoming.Arguments.Count} incoming).");

                if (p_Original.Arguments.Count == 0)
                    s_MergedFunction.Arguments = p_Incoming.Arguments;
                else if (p_Incoming.Arguments.Count == 0)
                    s_MergedFunction.Arguments = p_Original.Arguments;
                else if (p_Options.Prompt)
                {
                    Console.WriteLine("1.) Keep original arguments (default), 2.) Keep incoming arguments");
                    s_MergedFunction.Arguments = Console.ReadLine() == "2" ? p_Incoming.Arguments : p_Original.Arguments;
                }
                else
                {
                    s_MergedFunction.Arguments = p_Incoming.Arguments;
                }
            }
            else
            {
                // Same count: merge each argument by position
                for (var l_ArgIndex = 0; l_ArgIndex < p_Original.Arguments.Count; ++l_ArgIndex)
                {
                    var s_OriginalArgument = p_Original.Arguments[l_ArgIndex];
                    var s_IncomingArgument = p_Incoming.Arguments[l_ArgIndex];

                    s_MergedFunction.Arguments.Add(new SharedObjectSymbolFunctionArgument
                    {
                        ValueType = ResolveStringField(s_OriginalArgument.Name, nameof(s_OriginalArgument.ValueType), s_OriginalArgument.ValueType, s_IncomingArgument.ValueType, p_Options),
                        Name = ResolveStringField(s_OriginalArgument.Name, nameof(s_OriginalArgument.Name), s_OriginalArgument.Name, s_IncomingArgument.Name, p_Options),
                        Description = ResolveStringField(s_OriginalArgument.Name, nameof(s_OriginalArgument.Description), s_OriginalArgument.Description, s_IncomingArgument.Description, p_Options)
                    });
                }
            }

            return s_MergedFunction;
        }

        private static SharedObjectSymbolData MergeData(SharedObjectSymbolData p_Original, SharedObjectSymbolData p_Incoming, UpdateJsonOptions p_Options)
        {
            var s_MergedData = new SharedObjectSymbolData();
            MergeCommonFields(p_Original, p_Incoming, s_MergedData, p_Options);
            s_MergedData.ValueType = ResolveStringField(p_Original.EncodedId, nameof(p_Original.ValueType), p_Original.ValueType, p_Incoming.ValueType, p_Options);
            return s_MergedData;
        }

        private static SharedObjectSymbolStruct MergeStruct(SharedObjectSymbolStruct p_Original, SharedObjectSymbolStruct p_Incoming, UpdateJsonOptions p_Options)
        {
            // Struct member-level diffing isn't supported; the incoming (combining file's) definition wins wholesale
            var s_MergedStruct = new SharedObjectSymbolStruct
            {
                StructType = p_Incoming.StructType,
                Members = p_Incoming.Members,
                BaseStruct = p_Incoming.BaseStruct,
                IsPacked = p_Incoming.IsPacked,
                Alignment = p_Incoming.Alignment,
                Size = p_Incoming.Size
            };

            MergeCommonFields(p_Original, p_Incoming, s_MergedStruct, p_Options);
            return s_MergedStruct;
        }

        private static SharedObjectSymbol MergeBaseSymbol(SharedObjectSymbol p_Original, SharedObjectSymbol p_Incoming, UpdateJsonOptions p_Options)
        {
            var s_Merged = p_Incoming is SharedObjectSymbolTls ? new SharedObjectSymbolTls() : new SharedObjectSymbol();
            MergeCommonFields(p_Original, p_Incoming, s_Merged, p_Options);
            return s_Merged;
        }

        private static SharedObjectSymbol MergeSymbols(SharedObjectSymbol p_OriginalSymbol, SharedObjectSymbol p_IncomingSymbol, UpdateJsonOptions p_Options)
        {
            SharedObjectSymbol s_MergedSymbol;

            if (p_OriginalSymbol.GetType() != p_IncomingSymbol.GetType())
            {
                // The symbol's concrete type changed between files (eg. it went from unclassified to a
                // known Function/Data/etc). An unclassified/Unknown side always loses, silently.
                var s_OriginalIsUnknown = p_OriginalSymbol.SymbolType == SharedObjectSymbolType.Unknown;
                var s_IncomingIsUnknown = p_IncomingSymbol.SymbolType == SharedObjectSymbolType.Unknown;

                if (s_IncomingIsUnknown && !s_OriginalIsUnknown)
                    s_MergedSymbol = p_OriginalSymbol;
                else if (s_OriginalIsUnknown && !s_IncomingIsUnknown)
                    s_MergedSymbol = p_IncomingSymbol;
                else
                {
                    Console.WriteLine($"[WARN] {p_IncomingSymbol.EncodedId} ({p_IncomingSymbol.HexId}): symbol type changed between files ({p_OriginalSymbol.GetType().Name} -> {p_IncomingSymbol.GetType().Name}); keeping incoming.");
                    s_MergedSymbol = p_IncomingSymbol;
                }
            }
            else
            {
                s_MergedSymbol = p_IncomingSymbol switch
                {
                    SharedObjectSymbolFunction s_IncomingFunction => MergeFunction((SharedObjectSymbolFunction)p_OriginalSymbol, s_IncomingFunction, p_Options),
                    SharedObjectSymbolData s_IncomingData => MergeData((SharedObjectSymbolData)p_OriginalSymbol, s_IncomingData, p_Options),
                    SharedObjectSymbolStruct s_IncomingStruct => MergeStruct((SharedObjectSymbolStruct)p_OriginalSymbol, s_IncomingStruct, p_Options),
                    _ => MergeBaseSymbol(p_OriginalSymbol, p_IncomingSymbol, p_Options)
                };
            }

            // Version range always expands automatically to cover both symbols, regardless of the prompt setting
            s_MergedSymbol.MinVer = p_OriginalSymbol.MinVer < p_IncomingSymbol.MinVer ? p_OriginalSymbol.MinVer : p_IncomingSymbol.MinVer;
            s_MergedSymbol.MaxVer = p_OriginalSymbol.MaxVer > p_IncomingSymbol.MaxVer ? p_OriginalSymbol.MaxVer : p_IncomingSymbol.MaxVer;

            return s_MergedSymbol;
        }
    }
}
