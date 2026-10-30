namespace stubtool.web.Mangling;

public enum ManglingTarget
{
    /// <summary>GCC/Clang on 64-bit Linux, FreeBSD and the PS4 (LP64: long is 64 bits)</summary>
    Itanium,
    /// <summary>MSVC 64-bit (LLP64: long is 32 bits, pointers are __ptr64)</summary>
    Msvc64,
    /// <summary>MSVC 32-bit</summary>
    Msvc32,
}

/// <summary>
/// Mangled names use a typedef's underlying type, so the common standard typedefs are replaced before mangling,
/// as are the std::string style aliases. Any other unknown name is mangled as a class and reported back.
/// </summary>
public static class CppTypedefs
{
    private static readonly Dictionary<string, string> s_Fixed = new()
    {
        ["int8_t"] = "signed char", ["uint8_t"] = "unsigned char", ["int16_t"] = "short", ["uint16_t"] = "unsigned short",
        ["int32_t"] = "int", ["uint32_t"] = "unsigned int", ["nullptr_t"] = "decltype(nullptr)",
    };

    private static readonly Dictionary<string, string> s_Lp64 = new()
    {
        ["int64_t"] = "long", ["uint64_t"] = "unsigned long", ["size_t"] = "unsigned long", ["ssize_t"] = "long",
        ["ptrdiff_t"] = "long", ["intptr_t"] = "long", ["uintptr_t"] = "unsigned long", ["off_t"] = "long",
        ["time_t"] = "long", ["intmax_t"] = "long", ["uintmax_t"] = "unsigned long",
    };

    private static readonly Dictionary<string, string> s_Llp64 = new()
    {
        ["int64_t"] = "long long", ["uint64_t"] = "unsigned long long", ["size_t"] = "unsigned long long",
        ["ssize_t"] = "long long", ["ptrdiff_t"] = "long long", ["intptr_t"] = "long long",
        ["uintptr_t"] = "unsigned long long", ["time_t"] = "long long", ["intmax_t"] = "long long",
        ["uintmax_t"] = "unsigned long long",
    };

    private static readonly Dictionary<string, string> s_Ilp32 = new()
    {
        ["int64_t"] = "long long", ["uint64_t"] = "unsigned long long", ["size_t"] = "unsigned int", ["ssize_t"] = "int",
        ["ptrdiff_t"] = "int", ["intptr_t"] = "int", ["uintptr_t"] = "unsigned int", ["time_t"] = "long long",
        ["intmax_t"] = "long long", ["uintmax_t"] = "unsigned long long",
    };

    // std classes declared as struct, which MSVC mangles differently from class
    private static readonly HashSet<string> s_StdStructs =
    [
        "char_traits", "pair", "hash", "less", "greater", "equal_to", "not_equal_to", "less_equal", "greater_equal",
        "default_delete", "integral_constant", "nothrow_t", "input_iterator_tag", "output_iterator_tag",
        "forward_iterator_tag", "bidirectional_iterator_tag", "random_access_iterator_tag", "plus", "minus", "tm",
    ];

    /// <summary>
    /// Replaces typedefs and aliases throughout a type, and collects the names that are left as unknown classes
    /// </summary>
    public static CppType Resolve(CppType p_Type, ManglingTarget p_Target, ISet<string> p_UnknownNames) => p_Type switch
    {
        NamedType s_Named => ResolveNamed(s_Named, p_Target, p_UnknownNames),
        QualifiedType s_Qualified => s_Qualified with { Inner = Resolve(s_Qualified.Inner, p_Target, p_UnknownNames) },
        PointerType s_Pointer => s_Pointer with { Pointee = Resolve(s_Pointer.Pointee, p_Target, p_UnknownNames) },
        ReferenceType s_Reference => s_Reference with { Referee = Resolve(s_Reference.Referee, p_Target, p_UnknownNames) },
        ArrayType s_Array => s_Array with { Element = Resolve(s_Array.Element, p_Target, p_UnknownNames) },
        MemberPointerType s_Member => new MemberPointerType(Resolve(s_Member.Class, p_Target, p_UnknownNames), Resolve(s_Member.Member, p_Target, p_UnknownNames)),
        FunctionType s_Function => ResolveFunction(s_Function, p_Target, p_UnknownNames),
        _ => p_Type,
    };

