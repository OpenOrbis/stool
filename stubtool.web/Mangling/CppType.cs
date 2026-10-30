using System.Text;

namespace stubtool.web.Mangling;

[Flags]
public enum CvQuals
{
    None = 0,
    Const = 1,
    Volatile = 2,
    Restrict = 4,
}

/// <summary>
/// One component of a qualified name, ex: "vector" with template arguments &lt;int&gt;. Conversion operators
/// ("operator bool") also carry the type they convert to.
/// </summary>
public sealed record NamePart(string Text, IReadOnlyList<CppType>? TemplateArgs = null, CppType? ConversionType = null)
{
    /// <summary>The name without any decoration, used for constructor and destructor names</summary>
    public string BaseName => Text.StartsWith('~') ? Text[1..] : Text;
}

public sealed record CppName(IReadOnlyList<NamePart> Parts)
{
    public CppName(params NamePart[] p_Parts) : this((IReadOnlyList<NamePart>)p_Parts) { }

    public NamePart Last => Parts[^1];

    public CppName Append(NamePart p_Part) => new([.. Parts, p_Part]);

    public CppName WithLastArgs(IReadOnlyList<CppType> p_Args) => new([.. Parts.Take(Parts.Count - 1), Parts[^1] with { TemplateArgs = p_Args }]);

    public CppName WithLastText(string p_Text) => new([.. Parts.Take(Parts.Count - 1), Parts[^1] with { Text = p_Text }]);
}

/// <summary>
/// A C++ type, as read from a mangled name or a declaration, printed the way c++filt or undname would
/// </summary>
public abstract record CppType;

public sealed record BuiltinType(string Name) : CppType;

/// <summary>A class, struct, union or enum, or a type name we know nothing more about (ex: a typedef)</summary>
public sealed record NamedType(CppName Name, string? Keyword = null) : CppType;

public sealed record QualifiedType(CppType Inner, CvQuals Quals) : CppType;

public sealed record PointerType(CppType Pointee) : CppType;

public sealed record ReferenceType(CppType Referee, bool RValue) : CppType;

public sealed record ArrayType(CppType Element, string Size) : CppType;

public sealed record FunctionType(CppType? Return, IReadOnlyList<CppType> Params, bool Variadic, CvQuals Quals = CvQuals.None,
    string RefQualifier = "", string? CallingConvention = null) : CppType;

public sealed record MemberPointerType(CppType Class, CppType Member) : CppType;

public sealed record PackExpansionType(CppType Pattern) : CppType;

/// <summary>A template argument pack, printed as its types separated by commas</summary>
public sealed record PackType(IReadOnlyList<CppType> Elements) : CppType;

/// <summary>A non-type template argument or anything else that is printed as written, ex: "5", "true"</summary>
public sealed record LiteralType(string Text) : CppType;

/// <summary>
/// Keeps the recursive parsers from overflowing the stack (which would take the whole server down) on deeply nested
/// or very long input
/// </summary>
internal sealed class NestingLimit
{
    public const int c_MaxDepth = 200;
    public const int c_MaxLength = 16 * 1024;

    private int m_Depth;

    public static void CheckLength(string p_Text)
    {
        if (p_Text.Length > c_MaxLength)
            throw new FormatException($"Names longer than {c_MaxLength} characters aren't supported.");
    }

    public Scope Enter()
    {
        if (++m_Depth > c_MaxDepth)
        {
            m_Depth--;
            throw new FormatException("The name is nested too deeply.");
        }
        return new Scope(this);
    }

    public readonly struct Scope(NestingLimit p_Limit) : IDisposable
    {
        public void Dispose() => p_Limit.m_Depth--;
    }
}

/// <summary>
/// The differences between how c++filt (Itanium) and undname (MSVC) print the same thing
/// </summary>
public sealed record CppPrintStyle(bool SpaceBeforePointer, bool SpaceBetweenPointerAndQualifier, bool ClassKeywords,
    bool SpaceBetweenClosingAngles, bool VoidForEmptyParams, bool SpaceBeforeArray)
{
    /// <summary>GNU c++filt: "char const*", "char* const", "std::vector&lt;int, std::allocator&lt;int&gt; &gt;"</summary>
    public static readonly CppPrintStyle Itanium = new(false, true, false, true, false, true);

    /// <summary>llvm-undname: "char const *", "char *const", "class std::vector&lt;int, class std::allocator&lt;int&gt;&gt;"</summary>
    public static readonly CppPrintStyle Msvc = new(true, false, true, false, true, false);
}

