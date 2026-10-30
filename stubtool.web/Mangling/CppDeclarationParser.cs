using System.Text.RegularExpressions;

namespace stubtool.web.Mangling;

public enum MemberAccess
{
    /// <summary>Not a class member (a free function or a namespace variable)</summary>
    None,
    Public,
    Protected,
    Private,
}

/// <summary>
/// A function or variable declaration to mangle
/// </summary>
public sealed record CppDeclaration(CppName Name, CppType? Type, FunctionType? Function, MemberAccess Access, bool IsStatic, bool IsVirtual)
{
    public bool IsFunction => Function is not null;

    public bool IsConstructor => Name.Parts.Count >= 2 && Name.Last.Text == Name.Parts[^2].Text;

    public bool IsDestructor => Name.Last.Text.StartsWith('~');

    public bool IsConversion => Name.Last.ConversionType is not null;
}

/// <summary>
/// Reads a C++ declaration such as "int sce::Foo::bar(const char* name, int) const" for mangling. Accepts what
/// c++filt and undname print too (no return type, "char const*", "public: virtual ... __cdecl").
/// </summary>
public sealed partial class CppDeclarationParser
{
    private static readonly HashSet<string> s_BuiltinWords =
    [
        "void", "bool", "char", "wchar_t", "char8_t", "char16_t", "char32_t", "short", "int", "long", "signed", "unsigned",
        "float", "double", "__int8", "__int16", "__int32", "__int64", "__int128",
    ];

    // Ignored wherever they appear
    private static readonly HashSet<string> s_IgnoredWords =
    [
        "inline", "extern", "explicit", "constexpr", "consteval", "__cdecl", "__stdcall", "__fastcall", "__thiscall",
        "__vectorcall", "__ptr64", "__ptr32", "typename", "noexcept", "override", "final", "__restrict", "restrict",
        "__unaligned", "mutable", "register",
    ];

    private readonly string m_Text;
    private readonly NestingLimit m_Nesting = new();
    private int m_Pos;

    private CppDeclarationParser(string p_Text) => m_Text = p_Text;

    public static CppDeclaration Parse(string p_Text)
    {
        NestingLimit.CheckLength(p_Text);
        return new CppDeclarationParser(p_Text.Trim().TrimEnd(';')).ParseDeclaration();
    }

    private CppDeclaration ParseDeclaration()
    {
        var s_Access = MemberAccess.None;
        var s_Static = false;
        var s_Virtual = false;

        // undname style "public: static ..." and plain specifiers
        while (true)
        {
            SkipSpace();
            var s_Word = PeekWord();
            if (s_Word is "public" or "protected" or "private")
            {
                ReadWord();
                Expect(':');
                s_Access = Enum.Parse<MemberAccess>(s_Word, true);
            }
            else if (s_Word == "static")
            {
                ReadWord();
                s_Static = true;
            }
            else if (s_Word == "virtual")
            {
                ReadWord();
                s_Virtual = true;
            }
            else if (s_Word is not null && s_IgnoredWords.Contains(s_Word))
            {
                ReadWord();
            }
            else
            {
                break;
            }
        }

        // The return type and the name both start like a type, which one this is shows once we see what follows
        CppType? s_Type = null;
        CppName s_Name;
        var s_Start = m_Pos;
        var s_First = ParseQualifiedName();
        SkipIgnored();

        if (s_First is not null && Peek() is '(' or '\0' && !IsBuiltinName(s_First))
        {
            // No return type: a constructor, destructor, conversion operator, or c++filt output
            s_Name = s_First;
        }
        else
        {
            m_Pos = s_Start;
            s_Type = ParseType(true);
            SkipIgnored();
            s_Name = ParseQualifiedName() ?? throw Error("expected a name after the type");
        }

        // An explicit calling convention before the name, ex: int __stdcall Foo(int). MSVC mangles it, Itanium doesn't.
        var s_Convention = CallingConventionRegex().Matches(m_Text[..m_Pos]).LastOrDefault()?.Value;

        SkipIgnored();
        if (Peek() != '(')
        {
            if (Peek() != '\0')
                throw Error("expected ( or the end of the declaration");
            return new CppDeclaration(s_Name, s_Type, null, s_Access, s_Static, s_Virtual);
        }

        var (s_Params, s_Variadic) = ParseParameters();
        var s_Quals = CvQuals.None;
        var s_Ref = "";
        while (true)
        {
            SkipIgnored();
            if (TryWord("const"))
                s_Quals |= CvQuals.Const;
            else if (TryWord("volatile"))
                s_Quals |= CvQuals.Volatile;
            else if (TryText("&&"))
                s_Ref = "&&";
            else if (TryText("&"))
                s_Ref = "&";
            else if (Peek() == '(')
                SkipBalanced('(', ')'); // noexcept(...) and throw(...)
            else if (TryWord("throw"))
                continue;
            else if (Peek() == '=')
            {
                // = 0, = default, = delete
                m_Pos = m_Text.Length;
            }
            else
                break;
        }

        SkipSpace();
        if (Peek() == '{')
            m_Pos = m_Text.Length;
        if (Peek() != '\0')
            throw Error("unexpected text after the parameters");

        var s_Function = new FunctionType(s_Type, s_Params, s_Variadic, s_Quals, s_Ref, s_Convention);
        return new CppDeclaration(s_Name, s_Type, s_Function, s_Access, s_Static, s_Virtual);
    }

