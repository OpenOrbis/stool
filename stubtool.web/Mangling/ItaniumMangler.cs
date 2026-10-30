using System.Text;
using System.Text.RegularExpressions;

namespace stubtool.web.Mangling;

public sealed record MangledSymbol(string Symbol, string Description);

public sealed record ManglingResult(IReadOnlyList<MangledSymbol> Symbols, IReadOnlyList<string> Notes);

/// <summary>
/// Mangles a declaration for the Itanium C++ ABI (GCC, Clang, PS4). Function templates aren't supported, since their
/// mangling depends on the template's declaration, not just the specialization.
/// </summary>
public sealed partial class ItaniumMangler
{
    private static readonly CppPrintStyle s_Style = CppPrintStyle.Itanium;

    private static readonly Dictionary<string, char> s_BuiltinCodes =
        ItaniumDemangler.Builtins.ToDictionary(p => p.Value, p => p.Key);

    private static readonly Dictionary<string, string> s_DBuiltinCodes =
        ItaniumDemangler.DBuiltins.ToDictionary(p => p.Value, p => "D" + p.Key);

    // Binary operators win for the codes that are both, unary ones are picked by the number of operands
    private static readonly Dictionary<string, string> s_OperatorCodes = ItaniumDemangler.Operators
        .Where(p => p.Key is not ("ps" or "ng" or "ad" or "de"))
        .ToDictionary(p => char.IsAsciiLetter(p.Value[0]) ? "operator " + p.Value : "operator" + p.Value, p => p.Key);

    private static readonly Dictionary<string, string> s_UnaryOperatorCodes = new()
    {
        ["operator+"] = "ps", ["operator-"] = "ng", ["operator&"] = "ad", ["operator*"] = "de",
    };

    private static readonly Dictionary<string, string> s_Abbreviations = new()
    {
        ["std::allocator"] = "Sa",
        ["std::basic_string"] = "Sb",
        ["std::basic_string<char, std::char_traits<char>, std::allocator<char> >"] = "Ss",
        ["std::basic_istream<char, std::char_traits<char> >"] = "Si",
        ["std::basic_ostream<char, std::char_traits<char> >"] = "So",
        ["std::basic_iostream<char, std::char_traits<char> >"] = "Sd",
    };

    private readonly StringBuilder m_Out = new();
    private readonly List<string> m_Subs = [];
    private readonly bool m_UnaryOperator;
    private readonly string m_CtorDtorCode;

    private ItaniumMangler(bool p_UnaryOperator, string p_CtorDtorCode)
    {
        m_UnaryOperator = p_UnaryOperator;
        m_CtorDtorCode = p_CtorDtorCode;
    }

    public static ManglingResult Mangle(CppDeclaration p_Declaration)
    {
        var s_Unknown = new SortedSet<string>(StringComparer.Ordinal);
        var s_Declaration = p_Declaration with
        {
            Name = CppTypedefs.ResolveName(p_Declaration.Name, ManglingTarget.Itanium, s_Unknown),
            Function = p_Declaration.Function is null ? null : CppTypedefs.ResolveFunction(p_Declaration.Function, ManglingTarget.Itanium, s_Unknown),
        };

        CppTypedefs.CheckSize(s_Declaration);

        var s_Notes = new List<string>();
        var s_Name = s_Declaration.Name;
        if (s_Name.Last.TemplateArgs is not null && s_Declaration.IsFunction && !s_Declaration.IsConstructor)
            throw new NotSupportedException("Function templates can't be mangled from a declaration (their mangling refers to the template's parameters).");

        if (!s_Declaration.IsFunction && s_Name.Parts.Count == 1)
        {
            s_Notes.Add("Variables outside a namespace or class aren't mangled.");
            return new ManglingResult([new MangledSymbol(s_Name.Last.Text, "variable")], s_Notes);
        }

        // Operators taking one operand (counting this) are the unary ones, ex: operator-() const
        var s_Operands = (s_Declaration.Function?.Params.Count ?? 0) + (s_Name.Parts.Count > 1 && !s_Declaration.IsStatic ? 1 : 0);
        var s_Unary = s_Operands == 1;

        IEnumerable<(string Code, string Description)> s_Variants = s_Declaration.IsConstructor
            ? [("C1", "complete object constructor"), ("C2", "base object constructor")]
            : s_Declaration.IsDestructor
                ? [("D1", "complete object destructor"), ("D2", "base object destructor"), ("D0", "deleting destructor (virtual destructors only)")]
                : [("", s_Declaration.IsFunction ? "function" : "variable")];

        var s_Symbols = new List<MangledSymbol>();
        foreach (var (s_Code, s_Description) in s_Variants)
        {
            var s_Mangler = new ItaniumMangler(s_Unary, s_Code);
            s_Mangler.MangleEncoding(s_Declaration);
            s_Symbols.Add(new MangledSymbol(s_Mangler.m_Out.ToString(), s_Description));
        }

        if (s_Unknown.Count > 0)
            s_Notes.Add($"Mangled as class names: {string.Join(", ", s_Unknown)}. If any is a typedef, use its underlying type instead.");

        return new ManglingResult(s_Symbols, s_Notes);
    }

