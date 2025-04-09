using CommandLine;
using stubtool.Generating;
using stubtool.Stubs;
using System.Text.Json;

namespace stubtool.CLI
{
    [Verb("generate-stubs", HelpText = "Generates stubs from json.")]
    internal class GenStubsOptions : CommonOptions
    {
        /// <summary>
        /// Input stubtool .json file
        /// </summary>
        [Option('i', "input", Required = true, HelpText = "Input json file")]
        public string Input { get; set; } = string.Empty;

        /// <summary>
        /// Output folder directory to generate stubs into
        /// </summary>
        [Option('o', "output", Required = true, HelpText = "Output directory to place stubs")]
        public string Output { get; set; } = string.Empty;

        /// <summary>
        /// Create directory if it does not exist
        /// </summary>
        [Option('c', "create-directory", Default = true, HelpText = "Create output directory if it does not exist")]
        public bool CreateDirectory { get; set; } = true;
    }

    internal static class GenStubsCLI
    {
        public static int Run(GenStubsOptions p_Options)
        {
            if (string.IsNullOrWhiteSpace(p_Options.Input))
            {
                Console.WriteLine("Invalid input file specified.");
                return -1;
            }

            if (string.IsNullOrWhiteSpace(p_Options.Output))
            {
                Console.WriteLine("Invalid output directory specified.");
                return -2;
            }

            if (!Directory.Exists(p_Options.Output) && !p_Options.CreateDirectory)
            {
                Console.WriteLine($"Directory ({p_Options.Output}) does not exist.");
                return -3;
            }

            if (!Directory.Exists(p_Options.Output))
                Directory.CreateDirectory(p_Options.Output);

            var s_JsonContents = File.ReadAllText(p_Options.Input);
            if (string.IsNullOrWhiteSpace(s_JsonContents))
            {
                Console.WriteLine("Json contents is invalid.");
                return -4;
            }

            // Read in all of our shared objects
            var s_SharedObjects = JsonSerializer.Deserialize<SharedObjectModule[]>(s_JsonContents, Utils.SerializerOptions);
            if (s_SharedObjects is null)
            {
                Console.WriteLine($"");
                return -5;
            }

            var s_Generator = new StubGenerator(s_SharedObjects, p_Options.Output, p_Options.Quiet);

            if (!p_Options.Quiet)
                Console.WriteLine($"Starting generation of stubs of ({s_SharedObjects.Length}) objects.");

            if (!s_Generator.Generate())
            {
                Console.WriteLine("There was an error generating stubs.");
                return -6;
            }

            return 0;
        }
    }
}