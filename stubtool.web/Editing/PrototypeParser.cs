using System.Text;
using System.Text.RegularExpressions;

namespace stubtool.web.Editing;

public sealed record ParsedArgument(string ValueType, string Name, string Description);

public sealed record ParsedPrototype(string Name, string ReturnValueType, string ReturnValueDescription, string Description, IReadOnlyList<ParsedArgument> Arguments);

public sealed record PrototypeParseResult(IReadOnlyList<ParsedPrototype> Prototypes, IReadOnlyList<string> Warnings);

/// <summary>
/// Pulls function prototypes (and their doxygen comments) out of pasted C/C++ header text. It isn't a full C parser:
/// preprocessor lines, typedefs, structs and variables are skipped, and types are kept as written, formatted the way
/// the json writes them (ex: "const char*").
/// </summary>
public static partial class PrototypeParser
{
    // Removed from return types, they don't belong in the json
    private static readonly HashSet<string> s_Specifiers =
    [
        "extern", "static", "inline", "__inline", "__inline__", "__forceinline", "_Noreturn", "virtual", "explicit",
        "constexpr", "__cdecl", "__stdcall", "__fastcall", "__sysv_abi", "__ms_abi",
    ];

    // Words that are part of a type, so a parameter ending in one of these has no name (ex: "unsigned int")
    private static readonly HashSet<string> s_TypeWords =
    [
        "void", "char", "short", "int", "long", "float", "double", "signed", "unsigned", "bool", "_Bool", "wchar_t",
        "const", "volatile", "restrict", "__restrict", "struct", "union", "enum",
    ];

    // Qualifiers that can't be a type on their own, so "const T" still needs another word before a name
    private static readonly HashSet<string> s_Qualifiers = ["const", "volatile", "restrict", "__restrict", "struct", "union", "enum"];

    public static PrototypeParseResult Parse(string p_Text)
    {
        var s_Prototypes = new List<ParsedPrototype>();
        var s_Warnings = new List<string>();

        foreach (var (s_Declaration, s_Doc) in SplitDeclarations(p_Text.Replace("\r\n", "\n")))
        {
            if (TryParseDeclaration(s_Declaration, s_Doc, s_Warnings) is { } s_Prototype)
                s_Prototypes.Add(s_Prototype);
        }

        return new PrototypeParseResult(s_Prototypes, s_Warnings);
    }

