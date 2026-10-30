using System.Text.RegularExpressions;

namespace stubtool.web.Mangling;

/// <summary>
/// Demangles Itanium C++ ABI names (GCC, Clang and the PS4 toolchain, names starting with _Z). Output matches GNU
/// c++filt. Expressions in template arguments (X...E) and decltype aren't supported.
/// </summary>
public sealed partial class ItaniumDemangler
{
    private static readonly CppPrintStyle s_Style = CppPrintStyle.Itanium;

    private static readonly CppName StdName = new(new NamePart("std"));

    private readonly string m_Text;
    private readonly NestingLimit m_Nesting = new();
    private int m_Pos;

    /// <summary>Substitution candidates, either a CppName (a prefix) or a CppType</summary>
    private readonly List<object> m_Subs = [];

    /// <summary>The template arguments T_, T0_ ... refer to</summary>
    private List<CppType> m_TemplateParams = [];

    private ItaniumDemangler(string p_Text, int p_Start)
    {
        m_Text = p_Text;
        m_Pos = p_Start;
    }

    public static bool IsMangled(string p_Name) => p_Name.StartsWith("_Z") || p_Name.StartsWith("__Z");

    /// <summary>
    /// Returns the demangled name, or throws a FormatException saying where the name stopped making sense
    /// </summary>
    public static string Demangle(string p_Name)
    {
        var s_Name = p_Name.Trim();
        NestingLimit.CheckLength(s_Name);
        if (!IsMangled(s_Name))
            throw new FormatException("Itanium names start with _Z.");

        // Compiler generated clones, ex: "_Z3foov.constprop.0" is "foo() [clone .constprop.0]"
        var s_Clones = "";
        if (CloneSuffixRegex().Match(s_Name) is { Success: true } s_Clone)
        {
            s_Clones = string.Concat(CloneRegex().Matches(s_Clone.Value).Select(m => $" [clone {m.Value}]"));
            s_Name = s_Name[..s_Clone.Index];
        }

        var s_Demangler = new ItaniumDemangler(s_Name, s_Name.StartsWith("__Z") ? 3 : 2);
        var s_Result = s_Demangler.ParseEncoding();
        if (s_Demangler.m_Pos != s_Name.Length)
            s_Demangler.Fail("unexpected characters at the end");

        return s_Result + s_Clones;
    }

    public static bool TryDemangle(string p_Name, out string p_Result, out string? p_Error)
    {
        try
        {
            p_Result = Demangle(p_Name);
            p_Error = null;
            return true;
        }
        catch (FormatException s_Exception)
        {
            p_Result = "";
            p_Error = s_Exception.Message;
            return false;
        }
    }

    #region Encoding

    private sealed record NameInfo(CvQuals Quals, string RefQualifier, bool EndsWithTemplateArgs, bool IsCtorDtorOrConversion);

    private string ParseEncoding()
    {
        using var s_Nesting = m_Nesting.Enter();
        if (Peek() is 'T' or 'G')
            return ParseSpecialName();

        var (s_Name, s_Info) = ParseName(true);
        var s_PrintedName = CppPrinter.PrintName(s_Name, s_Style);

        // Data, or the end of a local name's function
        if (AtEnd || Peek() is 'E' or '.')
            return s_PrintedName;

        // Template functions (but not constructors, destructors or conversion operators) encode their return type first
        var s_Return = s_Info.EndsWithTemplateArgs && !s_Info.IsCtorDtorOrConversion ? ParseType() : null;
        var (s_Params, s_Variadic) = ParseBareFunctionType();
        var s_Function = new FunctionType(s_Return, s_Params, s_Variadic, s_Info.Quals, s_Info.RefQualifier);
        return CppPrinter.Print(s_Function, s_PrintedName, s_Style);
    }

    private (List<CppType> Params, bool Variadic) ParseBareFunctionType()
    {
        var s_Params = new List<CppType>();
        var s_Variadic = false;
        while (!AtEnd && Peek() is not ('E' or '.'))
        {
            if (Consume('z'))
            {
                s_Variadic = true;
                continue;
            }

            s_Params.Add(ParseType());
        }

        // "v" alone is an empty parameter list
        if (s_Params is [BuiltinType { Name: "void" }])
            s_Params.Clear();

        return (s_Params, s_Variadic);
    }

