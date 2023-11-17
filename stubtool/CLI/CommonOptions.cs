using CommandLine;

namespace stubtool.CLI
{
    internal class CommonOptions
    {
        public const string c_CommonOptionsGroup = "Common Options";

        [Option('q', "quiet", Default = false, Group = c_CommonOptionsGroup, HelpText = "Silences the output from the tool unless there was an error.")]
        public bool Quiet { get; set; }
    }
}