    /// <summary>
    /// Splits the text into top level declarations, each with the doc comment written right before it. Comments,
    /// preprocessor lines and the bodies of functions, structs and enums are dropped, extern "C" and namespace blocks
    /// are looked into.
    /// </summary>
    private static List<(string Declaration, string Doc)> SplitDeclarations(string p_Text)
    {
        var s_Result = new List<(string, string)>();
        var s_Current = new StringBuilder();
        var s_Doc = "";
        var s_HasBody = false;
        var s_ParenDepth = 0;
        var s_AtLineStart = true;

        void Finish(bool p_IsFunctionDefinition = false)
        {
            var s_Declaration = s_Current.ToString().Trim();
            if (s_Declaration.Length > 0 && (!s_HasBody || p_IsFunctionDefinition))
                s_Result.Add((s_Declaration, s_Doc));

            s_Current.Clear();
            s_Doc = "";
            s_HasBody = false;
            s_ParenDepth = 0;
        }

        var i = 0;
        while (i < p_Text.Length)
        {
            var c = p_Text[i];

            if (c == '/' && i + 1 < p_Text.Length && (p_Text[i + 1] == '/' || p_Text[i + 1] == '*'))
            {
                var s_IsBlock = p_Text[i + 1] == '*';
                var s_End = s_IsBlock ? p_Text.IndexOf("*/", i + 2, StringComparison.Ordinal) : p_Text.IndexOf('\n', i);
                s_End = s_End < 0 ? p_Text.Length : s_End + (s_IsBlock ? 2 : 0);
                var s_Comment = p_Text[i..s_End];

                // Doc comments (/** /*! /// //!) written before a declaration describe it, "///<" ones describe the line before
                var s_IsDoc = Regex.IsMatch(s_Comment, @"^(/\*\*(?!/)|/\*!|///(?!/)|//!)") && !Regex.IsMatch(s_Comment, @"^(/\*\*|/\*!|///|//!)<");
                if (s_IsDoc && s_Current.ToString().Trim().Length == 0)
                    s_Doc = s_Doc.Length > 0 ? s_Doc + "\n" + s_Comment : s_Comment;

                // Comments separate words, "int/**/x" is "int x"
                s_Current.Append(' ');
                i = s_End;
                continue;
            }

            if (c == '#' && s_AtLineStart)
            {
                // Preprocessor line, including any backslash continued lines
                while (i < p_Text.Length && !(p_Text[i] == '\n' && p_Text[i - 1] != '\\'))
                    i++;
                continue;
            }

            if (c == '\n')
                s_AtLineStart = true;
            else if (!char.IsWhiteSpace(c))
                s_AtLineStart = false;

            if (c is '"' or '\'')
            {
                // Copied through as-is so a ; or { inside doesn't split anything (ex: extern "C" or a default argument)
                var s_Start = i++;
                while (i < p_Text.Length && p_Text[i] != c)
                    i += p_Text[i] == '\\' ? 2 : 1;
                i = Math.Min(i + 1, p_Text.Length);
                s_Current.Append(p_Text, s_Start, i - s_Start);
                continue;
            }

            switch (c)
            {
                case '(':
                    s_ParenDepth++;
                    s_Current.Append(c);
                    break;

                case ')':
                    s_ParenDepth = Math.Max(0, s_ParenDepth - 1);
                    s_Current.Append(c);
                    break;

                case ';' when s_ParenDepth == 0:
                    Finish();
                    break;

                case '{' when s_ParenDepth == 0:
                    var s_Before = s_Current.ToString().Trim();
                    if (s_Before.Length == 0 || ExternOrNamespaceRegex().IsMatch(s_Before))
                    {
                        // Look inside the block as if it were top level, its closing } is skipped below
                        s_Current.Clear();
                        s_Doc = "";
                        break;
                    }

                    i = SkipBlock(p_Text, i);
                    if (s_Before.EndsWith(')') || TrailingQualifiersRegex().IsMatch(s_Before))
                    {
                        // A function definition: its declaration is the prototype, and no ; follows
                        Finish(true);
                        continue;
                    }

                    // struct/enum/union body, the rest up to the ; (ex: typedef struct { } name;) is dropped
                    s_HasBody = true;
                    continue;

                case '}' when s_ParenDepth == 0:
                    // End of an extern "C" or namespace block
                    s_Current.Clear();
                    s_Doc = "";
                    break;

                default:
                    s_Current.Append(c);
                    break;
            }

            i++;
        }

        Finish();
        return s_Result;
    }

    /// <summary>
    /// Returns the index just after the } that closes the { at p_Open, ignoring braces in comments and strings
    /// </summary>
    private static int SkipBlock(string p_Text, int p_Open)
    {
        var s_Depth = 0;
        var i = p_Open;
        while (i < p_Text.Length)
        {
            var c = p_Text[i];
            if (c == '/' && i + 1 < p_Text.Length && p_Text[i + 1] is '/' or '*')
            {
                var s_IsBlock = p_Text[i + 1] == '*';
                var s_End = s_IsBlock ? p_Text.IndexOf("*/", i + 2, StringComparison.Ordinal) : p_Text.IndexOf('\n', i);
                i = s_End < 0 ? p_Text.Length : s_End + (s_IsBlock ? 2 : 1);
                continue;
            }

            if (c is '"' or '\'')
            {
                i++;
                while (i < p_Text.Length && p_Text[i] != c)
                    i += p_Text[i] == '\\' ? 2 : 1;
            }
            else if (c == '{')
            {
                s_Depth++;
            }
            else if (c == '}' && --s_Depth == 0)
            {
                return i + 1;
            }

            i++;
        }

        return p_Text.Length;
    }