    private string ParseSpecialName()
    {
        if (Consume("TV"))
            return "vtable for " + PrintType(ParseType());
        if (Consume("TT"))
            return "VTT for " + PrintType(ParseType());
        if (Consume("TI"))
            return "typeinfo for " + PrintType(ParseType());
        if (Consume("TS"))
            return "typeinfo name for " + PrintType(ParseType());
        if (Consume("TH"))
            return "TLS init function for " + CppPrinter.PrintName(ParseName(false).Name, s_Style);
        if (Consume("TW"))
            return "TLS wrapper function for " + CppPrinter.PrintName(ParseName(false).Name, s_Style);
        if (Consume("TC"))
        {
            var s_Derived = ParseType();
            ParseNumber(true);
            Expect('_');
            var s_Base = ParseType();
            return $"construction vtable for {PrintType(s_Base)}-in-{PrintType(s_Derived)}";
        }
        if (Consume("Tc"))
        {
            ParseCallOffset();
            ParseCallOffset();
            return "covariant return thunk to " + ParseEncoding();
        }
        if (Consume('T'))
        {
            // Th <offset> _ or Tv <offset> _ <offset> _
            var s_Virtual = Peek() == 'v';
            ParseCallOffset();
            return (s_Virtual ? "virtual thunk to " : "non-virtual thunk to ") + ParseEncoding();
        }
        if (Consume("GV"))
            return "guard variable for " + CppPrinter.PrintName(ParseName(false).Name, s_Style);
        if (Consume("GR"))
        {
            var s_Name = CppPrinter.PrintName(ParseName(false).Name, s_Style);
            var s_Index = Peek() == '_' ? 0 : ParseSequenceId() + 1;
            Expect('_');
            return $"reference temporary #{s_Index} for {s_Name}";
        }
        if (Consume("GTt"))
            return "transaction clone for " + ParseEncoding();

        Fail("unknown special name");
        return "";
    }

    private void ParseCallOffset()
    {
        if (Consume('h'))
        {
            ParseNumber(true);
            Expect('_');
        }
        else if (Consume('v'))
        {
            ParseNumber(true);
            Expect('_');
            ParseNumber(true);
            Expect('_');
        }
        else
        {
            Fail("expected a thunk offset");
        }
    }

    #endregion

    #region Names

    private (CppName Name, NameInfo Info) ParseName(bool p_IsEncoding)
    {
        using var s_Nesting = m_Nesting.Enter();
        if (Peek() == 'N')
            return ParseNestedName(p_IsEncoding);
        if (Peek() == 'Z')
            return ParseLocalName(p_IsEncoding);

        CppName s_Name;
        if (Peek() == 'S' && Peek(1) != 't')
        {
            // <substitution> <template-args>
            s_Name = SubstitutionAsName(ParseSubstitution());
            if (Peek() != 'I')
                Fail("expected template arguments after a substitution");
        }
        else
        {
            var s_Std = Consume("St");
            var (s_Part, s_IsConversion) = ParseUnqualifiedName(null);
            s_Name = s_Std ? StdName.Append(s_Part) : new CppName(s_Part);
            if (Peek() != 'I')
                return (s_Name, new NameInfo(CvQuals.None, "", false, s_IsConversion));

            // <unscoped-template-name> is a substitution candidate
            m_Subs.Add(s_Name);
        }

        s_Name = s_Name.WithLastArgs(ParseTemplateArgs(p_IsEncoding));
        return (s_Name, new NameInfo(CvQuals.None, "", true, false));
    }