    [GeneratedRegex(@"\b(__cdecl|__stdcall|__fastcall|__thiscall|__vectorcall)\b")]
    private static partial Regex CallingConventionRegex();

    private static bool IsBuiltinName(CppName p_Name) => p_Name.Parts.Count == 1 && p_Name.Last.TemplateArgs is null &&
        p_Name.Last.Text.Split(' ').All(s_BuiltinWords.Contains);

    private (List<CppType> Params, bool Variadic) ParseParameters()
    {
        Expect('(');
        var s_Params = new List<CppType>();
        var s_Variadic = false;

        SkipSpace();
        if (TryText(")"))
            return (s_Params, false);

        while (true)
        {
            SkipIgnored();
            if (TryText("..."))
            {
                s_Variadic = true;
            }
            else
            {
                var s_Type = ParseType(false);
                SkipIgnored();

                // Optional parameter name and array suffix, then an optional default value
                if (PeekWord() is { } s_Word && !s_IgnoredWords.Contains(s_Word))
                    ReadWord();
                s_Type = ParseArraySuffix(s_Type);
                SkipSpace();
                if (Peek() == '=')
                    SkipDefaultValue();

                s_Params.Add(s_Type);
            }

            SkipSpace();
            if (TryText(")"))
                break;
            Expect(',');
        }

        // (void) is no parameters
        if (s_Params is [BuiltinType { Name: "void" }] && !s_Variadic)
            s_Params.Clear();

        return (s_Params, s_Variadic);
    }

    private CppType ParseArraySuffix(CppType p_Type)
    {
        var s_Sizes = new List<string>();
        SkipSpace();
        while (TryText("["))
        {
            var s_Start = m_Pos;
            while (Peek() is not (']' or '\0'))
                m_Pos++;
            s_Sizes.Add(m_Text[s_Start..m_Pos].Trim());
            Expect(']');
            SkipSpace();
        }

        // int a[2][3] is an array of 2 arrays of 3
        for (var i = s_Sizes.Count - 1; i >= 0; i--)
            p_Type = new ArrayType(p_Type, s_Sizes[i]);
        return p_Type;
    }

    private void SkipDefaultValue()
    {
        var s_Depth = 0;
        while (Peek() != '\0')
        {
            var c = Peek();
            if (c is '(' or '<' or '[' or '{')
                s_Depth++;
            else if (c is ')' or '>' or ']' or '}')
            {
                if (s_Depth == 0)
                    return;
                s_Depth--;
            }
            else if (c == ',' && s_Depth == 0)
                return;
            m_Pos++;
        }
    }

    #region Types

    /// <summary>
    /// Reads a type with its pointer/reference declarators, ex: "const char* const*", "void (*)(int)",
    /// "int Foo::*". A trailing name isn't read.
    /// </summary>
    private CppType ParseType(bool p_IsReturnType)
    {
        using var s_Nesting = m_Nesting.Enter();
        var s_Type = ParseBaseType();

        while (true)
        {
            SkipIgnored();
            if (TryText("*"))
            {
                s_Type = new PointerType(s_Type);
                s_Type = ParseTrailingQuals(s_Type);
            }
            else if (TryText("&&"))
            {
                s_Type = new ReferenceType(s_Type, true);
            }
            else if (TryText("&"))
            {
                s_Type = new ReferenceType(s_Type, false);
            }
            else if (!p_IsReturnType && Peek() == '(' && LooksLikeFunctionDeclarator())
            {
                s_Type = ParseFunctionDeclarator(s_Type);
            }
            else if (IsMemberPointerAhead())
            {
                var s_Class = ParseQualifiedName(true)!;
                Expect('*');
                s_Type = ParseTrailingQuals(new MemberPointerType(new NamedType(s_Class), s_Type));
            }
            else
            {
                return s_Type;
            }
        }
    }

