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

return Parser.Default.ParseArguments<EncodeOptions, ParseJsonOptions>(args).MapResult(
    (EncodeOptions p_Opts) => EncodeCLI.Run(p_Opts),
    (ParseJsonOptions p_Opts) => ParseJsonCLI.Run(p_Opts),
    err => -1
    );