    public static FunctionType ResolveFunction(FunctionType p_Function, ManglingTarget p_Target, ISet<string> p_UnknownNames) => p_Function with
    {
        Return = p_Function.Return is null ? null : Resolve(p_Function.Return, p_Target, p_UnknownNames),
        Params = [.. p_Function.Params.Select(p => Resolve(p, p_Target, p_UnknownNames))],
    };

    public static CppName ResolveName(CppName p_Name, ManglingTarget p_Target, ISet<string> p_UnknownNames) => new(
    [
        .. p_Name.Parts.Select(p => p with
        {
            TemplateArgs = p.TemplateArgs?.Select(a => Resolve(a, p_Target, p_UnknownNames)).ToList(),
            ConversionType = p.ConversionType is null ? null : Resolve(p.ConversionType, p_Target, p_UnknownNames),
        }),
    ]);

    private static CppType ResolveNamed(NamedType p_Named, ManglingTarget p_Target, ISet<string> p_UnknownNames)
    {
        var s_Parts = p_Named.Name.Parts;
        var s_IsStd = s_Parts.Count == 2 && s_Parts[0] is { Text: "std", TemplateArgs: null };
        var s_Last = s_Parts[^1];

        // size_t, std::size_t, int32_t, ...
        if ((s_Parts.Count == 1 || s_IsStd) && s_Last.TemplateArgs is null && p_Named.Keyword is null)
        {
            var s_Sized = p_Target switch
            {
                ManglingTarget.Itanium => s_Lp64,
                ManglingTarget.Msvc64 => s_Llp64,
                _ => s_Ilp32,
            };
            if (s_Fixed.TryGetValue(s_Last.Text, out var s_Builtin) || s_Sized.TryGetValue(s_Last.Text, out s_Builtin))
                return new BuiltinType(s_Builtin);

            if (s_IsStd && s_Last.Text is "string" or "wstring" or "u16string" or "u32string" or "istream" or "ostream" or "iostream")
                return StdAlias(s_Last.Text);
        }

        var s_Name = ResolveName(p_Named.Name, p_Target, p_UnknownNames);
        if (s_IsStd && s_Name.Last.TemplateArgs is { } s_Args)
            s_Name = s_Name.WithLastArgs(CompleteStdArgs(s_Last.Text, s_Args));

        var s_Keyword = p_Named.Keyword;
        if (s_Keyword is null)
        {
            if (s_Parts[0].Text == "std")
                s_Keyword = s_StdStructs.Contains(s_Last.Text) ? "struct" : "class";
            else
                p_UnknownNames.Add(CppPrinter.PrintName(p_Named.Name, CppPrintStyle.Itanium));
        }

        return new NamedType(s_Name, s_Keyword ?? "class");
    }

    /// <summary>
    /// Filling in default template arguments repeats types (vector&lt;T&gt; holds T twice), so nested templates grow
    /// exponentially. Stops before a declaration gets too big to print or mangle.
    /// </summary>
    public static void CheckSize(CppDeclaration p_Declaration)
    {
        const int c_MaxNodes = 20000;
        var s_Count = 0;

        void Visit(CppType? p_Type)
        {
            if (p_Type is null)
                return;
            if (++s_Count > c_MaxNodes)
                throw new FormatException("The declaration is too large to mangle.");

            switch (p_Type)
            {
                case NamedType s_Named:
                    VisitName(s_Named.Name);
                    break;
                case QualifiedType s_Qualified:
                    Visit(s_Qualified.Inner);
                    break;
                case PointerType s_Pointer:
                    Visit(s_Pointer.Pointee);
                    break;
                case ReferenceType s_Reference:
                    Visit(s_Reference.Referee);
                    break;
                case ArrayType s_Array:
                    Visit(s_Array.Element);
                    break;
                case MemberPointerType s_Member:
                    Visit(s_Member.Class);
                    Visit(s_Member.Member);
                    break;
                case FunctionType s_Function:
                    Visit(s_Function.Return);
                    foreach (var s_Param in s_Function.Params)
                        Visit(s_Param);
                    break;
            }
        }

        void VisitName(CppName p_Name)
        {
            foreach (var s_Part in p_Name.Parts)
            {
                Visit(s_Part.ConversionType);
                foreach (var s_Arg in s_Part.TemplateArgs ?? [])
                    Visit(s_Arg);
            }
        }

        VisitName(p_Declaration.Name);
        Visit(p_Declaration.Type);
        Visit(p_Declaration.Function);
    }