    /// <summary>
    /// Reads "(*name)(params)" or "(Class::*)(params) const" after a return type
    /// </summary>
    private CppType ParseFunctionDeclarator(CppType p_Return)
    {
        Expect('(');
        SkipIgnored();

        CppName? s_Class = null;
        if (IsMemberPointerAhead())
            s_Class = ParseQualifiedName(true);

        var s_Declarator = ReadPunctuation("*&");
        if (s_Declarator.Length == 0)
            throw Error("expected * or & in a function pointer");
        var s_PointerQuals = ParseCvWords();

        SkipIgnored();
        if (PeekWord() is { } s_Word && !s_IgnoredWords.Contains(s_Word))
            ReadWord();
        SkipSpace();

        // Pointer to array, ex: int (*)[4]
        if (TryText(")") && SkipSpaceThen() == '[')
        {
            CppType s_Array = ParseArraySuffix(p_Return);
            return s_Declarator == "&" ? new ReferenceType(s_Array, false) : new PointerType(s_Array);
        }
        if (m_Text[m_Pos - 1] != ')')
            Expect(')');

        var (s_Params, s_Variadic) = ParseParameters();
        var s_Quals = ParseCvWords();
        CppType s_Function = new FunctionType(p_Return, s_Params, s_Variadic, s_Quals);

        CppType s_Result = s_Class is not null ? new MemberPointerType(new NamedType(s_Class), s_Function)
            : s_Declarator == "&" ? new ReferenceType(s_Function, false)
            : new PointerType(s_Function);
        return s_PointerQuals == CvQuals.None ? s_Result : new QualifiedType(s_Result, s_PointerQuals);
    }

    private bool LooksLikeFunctionDeclarator()
    {
        var s_Save = m_Pos;
        try
        {
            m_Pos++;
            SkipIgnored();
            if (Peek() is '*' or '&')
                return true;
            return IsMemberPointerAhead();
        }
        finally
        {
            m_Pos = s_Save;
        }
    }

    /// <summary>
    /// True when a "Class::*" member pointer declarator follows
    /// </summary>
    private bool IsMemberPointerAhead()
    {
        var s_Save = m_Pos;
        try
        {
            SkipSpace();
            if (PeekWord() is null)
                return false;
            var s_Name = ParseQualifiedName(true);
            SkipSpace();
            return s_Name is not null && Peek() == '*' && m_Text[..m_Pos].TrimEnd().EndsWith("::");
        }
        catch (FormatException)
        {
            return false;
        }
        finally
        {
            m_Pos = s_Save;
        }
    }

    private CppType ParseBaseType()
    {
        var s_Quals = ParseCvWords();
        string? s_Keyword = null;
        SkipIgnored();

        CppType s_Type;
        if (PeekWord() is "class" or "struct" or "union" or "enum")
        {
            s_Keyword = ReadWord();
            SkipSpace();
            s_Type = new NamedType(ParseQualifiedName() ?? throw Error("expected a type name"), s_Keyword);
        }
        else if (PeekWord() is { } s_Word && s_BuiltinWords.Contains(s_Word))
        {
            s_Type = new BuiltinType(ParseBuiltin());
        }
        else if (TryText("decltype(nullptr)"))
        {
            s_Type = new BuiltinType("decltype(nullptr)");
        }
        else
        {
            s_Type = new NamedType(ParseQualifiedName() ?? throw Error("expected a type"));
        }

        // East const: "char const"
        s_Quals |= ParseCvWords();
        return s_Quals == CvQuals.None ? s_Type : new QualifiedType(s_Type, s_Quals);
    }

    private CppType ParseTrailingQuals(CppType p_Type)
    {
        var s_Quals = ParseCvWords();
        return s_Quals == CvQuals.None ? p_Type : new QualifiedType(p_Type, s_Quals);
    }

    private CvQuals ParseCvWords()
    {
        var s_Quals = CvQuals.None;
        while (true)
        {
            SkipSpace();
            if (TryWord("const"))
                s_Quals |= CvQuals.Const;
            else if (TryWord("volatile"))
                s_Quals |= CvQuals.Volatile;
            else if (TryWord("__restrict") || TryWord("restrict") || TryWord("__ptr64") || TryWord("__unaligned"))
                continue;
            else
                return s_Quals;
        }
    }