public static class CppPrinter
{
    public static string Print(CppType p_Type, CppPrintStyle p_Style) => Print(p_Type, "", p_Style);

    /// <summary>
    /// Prints a type around an inner declarator (a name, "*", "(&amp;)" ...), ex: Print(int[4], "(&amp;)") is "int (&amp;) [4]"
    /// </summary>
    public static string Print(CppType p_Type, string p_Inner, CppPrintStyle p_Style)
    {
        switch (p_Type)
        {
            case BuiltinType s_Builtin:
                return Join(s_Builtin.Name, p_Inner, p_Style);

            case LiteralType s_Literal:
                return Join(s_Literal.Text, p_Inner, p_Style);

            case NamedType s_Named:
                var s_Keyword = p_Style.ClassKeywords && s_Named.Keyword is not null ? s_Named.Keyword + " " : "";
                return Join(s_Keyword + PrintName(s_Named.Name, p_Style), p_Inner, p_Style);

            case QualifiedType { Inner: FunctionType s_Function } s_Qualified:
                // A cv qualified function type is a member function type, the qualifiers go after the parameters
                return Print(s_Function with { Quals = s_Function.Quals | s_Qualified.Quals }, p_Inner, p_Style);

            case QualifiedType s_Qualified when s_Qualified.Inner is PointerType or ReferenceType or MemberPointerType:
            {
                // "char* const": the qualifier belongs to the pointer, so it goes on the declarator side
                var s_Quals = PrintQuals(s_Qualified.Quals, p_Style);
                var s_Inner = p_Inner.Length == 0 ? s_Quals
                    : !p_Style.SpaceBeforePointer && p_Inner[0] is '*' or '&' ? s_Quals + p_Inner
                    : s_Quals + " " + p_Inner;
                return Print(s_Qualified.Inner, s_Inner, p_Style);
            }

            case QualifiedType s_Qualified:
                // "char const"
                return Join(Print(s_Qualified.Inner, p_Style) + " " + PrintQuals(s_Qualified.Quals, p_Style), p_Inner, p_Style);

            case PointerType s_Pointer:
                return Print(s_Pointer.Pointee, Wrap(s_Pointer.Pointee, "*" + PointerInner(s_Pointer.Pointee, p_Inner, p_Style)), p_Style);

            case ReferenceType s_Reference:
                return Print(s_Reference.Referee, Wrap(s_Reference.Referee, (s_Reference.RValue ? "&&" : "&") + PointerInner(s_Reference.Referee, p_Inner, p_Style)), p_Style);

            case MemberPointerType s_MemberPointer:
            {
                var s_Class = s_MemberPointer.Class is NamedType s_ClassName ? PrintName(s_ClassName.Name, p_Style) : Print(s_MemberPointer.Class, p_Style);
                return Print(s_MemberPointer.Member, Wrap(s_MemberPointer.Member, s_Class + "::*" + PointerInner(s_MemberPointer.Member, p_Inner, p_Style)), p_Style);
            }

            case ArrayType s_Array:
                var s_ArrayInner = p_Inner.Length > 0 && p_Style.SpaceBeforeArray ? p_Inner + " " : p_Inner;
                return Print(s_Array.Element, s_ArrayInner + "[" + s_Array.Size + "]", p_Style);

            case FunctionType s_Function:
            {
                var s_Suffix = "(" + PrintParams(s_Function.Params, s_Function.Variadic, p_Style) + ")";
                if (s_Function.Quals != CvQuals.None)
                    s_Suffix += " " + PrintQuals(s_Function.Quals, p_Style);
                if (s_Function.RefQualifier.Length > 0)
                    s_Suffix += " " + s_Function.RefQualifier;

                var s_Declarator = p_Inner + s_Suffix;
                return s_Function.Return is null ? s_Declarator : Print(s_Function.Return, s_Declarator, p_Style);
            }

            case PackType s_Pack:
                return Join(string.Join(", ", s_Pack.Elements.Select(e => Print(e, p_Style))), p_Inner, p_Style);

            case PackExpansionType s_Pack:
                return Print(s_Pack.Pattern, p_Inner, p_Style) + "...";

            default:
                throw new ArgumentOutOfRangeException(nameof(p_Type));
        }
    }