    private (CppName Name, NameInfo Info) ParseNestedName(bool p_IsEncoding)
    {
        Expect('N');
        var s_Quals = ParseCvQuals();
        var s_Ref = Consume('R') ? "&" : Consume('O') ? "&&" : "";

        CppName? s_SoFar = null;
        var s_EndsWithArgs = false;
        var s_IsSpecial = false;
        var s_Pushed = 0;

        while (!Consume('E'))
        {
            if (AtEnd)
                Fail("unterminated nested name");

            if (s_SoFar is null && Consume("St"))
            {
                s_SoFar = StdName;
                continue;
            }

            if (Peek() == 'S' && s_SoFar is null)
            {
                s_SoFar = SubstitutionAsName(ParseSubstitution());
                continue;
            }

            if (Peek() == 'T' && Peek(1) is '_' or (>= '0' and <= '9'))
            {
                s_SoFar = TypeAsName(ParseTemplateParam());
                s_EndsWithArgs = false;
                m_Subs.Add(s_SoFar);
                s_Pushed++;
                continue;
            }

            if (Peek() == 'I')
            {
                if (s_SoFar is null)
                    Fail("template arguments without a name");
                s_SoFar = s_SoFar!.WithLastArgs(ParseTemplateArgs(p_IsEncoding));
                s_EndsWithArgs = true;
                m_Subs.Add(s_SoFar);
                s_Pushed++;
                continue;
            }

            if (Peek() == 'D' && Peek(1) is 't' or 'T')
                Fail("decltype isn't supported");

            var (s_Part, s_Special) = ParseUnqualifiedName(s_SoFar);
            s_SoFar = s_SoFar is null ? new CppName(s_Part) : s_SoFar.Append(s_Part);
            s_EndsWithArgs = false;
            s_IsSpecial = s_Special;
            m_Subs.Add(s_SoFar);
            s_Pushed++;
        }

        if (s_SoFar is null || s_Pushed == 0)
            Fail("empty nested name");

        // The full name isn't a substitution candidate itself, a type adds it as a type
        m_Subs.RemoveAt(m_Subs.Count - 1);
        return (s_SoFar!, new NameInfo(s_Quals, s_Ref, s_EndsWithArgs, s_IsSpecial && !s_EndsWithArgs));
    }

    private (CppName Name, NameInfo Info) ParseLocalName(bool p_IsEncoding)
    {
        Expect('Z');
        var s_Function = ParseEncoding();
        Expect('E');

        if (Consume('s'))
        {
            ParseDiscriminator();
            return (new CppName(new NamePart(s_Function), new NamePart("string literal")), new NameInfo(CvQuals.None, "", false, false));
        }

        var s_Prefix = new NamePart(s_Function);
        if (Consume('d'))
        {
            // Default argument: Zd [number] _ name
            var s_Index = Peek() == '_' ? 0 : ParseNumber(false) + 1;
            Expect('_');
            var (s_Entity, s_EntityInfo) = ParseName(p_IsEncoding);
            return (new CppName([s_Prefix, new NamePart($"{{default arg#{s_Index + 1}}}"), .. s_Entity.Parts]), s_EntityInfo);
        }

        var (s_Name, s_Info) = ParseName(p_IsEncoding);
        ParseDiscriminator();
        return (new CppName([s_Prefix, .. s_Name.Parts]), s_Info);
    }

    private void ParseDiscriminator()
    {
        if (!Consume('_'))
            return;
        if (Consume('_'))
        {
            ParseNumber(false);
            Expect('_');
        }
        else
        {
            ParseNumber(false);
        }
    }

    /// <summary>
    /// Returns the name part, and whether it is a constructor, destructor or conversion operator (which have no
    /// return type in a template function's encoding)
    /// </summary>
    private (NamePart Part, bool IsSpecial) ParseUnqualifiedName(CppName? p_Scope)
    {
        var c = Peek();
        NamePart s_Part;
        var s_IsSpecial = false;

        if (char.IsAsciiDigit(c))
        {
            s_Part = new NamePart(ParseSourceName());
        }
        else if (c == 'L' && char.IsAsciiDigit(Peek(1)))
        {
            // Internal linkage (static) name
            m_Pos++;
            s_Part = new NamePart(ParseSourceName());
        }
        else if (c == 'C' && Peek(1) is '1' or '2' or '3' or '4' or '5' or 'I')
        {
            if (p_Scope is null)
                Fail("constructor without a class");
            m_Pos++;
            if (Consume('I'))
            {
                // Inheriting constructor: CI1 <base class>
                m_Pos++;
                ParseType();
            }
            else
            {
                m_Pos++;
            }
            s_Part = new NamePart(p_Scope!.Last.BaseName);
            s_IsSpecial = true;
        }
        else if (c == 'D' && Peek(1) is '0' or '1' or '2' or '4' or '5')
        {
            if (p_Scope is null)
                Fail("destructor without a class");
            m_Pos += 2;
            s_Part = new NamePart("~" + p_Scope!.Last.BaseName);
            s_IsSpecial = true;
        }
        else if (c == 'U' && Peek(1) == 't')
        {
            m_Pos += 2;
            var s_Index = Peek() == '_' ? 1 : ParseNumber(false) + 2;
            Expect('_');
            s_Part = new NamePart($"{{unnamed type#{s_Index}}}");
        }
        else if (c == 'U' && Peek(1) == 'l')
        {
            m_Pos += 2;
            var (s_Params, s_Variadic) = ParseLambdaParams();
            var s_Index = Peek() == '_' ? 1 : ParseNumber(false) + 2;
            Expect('_');
            s_Part = new NamePart($"{{lambda({CppPrinter.PrintParams(s_Params, s_Variadic, s_Style)})#{s_Index}}}");
        }
        else if (char.IsAsciiLetterLower(c))
        {
            (s_Part, s_IsSpecial) = ParseOperatorName();
        }
        else
        {
            Fail("expected a name");
            return default;
        }

        // ABI tags, ex: B5cxx11 is [abi:cxx11]
        while (Peek() == 'B' && char.IsAsciiDigit(Peek(1)))
        {
            m_Pos++;
            s_Part = s_Part with { Text = s_Part.Text + "[abi:" + ParseSourceName() + "]" };
        }

        return (s_Part, s_IsSpecial);
    }

