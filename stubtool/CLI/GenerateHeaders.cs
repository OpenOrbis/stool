using System.Text.Json;
using CommandLine;
using stubtool.Generating;
using stubtool.Stubs;

namespace stubtool.CLI
{
    [Verb("generate-headers", HelpText = "Generates headers from json.")]
    internal class GenHeadersOptions : CommonOptions
    {
        /// <summary>
        /// Input folder directory to parse .json files from
        /// </summary>
        [Option('i', "input", Required = true, HelpText = "Input directory to parse ps4libdoc .json files from")]
        public string Input { get; set; } = string.Empty;

        /// <summary>
        /// Output folder directory to parse .json files from
        /// </summary>
        [Option('o', "output", Required = true, HelpText = "Output directory to generate headers")]
        public string Output { get; set; } = string.Empty;

    }

    internal static class GenHeadersCLI
    {
        public static int Run(GenHeadersOptions p_Options)
        {
            if (string.IsNullOrWhiteSpace(p_Options.Input))
            {
                Console.WriteLine($"Invalid input file specified.");
                return -1;
            }

            if (string.IsNullOrWhiteSpace(p_Options.Output))
            {
                // TODO: Error
                return -2;
            }

            if (!Directory.Exists(p_Options.Output))
            {
                Console.Write($"Directory {p_Options.Output} doesnt exist do you want to create one! [Y/N] ");
                string input = Console.ReadLine();

                if(input == "Y" || input == "y"){
                    Directory.CreateDirectory(p_Options.Output);
                }
                else{
                    return -6;
                }
            }

            var s_JsonContents = File.ReadAllText(p_Options.Input);
            if (string.IsNullOrWhiteSpace(s_JsonContents))
            {
                Console.WriteLine("");
                return -3;
            }

            // Read in all of our shared objects
            var s_SharedObjects = JsonSerializer.Deserialize<SharedObjectModule[]>(s_JsonContents, Utils.SerializerOptions);
            if (s_SharedObjects is null)
            {
                Console.WriteLine($"");
                return -4;
            }

            var s_Generator = new DoxygenGenerator(s_SharedObjects, p_Options.Output, p_Options.Quiet);

            if (!p_Options.Quiet)
                Console.WriteLine($"Starting generation of ({s_SharedObjects.Length}) objects.");

            // Generate the headers
            if (!s_Generator.Generate())
            {
                Console.WriteLine("There was an error generating headers.");
                return -5;
            }
            
            return 0;
        }
    }
}