using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace stubtool.Parsing
{
    /// <summary>
    /// 
    /// </summary>
    public class PrototypeArg
    {
        /// <summary>
        /// 
        /// </summary>
        public string Type { get; set; } = string.Empty;

        /// <summary>
        /// 
        /// </summary>
        public string Name { get; set; } = string.Empty;
    }

    /// <summary>
    /// 
    /// </summary>
    public class PrototypeParser
    {
        /// <summary>
        /// 
        /// </summary>
        public string ReturnType { get; set; } = string.Empty;
        /// <summary>
        /// 
        /// </summary>
        public string DeclaringType { get; set; } = string.Empty; // For C++, might be null for C
        /// <summary>
        /// 
        /// </summary>
        public string Name { get; set; } = string.Empty;
        /// <summary>
        /// 
        /// </summary>
        public List<PrototypeArg> Arguments { get; set; } = new List<PrototypeArg>();

        /// <summary>
        /// After parsing is the class representing data?
        /// </summary>
        public bool IsData { get; protected set; } = false;

        /// <summary>
        /// Creates a new prototype parser with a specified prototype string
        /// </summary>
        /// <param name="p_Prototype">Input string</param>
        public PrototypeParser(string p_Prototype)
        {
            Arguments = new List<PrototypeArg>();
            ParsePrototype(p_Prototype);
        }

        private void ParsePrototype(string p_Prototype)
        {
            // Regular expression to match C/C++ function prototypes
            var s_Regex = new Regex(@"(\w+)\s+([:\w]*::)?(\w+)\((.*)\)");
            var s_Match = s_Regex.Match(p_Prototype);

            if (!s_Match.Success)
            {
                ParseDataDeclaration(p_Prototype);
                return;
            }

            ReturnType = s_Match.Groups[1].Value;
            DeclaringType = s_Match.Groups[2].Value.TrimEnd(':', ':');
            Name = s_Match.Groups[3].Value;

            var s_Args = s_Match.Groups[4].Value.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (var l_ArgIndex = 0; l_ArgIndex < s_Args.Length; ++l_ArgIndex)
            {
                var l_Arg = s_Args[l_ArgIndex];

                var s_Parts = l_Arg.Trim().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (s_Parts.Length == 1)
                {
                    Arguments.Add(new PrototypeArg
                    {
                        Type = s_Parts[0],
                        Name = s_Parts[0] == "void" ? string.Empty : $"arg{l_ArgIndex}"
                    });
                } 
                else if (s_Parts.Length >= 2) // Assuming each argument is in 'type name' format
                {
                    // Arguments.Add(new PrototypeArg { Type = s_Parts[0], Name = s_Parts[1] });
                    Arguments.Add(new PrototypeArg
                    {
                        Type = string.Join(" ", s_Parts.Take(s_Parts.Length - 1)),
                        Name = s_Parts.Last()
                    });
                }
                else
                {
                    // Handle other cases or throw an exception

                        throw new Exception("asdasdas");
                }
            }

            IsData = false;
        }

        private void ParseDataDeclaration(string p_Declaration)
        {
            var s_DataRegex = new Regex(@"(\w+)\s+(\w+);");
            var s_DataMatch = s_DataRegex.Match(p_Declaration);

            if (!s_DataMatch.Success)
                throw new ArgumentException("Invalid function prototype or data declaration format.");

            ReturnType = s_DataMatch.Groups[1].Value; // Type of the data
            Name = s_DataMatch.Groups[2].Value; // Name of the data

            IsData = true;
        }
    }
}