    private (List<CppType> Params, bool Variadic) ParseLambdaParams()
    {
        var s_Params = new List<CppType>();
        var s_Variadic = false;
        while (!Consume('E'))
        {
            if (AtEnd)
                Fail("unterminated lambda");
            if (Consume('z'))
                s_Variadic = true;
            else
                s_Params.Add(ParseType());
        }

        if (s_Params is [BuiltinType { Name: "void" }])
            s_Params.Clear();
        return (s_Params, s_Variadic);
    }

    private static readonly Dictionary<string, string> s_Operators = new()
    {
        ["nw"] = "new", ["na"] = "new[]", ["dl"] = "delete", ["da"] = "delete[]", ["ps"] = "+", ["ng"] = "-", ["ad"] = "&",
        ["de"] = "*", ["co"] = "~", ["pl"] = "+", ["mi"] = "-", ["ml"] = "*", ["dv"] = "/", ["rm"] = "%", ["an"] = "&",
        ["or"] = "|", ["eo"] = "^", ["aS"] = "=", ["pL"] = "+=", ["mI"] = "-=", ["mL"] = "*=", ["dV"] = "/=", ["rM"] = "%=",
        ["aN"] = "&=", ["oR"] = "|=", ["eO"] = "^=", ["ls"] = "<<", ["rs"] = ">>", ["lS"] = "<<=", ["rS"] = ">>=",
        ["eq"] = "==", ["ne"] = "!=", ["lt"] = "<", ["gt"] = ">", ["le"] = "<=", ["ge"] = ">=", ["ss"] = "<=>", ["nt"] = "!",
        ["aa"] = "&&", ["oo"] = "||", ["pp"] = "++", ["mm"] = "--", ["cm"] = ",", ["pm"] = "->*", ["pt"] = "->",
        ["cl"] = "()", ["ix"] = "[]", ["qu"] = "?", ["aw"] = "co_await",
    };

    public static IReadOnlyDictionary<string, string> Operators => s_Operators;

    private (NamePart Part, bool IsConversion) ParseOperatorName()
    {
        if (Consume("cv"))
            return (new NamePart("operator " + PrintType(ParseType())), true);

        if (Consume("li"))
            return (new NamePart("operator\"\" " + ParseSourceName()), false);

        if (Peek() == 'v' && char.IsAsciiDigit(Peek(1)))
        {
            m_Pos += 2;
            return (new NamePart("operator " + ParseSourceName()), false);
        }

        if (m_Pos + 2 <= m_Text.Length && s_Operators.TryGetValue(m_Text.Substring(m_Pos, 2), out var s_Operator))
        {
            m_Pos += 2;
            // "operator new", but "operator+"
            return (new NamePart(char.IsAsciiLetter(s_Operator[0]) ? "operator " + s_Operator : "operator" + s_Operator), false);
        }

        Fail("unknown operator");
        return default;
    }