    private static ParsedPrototype? TryParseDeclaration(string p_Declaration, string p_Doc, List<string> p_Warnings)
    {
        var s_Text = WhitespaceRegex().Replace(StripAttributes(p_Declaration), " ").Trim();

        // Not a function: typedefs (including function pointer types), variables, using/template lines
        if (!s_Text.Contains('(') || TypedefRegex().IsMatch(s_Text))
            return null;

        var s_Open = FindParameterList(s_Text);
        if (s_Open < 0)
        {
            p_Warnings.Add($"Skipped \"{Shorten(s_Text)}\": not a function prototype (function pointer variables aren't supported).");
            return null;
        }

        var s_Close = MatchingParen(s_Text, s_Open);
        var s_After = s_Text[(s_Close + 1)..].Trim();
        if (!TrailingQualifiersRegex().IsMatch(")" + s_After))
        {
            p_Warnings.Add($"Skipped \"{Shorten(s_Text)}\": unexpected \"{s_After}\" after the parameter list.");
            return null;
        }

        var s_AllTokens = Tokenize(s_Text[..s_Open]);
        if (s_AllTokens.Any(t => t is "static" or "inline" or "__inline" or "__inline__" or "__forceinline"))
        {
            // Defined in the header itself, so not something the library exports
            p_Warnings.Add($"Skipped \"{Shorten(s_Text)}\": static and inline functions aren't library exports.");
            return null;
        }

        var s_Tokens = s_AllTokens.Where(t => !s_Specifiers.Contains(t) && t != "\"C\"").ToList();
        if (s_Tokens.Count < 2 || !IsIdentifier(s_Tokens[^1]))
        {
            p_Warnings.Add($"Skipped \"{Shorten(s_Text)}\": couldn't find a return type and name.");
            return null;
        }

        var s_Name = s_Tokens[^1];
        if (s_Name.Contains("::"))
        {
            p_Warnings.Add($"{s_Name}: C++ names are mangled in the json, check the symbol name and NID.");
            s_Name = s_Name[(s_Name.LastIndexOf("::", StringComparison.Ordinal) + 2)..];
        }

        var s_ReturnType = FormatType(s_Tokens[..^1]);

        // Two type names in a row is usually an export or calling convention macro (ex: "SCE_API int")
        var s_Words = s_Tokens[..^1].Where(t => IsIdentifier(t) && !s_TypeWords.Contains(t)).ToList();
        if (s_Words.Count > 1)
            p_Warnings.Add($"{s_Name}: return type \"{s_ReturnType}\" may include a macro, check it.");
        var s_Arguments = ParseParameters(s_Name, s_Text[(s_Open + 1)..s_Close], p_Warnings);

        var (s_Description, s_ReturnDescription, s_ArgumentDescriptions) = ParseDoc(p_Doc, s_Name, s_ReturnType, s_Arguments, p_Warnings);
        s_Arguments = [.. s_Arguments.Select(a => a with { Description = s_ArgumentDescriptions.GetValueOrDefault(a.Name, "") })];

        return new ParsedPrototype(s_Name, s_ReturnType, s_ReturnDescription, s_Description, s_Arguments);
    }

    /// <summary>
    /// The ( that starts the parameter list: the first top level ( after an identifier. Returns -1 when the name is
    /// itself in parentheses, as in a function pointer variable "int (*fn)(int)".
    /// </summary>
    private static int FindParameterList(string p_Text)
    {
        var s_Open = p_Text.IndexOf('(');
        var s_Before = p_Text[..s_Open].TrimEnd();
        var s_Inside = p_Text[(s_Open + 1)..].TrimStart();
        var s_AfterName = s_Before.Length > 0 && (char.IsLetterOrDigit(s_Before[^1]) || s_Before[^1] == '_');
        return s_AfterName && !(s_Inside.Length > 0 && s_Inside[0] is '*' or '&' or '^') ? s_Open : -1;
    }