    private void MangleEncoding(CppDeclaration p_Declaration)
    {
        m_Out.Append("_Z");

        var s_Function = p_Declaration.Function;
        var s_Parts = p_Declaration.Name.Parts;
        var s_IsStd = s_Parts.Count > 1 && s_Parts[0] is { Text: "std", TemplateArgs: null };
        var s_Scoped = s_Parts.Count - (s_IsStd ? 1 : 0) > 1;

        if (!s_Scoped && s_Function is { Quals: CvQuals.None, RefQualifier: "" } or null)
        {
            // Unscoped: _Z3foov, _ZSt9terminatev
            if (s_IsStd)
                m_Out.Append("St");
            MangleUnqualified(s_Parts[^1], true);
        }
        else
        {
            m_Out.Append('N');
            if (s_Function is not null)
            {
                MangleQuals(s_Function.Quals);
                m_Out.Append(s_Function.RefQualifier switch { "&" => "R", "&&" => "O", _ => "" });
            }
            ManglePrefix(s_Parts, s_Parts.Count, true, true);
            m_Out.Append('E');
        }

        if (s_Function is null)
            return;

        if (s_Function.Params.Count == 0)
            m_Out.Append(s_Function.Variadic ? "" : "v");
        foreach (var s_Param in s_Function.Params)
            MangleType(Decay(s_Param));
        if (s_Function.Variadic)
            m_Out.Append('z');
    }

    /// <summary>
    /// Parameters are mangled as the function sees them: arrays and functions become pointers, top level const goes
    /// </summary>
    private static CppType Decay(CppType p_Type) => p_Type switch
    {
        ArrayType s_Array => new PointerType(s_Array.Element),
        FunctionType { Quals: CvQuals.None } s_Function => new PointerType(s_Function),
        QualifiedType { Inner: not FunctionType } s_Qualified => Decay(s_Qualified.Inner),
        _ => p_Type,
    };

    #region Names

    /// <summary>
    /// Mangles the first p_Count parts of a nested name, using and adding substitutions for each prefix. The full
    /// name (p_IsFinal) isn't a substitution candidate here, a class type adds it itself. p_IsFunctionName marks the
    /// declaration's own name, whose last part may be a constructor, destructor or unary operator.
    /// </summary>
    private void ManglePrefix(IReadOnlyList<NamePart> p_Parts, int p_Count, bool p_IsFinal, bool p_IsFunctionName = false)
    {
        if (p_Count == 1 && p_Parts[0] is { Text: "std", TemplateArgs: null })
        {
            m_Out.Append("St");
            return;
        }

        var s_Key = NameKey(p_Parts, p_Count, true);
        if (!p_IsFinal && (TryAbbreviation(s_Key) || TrySubstitution(s_Key)))
            return;

        var s_Part = p_Parts[p_Count - 1];
        var s_IsLast = p_IsFinal && p_IsFunctionName;
        if (s_Part.TemplateArgs is not null)
        {
            var s_TemplateKey = NameKey(p_Parts, p_Count, false);
            if (!TryAbbreviation(s_TemplateKey) && !TrySubstitution(s_TemplateKey))
            {
                if (p_Count > 1)
                    ManglePrefix(p_Parts, p_Count - 1, false);
                MangleUnqualified(s_Part, s_IsLast);
                m_Subs.Add(s_TemplateKey);
            }
            MangleTemplateArgs(s_Part.TemplateArgs);
        }
        else
        {
            if (p_Count > 1)
                ManglePrefix(p_Parts, p_Count - 1, false);
            MangleUnqualified(s_Part, s_IsLast, p_Count > 1 ? p_Parts[p_Count - 2] : null);
        }

        if (!p_IsFinal)
            m_Subs.Add(s_Key);
    }