    private string ParseSourceName()
    {
        var s_Length = ParseNumber(false);
        if (s_Length <= 0 || m_Pos + s_Length > m_Text.Length)
            Fail("bad name length");

        var s_Name = m_Text.Substring(m_Pos, (int)s_Length);
        m_Pos += (int)s_Length;
        return s_Name.StartsWith("_GLOBAL__N") ? "(anonymous namespace)" : s_Name;
    }

    #endregion

    #region Template arguments

    private List<CppType> ParseTemplateArgs(bool p_TagTemplates)
    {
        Expect('I');
        var s_Args = new List<CppType>();
        while (!Consume('E'))
        {
            if (AtEnd)
                Fail("unterminated template arguments");
            s_Args.Add(ParseTemplateArg());
        }

        // The innermost template arguments of the function's own name are what T_ refers to in its signature
        if (p_TagTemplates)
            m_TemplateParams = s_Args;

        return s_Args;
    }

    private CppType ParseTemplateArg()
    {
        switch (Peek())
        {
            case 'L':
                return ParseExprPrimary();

            case 'J':
            {
                // Argument pack, printed as its arguments separated by commas
                m_Pos++;
                var s_Args = new List<CppType>();
                while (!Consume('E'))
                {
                    if (AtEnd)
                        Fail("unterminated argument pack");
                    s_Args.Add(ParseTemplateArg());
                }
                return new PackType(s_Args);
            }

            case 'X':
                Fail("expressions in template arguments aren't supported");
                return null!;

            default:
                return ParseType();
        }
    }

    private CppType ParseExprPrimary()
    {
        Expect('L');

        if (Consume("_Z") || Consume('Z'))
        {
            var s_Encoding = ParseEncoding();
            Expect('E');
            return new LiteralType(s_Encoding);
        }

        var s_Type = ParseType();
        var s_Negative = Consume('n');
        var s_Start = m_Pos;
        while (!AtEnd && Peek() != 'E')
            m_Pos++;
        var s_Value = (s_Negative ? "-" : "") + m_Text[s_Start..m_Pos];
        Expect('E');

        return s_Type switch
        {
            BuiltinType { Name: "bool" } => new LiteralType(s_Value == "0" ? "false" : "true"),
            BuiltinType { Name: "decltype(nullptr)" } when s_Value.Length == 0 => new LiteralType("nullptr"),
            BuiltinType { Name: "int" } => new LiteralType(s_Value),
            BuiltinType { Name: "unsigned int" } => new LiteralType(s_Value + "u"),
            BuiltinType { Name: "long" } => new LiteralType(s_Value + "l"),
            BuiltinType { Name: "unsigned long" } => new LiteralType(s_Value + "ul"),
            BuiltinType { Name: "long long" } => new LiteralType(s_Value + "ll"),
            BuiltinType { Name: "unsigned long long" } => new LiteralType(s_Value + "ull"),
            _ => new LiteralType($"({PrintType(s_Type)}){s_Value}"),
        };
    }

    private CppType ParseTemplateParam()
    {
        Expect('T');
        var s_Index = Peek() == '_' ? 0 : ParseNumber(false) + 1;
        Expect('_');

        if (s_Index >= m_TemplateParams.Count)
            Fail($"template parameter T{(s_Index == 0 ? "" : s_Index - 1)}_ isn't defined");

        return m_TemplateParams[(int)s_Index];
    }

    #endregion

    #region Types

    private static readonly Dictionary<char, string> s_Builtins = new()
    {
        ['v'] = "void", ['w'] = "wchar_t", ['b'] = "bool", ['c'] = "char", ['a'] = "signed char", ['h'] = "unsigned char",
        ['s'] = "short", ['t'] = "unsigned short", ['i'] = "int", ['j'] = "unsigned int", ['l'] = "long",
        ['m'] = "unsigned long", ['x'] = "long long", ['y'] = "unsigned long long", ['n'] = "__int128",
        ['o'] = "unsigned __int128", ['f'] = "float", ['d'] = "double", ['e'] = "long double", ['g'] = "__float128",
    };

    private static readonly Dictionary<char, string> s_DBuiltins = new()
    {
        ['d'] = "decimal64", ['e'] = "decimal128", ['f'] = "decimal32", ['h'] = "half", ['i'] = "char32_t",
        ['s'] = "char16_t", ['u'] = "char8_t", ['a'] = "auto", ['c'] = "decltype(auto)", ['n'] = "decltype(nullptr)",
    };

