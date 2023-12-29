using System.Management.Automation;
using System.Text.Json;
using CommandLine;
using stubtool.Parsing;
using stubtool.Stubs;

namespace stubtool.CLI
{
    /// <summary>
    /// All of the options for the update-header verb
    /// </summary>
    [Verb("update-header", HelpText = "Updates a header definition.")]
    internal class UpdateHeaderOptions : CommonOptions
    {
        /// <summary>
        /// The input JSON file
        /// </summary>
        [Option('i', "input", HelpText = "Input json file.", Required = true)]
        public string Input { get; set; } = string.Empty;

        /// <summary>
        /// Library to search for symbol
        /// </summary>
        [Option('l', "lib", HelpText = "Library to update.", Required = true)]
        public string Library { get; set; } = string.Empty;

        /// <summary>
        /// The symbol name
        /// </summary>
        [Option('s', "symbol", HelpText = "Symbol name to search for (if id is not specified) (\"|PARSE|\" will pull the symbol name from prototype).")]
        public string Symbol { get; set; } = string.Empty;

        /// <summary>
        /// The id of the symbol
        /// </summary>
        [Option("id", HelpText = "Symbol id to search for (if symbol is not specified).")]
        public ulong Id { get; set; } = 0;

        /// <summary>
        /// Set if we will be parsing a function
        /// </summary>
        [Option("function", HelpText = "Flag must be present if parsing a function prototype.")]
        public bool Function { get; set; } = false;

        /// <summary>
        /// If we will be parsing data
        /// </summary>
        [Option("data", HelpText = "Flag must be set if parsing a data declaration.")]
        public bool Data { get; set; } = false;
        
        /// <summary>
        /// Description of this symbol
        /// </summary>
        [Option('d', "description", HelpText = "Description of data or function.")]
        public string Description { get; set; } = string.Empty;

        /// <summary>
        /// Minimum version information
        /// </summary>
        [Option('m', "minver", HelpText = "The firmware minimum version.")]
        public SemanticVersion MinVer { get; set; } = new SemanticVersion("1.0");
        
        /// <summary>
        /// The input prototype
        /// </summary>
        [Option('p', "prototype", HelpText = "Prototype string enclosed in quotes")]
        public string Prototype { get; set; } = string.Empty;
    }