    /// <summary>
    /// Reads a builtin type spelled with one or more words and returns the name c++filt uses for it
    /// </summary>
    private string ParseBuiltin()
    {
        var s_Words = new List<string>();
        while (PeekWord() is { } s_Word && s_BuiltinWords.Contains(s_Word))
        {
            ReadWord();
            s_Words.Add(s_Word);
            SkipSpace();
        }

        var s_Unsigned = s_Words.Remove("unsigned");
        var s_Signed = s_Words.Remove("signed");
        var s_Longs = s_Words.RemoveAll(w => w == "long");
        var s_Short = s_Words.Remove("short");
        s_Words.Remove("int");
        if (s_Longs > 0 || s_Short)
            s_Words.Remove("int");

        var s_Base = s_Words.Count switch
        {
            0 => s_Short ? "short" : s_Longs switch { 0 => "int", 1 => "long", _ => "long long" },
            1 => s_Words[0] switch
            {
                "double" when s_Longs > 0 => "long double",
                "__int8" => "char",
                "__int16" => "short",
                "__int32" => "int",
                "__int64" => "long long",
                var s_Other => s_Other,
            },
            _ => throw Error($"\"{string.Join(" ", s_Words)}\" isn't a type"),
        };

        if (s_Base == "char" && s_Signed)
            return "signed char";
        return s_Unsigned ? "unsigned " + s_Base : s_Base;
    }

    #endregion

    #region Names

    /// <summary>
    /// Reads a possibly qualified name with template arguments, ex: "std::vector&lt;int&gt;::push_back",
    /// "Foo::operator==", "Foo::~Foo". With p_MemberPointerPrefix it stops before the * of "Foo::*".
    /// Returns null when there's no name here.
    /// </summary>
    private CppName? ParseQualifiedName(bool p_MemberPointerPrefix = false)
    {
        using var s_Nesting = m_Nesting.Enter();
        SkipSpace();
        var s_Parts = new List<NamePart>();
        TryText("::");

        while (true)
        {
            SkipSpace();
            NamePart s_Part;
            if (TryText("~"))
            {
                s_Part = new NamePart("~" + (ReadWord() ?? throw Error("expected a destructor name")));
            }
            else if (PeekWord() == "operator")
            {
                ReadWord();
                s_Part = ParseOperatorName();
            }
            else if (PeekWord() is { } s_Word && s_BuiltinWords.Contains(s_Word) && s_Parts.Count == 0)
            {
                // A builtin type where a name was expected, so the caller can tell types and names apart
                return new CppName(new NamePart(ParseBuiltin()));
            }
            else if (TryText("(anonymous namespace)") || TryText("`anonymous namespace'"))
            {
                s_Part = new NamePart("(anonymous namespace)");
            }
            else if (PeekWord() is { } s_Name && s_Name is not ("const" or "volatile"))
            {
                ReadWord();
                s_Part = new NamePart(s_Name);
            }
            else
            {
                if (s_Parts.Count == 0)
                    return null;
                throw Error("expected a name after ::");
            }

            // ABI tags, ex: Foo[abi:cxx11]
            while (TryText("[abi:"))
            {
                var s_Start = m_Pos;
                while (Peek() is not (']' or '\0'))
                    m_Pos++;
                s_Part = s_Part with { Text = s_Part.Text + "[abi:" + m_Text[s_Start..m_Pos] + "]" };
                Expect(']');
            }

            SkipSpace();
            if (Peek() == '<')
                s_Part = s_Part with { TemplateArgs = ParseTemplateArgs() };

            s_Parts.Add(s_Part);

            SkipSpace();
            var s_Save = m_Pos;
            if (!TryText("::"))
                break;
            SkipSpace();
            if (p_MemberPointerPrefix && Peek() == '*')
                break;
            if (Peek() == '*')
            {
                // "int Foo::*" without asking for a member pointer prefix: the name ends before ::
                m_Pos = s_Save;
                break;
            }
        }

        return new CppName(s_Parts);
    }

    private static readonly string[] s_OperatorSymbols =
    [
        "<=>", "->*", "<<=", ">>=", "()", "[]", "->", "++", "--", "<<", ">>", "<=", ">=", "==", "!=", "&&", "||", "+=", "-=",
        "*=", "/=", "%=", "&=", "|=", "^=", "+", "-", "*", "/", "%", "^", "&", "|", "~", "!", "=", "<", ">", ",",
    ];

