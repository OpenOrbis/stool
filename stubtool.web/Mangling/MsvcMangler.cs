using System.Text;
using System.Text.RegularExpressions;

namespace stubtool.web.Mangling;

/// <summary>
/// How a declaration's scope should be read when mangling for MSVC, which (unlike Itanium) encodes whether a function
/// is a class member and its access
/// </summary>
public enum MsvcFunctionKind
{
    /// <summary>Use what the declaration says (public:, static, virtual, const), otherwise a free function</summary>
    Auto,
    FreeFunction,
    PublicMember,
    ProtectedMember,
    PrivateMember,
}

/// <summary>
/// Mangles a declaration the way Microsoft Visual C++ does
/// </summary>
public sealed partial class MsvcMangler
{
    private static readonly CppPrintStyle s_Style = CppPrintStyle.Msvc;

    private static readonly Dictionary<string, string> s_BuiltinCodes = new()
    {
        ["void"] = "X", ["signed char"] = "C", ["char"] = "D", ["unsigned char"] = "E", ["short"] = "F",
        ["unsigned short"] = "G", ["int"] = "H", ["unsigned int"] = "I", ["long"] = "J", ["unsigned long"] = "K",
        ["float"] = "M", ["double"] = "N", ["long double"] = "O", ["bool"] = "_N", ["long long"] = "_J",
        ["unsigned long long"] = "_K", ["__int64"] = "_J", ["unsigned __int64"] = "_K", ["wchar_t"] = "_W",
        ["char16_t"] = "_S", ["char32_t"] = "_U", ["char8_t"] = "_Q", ["__int128"] = "_L", ["unsigned __int128"] = "_M",
        ["decltype(nullptr)"] = "$$T", ["std::nullptr_t"] = "$$T",
    };

    private static readonly Dictionary<string, string> s_OperatorCodes = MsvcDemangler.Operators
        .Where(p => !p.Value.StartsWith('`'))
        .ToDictionary(p => p.Value, p => p.Key);

    private readonly bool m_X64;
    private readonly StringBuilder m_Out = new();
    private List<string> m_Names = [];
    private List<string> m_ParamTypes = [];

    private MsvcMangler(bool p_X64) => m_X64 = p_X64;

    public static ManglingResult Mangle(CppDeclaration p_Declaration, bool p_X64, MsvcFunctionKind p_Kind, bool p_Static, bool p_Virtual)
    {
        var s_Target = p_X64 ? ManglingTarget.Msvc64 : ManglingTarget.Msvc32;
        var s_Unknown = new SortedSet<string>(StringComparer.Ordinal);
        var s_Declaration = p_Declaration with
        {
            Name = CppTypedefs.ResolveName(p_Declaration.Name, s_Target, s_Unknown),
            Type = p_Declaration.Type is null ? null : CppTypedefs.Resolve(p_Declaration.Type, s_Target, s_Unknown),
            Function = p_Declaration.Function is null ? null : CppTypedefs.ResolveFunction(p_Declaration.Function, s_Target, s_Unknown),
        };

        CppTypedefs.CheckSize(s_Declaration);

        var s_Notes = new List<string>();
        var s_Access = ResolveAccess(s_Declaration, p_Kind, s_Notes);
        var s_Static = p_Static || s_Declaration.IsStatic;
        var s_Virtual = p_Virtual || s_Declaration.IsVirtual;
        if (s_Access == MemberAccess.None && (s_Static || s_Virtual) && s_Declaration.IsFunction)
            throw new FormatException("Static and virtual only apply to class members, pick a member access.");

        var s_Mangler = new MsvcMangler(p_X64);
        if (s_Declaration.IsFunction)
            s_Mangler.MangleFunction(s_Declaration, s_Access, s_Static, s_Virtual);
        else
            s_Mangler.MangleVariable(s_Declaration, s_Access);

        if (s_Unknown.Count > 0)
            s_Notes.Add($"Mangled as classes: {string.Join(", ", s_Unknown)}. Write struct, union or enum in front of a name that isn't a class, and use the underlying type of typedefs.");

        var s_Description = s_Declaration.IsFunction
            ? (s_Access == MemberAccess.None ? "free function" : $"{s_Access.ToString().ToLowerInvariant()}{(s_Static ? " static" : s_Virtual ? " virtual" : "")} member function")
            : "variable";
        return new ManglingResult([new MangledSymbol(s_Mangler.m_Out.ToString(), s_Description)], s_Notes);
    }