    private static int MatchingParen(string p_Text, int p_Open)
    {
        var s_Depth = 0;
        for (var i = p_Open; i < p_Text.Length; i++)
        {
            if (p_Text[i] == '(')
                s_Depth++;
            else if (p_Text[i] == ')' && --s_Depth == 0)
                return i;
        }

        return p_Text.Length - 1;
    }

    private static List<ParsedArgument> ParseParameters(string p_Function, string p_Parameters, List<string> p_Warnings)
    {
        var s_Parameters = SplitTopLevel(p_Parameters, ',').Select(p => p.Trim()).ToList();

        // "()" and "(void)" both take nothing
        if (s_Parameters is [""] or ["void"])
            return [];

        var s_Arguments = new List<ParsedArgument>();
        foreach (var s_Parameter in s_Parameters)
        {
            // Default arguments (C++) aren't kept
            var s_Text = SplitTopLevel(s_Parameter, '=')[0].Trim();

            if (s_Text == "...")
            {
                s_Arguments.Add(new ParsedArgument("...", "", ""));
                continue;
            }

            // Function pointer parameter, ex: "void (*callback)(int)". The name sits inside the parentheses.
            if (FunctionPointerRegex().Match(s_Text) is { Success: true } s_Pointer)
            {
                var s_PointerName = s_Pointer.Groups["name"].Value;
                var s_PointerType = WhitespaceRegex().Replace(s_Text.Remove(s_Pointer.Groups["name"].Index, s_PointerName.Length), " ").Replace(" )", ")");
                p_Warnings.Add($"{p_Function}: argument \"{s_PointerName}\" is a function pointer. Headers are written as \"type name\", so use a typedef for its type.");
                s_Arguments.Add(new ParsedArgument(s_PointerType, s_PointerName, ""));
                continue;
            }

            // Arrays decay to pointers in a parameter list, "char buf[64]" is "char* buf"
            var s_Arrays = ArraySuffixRegex().Match(s_Text);
            var s_ArrayCount = 0;
            if (s_Arrays.Success)
            {
                s_ArrayCount = s_Arrays.Groups[1].Captures.Count;
                if (s_ArrayCount > 1)
                    p_Warnings.Add($"{p_Function}: multi-dimensional array argument \"{s_Text}\" was turned into a pointer to pointer, check its type.");
                s_Text = s_Text[..s_Arrays.Index];
            }

            var s_Tokens = Tokenize(s_Text);
            s_Tokens.AddRange(Enumerable.Repeat("*", s_ArrayCount));

            // The last word is the name, unless it is part of the type (ex: "unsigned int", "size_t", "const char*")
            var s_Name = "";
            var s_NameIndex = s_ArrayCount > 0 ? s_Tokens.Count - s_ArrayCount - 1 : s_Tokens.Count - 1;
            if (s_NameIndex >= 1 && IsIdentifier(s_Tokens[s_NameIndex]) && !s_TypeWords.Contains(s_Tokens[s_NameIndex]) &&
                s_Tokens[..s_NameIndex].Any(t => IsIdentifier(t) && !s_Qualifiers.Contains(t)))
            {
                s_Name = s_Tokens[s_NameIndex];
                s_Tokens.RemoveAt(s_NameIndex);
            }

            s_Arguments.Add(new ParsedArgument(FormatType(s_Tokens), s_Name, ""));
        }

        // Unnamed arguments are named by position (arg0, arg1, ...) so the generated header names every parameter
        return [.. s_Arguments.Select((a, i) => a.Name.Length == 0 && a.ValueType != "..." ? a with { Name = $"arg{i}" } : a)];
    }

