using CommandLine;

namespace stubtool.CLI
{
    /// <summary>
    /// Verb that will handle the encoding of a string to a NID
    /// </summary>
    [Verb("encode", HelpText = "Encodes a string to a Orbis NID")]
    internal class EncodeOptions : CommonOptions
    {
        /// <summary>
        /// Name to be converted to a NID
        /// </summary>
        [Option('n', "name", HelpText = "Name to encode to NID", Required = true)]
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    /// This class holds the functionality for this CLI option
    /// </summary>
    internal static class EncodeCLI
    {
        /// <summary>
        /// This function executes when the specific verb for encode is passed
        /// </summary>
        /// <param name="p_Options">The encode cli options</param>
        /// <returns>0 on success, negative number otherwise</returns>
        public static int Run(EncodeOptions p_Options)
        {
            // Validate that we have some kind of string before encoding
            if (string.IsNullOrWhiteSpace(p_Options.Name))
            {
                Console.WriteLine("Cannot encode empty name to NID.");
                return -1;
            }

            // If we are running in quiet mode, then don't add the extra text (helps with scripting)
            if (p_Options.Quiet)
                Console.WriteLine(Utils.EncodeName(p_Options.Name));
            else
                Console.WriteLine($"{p_Options.Name} : {Utils.EncodeName(p_Options.Name)}");

            return 0;
        }
    }
}