    private static MemberAccess ResolveAccess(CppDeclaration p_Declaration, MsvcFunctionKind p_Kind, List<string> p_Notes)
    {
        switch (p_Kind)
        {
            case MsvcFunctionKind.FreeFunction:
                return MemberAccess.None;
            case MsvcFunctionKind.PublicMember:
                return MemberAccess.Public;
            case MsvcFunctionKind.ProtectedMember:
                return MemberAccess.Protected;
            case MsvcFunctionKind.PrivateMember:
                return MemberAccess.Private;
        }

        if (p_Declaration.Access != MemberAccess.None)
            return p_Declaration.Access;

        // Only class members can be const, virtual, static (in this sense), constructors or destructors
        var s_Function = p_Declaration.Function;
        if (p_Declaration.IsConstructor || p_Declaration.IsDestructor || p_Declaration.IsConversion || p_Declaration.IsVirtual ||
            p_Declaration.IsStatic || s_Function is { Quals: not CvQuals.None } or { RefQualifier.Length: > 0 })
        {
            p_Notes.Add("Mangled as a public member, pick the access if it's protected or private.");
            return MemberAccess.Public;
        }

        if (p_Declaration.Name.Parts.Count > 1)
        {
            var s_Scope = CppPrinter.PrintName(new CppName([.. p_Declaration.Name.Parts.Take(p_Declaration.Name.Parts.Count - 1)]), s_Style);
            p_Notes.Add($"Mangled as {(p_Declaration.IsFunction ? "a function" : "a variable")} in namespace {s_Scope}. If {s_Scope} is a class, pick the member's access.");
        }
        return MemberAccess.None;
    }

    #region Symbols

    private void MangleFunction(CppDeclaration p_Declaration, MemberAccess p_Access, bool p_Static, bool p_Virtual)
    {
        var s_Function = p_Declaration.Function!;
        m_Out.Append('?');
        MangleSymbolName(p_Declaration);

        // Access and kind: A private, I protected, Q public; +2 static, +4 virtual; Y free function
        if (p_Access == MemberAccess.None)
        {
            m_Out.Append('Y');
        }
        else
        {
            var s_Base = p_Access switch { MemberAccess.Private => 'A', MemberAccess.Protected => 'I', _ => 'Q' };
            m_Out.Append((char)(s_Base + (p_Static ? 2 : p_Virtual ? 4 : 0)));
        }

        var s_HasThis = p_Access != MemberAccess.None && !p_Static;
        if (s_HasThis)
        {
            if (m_X64)
                m_Out.Append('E');
            m_Out.Append(s_Function.RefQualifier switch { "&" => "G", "&&" => "H", _ => "" });
            m_Out.Append(CvLetter(s_Function.Quals));
        }

        m_Out.Append(CallingConventionLetter(s_Function.CallingConvention, s_HasThis, s_Function.Variadic));

        if (p_Declaration.IsConstructor || p_Declaration.IsDestructor)
            m_Out.Append('@');
        else if (p_Declaration.IsConversion)
            MangleReturnType(p_Declaration.Name.Last.ConversionType!);
        else
            MangleReturnType(s_Function.Return ?? throw new FormatException("MSVC mangles the return type, add it to the declaration."));

        MangleParameters(s_Function.Params, s_Function.Variadic);
        m_Out.Append('Z');
    }

    private void MangleVariable(CppDeclaration p_Declaration, MemberAccess p_Access)
    {
        var s_Type = p_Declaration.Type ?? throw new FormatException("MSVC mangles a variable's type, add it to the declaration.");
        m_Out.Append('?');
        MangleSymbolName(p_Declaration);

        m_Out.Append(p_Access switch
        {
            MemberAccess.Private => '0',
            MemberAccess.Protected => '1',
            MemberAccess.Public => '2',
            _ => '3',
        });

        var s_Quals = s_Type is QualifiedType { Inner: not (PointerType or ReferenceType) } s_Qualified ? s_Qualified.Quals : CvQuals.None;
        var s_Unqualified = s_Quals != CvQuals.None ? ((QualifiedType)s_Type).Inner : s_Type;
        MangleType(s_Unqualified);

        // Pointer variables repeat their pointee's qualifiers, other variables give their own
        if (Unqualify(s_Type) is PointerType or ReferenceType)
        {
            if (m_X64)
                m_Out.Append('E');
            m_Out.Append(CvLetter(QualsOf(Unqualify(s_Type) is PointerType s_Pointer ? s_Pointer.Pointee : ((ReferenceType)Unqualify(s_Type)).Referee)));
        }
        else
        {
            m_Out.Append(CvLetter(s_Quals));
        }
    }

    #endregion

    #region Names