    public static IReadOnlyDictionary<char, string> Builtins => s_Builtins;
    public static IReadOnlyDictionary<char, string> DBuiltins => s_DBuiltins;

    private CppType ParseType()
    {
        using var s_Nesting = m_Nesting.Enter();
        if (AtEnd)
            Fail("expected a type");

        var c = Peek();
        if (s_Builtins.TryGetValue(c, out var s_Builtin))
        {
            m_Pos++;
            return new BuiltinType(s_Builtin);
        }

        CppType s_Type;
        switch (c)
        {
            case 'z':
                m_Pos++;
                return new BuiltinType("...");

            case 'u':
                m_Pos++;
                s_Type = new BuiltinType(ParseSourceName());
                break;

            case 'r' or 'V' or 'K':
            {
                var s_Quals = ParseCvQuals();
                var s_Inner = ParseType();
                s_Type = s_Inner is FunctionType s_Function ? s_Function with { Quals = s_Quals } : new QualifiedType(s_Inner, s_Quals);
                break;
            }

            case 'P':
                m_Pos++;
                s_Type = new PointerType(ParseType());
                break;

            case 'R' or 'O':
                m_Pos++;
                s_Type = new ReferenceType(ParseType(), c == 'O');
                break;

            case 'C' or 'G':
                m_Pos++;
                s_Type = new LiteralType(PrintType(ParseType()) + (c == 'C' ? " _Complex" : " _Imaginary"));
                break;

            case 'F':
                s_Type = ParseFunctionType();
                break;

            case 'A':
            {
                m_Pos++;
                var s_Start = m_Pos;
                while (!AtEnd && Peek() != '_')
                    m_Pos++;
                var s_Size = m_Text[s_Start..m_Pos];
                Expect('_');
                s_Type = new ArrayType(ParseType(), s_Size);
                break;
            }

            case 'M':
            {
                m_Pos++;
                var s_Class = ParseType();
                s_Type = new MemberPointerType(s_Class, ParseType());
                break;
            }

            case 'T' when Peek(1) is 's' or 'u' or 'e':
                // Elaborated type specifier (struct/union/enum), printed the same as the plain name
                m_Pos += 2;
                s_Type = new NamedType(ParseName(false).Name);
                break;

            case 'T':
                s_Type = ParseTemplateParam();
                if (Peek() == 'I')
                {
                    m_Subs.Add(s_Type);
                    s_Type = new NamedType(TypeAsName(s_Type).WithLastArgs(ParseTemplateArgs(false)));
                }
                break;

            case 'S' when Peek(1) != 't':
            {
                var s_Substitution = ParseSubstitution();
                if (Peek() != 'I')
                    return SubstitutionAsType(s_Substitution);

                s_Type = new NamedType(SubstitutionAsName(s_Substitution).WithLastArgs(ParseTemplateArgs(false)));
                break;
            }

            case 'D':
            {
                var d = Peek(1);
                if (s_DBuiltins.TryGetValue(d, out var s_DBuiltin))
                {
                    m_Pos += 2;
                    return new BuiltinType(s_DBuiltin);
                }

                if (d == 'F')
                {
                    // _FloatN
                    m_Pos += 2;
                    var s_Bits = ParseNumber(false);
                    Expect('_');
                    return new BuiltinType($"_Float{s_Bits}");
                }

                if (d == 'p')
                {
                    // Expanding a known argument pack repeats the pattern for each of its types, ex: Dp RT_ with <int, char> is "int&, char&"
                    m_Pos += 2;
                    var s_Pattern = ParseType();
                    s_Type = FindPack(s_Pattern) is { } s_Pack
                        ? new PackType([.. s_Pack.Elements.Select(e => ReplacePack(s_Pattern, s_Pack, e))])
                        : new PackExpansionType(s_Pattern);
                    break;
                }

                if (d is 'o' or 'O' or 'w' or 'x')
                {
                    // Exception specification on a function type, ignored in the output like c++filt does for Do
                    m_Pos += 2;
                    if (d == 'O')
                    {
                        Fail("noexcept expressions aren't supported");
                    }
                    else if (d == 'w')
                    {
                        while (!Consume('E'))
                            ParseType();
                    }
                    return ParseType();
                }

                Fail(d is 't' or 'T' ? "decltype isn't supported" : "vector and other D types aren't supported");
                return null!;
            }

            case 'U':
            {
                // Vendor qualifier, ex: U8__vector
                m_Pos++;
                var s_Qualifier = ParseSourceName();
                var s_Inner = ParseType();
                s_Type = new LiteralType(PrintType(s_Inner) + " " + s_Qualifier);
                break;
            }

            default:
                // <class-enum-type>, a name
                if (!(char.IsAsciiDigit(c) || c is 'N' or 'Z' or 'S'))
                    Fail($"unknown type '{c}'");
                s_Type = new NamedType(ParseName(false).Name);
                break;
        }

        m_Subs.Add(s_Type);
        return s_Type;
    }

