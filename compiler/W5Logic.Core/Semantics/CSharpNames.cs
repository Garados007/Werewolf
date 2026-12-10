namespace W5Logic;

/// <summary>
/// The names in generated C# code that C# may look up as a type or namespace from the namespace
/// of the code: the identifiers that don't follow a <c>.</c>, <c>::</c> or <c>@</c> and start
/// with an upper case letter (the types, namespaces and members the code uses; its own locals
/// and parameters start with a lower case letter or <c>@</c>), and <c>var</c>, <c>dynamic</c>,
/// <c>nameof</c>. Strings, characters, comments and directives are skipped.
/// </summary>
internal static class CSharpNames
{
    private static readonly HashSet<string> TypeLike = new(StringComparer.Ordinal) { "var", "dynamic", "nameof" };

    public static IEnumerable<string> Identifiers(string code)
    {
        var i = 0;
        var previous = '\n';
        while (i < code.Length)
        {
            var c = code[i];
            if (c == '#' && previous == '\n')
            {
                // a directive (#line, #nullable) runs to the end of the line
                while (i < code.Length && code[i] != '\n')
                    i++;
                continue;
            }
            if (c == '/' && i + 1 < code.Length && code[i + 1] == '/')
            {
                while (i < code.Length && code[i] != '\n')
                    i++;
                continue;
            }
            if (c is '"' or '\'')
            {
                i++;
                while (i < code.Length && code[i] != c)
                    i += code[i] == '\\' ? 2 : 1;
                i++;
                previous = c;
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                var start = i;
                while (i < code.Length && (char.IsLetterOrDigit(code[i]) || code[i] == '_'))
                    i++;
                var name = code.Substring(start, i - start);
                if (previous is not ('.' or ':' or '@') && (char.IsUpper(name[0]) || TypeLike.Contains(name)))
                    yield return name;
                previous = 'a';
                continue;
            }
            if (!char.IsWhiteSpace(c) || c == '\n')
                previous = c;
            i++;
        }
    }

    /// <summary>The reserved keywords of C#: they can't be a part of a namespace.</summary>
    public static bool IsKeyword(string name) => Keywords.Contains(name);

    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "__arglist", "__makeref", "__reftype", "__refvalue",
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed",
        "short", "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw",
        "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using",
        "virtual", "void", "volatile", "while",
    };
}