    /// <summary>
    /// The symbol's own name then its scopes innermost first, ex: ??0LocalFile@np@sce@@ for sce::np::LocalFile::LocalFile
    /// </summary>
    private void MangleSymbolName(CppDeclaration p_Declaration)
    {
        var s_Parts = p_Declaration.Name.Parts;
        var s_Last = s_Parts[^1];

        if (p_Declaration.IsConstructor)
            m_Out.Append("?0");
        else if (p_Declaration.IsDestructor)
            m_Out.Append("?1");
        else if (p_Declaration.IsConversion)
            m_Out.Append("?B");
        else if (s_Last.Text.StartsWith("operator") && !IsIdentifier(s_Last.Text))
            m_Out.Append('?').Append(s_OperatorCodes.TryGetValue(s_Last.Text, out var s_Code) ? s_Code : throw new FormatException($"{s_Last.Text} can't be mangled for MSVC."));
        else if (s_Last.TemplateArgs is not null)
            // Function template names aren't remembered for back references
            m_Out.Append(MangleTemplateInstantiation(s_Last));
        else
            MangleSimpleName(s_Last.Text);

        for (var i = s_Parts.Count - 2; i >= 0; i--)
            MangleNamePiece(s_Parts[i]);
        m_Out.Append('@');
    }

    /// <summary>
    /// A class name as a type: Foo@ns@@
    /// </summary>
    private void MangleTypeName(CppName p_Name)
    {
        for (var i = p_Name.Parts.Count - 1; i >= 0; i--)
            MangleNamePiece(p_Name.Parts[i]);
        m_Out.Append('@');
    }

    private void MangleNamePiece(NamePart p_Part)
    {
        if (p_Part.Text == "(anonymous namespace)")
            throw new NotSupportedException("MSVC names anonymous namespaces with a hash that can't be worked out from the declaration.");

        if (p_Part.TemplateArgs is null)
        {
            MangleSimpleName(p_Part.Text);
            return;
        }

        var s_Instantiation = MangleTemplateInstantiation(p_Part);
        var s_Index = m_Names.IndexOf(s_Instantiation);
        if (s_Index >= 0)
        {
            m_Out.Append(s_Index);
            return;
        }

        m_Out.Append(s_Instantiation);
        if (m_Names.Count < 10)
            m_Names.Add(s_Instantiation);
    }

    private void MangleSimpleName(string p_Name)
    {
        if (!IsIdentifier(p_Name))
            throw new FormatException($"\"{p_Name}\" isn't a name that can be mangled.");

        var s_Index = m_Names.IndexOf(p_Name);
        if (s_Index >= 0)
        {
            m_Out.Append(s_Index);
            return;
        }

        m_Out.Append(p_Name).Append('@');
        if (m_Names.Count < 10)
            m_Names.Add(p_Name);
    }

    /// <summary>
    /// ?$name@args@, mangled with its own back reference tables
    /// </summary>
    private string MangleTemplateInstantiation(NamePart p_Part)
    {
        var s_Inner = new MsvcMangler(m_X64);
        s_Inner.m_Out.Append("?$");
        if (p_Part.Text.StartsWith("operator") && s_OperatorCodes.TryGetValue(p_Part.Text, out var s_Code))
            s_Inner.m_Out.Append('?').Append(s_Code);
        else
            s_Inner.MangleSimpleName(p_Part.Text);

        foreach (var s_Arg in p_Part.TemplateArgs!)
        {
            if (s_Arg is LiteralType s_Literal)
                s_Inner.MangleTemplateLiteral(s_Literal.Text);
            else if (s_Arg is QualifiedType { Inner: not (PointerType or MemberPointerType) } s_Qualified)
            {
                s_Inner.m_Out.Append("$$C").Append(CvLetter(s_Qualified.Quals));
                s_Inner.MangleType(s_Qualified.Inner);
            }
            else
                s_Inner.MangleType(s_Arg);
        }

        s_Inner.m_Out.Append('@');
        return s_Inner.m_Out.ToString();
    }

    private void MangleTemplateLiteral(string p_Text)
    {
        var s_Value = p_Text switch
        {
            "true" => 1,
            "false" => 0,
            _ => IntegerRegex().Match(p_Text) is { Success: true } s_Match
                ? long.Parse(s_Match.Groups["value"].Value) * (s_Match.Groups["minus"].Success ? -1 : 1)
                : throw new FormatException($"Template argument \"{p_Text}\" isn't supported, only integers, true and false are."),
        };
        m_Out.Append("$0").Append(EncodeNumber(s_Value));
    }