    /// <summary>
    /// Mangled names include defaulted template arguments, so std::vector&lt;int&gt; is really
    /// std::vector&lt;int, std::allocator&lt;int&gt;&gt;. Fills them in for the common std templates.
    /// </summary>
    private static List<CppType> CompleteStdArgs(string p_Template, IReadOnlyList<CppType> p_Args)
    {
        var s_Args = p_Args.ToList();
        CppType Allocator(CppType p_Of) => StdClass("allocator", "class", p_Of);
        CppType PairAllocator() => Allocator(new NamedType(new CppName(new NamePart("std"),
            new NamePart("pair", [new QualifiedType(s_Args[0], CvQuals.Const), s_Args[1]])), "struct"));

        List<Func<CppType>> s_Defaults = p_Template switch
        {
            "vector" or "list" or "deque" or "forward_list" when s_Args.Count >= 1 => [() => Allocator(s_Args[0])],
            "set" or "multiset" when s_Args.Count >= 1 => [() => StdClass("less", "struct", s_Args[0]), () => Allocator(s_Args[0])],
            "map" or "multimap" when s_Args.Count >= 2 => [() => StdClass("less", "struct", s_Args[0]), PairAllocator],
            "unordered_set" or "unordered_multiset" when s_Args.Count >= 1 =>
                [() => StdClass("hash", "struct", s_Args[0]), () => StdClass("equal_to", "struct", s_Args[0]), () => Allocator(s_Args[0])],
            "unordered_map" or "unordered_multimap" when s_Args.Count >= 2 =>
                [() => StdClass("hash", "struct", s_Args[0]), () => StdClass("equal_to", "struct", s_Args[0]), PairAllocator],
            "basic_string" when s_Args.Count >= 1 => [() => StdClass("char_traits", "struct", s_Args[0]), () => Allocator(s_Args[0])],
            "basic_istream" or "basic_ostream" or "basic_iostream" or "basic_streambuf" or "basic_filebuf" or "basic_ios"
                or "istreambuf_iterator" or "ostreambuf_iterator" when s_Args.Count >= 1 => [() => StdClass("char_traits", "struct", s_Args[0])],
            "unique_ptr" when s_Args.Count >= 1 => [() => StdClass("default_delete", "struct", s_Args[0])],
            _ => [],
        };

        // The defaults list covers the arguments after the required ones
        var s_Required = p_Template is "map" or "multimap" or "unordered_map" or "unordered_multimap" ? 2 : 1;
        for (var i = Math.Max(0, s_Args.Count - s_Required); i < s_Defaults.Count; i++)
            s_Args.Add(s_Defaults[i]());
        return s_Args;
    }

    private static NamedType StdAlias(string p_Alias)
    {
        var (s_Template, s_Char) = p_Alias switch
        {
            "string" => ("basic_string", "char"),
            "wstring" => ("basic_string", "wchar_t"),
            "u16string" => ("basic_string", "char16_t"),
            "u32string" => ("basic_string", "char32_t"),
            "istream" => ("basic_istream", "char"),
            "ostream" => ("basic_ostream", "char"),
            _ => ("basic_iostream", "char"),
        };

        var s_CharType = new BuiltinType(s_Char);
        List<CppType> s_Args = [s_CharType, StdClass("char_traits", "struct", s_CharType)];
        if (s_Template == "basic_string")
            s_Args.Add(StdClass("allocator", "class", s_CharType));
        return new NamedType(new CppName(new NamePart("std"), new NamePart(s_Template, s_Args)), "class");
    }

    private static NamedType StdClass(string p_Name, string p_Keyword, CppType p_Arg) =>
        new(new CppName(new NamePart("std"), new NamePart(p_Name, [p_Arg])), p_Keyword);
}
