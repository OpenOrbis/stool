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

        [Option('c', "create-directory", Default = true, HelpText = "Create output directory if it does not exist")]
        public bool CreateDirectory { get; set; } = true;
    }

    internal static class GenHeadersCLI
    {
        public static int Run(GenHeadersOptions p_Options)
        {
            // Validate input directory
            if (string.IsNullOrWhiteSpace(p_Options.Input))
            {
                Console.WriteLine("Invalid input file specified.");
                return -1;
            }

            // Validate output directory
            if (string.IsNullOrWhiteSpace(p_Options.Output))
            {
                Console.WriteLine("Invalid output directory specified.");
                return -2;
            }

            // Validate that the directory exists AND that create directory is not
            if (!Directory.Exists(p_Options.Output) && !p_Options.CreateDirectory)
            {
                Console.WriteLine($"Directory does not exist ({p_Options.Output}).");
                return -3;
            }

            // Create the directory if it does not exist
            if (!Directory.Exists(p_Options.Output))
                Directory.CreateDirectory(p_Options.Output);

            // Read all of the files
            var s_JsonContents = File.ReadAllText(p_Options.Input);
            if (string.IsNullOrWhiteSpace(s_JsonContents))
            {
                Console.WriteLine("Invalid input file contents.");
                return -4;
            }

            // Read in all of our shared objects
            var s_SharedObjects = JsonSerializer.Deserialize<SharedObjectModule[]>(s_JsonContents, Utils.SerializerOptions);
            if (s_SharedObjects is null)
            {
                Console.WriteLine($"Could not parse the input file contents.");
                return -5;
            }

            // Create a new Doxygen generator
            var s_Generator = new DoxygenGenerator(s_SharedObjects, p_Options.Output, p_Options.Quiet);

            // Write a log
            if (!p_Options.Quiet)
                Console.WriteLine($"Starting generation of ({s_SharedObjects.Length}) objects.");

            // Generate the headers
            if (!s_Generator.Generate())
            {
                Console.WriteLine("There was an error generating headers.");
                return -6;
            }
            
            return 0;
        }
    }
}