    /// <summary>
    /// 1-10 are 0-9, other values are hex digits A-P ending in @, negative values start with ?
    /// </summary>
    public static string EncodeNumber(long p_Value)
    {
        if (p_Value < 0)
            return "?" + EncodeNumber(-p_Value);
        if (p_Value is >= 1 and <= 10)
            return ((char)('0' + p_Value - 1)).ToString();
        if (p_Value == 0)
            return "A@";

        var s_Digits = "";
        for (var s_Value = p_Value; s_Value > 0; s_Value /= 16)
            s_Digits = (char)('A' + s_Value % 16) + s_Digits;
        return s_Digits + "@";
    }

    #endregion

    #region Types

    private void MangleReturnType(CppType p_Type)
    {
        // Classes, structs, unions and enums returned by value carry their qualifiers: ?A, ?B
        var s_Inner = Unqualify(p_Type);
        if (s_Inner is NamedType)
        {
            m_Out.Append('?').Append(CvLetter(QualsOf(p_Type)));
            MangleType(s_Inner);
            return;
        }

        MangleType(s_Inner is PointerType or ReferenceType ? p_Type : s_Inner);
    }

    private void MangleParameters(IReadOnlyList<CppType> p_Params, bool p_Variadic)
    {
        if (p_Params.Count == 0)
        {
            m_Out.Append(p_Variadic ? "Z" : "X");
            return;
        }

        foreach (var s_Param in p_Params)
            MangleParameter(s_Param);
        m_Out.Append(p_Variadic ? 'Z' : '@');
    }

    /// <summary>
    /// Parameters longer than one character are remembered, and repeats refer back to them with 0-9
    /// </summary>
    private void MangleParameter(CppType p_Type)
    {
        var s_Type = p_Type switch
        {
            // Arrays decay to const pointers, functions to pointers
            ArrayType s_Array => new QualifiedType(new PointerType(s_Array.Element), CvQuals.Const),
            FunctionType s_Function => new PointerType(s_Function),
            // Top level const on a value parameter isn't part of the signature, on a pointer it is
            QualifiedType { Inner: not (PointerType or ReferenceType or MemberPointerType) } s_Qualified => s_Qualified.Inner,
            _ => p_Type,
        };

        var s_Key = CppPrinter.Print(s_Type, s_Style);
        var s_Index = m_ParamTypes.IndexOf(s_Key);
        if (s_Index >= 0)
        {
            m_Out.Append(s_Index);
            return;
        }

        var s_Start = m_Out.Length;
        MangleType(s_Type);
        if (m_Out.Length - s_Start > 1 && m_ParamTypes.Count < 10)
            m_ParamTypes.Add(s_Key);
    }

    private void MangleType(CppType p_Type)
    {
        switch (p_Type)
        {
            case BuiltinType s_Builtin:
                m_Out.Append(s_BuiltinCodes.TryGetValue(s_Builtin.Name, out var s_Code) ? s_Code : throw new FormatException($"\"{s_Builtin.Name}\" can't be mangled for MSVC."));
                return;

            case NamedType s_Named:
                m_Out.Append(s_Named.Keyword switch { "struct" => "U", "union" => "T", "enum" => "W4", _ => "V" });
                MangleTypeName(s_Named.Name);
                return;

            case QualifiedType { Inner: PointerType s_Pointer } s_Qualified:
                ManglePointer(s_Pointer, s_Qualified.Quals);
                return;

            case QualifiedType { Inner: MemberPointerType s_Member } s_Qualified:
                ManglePointer(s_Member, s_Qualified.Quals);
                return;

            case QualifiedType s_Qualified:
                // Only reachable for a qualified type outside a pointer, where MSVC has nowhere to put the qualifiers
                MangleType(s_Qualified.Inner);
                return;

            case PointerType or MemberPointerType:
                ManglePointer(p_Type, CvQuals.None);
                return;

            case ReferenceType s_Reference:
                m_Out.Append(s_Reference.RValue ? "$$Q" : "A");
                ManglePointee(s_Reference.Referee);
                return;

            case FunctionType s_Function:
                m_Out.Append("$$A6");
                MangleFunctionType(s_Function);
                return;

            case ArrayType:
                ManglePointee(p_Type);
                return;

            default:
                throw new FormatException($"\"{CppPrinter.Print(p_Type, s_Style)}\" can't be mangled for MSVC.");
        }
    }