    /// <summary>
    /// Reads the description, return description and parameter descriptions from a doxygen comment. Accepts both
    /// "@param name text" and the "@param type name text" stubtool writes, @ or \ commands, and [in]/[out] markers.
    /// </summary>
    private static (string Description, string ReturnDescription, Dictionary<string, string> Arguments) ParseDoc(
        string p_Doc, string p_Function, string p_ReturnType, List<ParsedArgument> p_Arguments, List<string> p_Warnings)
    {
        var s_Description = new List<string>();
        var s_Return = new List<string>();
        var s_Arguments = new Dictionary<string, string>();

        // Lines a command's text continues onto, until the next command or a blank line
        List<string>? s_Continuation = null;
        string? s_ContinuedArgument = null;

        void EndArgument()
        {
            if (s_ContinuedArgument is not null && s_Continuation is not null)
                s_Arguments[s_ContinuedArgument] = string.Join(" ", s_Continuation);
            s_ContinuedArgument = null;
        }

        foreach (var s_RawLine in DocLines(p_Doc))
        {
            var s_Line = s_RawLine.Trim();
            var s_Command = DocCommandRegex().Match(s_Line);

            if (!s_Command.Success)
            {
                if (s_Line.Length == 0)
                {
                    EndArgument();
                    s_Continuation = null;
                    if (s_Description.Count > 0 && s_Description[^1].Length > 0)
                        s_Description.Add("");
                }
                else
                {
                    (s_Continuation ?? s_Description).Add(s_Line);
                }

                continue;
            }

            EndArgument();
            var s_Rest = s_Line[s_Command.Length..].Trim();
            switch (s_Command.Groups["command"].Value)
            {
                case "brief" or "details" or "short":
                    s_Continuation = null;
                    s_Description.Add(s_Rest);
                    break;

                case "return" or "returns" or "result":
                    // stubtool writes "@return type text"
                    if (s_Rest.StartsWith(p_ReturnType + " ", StringComparison.Ordinal))
                        s_Rest = s_Rest[p_ReturnType.Length..].TrimStart();
                    s_Continuation = s_Return;
                    if (s_Rest.Length > 0)
                        s_Return.Add(s_Rest);
                    break;

                case "retval":
                    s_Continuation = s_Return;
                    s_Return.Add(s_Rest);
                    break;

                case "param":
                    var s_Words = s_Rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    // The name is the first word, or a later one when the type is written first (stubtool's format)
                    var s_NameIndex = Array.FindIndex(s_Words, 0, Math.Min(s_Words.Length, 6), w => p_Arguments.Any(a => a.Name.Length > 0 && a.Name == w));
                    if (s_NameIndex < 0)
                    {
                        p_Warnings.Add($"{p_Function}: \"@param {s_Rest}\" doesn't name an argument, it was left out.");
                        s_Continuation = null;
                        break;
                    }

                    s_ContinuedArgument = s_Words[s_NameIndex];
                    s_Continuation = [string.Join(" ", s_Words[(s_NameIndex + 1)..])];
                    break;

                default:
                    // Other commands (@note, @see, ...) stay in the description as written
                    s_Continuation = null;
                    s_Description.Add(s_Line);
                    break;
            }
        }

        EndArgument();

        while (s_Description.Count > 0 && s_Description[^1].Length == 0)
            s_Description.RemoveAt(s_Description.Count - 1);

        return (string.Join("\n", s_Description), string.Join(" ", s_Return), s_Arguments);
    }

    /// <summary>
    /// The lines of a doc comment without the comment markers and leading *
    /// </summary>
    private static IEnumerable<string> DocLines(string p_Doc)
    {
        foreach (var s_Line in p_Doc.Split('\n'))
        {
            var s_Text = s_Line.Trim();
            s_Text = DocMarkerRegex().Replace(s_Text, "");
            if (s_Text.EndsWith("*/", StringComparison.Ordinal))
                s_Text = s_Text[..^2];
            yield return s_Text.TrimStart('*', ' ', '\t');
        }
    }

    /// <summary>
    /// Joins type tokens the way the json writes them: words separated by spaces, * and &amp; attached to what's before
    /// (ex: "const char*", "char* const")
    /// </summary>
    private static string FormatType(IEnumerable<string> p_Tokens)
    {
        var s_Builder = new StringBuilder();
        foreach (var s_Token in p_Tokens)
        {
            if (s_Builder.Length > 0 && s_Token is not ("*" or "&" or "&&"))
                s_Builder.Append(' ');
            s_Builder.Append(s_Token);
        }

        return s_Builder.ToString();
    }