    /// <summary>
    /// A class or enum used as a type: Foo, St9exception, N3sce2np6HandleE, with substitutions
    /// </summary>
    private void MangleClassName(CppName p_Name)
    {
        var s_Parts = p_Name.Parts;
        var s_Key = NameKey(s_Parts, s_Parts.Count, true);
        if (TryAbbreviation(s_Key) || TrySubstitution(s_Key))
            return;

        var s_IsStd = s_Parts.Count > 1 && s_Parts[0] is { Text: "std", TemplateArgs: null };
        if (s_Parts.Count - (s_IsStd ? 1 : 0) == 1)
        {
            var s_Part = s_Parts[^1];
            if (s_Part.TemplateArgs is not null)
            {
                var s_TemplateKey = NameKey(s_Parts, s_Parts.Count, false);
                if (!TryAbbreviation(s_TemplateKey) && !TrySubstitution(s_TemplateKey))
                {
                    if (s_IsStd)
                        m_Out.Append("St");
                    MangleUnqualified(s_Part, false);
                    m_Subs.Add(s_TemplateKey);
                }
                MangleTemplateArgs(s_Part.TemplateArgs);
            }
            else
            {
                if (s_IsStd)
                    m_Out.Append("St");
                MangleUnqualified(s_Part, false);
            }
        }
        else
        {
            m_Out.Append('N');
            ManglePrefix(s_Parts, s_Parts.Count, true);
            m_Out.Append('E');
        }

        m_Subs.Add(s_Key);
    }

    private void MangleUnqualified(NamePart p_Part, bool p_IsFunctionName, NamePart? p_Scope = null)
    {
        var s_Text = p_Part.Text;

        if (p_IsFunctionName && m_CtorDtorCode.Length > 0)
        {
            m_Out.Append(m_CtorDtorCode);
            return;
        }

        if (p_Part.ConversionType is { } s_Conversion)
        {
            m_Out.Append("cv");
            MangleType(s_Conversion);
            return;
        }

        if (s_Text.StartsWith("operator"))
        {
            if (m_UnaryOperator && p_IsFunctionName && s_UnaryOperatorCodes.TryGetValue(s_Text, out var s_Unary))
            {
                m_Out.Append(s_Unary);
                return;
            }
            if (s_OperatorCodes.TryGetValue(s_Text, out var s_Code))
            {
                m_Out.Append(s_Code);
                return;
            }
            if (s_Text.StartsWith("operator\"\" "))
            {
                m_Out.Append("li");
                AppendSourceName(s_Text["operator\"\" ".Length..]);
                return;
            }
        }

        if (s_Text == "(anonymous namespace)")
        {
            m_Out.Append("12_GLOBAL__N_1");
            return;
        }

        // ABI tags follow the name: Foo[abi:cxx11] is 3FooB5cxx11
        var s_Tags = s_Text.Split("[abi:");
        if (!IdentifierRegex().IsMatch(s_Tags[0]))
            throw new FormatException($"\"{s_Text}\" isn't a name that can be mangled.");

        AppendSourceName(s_Tags[0]);
        foreach (var s_Tag in s_Tags.Skip(1))
        {
            m_Out.Append('B');
            AppendSourceName(s_Tag.TrimEnd(']'));
        }
    }

    private void AppendSourceName(string p_Name) => m_Out.Append(p_Name.Length).Append(p_Name);

    private void MangleTemplateArgs(IReadOnlyList<CppType> p_Args)
    {
        m_Out.Append('I');
        foreach (var s_Arg in p_Args)
        {
            if (s_Arg is LiteralType s_Literal)
                MangleLiteral(s_Literal.Text);
            else
                MangleType(s_Arg);
        }
        m_Out.Append('E');
    }

    private void MangleLiteral(string p_Text)
    {
        switch (p_Text)
        {
            case "true":
                m_Out.Append("Lb1E");
                return;
            case "false":
                m_Out.Append("Lb0E");
                return;
            case "nullptr":
                m_Out.Append("LDnE");
                return;
        }

        var s_Match = IntegerRegex().Match(p_Text);
        if (!s_Match.Success)
            throw new FormatException($"Template argument \"{p_Text}\" isn't supported, only integers, true, false and nullptr are.");

        var s_Unsigned = s_Match.Groups["unsigned"].Success;
        var s_Code = s_Match.Groups["long"].Value.Length switch
        {
            0 => s_Unsigned ? 'j' : 'i',
            1 => s_Unsigned ? 'm' : 'l',
            _ => s_Unsigned ? 'y' : 'x',
        };
        m_Out.Append('L').Append(s_Code).Append(s_Match.Groups["minus"].Success ? "n" : "").Append(s_Match.Groups["value"].Value).Append('E');
    }

    #endregion

    #region Types