    private static PackType? FindPack(CppType p_Type) => p_Type switch
    {
        PackType s_Pack => s_Pack,
        QualifiedType s_Qualified => FindPack(s_Qualified.Inner),
        PointerType s_Pointer => FindPack(s_Pointer.Pointee),
        ReferenceType s_Reference => FindPack(s_Reference.Referee),
        _ => null,
    };

    private static CppType ReplacePack(CppType p_Type, PackType p_Pack, CppType p_Element) => p_Type switch
    {
        _ when p_Type == p_Pack => p_Element,
        QualifiedType s_Qualified => s_Qualified with { Inner = ReplacePack(s_Qualified.Inner, p_Pack, p_Element) },
        PointerType s_Pointer => s_Pointer with { Pointee = ReplacePack(s_Pointer.Pointee, p_Pack, p_Element) },
        ReferenceType s_Reference => s_Reference with { Referee = ReplacePack(s_Reference.Referee, p_Pack, p_Element) },
        _ => p_Type,
    };

    private FunctionType ParseFunctionType()
    {
        Expect('F');
        Consume('Y');
        var s_Return = ParseType();

        var s_Params = new List<CppType>();
        var s_Variadic = false;
        var s_Ref = "";
        while (!Consume('E'))
        {
            if (AtEnd)
                Fail("unterminated function type");
            if (Peek() is 'R' or 'O' && Peek(1) == 'E')
            {
                s_Ref = Peek() == 'R' ? "&" : "&&";
                m_Pos++;
                continue;
            }
            if (Consume('z'))
            {
                s_Variadic = true;
                continue;
            }
            s_Params.Add(ParseType());
        }

        if (s_Params is [BuiltinType { Name: "void" }])
            s_Params.Clear();

        return new FunctionType(s_Return, s_Params, s_Variadic, CvQuals.None, s_Ref);
    }

    private CvQuals ParseCvQuals()
    {
        var s_Quals = CvQuals.None;
        if (Consume('r'))
            s_Quals |= CvQuals.Restrict;
        if (Consume('V'))
            s_Quals |= CvQuals.Volatile;
        if (Consume('K'))
            s_Quals |= CvQuals.Const;
        return s_Quals;
    }

    #endregion

    #region Substitutions

    /// <summary>The S abbreviations (Sa, Ss, ...), c++filt always prints their full name</summary>
    private sealed record StdAbbreviation(CppName Full);

    private static NamePart CharArgs(string p_Template, bool p_WithAllocator)
    {
        var s_Char = new BuiltinType("char");
        List<CppType> s_Args = [s_Char, new NamedType(new CppName(new NamePart("std"), new NamePart("char_traits", [s_Char])))];
        if (p_WithAllocator)
            s_Args.Add(new NamedType(new CppName(new NamePart("std"), new NamePart("allocator", [s_Char]))));
        return new NamePart(p_Template, s_Args);
    }

    private static readonly Dictionary<char, StdAbbreviation> s_Abbreviations = new()
    {
        ['a'] = new(new CppName(new NamePart("std"), new NamePart("allocator"))),
        ['b'] = new(new CppName(new NamePart("std"), new NamePart("basic_string"))),
        ['s'] = new(new CppName(new NamePart("std"), CharArgs("basic_string", true))),
        ['i'] = new(new CppName(new NamePart("std"), CharArgs("basic_istream", false))),
        ['o'] = new(new CppName(new NamePart("std"), CharArgs("basic_ostream", false))),
        ['d'] = new(new CppName(new NamePart("std"), CharArgs("basic_iostream", false))),
    };