    private NamePart ParseOperatorName()
    {
        SkipSpace();
        foreach (var s_Symbol in s_OperatorSymbols)
        {
            if (TryText(s_Symbol))
                return new NamePart("operator" + s_Symbol);
        }

        foreach (var s_Word in (string[])["new", "delete"])
        {
            if (!TryWord(s_Word))
                continue;
            SkipSpace();
            return new NamePart("operator " + s_Word + (TryText("[]") ? "[]" : ""));
        }

        if (TryWord("co_await"))
            return new NamePart("operator co_await");

        if (TryText("\"\""))
        {
            SkipSpace();
            return new NamePart("operator\"\" " + ReadWord());
        }

        // Conversion operator, ex: operator bool
        var s_Type = ParseType(true);
        return new NamePart("operator " + CppPrinter.Print(s_Type, CppPrintStyle.Itanium), null, s_Type);
    }

    private List<CppType> ParseTemplateArgs()
    {
        Expect('<');
        var s_Args = new List<CppType>();
        SkipSpace();
        if (TryText(">"))
            return s_Args;

        while (true)
        {
            SkipSpace();
            var c = Peek();
            if (char.IsAsciiDigit(c) || c == '-' || PeekWord() is "true" or "false" or "nullptr")
            {
                var s_Start = m_Pos;
                while (Peek() is not (',' or '>' or '\0'))
                    m_Pos++;
                s_Args.Add(new LiteralType(m_Text[s_Start..m_Pos].Trim()));
            }
            else
            {
                s_Args.Add(ParseType(false));
            }

            SkipSpace();
            if (TryText(">"))
                return s_Args;
            Expect(',');
        }
    }

    #endregion

    #region Reading

    private char Peek() => m_Pos < m_Text.Length ? m_Text[m_Pos] : '\0';

    private char SkipSpaceThen()
    {
        SkipSpace();
        return Peek();
    }

    private void SkipSpace()
    {
        while (m_Pos < m_Text.Length && char.IsWhiteSpace(m_Text[m_Pos]))
            m_Pos++;
    }

    private void SkipIgnored()
    {
        while (true)
        {
            SkipSpace();
            if (PeekWord() is { } s_Word && s_IgnoredWords.Contains(s_Word) && s_Word != "noexcept")
                ReadWord();
            else
                return;
        }
    }

    private string? PeekWord()
    {
        var s_End = m_Pos;
        while (s_End < m_Text.Length && (char.IsLetterOrDigit(m_Text[s_End]) || m_Text[s_End] == '_'))
            s_End++;
        return s_End > m_Pos && !char.IsAsciiDigit(m_Text[m_Pos]) ? m_Text[m_Pos..s_End] : null;
    }

    private string? ReadWord()
    {
        var s_Word = PeekWord();
        if (s_Word is not null)
            m_Pos += s_Word.Length;
        return s_Word;
    }

    private bool TryWord(string p_Word)
    {
        if (PeekWord() != p_Word)
            return false;
        m_Pos += p_Word.Length;
        return true;
    }

    private bool TryText(string p_Text)
    {
        if (string.CompareOrdinal(m_Text, m_Pos, p_Text, 0, p_Text.Length) != 0)
            return false;
        m_Pos += p_Text.Length;
        return true;
    }

    private string ReadPunctuation(string p_Chars)
    {
        SkipSpace();
        var s_Start = m_Pos;
        while (p_Chars.Contains(Peek()))
            m_Pos++;
        return m_Text[s_Start..m_Pos];
    }

    private void SkipBalanced(char p_Open, char p_Close)
    {
        var s_Depth = 0;
        do
        {
            if (Peek() == p_Open)
                s_Depth++;
            else if (Peek() == p_Close)
                s_Depth--;
            m_Pos++;
        } while (s_Depth > 0 && m_Pos < m_Text.Length);
    }

    private void Expect(char p_Char)
    {
        SkipSpace();
        if (Peek() != p_Char)
            throw Error($"expected '{p_Char}'");
        m_Pos++;
    }

    private FormatException Error(string p_Reason) =>
        new($"Couldn't read the declaration at position {m_Pos} ({(m_Pos >= m_Text.Length ? "end" : $"'{m_Text[m_Pos..Math.Min(m_Text.Length, m_Pos + 15)]}'")}): {p_Reason}.");

    #endregion
}