    private void MangleType(CppType p_Type)
    {
        switch (p_Type)
        {
            case BuiltinType s_Builtin:
                if (s_BuiltinCodes.TryGetValue(s_Builtin.Name, out var s_Code))
                    m_Out.Append(s_Code);
                else if (s_DBuiltinCodes.TryGetValue(s_Builtin.Name, out var s_DCode))
                    m_Out.Append(s_DCode);
                else
                    throw new FormatException($"\"{s_Builtin.Name}\" can't be mangled.");
                return;

            case NamedType s_Named:
                MangleClassName(s_Named.Name);
                return;

            case LiteralType or PackType or PackExpansionType:
                throw new FormatException($"\"{CppPrinter.Print(p_Type, s_Style)}\" can't be mangled as a type.");
        }

        var s_Key = "T:" + CppPrinter.Print(p_Type, s_Style);
        if (TrySubstitution(s_Key))
            return;

        switch (p_Type)
        {
            case QualifiedType s_Qualified:
                MangleQuals(s_Qualified.Quals);
                MangleType(s_Qualified.Inner);
                break;

            case PointerType s_Pointer:
                m_Out.Append('P');
                MangleType(s_Pointer.Pointee);
                break;

            case ReferenceType s_Reference:
                m_Out.Append(s_Reference.RValue ? 'O' : 'R');
                MangleType(s_Reference.Referee);
                break;

            case ArrayType s_Array:
                m_Out.Append('A').Append(s_Array.Size).Append('_');
                MangleType(s_Array.Element);
                break;

            case MemberPointerType s_Member:
                m_Out.Append('M');
                MangleType(s_Member.Class);
                MangleType(s_Member.Member);
                break;

            case FunctionType { Quals: not CvQuals.None } s_Qualified:
                // A member function type's qualifiers wrap it: KFviE
                MangleQuals(s_Qualified.Quals);
                MangleType(s_Qualified with { Quals = CvQuals.None });
                break;

            case FunctionType s_Function:
                m_Out.Append('F');
                MangleType(s_Function.Return ?? new BuiltinType("void"));
                if (s_Function.Params.Count == 0 && !s_Function.Variadic)
                    m_Out.Append('v');
                foreach (var s_Param in s_Function.Params)
                    MangleType(Decay(s_Param));
                if (s_Function.Variadic)
                    m_Out.Append('z');
                m_Out.Append(s_Function.RefQualifier switch { "&" => "R", "&&" => "O", _ => "" });
                m_Out.Append('E');
                break;
        }

        m_Subs.Add(s_Key);
    }

    private void MangleQuals(CvQuals p_Quals)
    {
        if (p_Quals.HasFlag(CvQuals.Restrict))
            m_Out.Append('r');
        if (p_Quals.HasFlag(CvQuals.Volatile))
            m_Out.Append('V');
        if (p_Quals.HasFlag(CvQuals.Const))
            m_Out.Append('K');
    }

    #endregion

    #region Substitutions

    /// <summary>
    /// The substitution key of the first p_Count parts, with or without the last part's template arguments.
    /// Class types use the same keys, so a class seen as a prefix is found again as a type and the other way around.
    /// </summary>
    private static string NameKey(IReadOnlyList<NamePart> p_Parts, int p_Count, bool p_WithArgs)
    {
        var s_Parts = p_Parts.Take(p_Count).ToList();
        if (!p_WithArgs)
            s_Parts[^1] = s_Parts[^1] with { TemplateArgs = null };
        return "N:" + CppPrinter.PrintName(new CppName(s_Parts), s_Style);
    }

    private bool TryAbbreviation(string p_Key)
    {
        if (!s_Abbreviations.TryGetValue(p_Key[2..], out var s_Abbreviation))
            return false;
        m_Out.Append(s_Abbreviation);
        return true;
    }

    private bool TrySubstitution(string p_Key)
    {
        var s_Index = m_Subs.IndexOf(p_Key);
        if (s_Index < 0)
            return false;

        m_Out.Append('S');
        if (s_Index > 0)
            m_Out.Append(ToBase36(s_Index - 1));
        m_Out.Append('_');
        return true;
    }

    private static string ToBase36(int p_Value)
    {
        const string c_Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        var s_Result = "";
        do
        {
            s_Result = c_Digits[p_Value % 36] + s_Result;
            p_Value /= 36;
        } while (p_Value > 0);
        return s_Result;
    }

    #endregion

    [GeneratedRegex(@"^[A-Za-z_$][A-Za-z0-9_$]*$")]
    private static partial Regex IdentifierRegex();

    [GeneratedRegex(@"^(?<minus>-)?(?<value>\d+)(?<unsigned>[uU])?(?<long>[lL]{0,2})$")]
    private static partial Regex IntegerRegex();
}