    private object ParseSubstitution()
    {
        Expect('S');

        if (s_Abbreviations.TryGetValue(Peek(), out var s_Abbreviation))
        {
            m_Pos++;
            return s_Abbreviation;
        }

        var s_Index = Peek() == '_' ? 0 : ParseSequenceId() + 1;
        Expect('_');
        if (s_Index >= m_Subs.Count)
            Fail($"substitution S{(s_Index == 0 ? "" : ToBase36(s_Index - 1))}_ isn't defined");

        return m_Subs[(int)s_Index];
    }

    private static string ToBase36(long p_Value)
    {
        const string c_Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        var s_Result = "";
        do
        {
            s_Result = c_Digits[(int)(p_Value % 36)] + s_Result;
            p_Value /= 36;
        } while (p_Value > 0);
        return s_Result;
    }

    private static CppName SubstitutionAsName(object p_Substitution) => p_Substitution switch
    {
        CppName s_Name => s_Name,
        StdAbbreviation s_Abbreviation => s_Abbreviation.Full,
        CppType s_Type => TypeAsName(s_Type),
        _ => throw new FormatException("bad substitution"),
    };

    private static CppType SubstitutionAsType(object p_Substitution) => p_Substitution switch
    {
        CppType s_Type => s_Type,
        CppName s_Name => new NamedType(s_Name),
        StdAbbreviation s_Abbreviation => new NamedType(s_Abbreviation.Full),
        _ => throw new FormatException("bad substitution"),
    };

    private static CppName TypeAsName(CppType p_Type) => p_Type switch
    {
        NamedType s_Named => s_Named.Name,
        _ => new CppName(new NamePart(CppPrinter.Print(p_Type, s_Style))),
    };

    #endregion

    #region Reading

    private bool AtEnd => m_Pos >= m_Text.Length;

    private char Peek(int p_Offset = 0) => m_Pos + p_Offset < m_Text.Length ? m_Text[m_Pos + p_Offset] : '\0';

    private bool Consume(char p_Char)
    {
        if (Peek() != p_Char)
            return false;
        m_Pos++;
        return true;
    }

    private bool Consume(string p_Text)
    {
        if (string.CompareOrdinal(m_Text, m_Pos, p_Text, 0, p_Text.Length) != 0)
            return false;
        m_Pos += p_Text.Length;
        return true;
    }

    private void Expect(char p_Char)
    {
        if (!Consume(p_Char))
            Fail($"expected '{p_Char}'");
    }

    private long ParseNumber(bool p_AllowNegative)
    {
        var s_Negative = p_AllowNegative && Consume('n');
        var s_Start = m_Pos;
        while (char.IsAsciiDigit(Peek()))
            m_Pos++;
        if (s_Start == m_Pos)
            Fail("expected a number");
        var s_Value = long.Parse(m_Text.AsSpan(s_Start, m_Pos - s_Start));
        return s_Negative ? -s_Value : s_Value;
    }

    private long ParseSequenceId()
    {
        long s_Value = 0;
        var s_Start = m_Pos;
        while (Peek() is >= '0' and <= '9' or >= 'A' and <= 'Z')
        {
            var c = m_Text[m_Pos++];
            s_Value = s_Value * 36 + (c <= '9' ? c - '0' : c - 'A' + 10);
        }
        if (s_Start == m_Pos)
            Fail("expected a substitution index");
        return s_Value;
    }

    private string PrintType(CppType p_Type) => CppPrinter.Print(p_Type, s_Style);

    private void Fail(string p_Reason) =>
        throw new FormatException($"Couldn't demangle at position {m_Pos} ({(AtEnd ? "end of name" : $"'{m_Text[m_Pos..Math.Min(m_Text.Length, m_Pos + 12)]}'")}): {p_Reason}.");

    [GeneratedRegex(@"(\.[A-Za-z_]+(\.\d+)*|\.\d+)+$")]
    private static partial Regex CloneSuffixRegex();

    [GeneratedRegex(@"\.[A-Za-z_]+(\.\d+)*|\.\d+")]
    private static partial Regex CloneRegex();

    #endregion
}
