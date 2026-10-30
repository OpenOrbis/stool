namespace stubtool.web.Mangling;

/// <summary>
/// Demangles Microsoft Visual C++ names (starting with ?). Output matches llvm-undname, which leaves out __ptr64.
/// </summary>
public sealed class MsvcDemangler
{
    private static readonly CppPrintStyle s_Style = CppPrintStyle.Msvc;

    private readonly string m_Text;
    private readonly NestingLimit m_Nesting = new();
    private int m_Pos;

    /// <summary>Names that 0-9 refer back to inside names</summary>
    private List<NamePart> m_Names = [];

    /// <summary>Parameter types that 0-9 refer back to in parameter lists</summary>
    private List<CppType> m_ParamTypes = [];

    private MsvcDemangler(string p_Text) => m_Text = p_Text;

    public static bool IsMangled(string p_Name) => p_Name.StartsWith('?');

    public static string Demangle(string p_Name)
    {
        NestingLimit.CheckLength(p_Name);
        var s_Demangler = new MsvcDemangler(p_Name.Trim());
        var s_Result = s_Demangler.ParseSymbol();
        if (!s_Demangler.AtEnd)
            s_Demangler.Fail("unexpected characters at the end");
        return s_Result;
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

    #region Symbols

    private string ParseSymbol()
    {
        using var s_Nesting = m_Nesting.Enter();
        Expect('?');

        if (Peek() == '?' && Peek(1) == '_' && Peek(2) == 'C' && Peek(3) == '@')
        {
            // String literal, its contents are a hash
            m_Pos = m_Text.Length;
            return "`string'";
        }

        if (Peek() == '?' && Peek(1) == '_' && Peek(2) == 'R' && Peek(3) == '0')
        {
            // RTTI type descriptor: ??_R0 <type> @8
            m_Pos += 4;
            var s_Type = ParseType(TypeContext.Result);
            Expect('@');
            Expect('8');
            return Print(s_Type) + " `RTTI Type Descriptor'";
        }

        var (s_Name, s_Special) = ParseFullName(true);

        if (AtEnd)
            return CppPrinter.PrintName(s_Name, s_Style);

        var c = Peek();
        if (c is >= '0' and <= '4')
            return ParseVariable(s_Name);

        if (c is '6' or '7')
        {
            // vftable / vbtable: cv, then the base classes it is for
            m_Pos++;
            var s_Quals = ParseCvLetter(out _);
            var s_For = new List<string>();
            while (!Consume('@'))
            {
                if (AtEnd)
                    Fail("unterminated vftable");
                s_For.Add(CppPrinter.PrintName(ParseNameChain(ParseNamePiece()), s_Style));
            }
            var s_Text = (s_Quals.HasFlag(CvQuals.Const) ? "const " : "") + CppPrinter.PrintName(s_Name, s_Style);
            return s_For.Count == 0 ? s_Text : s_Text + "{for " + string.Join(", ", s_For.Select(f => $"`{f}'")) + "}";
        }

        if (c == '8')
        {
            // RTTI data (base class array, class hierarchy descriptor)
            m_Pos++;
            return CppPrinter.PrintName(s_Name, s_Style);
        }

        return ParseFunction(s_Name, s_Special);
    }

    private string ParseVariable(CppName p_Name)
    {
        var s_Prefix = Next() switch
        {
            '0' => "private: static ",
            '1' => "protected: static ",
            '2' => "public: static ",
            _ => "",
        };

        var s_Type = ParseType(TypeContext.Drop);
        if (s_Type is PointerType or ReferenceType || s_Type is QualifiedType { Inner: PointerType or ReferenceType })
        {
            // Pointers repeat their pointee's qualifiers here
            ParsePointerModifiers();
            ParseCvLetter(out _);
        }
        else
        {
            var s_Quals = ParseCvLetter(out _);
            if (s_Quals != CvQuals.None)
                s_Type = new QualifiedType(s_Type, s_Quals);
        }

        return s_Prefix + CppPrinter.Print(s_Type, CppPrinter.PrintName(p_Name, s_Style), s_Style);
    }

    private string ParseFunction(CppName p_Name, SpecialName p_Special)
    {
        var s_Access = Next();
        var s_Prefix = "";
        var s_Member = true;
        var s_Static = false;

        if (s_Access == '$')
        {
            Fail("vtordisp thunks aren't supported");
        }
        else if (s_Access is 'Y' or 'Z')
        {
            s_Member = false;
        }
        else if (s_Access is >= 'A' and <= 'X')
        {
            var s_Index = (s_Access - 'A') / 2;
            s_Prefix = (s_Index / 4) switch { 0 => "private: ", 1 => "protected: ", _ => "public: " };
            switch (s_Index % 4)
            {
                case 1:
                    s_Prefix += "static ";
                    s_Static = true;
                    break;
                case 2:
                    s_Prefix += "virtual ";
                    break;
                case 3:
                    // Adjustor thunk
                    var s_Offset = ParseNumber();
                    s_Prefix = "[thunk]:" + s_Prefix + "virtual ";
                    p_Name = p_Name.WithLastText(p_Name.Last.Text + $"`adjustor{{{s_Offset}}}'");
                    break;
            }
        }
        else
        {
            Fail("unknown function access");
        }

        var s_Quals = CvQuals.None;
        var s_Ref = "";
        if (s_Member && !s_Static)
        {
            ParsePointerModifiers();
            if (Consume('G'))
                s_Ref = "&";
            else if (Consume('H'))
                s_Ref = "&&";
            s_Quals = ParseCvLetter(out _);
        }

        var s_Convention = ParseCallingConvention();

        CppType? s_Return = null;
        if (!Consume('@'))
            s_Return = ParseType(TypeContext.Result);

        var (s_Params, s_Variadic) = ParseParameterList();
        ParseThrowSpec();

        if (p_Special == SpecialName.Conversion)
            p_Name = p_Name.WithLastText("operator " + Print(s_Return!));

        var s_Declarator = s_Convention + " " + CppPrinter.PrintName(p_Name, s_Style) + "(" + CppPrinter.PrintParams(s_Params, s_Variadic, s_Style) + ")";
        if (s_Quals != CvQuals.None)
            s_Declarator += " " + CppPrinter.PrintQuals(s_Quals, s_Style);
        if (s_Ref.Length > 0)
            s_Declarator += " " + s_Ref;

        return s_Prefix + (s_Return is null ? "" : Print(s_Return) + " ") + s_Declarator;
    }

    private (List<CppType> Params, bool Variadic) ParseParameterList()
    {
        var s_Params = new List<CppType>();
        if (Consume('X'))
            return (s_Params, false);

        while (!AtEnd && Peek() is not ('@' or 'Z'))
        {
            if (char.IsAsciiDigit(Peek()))
            {
                var s_Index = Next() - '0';
                if (s_Index >= m_ParamTypes.Count)
                    Fail($"parameter back reference {s_Index} isn't defined");
                s_Params.Add(m_ParamTypes[s_Index]);
                continue;
            }

            var s_Start = m_Pos;
            var s_Type = ParseType(TypeContext.Drop);
            if (m_Pos - s_Start > 1 && m_ParamTypes.Count < 10)
                m_ParamTypes.Add(s_Type);
            s_Params.Add(s_Type);
        }

        if (Consume('Z'))
            return (s_Params, true);
        Expect('@');
        return (s_Params, false);
    }

    private void ParseThrowSpec()
    {
        if (Consume("_E"))
            return;
        Expect('Z');
    }

    private string ParseCallingConvention() => Next() switch
    {
        'A' or 'B' => "__cdecl",
        'C' or 'D' => "__pascal",
        'E' or 'F' => "__thiscall",
        'G' or 'H' => "__stdcall",
        'I' or 'J' => "__fastcall",
        'M' or 'N' => "__clrcall",
        'O' or 'P' => "__eabi",
        'Q' => "__vectorcall",
        'S' => "__attribute__((__swiftcall__))",
        'W' => "__attribute__((__swiftasynccall__))",
        _ => throw Error("unknown calling convention"),
    };

    #endregion

    #region Names

    private enum SpecialName { None, Constructor, Destructor, Conversion }

    private static readonly Dictionary<string, string> s_Operators = new()
    {
        ["2"] = "operator new", ["3"] = "operator delete", ["4"] = "operator=", ["5"] = "operator>>", ["6"] = "operator<<",
        ["7"] = "operator!", ["8"] = "operator==", ["9"] = "operator!=", ["A"] = "operator[]", ["C"] = "operator->",
        ["D"] = "operator*", ["E"] = "operator++", ["F"] = "operator--", ["G"] = "operator-", ["H"] = "operator+",
        ["I"] = "operator&", ["J"] = "operator->*", ["K"] = "operator/", ["L"] = "operator%", ["M"] = "operator<",
        ["N"] = "operator<=", ["O"] = "operator>", ["P"] = "operator>=", ["Q"] = "operator,", ["R"] = "operator()",
        ["S"] = "operator~", ["T"] = "operator^", ["U"] = "operator|", ["V"] = "operator&&", ["W"] = "operator||",
        ["X"] = "operator*=", ["Y"] = "operator+=", ["Z"] = "operator-=", ["_0"] = "operator/=", ["_1"] = "operator%=",
        ["_2"] = "operator>>=", ["_3"] = "operator<<=", ["_4"] = "operator&=", ["_5"] = "operator|=", ["_6"] = "operator^=",
        ["_7"] = "`vftable'", ["_8"] = "`vbtable'", ["_9"] = "`vcall'", ["_A"] = "`typeof'", ["_B"] = "`local static guard'",
        ["_D"] = "`vbase dtor'", ["_E"] = "`vector deleting dtor'", ["_F"] = "`default ctor closure'",
        ["_G"] = "`scalar deleting dtor'", ["_H"] = "`vector ctor iterator'", ["_I"] = "`vector dtor iterator'",
        ["_J"] = "`vector vbase ctor iterator'", ["_K"] = "`virtual displacement map'", ["_L"] = "`eh vector ctor iterator'",
        ["_M"] = "`eh vector dtor iterator'", ["_N"] = "`eh vector vbase ctor iterator'", ["_O"] = "`copy ctor closure'",
        ["_S"] = "`local vftable'", ["_T"] = "`local vftable ctor closure'", ["_U"] = "operator new[]",
        ["_V"] = "operator delete[]", ["_X"] = "`placement delete closure'", ["_Y"] = "`placement delete[] closure'",
        ["__L"] = "operator co_await", ["__M"] = "operator<=>",
    };

    public static IReadOnlyDictionary<string, string> Operators => s_Operators;

    /// <summary>
    /// Reads a symbol's name: its own (possibly special) name followed by its scopes, innermost first, up to @
    /// </summary>
    private (CppName Name, SpecialName Special) ParseFullName(bool p_IsSymbol)
    {
        using var s_Nesting = m_Nesting.Enter();
        var s_Special = SpecialName.None;
        NamePart s_First;

        if (p_IsSymbol && Peek() == '?' && Peek(1) != '$')
        {
            m_Pos++;
            (s_First, s_Special) = ParseSpecialName();
        }
        else
        {
            s_First = ParseNamePiece();
        }

        var s_Name = ParseNameChain(s_First);

        // Constructors and destructors are named after their class
        if (s_Special is SpecialName.Constructor or SpecialName.Destructor)
        {
            if (s_Name.Parts.Count < 2)
                Fail("constructor without a class");
            var s_Class = s_Name.Parts[^2].Text;
            s_Name = s_Name.WithLastText(s_Special == SpecialName.Destructor ? "~" + s_Class : s_Class);
        }

        return (s_Name, s_Special);
    }

    /// <summary>
    /// Reads the scopes after p_First up to the terminating @ and returns the name outermost first
    /// </summary>
    private CppName ParseNameChain(NamePart p_First)
    {
        var s_Parts = new List<NamePart> { p_First };
        while (!Consume('@'))
        {
            if (AtEnd)
                Fail("unterminated name");

            if (Peek() == '?' && char.IsAsciiDigit(Peek(1)))
            {
                // Local scope: ?<number>?<enclosing function symbol>
                m_Pos++;
                var s_Number = ParseNumber();
                Expect('?');
                var s_Function = ParseSymbol();
                s_Parts.Add(new NamePart($"`{s_Number}'"));
                s_Parts.Add(new NamePart($"`{s_Function}'"));
                continue;
            }

            s_Parts.Add(ParseNamePiece());
        }

        s_Parts.Reverse();
        return new CppName(s_Parts);
    }

    /// <summary>
    /// One simple name: a back reference, an identifier, a template instantiation or an anonymous namespace
    /// </summary>
    private NamePart ParseNamePiece()
    {
        if (char.IsAsciiDigit(Peek()))
        {
            var s_Index = Next() - '0';
            if (s_Index >= m_Names.Count)
                Fail($"name back reference {s_Index} isn't defined");
            return m_Names[s_Index];
        }

        if (Consume("?$"))
        {
            var s_Template = ParseTemplateInstantiation();
            Memorize(s_Template);
            return s_Template;
        }

        if (Consume("?A"))
        {
            // ?A0x1234abcd@
            while (!Consume('@'))
            {
                if (AtEnd)
                    Fail("unterminated anonymous namespace");
                m_Pos++;
            }
            var s_Anonymous = new NamePart("`anonymous namespace'");
            Memorize(s_Anonymous);
            return s_Anonymous;
        }

        var s_Part = new NamePart(ParseIdentifier());
        Memorize(s_Part);
        return s_Part;
    }

    private NamePart ParseTemplateInstantiation()
    {
        // Template arguments have their own back reference tables
        var s_OuterNames = m_Names;
        var s_OuterParams = m_ParamTypes;
        m_Names = [];
        m_ParamTypes = [];

        NamePart s_Name;
        if (Consume('?'))
        {
            var (s_Operator, s_Special) = ParseSpecialName();
            if (s_Special != SpecialName.None)
                Fail("template constructors aren't supported");
            s_Name = s_Operator;
        }
        else
        {
            s_Name = new NamePart(ParseIdentifier());
            Memorize(s_Name);
        }

        var s_Args = new List<CppType>();
        while (!Consume('@'))
        {
            if (AtEnd)
                Fail("unterminated template arguments");
            s_Args.Add(ParseTemplateArg());
        }

        m_Names = s_OuterNames;
        m_ParamTypes = s_OuterParams;
        return s_Name with { TemplateArgs = s_Args };
    }

    private CppType ParseTemplateArg()
    {
        if (Consume("$0"))
            return new LiteralType(ParseNumber().ToString());
        if (Consume("$1"))
        {
            // Address of a symbol, undname prints the whole symbol ("&int x")
            return new LiteralType("&" + ParseSymbol());
        }
        if (Consume("$$V") || Consume("$$Z") || Consume("$$$V"))
            return new PackType([]);

        return ParseType(TypeContext.TemplateArg);
    }

    private (NamePart Part, SpecialName Special) ParseSpecialName()
    {
        if (Consume('0'))
            return (new NamePart(""), SpecialName.Constructor);
        if (Consume('1'))
            return (new NamePart(""), SpecialName.Destructor);
        if (Consume('B'))
            return (new NamePart("operator"), SpecialName.Conversion);

        if (Consume("_R"))
        {
            var s_Kind = Next();
            switch (s_Kind)
            {
                case '1':
                {
                    var s_Values = Enumerable.Range(0, 4).Select(_ => ParseNumber()).ToList();
                    return (new NamePart($"`RTTI Base Class Descriptor at ({string.Join(", ", s_Values)})'"), SpecialName.None);
                }
                case '2':
                    return (new NamePart("`RTTI Base Class Array'"), SpecialName.None);
                case '3':
                    return (new NamePart("`RTTI Class Hierarchy Descriptor'"), SpecialName.None);
                case '4':
                    return (new NamePart("`RTTI Complete Object Locator'"), SpecialName.None);
                default:
                    Fail("unknown RTTI name");
                    break;
            }
        }

        foreach (var s_Length in (int[])[3, 2, 1])
        {
            if (m_Pos + s_Length <= m_Text.Length && s_Operators.TryGetValue(m_Text.Substring(m_Pos, s_Length), out var s_Operator))
            {
                m_Pos += s_Length;
                return (new NamePart(s_Operator), SpecialName.None);
            }
        }

        Fail("unknown special name");
        return default;
    }

    private string ParseIdentifier()
    {
        var s_End = m_Text.IndexOf('@', m_Pos);
        if (s_End <= m_Pos)
            Fail("expected a name");
        var s_Identifier = m_Text[m_Pos..s_End];
        m_Pos = s_End + 1;
        return s_Identifier;
    }

    private void Memorize(NamePart p_Part)
    {
        if (m_Names.Count < 10 && !m_Names.Contains(p_Part, NamePartComparer.Instance))
            m_Names.Add(p_Part);
    }

    private sealed class NamePartComparer : IEqualityComparer<NamePart>
    {
        public static readonly NamePartComparer Instance = new();

        public bool Equals(NamePart? x, NamePart? y) =>
            x is not null && y is not null && CppPrinter.PrintPart(x, s_Style) == CppPrinter.PrintPart(y, s_Style);

        public int GetHashCode(NamePart p_Part) => CppPrinter.PrintPart(p_Part, s_Style).GetHashCode();
    }

    #endregion

    #region Types

    private enum TypeContext { Drop, Result, TemplateArg }

    private static readonly Dictionary<char, string> s_Builtins = new()
    {
        ['X'] = "void", ['C'] = "signed char", ['D'] = "char", ['E'] = "unsigned char", ['F'] = "short",
        ['G'] = "unsigned short", ['H'] = "int", ['I'] = "unsigned int", ['J'] = "long", ['K'] = "unsigned long",
        ['M'] = "float", ['N'] = "double", ['O'] = "long double",
    };

    private static readonly Dictionary<char, string> s_ExtendedBuiltins = new()
    {
        ['N'] = "bool", ['J'] = "__int64", ['K'] = "unsigned __int64", ['W'] = "wchar_t", ['S'] = "char16_t",
        ['U'] = "char32_t", ['Q'] = "char8_t", ['D'] = "__int8", ['E'] = "unsigned __int8", ['F'] = "__int16",
        ['G'] = "unsigned __int16", ['H'] = "__int32", ['I'] = "unsigned __int32", ['L'] = "__int128",
        ['M'] = "unsigned __int128",
    };

    public static IReadOnlyDictionary<char, string> Builtins => s_Builtins;
    public static IReadOnlyDictionary<char, string> ExtendedBuiltins => s_ExtendedBuiltins;

    private CppType ParseType(TypeContext p_Context)
    {
        using var s_Nesting = m_Nesting.Enter();
        if (AtEnd)
            Fail("expected a type");

        // Return values and template arguments may carry their own qualifiers: ?A, ?B, $$C
        if (p_Context != TypeContext.Drop && (Peek() == '?' || (Peek() == '$' && Peek(1) == '$' && Peek(2) == 'C')))
        {
            m_Pos += Peek() == '?' ? 1 : 3;
            var s_Quals = ParseCvLetter(out _);
            var s_Inner = ParseType(TypeContext.Drop);
            return s_Quals == CvQuals.None ? s_Inner : new QualifiedType(s_Inner, s_Quals);
        }

        var c = Next();
        if (s_Builtins.TryGetValue(c, out var s_Builtin))
            return new BuiltinType(s_Builtin);

        switch (c)
        {
            case '_':
            {
                var d = Next();
                if (s_ExtendedBuiltins.TryGetValue(d, out var s_Extended))
                    return new BuiltinType(s_Extended);
                Fail($"unknown type _{d}");
                return null!;
            }

            case 'T' or 'U' or 'V':
                return new NamedType(ParseFullName(false).Name, c switch { 'T' => "union", 'U' => "struct", _ => "class" });

            case 'W':
                Next(); // Underlying size, 4 is int
                return new NamedType(ParseFullName(false).Name, "enum");

            case 'P' or 'Q' or 'R' or 'S':
                return ParsePointer(c);

            case 'A' or 'B':
            {
                var s_Referee = ParsePointee(out var s_Class);
                if (s_Class is not null)
                    Fail("reference to member isn't valid");
                var s_Reference = new ReferenceType(s_Referee, false);
                return c == 'B' ? new QualifiedType(s_Reference, CvQuals.Volatile) : s_Reference;
            }

            case 'Y':
            {
                m_Pos--;
                return ParseArray();
            }

            case '$':
                if (Consume("$Q") || Consume("$R"))
                {
                    var s_Referee = ParsePointee(out _);
                    return new ReferenceType(s_Referee, true);
                }
                if (Consume("$T"))
                    return new BuiltinType("std::nullptr_t");
                if (Consume("$A6"))
                    return ParseFunctionType(null);
                if (Consume("$B"))
                    return ParseArray();
                Fail("unknown $ type");
                return null!;
        }

        Fail($"unknown type '{c}'");
        return null!;
    }

    private CppType ParsePointer(char p_Kind)
    {
        var s_PointerQuals = p_Kind switch
        {
            'Q' => CvQuals.Const,
            'R' => CvQuals.Volatile,
            'S' => CvQuals.Const | CvQuals.Volatile,
            _ => CvQuals.None,
        };

        CppType s_Result;
        if (Consume('6'))
        {
            s_Result = new PointerType(ParseFunctionType(null));
        }
        else if (Consume('8'))
        {
            // Pointer to member function: class, this qualifiers, then the function
            var s_Class = ParseFullName(false).Name;
            ParsePointerModifiers();
            var s_ThisQuals = ParseCvLetter(out _);
            var s_Function = ParseFunctionType(null) with { Quals = s_ThisQuals };
            s_Result = new MemberPointerType(new NamedType(s_Class), s_Function);
        }
        else
        {
            var s_Pointee = ParsePointee(out var s_Class);
            s_Result = s_Class is null ? new PointerType(s_Pointee) : new MemberPointerType(new NamedType(s_Class), s_Pointee);
        }

        return s_PointerQuals == CvQuals.None ? s_Result : new QualifiedType(s_Result, s_PointerQuals);
    }

    /// <summary>
    /// What a pointer or reference points to: modifiers, the pointee's cv (or a member pointer's class), the type
    /// </summary>
    private CppType ParsePointee(out CppName? p_Class)
    {
        ParsePointerModifiers();
        var s_Quals = ParseCvLetter(out var s_IsMember);
        p_Class = s_IsMember ? ParseFullName(false).Name : null;

        var s_Pointee = Peek() == 'Y' ? ParseArray() : ParseType(TypeContext.Drop);

        // A const pointer pointee (Q) repeats its const here, ex: PEBQEBD is char const *const *
        if (s_Pointee is QualifiedType s_Qualified)
            return s_Qualified with { Quals = s_Qualified.Quals | s_Quals };
        return s_Quals == CvQuals.None ? s_Pointee : new QualifiedType(s_Pointee, s_Quals);
    }

    private CppType ParseArray()
    {
        Expect('Y');
        var s_Dimensions = ParseNumber();
        var s_Sizes = Enumerable.Range(0, (int)s_Dimensions).Select(_ => ParseNumber()).ToList();
        CppType s_Type = ParseType(TypeContext.Drop);
        for (var i = s_Sizes.Count - 1; i >= 0; i--)
            s_Type = new ArrayType(s_Type, s_Sizes[i].ToString());
        return s_Type;
    }

    private FunctionType ParseFunctionType(CppName? p_Class)
    {
        var s_Convention = ParseCallingConvention();
        CppType s_Return = Consume('@') ? new BuiltinType("void") : ParseType(TypeContext.Result);
        var (s_Params, s_Variadic) = ParseParameterList();
        ParseThrowSpec();
        return new FunctionType(s_Return, s_Params, s_Variadic, CallingConvention: s_Convention);
    }

    private void ParsePointerModifiers()
    {
        // E __ptr64, I __restrict, F __unaligned
        while (Peek() is 'E' or 'I' or 'F')
            m_Pos++;
    }

    /// <summary>
    /// A-D are cv for plain pointees, Q-T the same for member pointers (which a class name follows)
    /// </summary>
    private CvQuals ParseCvLetter(out bool p_IsMember)
    {
        var c = Next();
        p_IsMember = c is >= 'Q' and <= 'T';
        return c switch
        {
            'A' or 'Q' => CvQuals.None,
            'B' or 'R' => CvQuals.Const,
            'C' or 'S' => CvQuals.Volatile,
            'D' or 'T' => CvQuals.Const | CvQuals.Volatile,
            _ => throw Error("expected a cv qualifier"),
        };
    }

    #endregion

    #region Reading

    private bool AtEnd => m_Pos >= m_Text.Length;

    private char Peek(int p_Offset = 0) => m_Pos + p_Offset < m_Text.Length ? m_Text[m_Pos + p_Offset] : '\0';

    private char Next()
    {
        if (AtEnd)
            Fail("unexpected end of name");
        return m_Text[m_Pos++];
    }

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

    /// <summary>
    /// MSVC numbers: 0-9 are 1-10, otherwise hex digits A-P ending in @, ? in front for negative
    /// </summary>
    private long ParseNumber()
    {
        var s_Negative = Consume('?');
        long s_Value;
        if (char.IsAsciiDigit(Peek()))
        {
            s_Value = Next() - '0' + 1;
        }
        else
        {
            s_Value = 0;
            while (!Consume('@'))
            {
                var c = Next();
                if (c is < 'A' or > 'P')
                    Fail("bad number");
                s_Value = s_Value * 16 + (c - 'A');
            }
        }
        return s_Negative ? -s_Value : s_Value;
    }

    private string Print(CppType p_Type) => CppPrinter.Print(p_Type, s_Style);

    private void Fail(string p_Reason) => throw Error(p_Reason);

    private FormatException Error(string p_Reason) =>
        new($"Couldn't demangle at position {m_Pos} ({(AtEnd ? "end of name" : $"'{m_Text[m_Pos..Math.Min(m_Text.Length, m_Pos + 12)]}'")}): {p_Reason}.");

    #endregion
}
