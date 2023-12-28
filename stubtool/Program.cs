// See https://aka.ms/new-console-template for more information
using CommandLine;
using System.Diagnostics;
using System.Reflection;
using stubtool.CLI;

// Grab common information about the current program
var s_ToolName = Assembly.GetExecutingAssembly().GetName().Name;
var s_ToolVersion = Assembly.GetExecutingAssembly().GetName().Version;
var s_ToolVersionInformation = FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location);
var s_ToolCompanyName = s_ToolVersionInformation.CompanyName;

Console.WriteLine($"{s_ToolName} {s_ToolVersion} - {s_ToolCompanyName}");

var s_Parser = new Parser(p_Settings =>
{
    p_Settings.IgnoreUnknownArguments = true;
});

return s_Parser.ParseArguments<EncodeOptions, ParseJsonOptions, UpdateJsonOptions, GenHeadersOptions, UpdateHeaderOptions>(args).MapResult(
    (EncodeOptions p_Opts) => EncodeCLI.Run(p_Opts),
    (ParseJsonOptions p_Opts) => ParseJsonCLI.Run(p_Opts),
    (UpdateJsonOptions p_Opts) => UpdateJsonCLI.Run(p_Opts),
    (GenHeadersOptions p_Opts) => GenHeadersCLI.Run(p_Opts),
    (UpdateHeaderOptions p_Opts) => UpdateHeaderCLI.Run(p_Opts),
    err => -1
    );