    public static string PrintName(CppName p_Name, CppPrintStyle p_Style) =>
        string.Join("::", p_Name.Parts.Select(p => PrintPart(p, p_Style)));

    public static string PrintPart(NamePart p_Part, CppPrintStyle p_Style)
    {
        if (p_Part.TemplateArgs is null)
            return p_Part.Text;

        var s_Builder = new StringBuilder(p_Part.Text);

        // "operator< <int>" rather than "operator<<int>"
        if (p_Part.Text.EndsWith('<'))
            s_Builder.Append(' ');

        s_Builder.Append('<').Append(string.Join(", ", p_Part.TemplateArgs.Select(a => Print(a, p_Style))));
        if (p_Style.SpaceBetweenClosingAngles && s_Builder[^1] == '>')
            s_Builder.Append(' ');
        return s_Builder.Append('>').ToString();
    }

    public static string PrintParams(IReadOnlyList<CppType> p_Params, bool p_Variadic, CppPrintStyle p_Style)
    {
        var s_Params = p_Params.Select(p => Print(p, p_Style)).ToList();
        if (p_Variadic)
            s_Params.Add("...");
        if (s_Params.Count == 0 && p_Style.VoidForEmptyParams)
            return "void";
        return string.Join(", ", s_Params);
    }

    public static string PrintQuals(CvQuals p_Quals, CppPrintStyle p_Style)
    {
        var s_Words = new List<string>();
        if (p_Quals.HasFlag(CvQuals.Const))
            s_Words.Add("const");
        if (p_Quals.HasFlag(CvQuals.Volatile))
            s_Words.Add("volatile");
        if (p_Quals.HasFlag(CvQuals.Restrict))
            s_Words.Add(p_Style == CppPrintStyle.Msvc ? "__restrict" : "restrict");
        return string.Join(" ", s_Words);
    }

    /// <summary>
    /// Puts the left side of a type before its declarator: "char" and "*" is "char*" (or "char *"), "int" and "x" is "int x"
    /// </summary>
    private static string Join(string p_Left, string p_Inner, CppPrintStyle p_Style)
    {
        if (p_Inner.Length == 0)
            return p_Left;
        if (p_Inner[0] is '*' or '&' && !p_Style.SpaceBeforePointer)
            return p_Left + p_Inner;
        return p_Left + " " + p_Inner;
    }

    /// <summary>
    /// What follows a * or &amp;: "* const" in c++filt, "*const" in undname. c++filt also spaces "void* (*)()", but
    /// not when the pointer itself ends up in parentheses: "void (*(*)())(int)".
    /// </summary>
    private static string PointerInner(CppType p_Target, string p_Inner, CppPrintStyle p_Style)
    {
        if (p_Inner.Length == 0)
            return p_Inner;
        if (char.IsLetter(p_Inner[0]) || p_Inner[0] == '_')
            return p_Style.SpaceBetweenPointerAndQualifier ? " " + p_Inner : p_Inner;
        return p_Inner[0] == '(' && Wrap(p_Target, "") == "" ? " " + p_Inner : p_Inner;
    }

    /// <summary>
    /// Pointers and references to functions and arrays need parentheses: "void (*)(int)", "int (&amp;) [4]"
    /// </summary>
    private static string Wrap(CppType p_Target, string p_Declarator)
    {
        var s_Target = p_Target is QualifiedType { Inner: FunctionType } s_Qualified ? s_Qualified.Inner : p_Target;
        return s_Target switch
        {
            FunctionType { CallingConvention: { } s_Convention } => "(" + s_Convention + " " + p_Declarator + ")",
            FunctionType or ArrayType => "(" + p_Declarator + ")",
            _ => p_Declarator,
        };
    }
}