    internal static class UpdateHeaderCLI
    {
        public static int Run(UpdateHeaderOptions p_Options)
        {
            if (!Validate(p_Options))
                return -1;

            var s_Parser = new PrototypeParser(p_Options.Prototype);
            if (s_Parser.IsData != p_Options.Data && !s_Parser.IsData == p_Options.Function)
            {
                Console.WriteLine("Something royally screwed up, parser and flags disagree.");
                return -2;
            }

            if (p_Options.Symbol == "|PARSE|")
            {
                if (!p_Options.Quiet)
                    Console.WriteLine($"Parsed name ({s_Parser.Name}).");
                
                p_Options.Symbol = s_Parser.Name;
            }

            var s_JsonContents = File.ReadAllText(p_Options.Input);
            if (string.IsNullOrWhiteSpace(s_JsonContents))
            {
                Console.WriteLine($"Could not read the contents of ({p_Options.Input}).");
                return -3;
            }

            var s_SharedObjects = JsonSerializer.Deserialize<SharedObject[]>(s_JsonContents, Utils.SerializerOptions);
            if (s_SharedObjects is null)
            {
                Console.WriteLine("Could not deserialize json format.");
                return -4;
            }

            bool s_HasSymbol = !string.IsNullOrWhiteSpace(p_Options.Symbol);
            bool s_HasUpdated = false;

            foreach (var l_SharedObject in s_SharedObjects)
            {
                if (s_HasUpdated)
                    break;
                foreach (var l_Module in l_SharedObject.Modules)
                {
                    if (s_HasUpdated)
                        break;

                    for (var i = 0; i < l_Module.Libraries.Count; ++i)
                    {
                        var l_Library = l_Module.Libraries[i];

                        // We only check exported libraries
                        if (!l_Library.Exported)
                            continue;
                        
                        // Validate the library by name
                        if (!l_Library.Name.Equals(p_Options.Library, StringComparison.CurrentCultureIgnoreCase))
                            continue;
                        
                        SharedObjectSymbol? l_Symbol;
                        if (s_HasSymbol)
                            l_Symbol = l_Library.Symbols.FirstOrDefault(p_Symbol => p_Symbol.Name.Equals(p_Options.Symbol, StringComparison.CurrentCulture));
                        else
                            l_Symbol = l_Library.Symbols.FirstOrDefault(p_Symbol => p_Symbol.Id == p_Options.Id);
                        
                        if (l_Symbol is null)
                            continue;

                        var s_SymbolIndex = l_Library.Symbols.IndexOf(l_Symbol);
                        if (s_SymbolIndex == -1)
                        {
                            // TODO: Error message
                            continue;
                        }

                        if (p_Options.Data)
                        {
                            var s_DataSymbol = new SharedObjectSymbolData
                            {
                                Id = l_Symbol.Id,
                                EncodedId = l_Symbol.EncodedId,
                                Name = l_Symbol.Name,
                                Description = string.IsNullOrWhiteSpace(p_Options.Description) ? l_Symbol.Description : p_Options.Description,
                                SymbolType = SharedObjectSymbolType.Data,
                                MinVer = p_Options.MinVer < l_Symbol.MinVer ? p_Options.MinVer : l_Symbol.MinVer, // TODO: Sanity Check
                                ValueType = s_Parser.ReturnType
                            };

                            l_Library.Symbols[s_SymbolIndex] = s_DataSymbol;
                            s_HasUpdated = true;
                        }
                        else if (p_Options.Function)
                        {
                            var s_FunctionSymbol = new SharedObjectSymbolFunction
                            {
                                Id = l_Symbol.Id,
                                EncodedId = l_Symbol.EncodedId,
                                Name = l_Symbol.Name,
                                Description = string.IsNullOrWhiteSpace(p_Options.Description) ? l_Symbol.Description : p_Options.Description,
                                SymbolType = SharedObjectSymbolType.Function,
                                MinVer = p_Options.MinVer < l_Symbol.MinVer ? p_Options.MinVer : l_Symbol.MinVer, // TODO: Sanity Check
                                ReturnValueType = s_Parser.ReturnType,
                                ReturnValueDescription = string.Empty,
                                Arguments = new List<SharedObjectSymbolFunctionArgument>()
                            };
                            
                            foreach (var l_Arg in s_Parser.Arguments)
                                s_FunctionSymbol.Arguments.Add(new SharedObjectSymbolFunctionArgument
                                {
                                    ValueType = l_Arg.Type,
                                    Name = l_Arg.Name
                                });

                            l_Library.Symbols[s_SymbolIndex] = s_FunctionSymbol;
                            s_HasUpdated = true;
                        }

                        if (s_HasUpdated)
                            break;
                    }
                }
            }

            if (!s_HasUpdated)
            {
                Console.WriteLine($"could not find or update symbol ({p_Options.Id}) ({p_Options.Symbol}).");
                return -5;
            }

            // Write out all of our updated json documents
            var s_OutputJsonData = JsonSerializer.Serialize(s_SharedObjects, Utils.SerializerOptions);

            // Write all of the data
            File.WriteAllText(p_Options.Input, s_OutputJsonData);

            return 0;
        }

        private static bool Validate(UpdateHeaderOptions p_Options)
        {
            // Check to make sure one, but not both of the flags are specified
            if ((p_Options.Data ^ p_Options.Function) == false)
            {
                Console.WriteLine("Flags for if this symbol is data or function cannot both be specified, or none specified.");
                return false;
            }

            // Check to make sure we have either symbol or id
            if (string.IsNullOrWhiteSpace(p_Options.Symbol) && p_Options.Id == 0)
            {
                Console.WriteLine("Symbol OR Id have to be specified.");
                return false;
            }

            // Check to make sure that don't have both
            if (!string.IsNullOrWhiteSpace(p_Options.Symbol) && p_Options.Id != 0)
            {
                Console.WriteLine("Symbol OR id have to specified, not both.");
                return false;
            }

            // Validate that the JSON file exists
            if (!File.Exists(p_Options.Input))
            {
                Console.WriteLine($"Input file: ({p_Options.Input}) cannot be found.");
                return false;
            }
            return true;
        }
    }
}