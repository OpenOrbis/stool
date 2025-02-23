// See https://aka.ms/new-console-template for more information
using CommandLine;
using System.Diagnostics;
using System.Reflection;
using stubtool.CLI;
using stubtool;

// Grab common information about the current program
var s_ToolName = Assembly.GetExecutingAssembly().GetName().Name;
var s_ToolVersion = Assembly.GetExecutingAssembly().GetName().Version;
var s_ToolVersionInformation = FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location);
var s_ToolCompanyName = s_ToolVersionInformation.CompanyName;

Console.WriteLine($"{s_ToolName} {s_ToolVersion} - {s_ToolCompanyName}");

var s_Parser = new Parser(p_Settings =>
{
    p_Settings.IgnoreUnknownArguments = true;
    p_Settings.HelpWriter = Console.Out;
});

return s_Parser.ParseArguments<EncodeOptions, ParseLibdocOptions, UpdateJsonOptions, GenHeadersOptions, UpdateHeaderOptions, ParseBinariesOptions, GenStubsOptions>(args).MapResult(
    (EncodeOptions p_Opts) => EncodeCLI.Run(p_Opts),
    (ParseLibdocOptions p_Opts) => ParseLibdocCLI.Run(p_Opts),
    (UpdateJsonOptions p_Opts) => UpdateJsonCLI.Run(p_Opts),
    (GenHeadersOptions p_Opts) => GenHeadersCLI.Run(p_Opts),
    (UpdateHeaderOptions p_Opts) => UpdateHeaderCLI.Run(p_Opts),
    (ParseBinariesOptions p_Opts) => ParseBinariesCLI.Run(p_Opts),
    (GenStubsOptions p_Opts) => GenStubsCLI.Run(p_Opts),
    err => -1
    );