    /// <summary>
    /// Words (including C++ qualified names and templates like std::vector&lt;int&gt;) and the * and &amp; between them
    /// </summary>
    private static List<string> Tokenize(string p_Text) => [.. TokenRegex().Matches(p_Text).Select(m => m.Value.Replace(" ", ""))];

    private static bool IsIdentifier(string p_Token) => p_Token.Length > 0 && (char.IsLetter(p_Token[0]) || p_Token[0] == '_') && !p_Token.Contains('<');

    private static List<string> SplitTopLevel(string p_Text, char p_Separator)
    {
        var s_Parts = new List<string>();
        var s_Depth = 0;
        var s_Start = 0;
        for (var i = 0; i < p_Text.Length; i++)
        {
            switch (p_Text[i])
            {
                case '(' or '[' or '<' or '{':
                    s_Depth++;
                    break;
                case ')' or ']' or '>' or '}':
                    s_Depth--;
                    break;
                default:
                    if (p_Text[i] == p_Separator && s_Depth == 0)
                    {
                        s_Parts.Add(p_Text[s_Start..i]);
                        s_Start = i + 1;
                    }
                    break;
            }
        }

        s_Parts.Add(p_Text[s_Start..]);
        return s_Parts;
    }

    /// <summary>
    /// Removes __attribute__((...)), __declspec(...), [[...]] and similar, which aren't part of the type
    /// </summary>
    private static string StripAttributes(string p_Text)
    {
        var s_Text = CppAttributeRegex().Replace(p_Text, " ");
        Match s_Match;
        while ((s_Match = AttributeRegex().Match(s_Text)).Success)
        {
            var s_Open = s_Text.IndexOf('(', s_Match.Index);
            var s_Close = MatchingParen(s_Text, s_Open);
            s_Text = s_Text[..s_Match.Index] + " " + s_Text[(s_Close + 1)..];
        }

        return s_Text;
    }

    private static string Shorten(string p_Text) => p_Text.Length > 60 ? p_Text[..57] + "..." : p_Text;

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"^(extern\s*""C(\+\+)?""|(inline\s+)?namespace(\s+[\w:]+)?)$")]
    private static partial Regex ExternOrNamespaceRegex();

    // What can follow a member function's parameter list: const, noexcept, override, = 0, -> type, ...
    [GeneratedRegex(@"\)\s*((const|volatile|noexcept(\(.*\))?|throw\(.*\)|override|final|&{1,2})\s*)*(=\s*(0|default|delete))?$|^\s*$")]
    private static partial Regex TrailingQualifiersRegex();

    [GeneratedRegex(@"^(typedef|using|template|return|static_assert)\b")]
    private static partial Regex TypedefRegex();

    [GeneratedRegex(@"\(\s*(?:\w+\s+)?[*&^]\s*(?<name>\w*)\s*\)\s*\(")]
    private static partial Regex FunctionPointerRegex();

    [GeneratedRegex(@"(\s*\[[^\]]*\])+\s*$")]
    private static partial Regex ArraySuffixRegex();

    [GeneratedRegex(@"[A-Za-z_]\w*(\s*::\s*[A-Za-z_~]\w*)*(\s*<[^;()]*>)?|\*|&&|&|""C""")]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"^[@\\](?<command>\w+)(\[[^\]]*\])?")]
    private static partial Regex DocCommandRegex();

    [GeneratedRegex(@"^(/\*\*|/\*!|///|//!)")]
    private static partial Regex DocMarkerRegex();

    [GeneratedRegex(@"\[\[.*?\]\]")]
    private static partial Regex CppAttributeRegex();

    [GeneratedRegex(@"\b(__attribute__|__attribute|__declspec|__asm__|__asm|asm|alignas|_Alignas)\s*\(")]
    private static partial Regex AttributeRegex();
}