    private void ManglePointer(CppType p_Pointer, CvQuals p_PointerQuals)
    {
        m_Out.Append(p_PointerQuals.HasFlag(CvQuals.Const)
            ? p_PointerQuals.HasFlag(CvQuals.Volatile) ? 'S' : 'Q'
            : p_PointerQuals.HasFlag(CvQuals.Volatile) ? 'R' : 'P');

        switch (p_Pointer)
        {
            case PointerType { Pointee: FunctionType s_Function }:
                m_Out.Append('6');
                MangleFunctionType(s_Function);
                return;

            case PointerType s_Pointer:
                ManglePointee(s_Pointer.Pointee);
                return;

            case MemberPointerType { Member: FunctionType s_Method, Class: NamedType s_Class }:
                // P8 class @ this-qualifiers function
                m_Out.Append('8');
                MangleTypeName(s_Class.Name);
                if (m_X64)
                    m_Out.Append('E');
                m_Out.Append(CvLetter(s_Method.Quals));
                MangleFunctionType(s_Method with { Quals = CvQuals.None }, true);
                return;

            case MemberPointerType { Class: NamedType s_DataClass } s_Data:
                if (m_X64)
                    m_Out.Append('E');
                // Q-T are A-D for member pointers, followed by the class
                m_Out.Append((char)(CvLetter(QualsOf(s_Data.Member)) - 'A' + 'Q'));
                MangleTypeName(s_DataClass.Name);
                MangleType(Unqualify(s_Data.Member));
                return;

            default:
                throw new FormatException("Unsupported pointer.");
        }
    }

    /// <summary>
    /// __ptr64, the pointee's qualifiers, then the pointee (a const pointer pointee repeats its const: PEBQEBD)
    /// </summary>
    private void ManglePointee(CppType p_Pointee)
    {
        if (m_X64)
            m_Out.Append('E');
        m_Out.Append(CvLetter(QualsOf(p_Pointee)));

        var s_Inner = Unqualify(p_Pointee);
        if (s_Inner is ArrayType)
        {
            // Y <dimensions> <sizes> <element>
            var s_Sizes = new List<long>();
            while (s_Inner is ArrayType s_Array)
            {
                s_Sizes.Add(long.TryParse(s_Array.Size, out var s_Size) ? s_Size : throw new FormatException($"Array size \"{s_Array.Size}\" must be a number."));
                s_Inner = s_Array.Element;
            }
            m_Out.Append('Y').Append(EncodeNumber(s_Sizes.Count));
            foreach (var s_Size in s_Sizes)
                m_Out.Append(EncodeNumber(s_Size));
            MangleType(Unqualify(s_Inner));
            return;
        }

        MangleType(p_Pointee is QualifiedType { Inner: PointerType or MemberPointerType } ? p_Pointee : s_Inner);
    }

    private void MangleFunctionType(FunctionType p_Function, bool p_IsMember = false)
    {
        m_Out.Append(CallingConventionLetter(p_Function.CallingConvention, p_IsMember, p_Function.Variadic));
        MangleReturnType(p_Function.Return ?? new BuiltinType("void"));
        MangleParameters(p_Function.Params, p_Function.Variadic);
        m_Out.Append('Z');
    }

    /// <summary>
    /// x64 has one calling convention (except __vectorcall). On x86 members default to __thiscall unless they're
    /// variadic, everything else to __cdecl.
    /// </summary>
    private char CallingConventionLetter(string? p_Convention, bool p_IsMember, bool p_Variadic)
    {
        if (p_Convention == "__vectorcall")
            return 'Q';
        if (m_X64)
            return 'A';
        return p_Convention switch
        {
            "__cdecl" => 'A',
            "__thiscall" => 'E',
            "__stdcall" => 'G',
            "__fastcall" => 'I',
            _ => p_IsMember && !p_Variadic ? 'E' : 'A',
        };
    }

    private static CppType Unqualify(CppType p_Type) => p_Type is QualifiedType s_Qualified ? s_Qualified.Inner : p_Type;

    private static CvQuals QualsOf(CppType p_Type) => p_Type is QualifiedType s_Qualified ? s_Qualified.Quals : CvQuals.None;

    private static char CvLetter(CvQuals p_Quals) =>
        (p_Quals & (CvQuals.Const | CvQuals.Volatile)) switch
        {
            CvQuals.Const => 'B',
            CvQuals.Volatile => 'C',
            CvQuals.Const | CvQuals.Volatile => 'D',
            _ => 'A',
        };

    private static bool IsIdentifier(string p_Text) => IdentifierRegex().IsMatch(p_Text);

    #endregion

    [GeneratedRegex(@"^[A-Za-z_$][A-Za-z0-9_$]*$")]
    private static partial Regex IdentifierRegex();

    [GeneratedRegex(@"^(?<minus>-)?(?<value>\d+)[uUlL]*$")]
    private static partial Regex IntegerRegex();
}
