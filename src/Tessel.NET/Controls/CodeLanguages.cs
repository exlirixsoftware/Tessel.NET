using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Tessel.NET.Controls;

/// <summary>What a piece of source code is, for coloring.</summary>
public enum CodeTokenKind
{
    Plain,
    Keyword,
    Type,
    Function,
    String,
    Number,
    Comment,
    Constant,
    Attribute,
    Tag,
    Property,
    Variable,
    Operator,
    Punctuation,
}

/// <summary>A colored span of a source text: <see cref="Start"/> and <see cref="Length"/> are positions in the text.</summary>
public readonly record struct CodeToken(int Start, int Length, CodeTokenKind Kind);

/// <summary>
/// A programming language the highlighter knows: its name, the file extensions and aliases it is found by, and how to split its source into
/// <see cref="CodeToken"/>s. The list of all languages is <see cref="CodeLanguages.All"/>.
/// </summary>
public sealed class CodeLanguage
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    private Regex? _regex;
    private List<CodeTokenKind>? _kinds;

    internal CodeLanguage(string name, string[] aliases, string[] extensions)
    {
        Name = name;
        Aliases = aliases;
        Extensions = extensions;
    }

    public string Name { get; }

    /// <summary>Other names ("js", "c#", "shell").</summary>
    public IReadOnlyList<string> Aliases { get; }

    /// <summary>File extensions with the dot (".cs").</summary>
    public IReadOnlyList<string> Extensions { get; }

    internal string Keywords { get; init; } = string.Empty;

    internal string Types { get; init; } = string.Empty;

    internal string Constants { get; init; } = string.Empty;

    /// <summary>Library functions that are colored like function calls even without a parenthesis ("echo").</summary>
    internal string Builtins { get; init; } = string.Empty;

    internal bool IgnoreCase { get; init; }

    /// <summary>Capitalized words (class names) are colored as types.</summary>
    internal bool PascalTypes { get; init; }

    internal bool Functions { get; init; } = true;

    internal bool Numbers { get; init; } = true;

    /// <summary>Markup (HTML, XML): only tags, attributes, strings and comments are colored.</summary>
    internal bool Markup { get; init; }

    internal string[] LineComments { get; init; } = [];

    internal (string Start, string End)[] BlockComments { get; init; } = [];

    /// <summary>Regular expressions of string literals, most specific first.</summary>
    internal string[] Strings { get; init; } = [];

    /// <summary>Rules that must win over comments and strings (XML comments, JSON keys, ...).</summary>
    internal (CodeTokenKind Kind, string Pattern)[] Before { get; init; } = [];

    /// <summary>Rules that come after strings and before keywords (decorators, preprocessor lines, variables, ...).</summary>
    internal (CodeTokenKind Kind, string Pattern)[] After { get; init; } = [];

    /// <summary>Patterns that suggest a text is in this language, with a weight each (used by <see cref="CodeDetector"/>).</summary>
    internal (string Pattern, int Weight)[] Signatures { get; init; } = [];

    internal bool SignatureIgnoreCase { get; init; }

    public override string ToString() => Name;

    private static string Words(string list) => string.Join('|', list.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape));

    private void Build()
    {
        var parts = new List<(CodeTokenKind Kind, string Pattern)>();
        foreach (var rule in Before) parts.Add(rule);
        foreach (var (start, end) in BlockComments)
        {
            parts.Add((CodeTokenKind.Comment, Regex.Escape(start) + @"[\s\S]*?(?:" + Regex.Escape(end) + @"|\z)"));
        }
        foreach (var comment in LineComments) parts.Add((CodeTokenKind.Comment, Regex.Escape(comment) + @"[^\r\n]*"));
        foreach (var pattern in Strings) parts.Add((CodeTokenKind.String, pattern));
        foreach (var rule in After) parts.Add(rule);

        var ignoreCase = IgnoreCase ? "(?i:" : "(?:";
        if (Numbers)
        {
            parts.Add((CodeTokenKind.Number, @"\b0[xX][0-9a-fA-F_]+[uUlL]*\b|\b0[bB][01_]+\b|(?<![\w.])\d[\d_]*(?:\.\d[\d_]*)?(?:[eE][+-]?\d+)?[fFdDmMlLuUnN]*\b|(?<![\w])\.\d+(?:[eE][+-]?\d+)?[fFdD]?\b"));
        }
        if (Constants.Length > 0) parts.Add((CodeTokenKind.Constant, @"\b" + ignoreCase + Words(Constants) + @")\b"));
        if (Types.Length > 0) parts.Add((CodeTokenKind.Type, @"\b" + ignoreCase + Words(Types) + @")\b"));
        if (Keywords.Length > 0) parts.Add((CodeTokenKind.Keyword, @"\b" + ignoreCase + Words(Keywords) + @")\b"));
        if (Builtins.Length > 0) parts.Add((CodeTokenKind.Function, @"\b" + ignoreCase + Words(Builtins) + @")\b"));
        if (PascalTypes) parts.Add((CodeTokenKind.Type, @"(?<=\b(?:new|class|struct|interface|enum|record|trait|impl|extends|implements)\s+)[A-Z][A-Za-z0-9_]*|\b[A-Z][A-Za-z0-9_]*[a-z][A-Za-z0-9_]*\b(?!\s*\()"));
        if (Functions) parts.Add((CodeTokenKind.Function, @"\b[A-Za-z_]\w*(?=\s*\()"));
        if (!Markup)
        {
            parts.Add((CodeTokenKind.Operator, @"[+\-*/%=<>!&|^~?:]+"));
            parts.Add((CodeTokenKind.Punctuation, @"[{}()\[\];,.]"));
        }

        _kinds = [];
        var builder = new StringBuilder();
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0) builder.Append('|');
            builder.Append("(?<g").Append(i).Append('>').Append(parts[i].Pattern).Append(')');
            _kinds.Add(parts[i].Kind);
        }
        _regex = new Regex(builder.ToString(), RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled, MatchTimeout);
    }

    /// <summary>
    /// Splits the code into tokens in order. Text between tokens is not returned (it is plain). The tokens never overlap; a text the engine
    /// cannot finish in time is returned with no tokens.
    /// </summary>
    public IReadOnlyList<CodeToken> Tokenize(string code)
    {
        if (string.IsNullOrEmpty(code)) return [];
        if (_regex == null) Build();

        var tokens = new List<CodeToken>();
        try
        {
            foreach (Match match in _regex!.Matches(code))
            {
                if (match.Length == 0) continue;
                for (var i = 0; i < _kinds!.Count; i++)
                {
                    if (!match.Groups["g" + i].Success) continue;
                    tokens.Add(new CodeToken(match.Index, match.Length, _kinds[i]));
                    break;
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            return [];
        }
        return tokens;
    }
}

/// <summary>The languages the highlighter and the <see cref="CodeDetector"/> know.</summary>
public static class CodeLanguages
{
    private const string Dq = "\"";

    private static string Quoted(string q)
    {
        var e = Regex.Escape(q);
        return $@"{e}(?:\\.|[^{e}\\\r\n])*(?:{e}|(?=\r?\n)|\z)";
    }

    private static string Triple(string q)
    {
        var e = Regex.Escape(q);
        return $@"{e}{e}{e}[\s\S]*?(?:{e}{e}{e}|\z)";
    }

    private static readonly string Double = Quoted("\"");
    private static readonly string Single = Quoted("'");
    private static readonly string Backtick = @"`(?:\\[\s\S]|[^`\\])*(?:`|\z)";
    private static readonly string CVerbatim = "@" + Dq + "(?:" + Dq + Dq + "|[^" + Dq + "])*(?:" + Dq + @"|\z)";

    public static CodeLanguage CSharp { get; } = new("C#", ["csharp", "c#", "cs", "dotnet"], [".cs", ".csx"])
    {
        Keywords = "abstract as base break case catch checked class const continue default delegate do else enum event explicit extern finally fixed for foreach goto if implicit in interface internal is lock namespace new operator out override params private protected public readonly ref return sealed sizeof stackalloc static struct switch this throw try typeof unchecked unsafe using virtual volatile while async await record init required with when yield get set partial where select from orderby group into let join on equals global nameof",
        Types = "bool byte char decimal double float int long object sbyte short string uint ulong ushort void var dynamic nint nuint",
        Constants = "true false null",
        PascalTypes = true,
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [Triple("\""), CVerbatim, "[$@]{1,2}" + Double, Double, Single],
        After = [(CodeTokenKind.Attribute, @"(?<=^|\s)\[[A-Z]\w*(?:\([^\]\r\n]*\))?\]"), (CodeTokenKind.Attribute, @"^[ \t]*#\s*\w+[^\r\n]*")],
        Signatures =
        [
            (@"\busing\s+System", 6), (@"\bnamespace\s+[\w.]+", 3), (@"\b(?:public|private|internal|protected)\s+(?:static\s+|sealed\s+|abstract\s+|partial\s+)*(?:class|record|struct|interface|void|string|int|async|bool|readonly)\b", 4),
            (@"\bConsole\.Write(?:Line)?\(", 6), (@"\bget;\s*(?:set;|init;)?", 4), (@"\bforeach\s*\(\s*(?:var|\w+)\s+\w+\s+in\b", 4), (@"\bstring\[\]", 3), (@"\b(?:var|string|int)\s+\w+\s*=", 1), (@"\basync\s+Task\b", 5),
            (@"\bList<\w+>", 3), (@"\bnew\s+\w+\(.*\)\s*;", 1), (@"=>", 1), (@"\[(?:HttpGet|Fact|Test|Serializable|Obsolete)\b", 5), (@"\bstatic\s+void\s+Main\b", 7), (@"\bawait\s+\w+", 2),
        ],
    };

    public static CodeLanguage Java { get; } = new("Java", ["java"], [".java"])
    {
        Keywords = "abstract assert break case catch class const continue default do else enum extends final finally for goto if implements import instanceof interface native new package private protected public return static strictfp super switch synchronized this throw throws transient try volatile while var record sealed permits yield",
        Types = "boolean byte char double float int long short void String Object Integer List Map Set",
        Constants = "true false null",
        PascalTypes = true,
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [Triple("\""), Double, Single],
        After = [(CodeTokenKind.Attribute, @"@[A-Za-z_]\w*(?:\.\w+)*")],
        Signatures =
        [
            (@"\bpublic\s+static\s+void\s+main\s*\(", 9), (@"\bSystem\.out\.print", 7), (@"\bimport\s+java\.", 7), (@"\bimport\s+(?:org|javax|com)\.[\w.]+;", 5), (@"\bpackage\s+[\w.]+;", 4), (@"\b(?:public|private|protected)\s+(?:static\s+|final\s+)*\w+\s+\w+\s*\(", 2),
            (@"\bpublic\s+class\s+\w+", 4), (@"\bnew\s+ArrayList<", 5), (@"\b(?:extends|implements)\s+\w+", 3), (@"@Override\b", 5), (@"\bString\[\]\s+args", 6), (@"\bthrows\s+\w+", 4),
        ],
    };

    public static CodeLanguage JavaScript { get; } = new("JavaScript", ["javascript", "js", "node", "jsx", "mjs"], [".js", ".jsx", ".mjs", ".cjs"])
    {
        Keywords = "async await break case catch class const continue debugger default delete do else export extends finally for from function if import in instanceof let new of return static super switch this throw try typeof var void while with yield get set as",
        Constants = "true false null undefined NaN Infinity",
        Builtins = "console document window require module process",
        PascalTypes = true,
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [Backtick, Double, Single],
        After = [(CodeTokenKind.String, @"(?<![\w\)\]])/(?![/*\s])(?:\\.|\[(?:\\.|[^\]\r\n])*\]|[^/\\\r\n\[])+/[gimsuyd]*")],
        Signatures =
        [
            (@"\bconsole\.(?:log|error|warn)\(", 6), (@"\b(?:const|let)\s+\w+\s*=", 3), (@"=>", 1), (@"\bfunction\s*\w*\s*\(", 3), (@"\brequire\(\s*['""]", 4), (@"\bdocument\.(?:getElementById|querySelector|createElement)", 5), (@"===|!==", 3),
            (@"\bimport\s+.+\s+from\s+['""]", 4), (@"\bexport\s+(?:default\s+|const\s+|function\s+)", 4), (@"\bmodule\.exports\b", 6), (@"\basync\s+function\b|\bawait\s+fetch\(", 4), (@"\bundefined\b", 2), (@"\.then\(", 3), (@"\$\{[^}]+\}", 1),
        ],
    };

    public static CodeLanguage TypeScript { get; } = new("TypeScript", ["typescript", "ts", "tsx"], [".ts", ".tsx"])
    {
        Keywords = "abstract as async await break case catch class const continue declare default delete do else enum export extends finally for from function get if implements import in infer instanceof interface is keyof let namespace new of override private protected public readonly return satisfies set static super switch this throw try type typeof var void while yield",
        Types = "any boolean never number object string symbol unknown bigint void",
        Constants = "true false null undefined NaN Infinity",
        Builtins = "console document window require",
        PascalTypes = true,
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [Backtick, Double, Single],
        After = [(CodeTokenKind.Attribute, @"@[A-Za-z_]\w*")],
        Signatures =
        [
            (@":\s*(?:string|number|boolean|any|unknown|void)\b", 5), (@"\binterface\s+\w+\s*(?:<[^>]*>)?\s*(?:extends\s+\w+\s*)?\{", 5), (@"\bexport\s+(?:type|interface|enum)\b", 6), (@"\btype\s+\w+\s*(?:<[^>]*>)?\s*=", 5), (@"\bas\s+(?:const|string|number|any|unknown)\b", 4),
            (@"\b(?:readonly|private|public|protected)\s+\w+\s*[:?]", 3), (@"<[A-Z]\w*(?:,\s*\w+)*>\(", 2), (@"\bconsole\.log\(", 2), (@"\b(?:const|let)\s+\w+\s*:\s*\w+", 5), (@"\bimport\s+.+\s+from\s+['""]", 2), (@"\bfunction\s+\w+\s*\([^)]*:\s*\w+", 5),
        ],
    };

    public static CodeLanguage Python { get; } = new("Python", ["python", "py", "python3"], [".py", ".pyw", ".pyi"])
    {
        Keywords = "and as assert async await break class continue def del elif else except finally for from global if import in is lambda nonlocal not or pass raise return try while with yield match case",
        Constants = "True False None",
        Builtins = "print len range int str float list dict set tuple open type isinstance super enumerate zip map filter sorted sum min max abs input",
        PascalTypes = true,
        LineComments = ["#"],
        Strings = [@"[rRbBfFuU]{0,2}" + Triple("\""), @"[rRbBfFuU]{0,2}" + Triple("'"), @"[rRbBfFuU]{0,2}" + Double, @"[rRbBfFuU]{0,2}" + Single],
        After = [(CodeTokenKind.Attribute, @"^[ \t]*@[A-Za-z_][\w.]*"), (CodeTokenKind.Variable, @"\b(?:self|cls)\b")],
        Signatures =
        [
            (@"^[ \t]*def\s+\w+\s*\([^)]*\)\s*(?:->\s*[\w\[\], .|]+)?\s*:", 7), (@"^[ \t]*class\s+\w+(?:\([^)]*\))?\s*:", 6), (@"^[ \t]*(?:from\s+[\w.]+\s+)?import\s+[\w., *]+\s*$", 4), (@"\bprint\(", 2), (@"\bself\.\w+", 4), (@"^[ \t]*elif\b", 5),
            (@"\b__name__\s*==\s*['""]__main__['""]", 8), (@"^[ \t]*(?:if|for|while|else|try|except|finally|with)\b[^\r\n]*:\s*$", 3), (@"\bNone\b|\bTrue\b|\bFalse\b", 2), (@"\bdef\s+__\w+__\(", 6), (@"\bf['""][^'""]*\{[^}]+\}", 4), (@"\blen\(|\brange\(", 2), (@"^[ \t]*@\w+", 1),
        ],
    };

    public static CodeLanguage C { get; } = new("C", ["c"], [".c", ".h"])
    {
        Keywords = "auto break case const continue default do else enum extern for goto if inline register restrict return sizeof static struct switch typedef union volatile while",
        Types = "char double float int long short signed unsigned void size_t FILE uint8_t uint16_t uint32_t uint64_t int8_t int16_t int32_t int64_t bool",
        Constants = "NULL true false EOF",
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [Double, Single],
        After = [(CodeTokenKind.Attribute, @"^[ \t]*#[ \t]*\w+[^\r\n]*")],
        Signatures =
        [
            (@"#include\s*<\w+\.h>", 7), (@"\bint\s+main\s*\(", 7), (@"\bprintf\s*\(", 4), (@"\bmalloc\s*\(|\bfree\s*\(", 4), (@"\bscanf\s*\(", 4), (@"#define\s+\w+", 3), (@"\bstruct\s+\w+\s*\{", 3), (@"\btypedef\s+(?:struct|enum|union)", 5), (@"\bsizeof\s*\(", 2), (@"\bchar\s*\*", 4), (@"->\w+", 1),
        ],
    };

    public static CodeLanguage Cpp { get; } = new("C++", ["cpp", "c++", "cc", "cxx", "hpp"], [".cpp", ".cc", ".cxx", ".hpp", ".hh", ".hxx"])
    {
        Keywords = "alignas alignof and asm auto break case catch class concept const consteval constexpr constinit const_cast continue co_await co_return co_yield decltype default delete do dynamic_cast else enum explicit export extern for friend goto if inline mutable namespace new noexcept not operator or override private protected public register reinterpret_cast requires return sizeof static static_assert static_cast struct switch template this thread_local throw try typedef typeid typename union using virtual volatile while",
        Types = "bool char char8_t char16_t char32_t double float int long short signed unsigned void wchar_t size_t string vector map set unique_ptr shared_ptr array optional",
        Constants = "true false nullptr NULL",
        PascalTypes = true,
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [@"R""\((?:[\s\S]*?)\)""", Double, Single],
        After = [(CodeTokenKind.Attribute, @"^[ \t]*#[ \t]*\w+[^\r\n]*")],
        Signatures =
        [
            (@"#include\s*<(?:iostream|vector|string|memory|map|algorithm|fstream|sstream|cstdio|cstdlib)>", 8), (@"\bstd::\w+", 6), (@"\bcout\s*<<|\bcin\s*>>", 6), (@"\btemplate\s*<", 5), (@"\busing\s+namespace\s+std", 8), (@"\bclass\s+\w+\s*(?::\s*(?:public|private)\s+\w+)?\s*\{", 3),
            (@"\bnullptr\b", 4), (@"\bvirtual\b|\boverride\b", 3), (@"\bint\s+main\s*\(", 3), (@"\bauto\s+\w+\s*=", 3), (@"::\w+\(", 2), (@"\bnew\s+\w+(?:<[^>]*>)?\s*[(\[]", 1), (@"\bendl\b", 5),
        ],
    };

    public static CodeLanguage Go { get; } = new("Go", ["go", "golang"], [".go"])
    {
        Keywords = "break case chan const continue default defer else fallthrough for func go goto if import interface map package range return select struct switch type var",
        Types = "bool byte complex64 complex128 error float32 float64 int int8 int16 int32 int64 rune string uint uint8 uint16 uint32 uint64 uintptr any",
        Constants = "true false nil iota",
        Builtins = "append cap close copy delete len make new panic print println recover",
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [Backtick, Double, Single],
        Signatures =
        [
            (@"^\s*package\s+\w+\s*$", 6), (@"\bfunc\s+(?:\(\s*\w+\s+\*?\w+\s*\)\s*)?\w+\s*\(", 6), (@":=", 4), (@"\bfmt\.(?:Print|Sprintf|Errorf|Fprint)", 7), (@"\bgo\s+func\s*\(", 5), (@"\bdefer\s+\w+", 4), (@"\bimport\s*\(\s*$", 4), (@"\bchan\s+\w+", 4), (@"\berr\s*!=\s*nil", 6), (@"\btype\s+\w+\s+struct\s*\{", 5), (@"\bmake\(\s*(?:\[\]|map|chan)", 5),
        ],
    };

    public static CodeLanguage Rust { get; } = new("Rust", ["rust", "rs"], [".rs"])
    {
        Keywords = "as async await break const continue crate dyn else enum extern fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait type unsafe use where while",
        Types = "bool char f32 f64 i8 i16 i32 i64 i128 isize str u8 u16 u32 u64 u128 usize String Vec Option Result Box Rc Arc HashMap",
        Constants = "true false None Some Ok Err",
        PascalTypes = true,
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [@"b?r(#*)""[\s\S]*?""\1", Double, @"b?'(?:\\.|[^'\\\r\n])'"],
        After = [(CodeTokenKind.Attribute, @"#!?\[[^\]\r\n]*\]"), (CodeTokenKind.Constant, @"'[a-z_]\w*\b(?!')"), (CodeTokenKind.Function, @"\b[a-z_]\w*!(?=\s*[(\[{])")],
        Signatures =
        [
            (@"\bfn\s+\w+\s*(?:<[^>]*>)?\s*\(", 6), (@"\blet\s+mut\b", 7), (@"\bprintln!\s*\(|\bformat!\s*\(|\bvec!\s*\[", 7), (@"\bimpl(?:<[^>]*>)?\s+\w+", 5), (@"\buse\s+std::", 7), (@"\bpub\s+(?:fn|struct|enum|mod)\b", 5), (@"->\s*(?:Result|Option|Self|\w+)\s*(?:<|\{)", 2), (@"\bmatch\s+\w+\s*\{", 4), (@"&(?:mut\s+)?\w+", 1), (@"::\w+", 1), (@"#\[derive\(", 7), (@"\bunwrap\(\)", 4),
        ],
    };

    public static CodeLanguage Kotlin { get; } = new("Kotlin", ["kotlin", "kt", "kts"], [".kt", ".kts"])
    {
        Keywords = "abstract annotation as break by catch class companion const constructor continue crossinline data delegate do else enum expect external final finally for fun get if import in infix init inline inner interface internal is lateinit noinline object open operator out override package private protected public reified return sealed set super suspend tailrec this throw try typealias val var vararg when where while",
        Types = "Any Boolean Byte Char Double Float Int Long Nothing Short String Unit List Map Set Array",
        Constants = "true false null",
        PascalTypes = true,
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [Triple("\""), Double, Single],
        After = [(CodeTokenKind.Attribute, @"@[A-Za-z_]\w*")],
        Signatures =
        [
            (@"\bfun\s+(?:<[^>]*>\s*)?\w+\s*\(", 7), (@"\bval\s+\w+\s*[:=]", 4), (@"\bvar\s+\w+\s*:\s*\w+", 4), (@"\bdata\s+class\b", 7), (@"\bwhen\s*(?:\(.*\))?\s*\{", 5), (@"\bprintln\(", 2), (@"\bcompanion\s+object\b", 7), (@"\bimport\s+(?:kotlin|android|androidx)\.", 7), (@"\bpackage\s+[\w.]+\s*$", 1), (@"\?\.|\?:|!!", 3), (@"\bit\b\.", 1),
        ],
    };

    public static CodeLanguage Swift { get; } = new("Swift", ["swift"], [".swift"])
    {
        Keywords = "actor any as associatedtype async await break case catch class continue default defer deinit do else enum extension fallthrough fileprivate final for func guard if import in indirect init inout internal is lazy let mutating nonisolated open operator override private protocol public repeat required rethrows return self Self static struct subscript super switch throw throws try typealias var weak where while willSet didSet",
        Types = "Any AnyObject Bool Character Double Float Int Int8 Int16 Int32 Int64 String UInt Void Array Dictionary Set Optional",
        Constants = "true false nil",
        PascalTypes = true,
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [Triple("\""), Double],
        After = [(CodeTokenKind.Attribute, @"@[A-Za-z_]\w*"), (CodeTokenKind.Attribute, @"^[ \t]*#\w+[^\r\n]*")],
        Signatures =
        [
            (@"\bimport\s+(?:Foundation|UIKit|SwiftUI|Combine|AppKit)\b", 9), (@"\bguard\s+let\b|\bif\s+let\b", 7), (@"\bfunc\s+\w+\s*(?:<[^>]*>)?\s*\([^)]*\)\s*(?:->\s*\w+)?", 3), (@"\blet\s+\w+\s*(?::\s*\w+)?\s*=", 2), (@"\bvar\s+\w+\s*:\s*\w+", 2), (@"\bstruct\s+\w+\s*:\s*(?:View|Codable|Hashable)", 8), (@"@(?:State|Published|ObservedObject|main)\b", 7), (@"\bprint\(", 1), (@"\.\w+\s*\{\s*\$0|\$0\b", 4), (@"\bextension\s+\w+", 5),
        ],
    };

    public static CodeLanguage Php { get; } = new("PHP", ["php"], [".php", ".phtml"])
    {
        Keywords = "abstract and array as break callable case catch class clone const continue declare default do echo else elseif empty enddeclare endfor endforeach endif endswitch endwhile enum extends final finally fn for foreach function global goto if implements include include_once instanceof insteadof interface isset list match namespace new or print private protected public readonly require require_once return static switch throw trait try unset use var while xor yield",
        Types = "int float bool string array object mixed void iterable callable never self parent",
        Constants = "true false null TRUE FALSE NULL",
        PascalTypes = true,
        LineComments = ["//", "#"],
        BlockComments = [("/*", "*/")],
        Strings = [Double, Single],
        Before = [(CodeTokenKind.Tag, @"<\?(?:php|=)?|\?>")],
        After = [(CodeTokenKind.Variable, @"\$\{[^}\r\n]*\}|\$\w+")],
        Signatures =
        [
            (@"<\?php", 10), (@"\$\w+\s*=", 3), (@"\becho\s+", 3), (@"\bfunction\s+\w+\s*\([^)]*\)\s*(?::\s*\??\w+)?\s*\{", 2), (@"->\w+\(", 2), (@"\barray\s*\(", 3), (@"\$this->", 6), (@"::\w+", 1), (@"\bnamespace\s+[\w\\]+;", 4), (@"\buse\s+[\w\\]+;", 3), (@"\bforeach\s*\(\s*\$\w+\s+as\b", 7),
        ],
    };

    public static CodeLanguage Ruby { get; } = new("Ruby", ["ruby", "rb"], [".rb", ".rake", ".gemspec"])
    {
        Keywords = "BEGIN END alias and begin break case class def defined? do else elsif end ensure for if in module next not or redo rescue retry return self super then undef unless until when while yield",
        Constants = "true false nil",
        Builtins = "puts print p require require_relative include extend attr_accessor attr_reader attr_writer raise lambda proc loop gets",
        PascalTypes = true,
        LineComments = ["#"],
        BlockComments = [("=begin", "=end")],
        Strings = [Double, Single],
        After = [(CodeTokenKind.Constant, @"(?<![:\w]):[A-Za-z_]\w*[?!]?"), (CodeTokenKind.Variable, @"@@?\w+|\$\w+")],
        Signatures =
        [
            (@"^[ \t]*def\s+\w+[?!]?", 4), (@"\bputs\s+", 4), (@"^[ \t]*end\s*$", 4), (@"\brequire(?:_relative)?\s+['""]", 4), (@"\bdo\s*\|[\w, ]+\|", 6), (@"\battr_(?:accessor|reader|writer)\b", 7), (@"@\w+\s*=", 3), (@"\b(?:elsif|unless)\b", 5), (@"\.each\s+(?:do|\{)", 5), (@"^[ \t]*class\s+\w+\s*(?:<\s*\w+)?\s*$", 4), (@"=>\s*[:""']", 1), (@"#\{[^}]+\}", 3),
        ],
    };

    public static CodeLanguage Sql { get; } = new("SQL", ["sql", "mysql", "postgresql", "tsql", "plsql"], [".sql"])
    {
        IgnoreCase = true,
        SignatureIgnoreCase = true,
        Keywords = "add all alter and any as asc between by case check column commit constraint create cross database default delete desc distinct drop else end exists foreign from full group having if in index inner insert into is join key left like limit not null offset on or order outer primary references replace returns right rollback select set table then top truncate union unique update using values view when where with begin declare exec procedure function trigger grant revoke",
        Types = "int integer bigint smallint tinyint decimal numeric float real double varchar nvarchar char nchar text date datetime datetime2 timestamp time boolean bit blob uuid serial money json",
        Constants = "true false null",
        LineComments = ["--"],
        BlockComments = [("/*", "*/")],
        Strings = [@"'(?:''|[^'])*(?:'|\z)"],
        After = [(CodeTokenKind.Property, @"""[^""\r\n]*""|\[[A-Za-z_][\w ]*\]|`[^`\r\n]*`")],
        Signatures =
        [
            (@"\bselect\b[\s\S]*?\bfrom\b", 8), (@"\binsert\s+into\b", 8), (@"\bcreate\s+(?:or\s+replace\s+)?(?:table|view|index|database|procedure|function)\b", 8), (@"\bupdate\s+\w+\s+set\b", 8), (@"\bdelete\s+from\b", 8), (@"\bwhere\b", 2), (@"\b(?:inner|left|right|outer|cross)?\s*join\b", 3), (@"\bgroup\s+by\b|\border\s+by\b", 4), (@"\balter\s+table\b|\bdrop\s+table\b", 8), (@"\bcount\(\s*\*\s*\)", 4), (@"\bvalues\s*\(", 3),
        ],
    };

    public static CodeLanguage Html { get; } = new("HTML", ["html", "htm", "xhtml"], [".html", ".htm", ".xhtml"])
    {
        Markup = true,
        Numbers = false,
        Functions = false,
        BlockComments = [("<!--", "-->")],
        Strings = [@"(?<==\s*)""[^""]*""?", @"(?<==\s*)'[^']*'?"],
        Before = [(CodeTokenKind.Attribute, @"<!DOCTYPE[^>]*>"), (CodeTokenKind.Tag, @"</?[A-Za-z][\w:.\-]*"), (CodeTokenKind.Tag, @"/?>")],
        After = [(CodeTokenKind.Property, @"[A-Za-z_:@][\w:.\-]*(?=\s*=)"), (CodeTokenKind.Constant, @"&#?\w+;")],
        Signatures =
        [
            (@"<!DOCTYPE\s+html", 10), (@"</?(?:html|head|body|div|span|p|a|ul|ol|li|script|style|table|tr|td|form|input|button|h[1-6]|img|link|meta|nav|section|header|footer)\b", 4), (@"\b(?:class|id|href|src|style)\s*=\s*""", 3), (@"</\w+>", 1), (@"<br\s*/?>", 3),
        ],
    };

    public static CodeLanguage Xml { get; } = new("XML", ["xml", "xaml", "svg", "csproj", "axaml", "plist", "xsl"], [".xml", ".xaml", ".axaml", ".svg", ".csproj", ".props", ".targets", ".config", ".xsd", ".resx"])
    {
        Markup = true,
        Numbers = false,
        Functions = false,
        BlockComments = [("<!--", "-->")],
        Strings = [@"(?<==\s*)""[^""]*""?", @"(?<==\s*)'[^']*'?"],
        Before = [(CodeTokenKind.String, @"<!\[CDATA\[[\s\S]*?(?:\]\]>|\z)"), (CodeTokenKind.Attribute, @"<\?[\s\S]*?(?:\?>|\z)"), (CodeTokenKind.Tag, @"</?[A-Za-z_][\w:.\-]*"), (CodeTokenKind.Tag, @"/?>")],
        After = [(CodeTokenKind.Property, @"[A-Za-z_:][\w:.\-]*(?=\s*=)"), (CodeTokenKind.Constant, @"&#?\w+;")],
        Signatures =
        [
            (@"<\?xml\b", 10), (@"\bxmlns(?::\w+)?\s*=", 6), (@"<\w[\w:.\-]*(?:\s+[\w:.\-]+\s*=\s*""[^""]*"")*\s*/?>[\s\S]*</\w[\w:.\-]*>", 3), (@"\bx:(?:Name|Class|Key)\s*=", 6), (@"<(?:Project|Window|UserControl|Grid|StackPanel|ResourceDictionary|configuration|PropertyGroup)\b", 5), (@"<!\[CDATA\[", 5), (@"</\w[\w:.\-]*>", 1),
        ],
    };

    public static CodeLanguage Css { get; } = new("CSS", ["css", "scss", "sass", "less"], [".css", ".scss", ".sass", ".less"])
    {
        Constants = "inherit initial unset none auto normal transparent currentColor",
        Functions = true,
        Numbers = false,
        BlockComments = [("/*", "*/")],
        LineComments = ["//"],
        Strings = [Double, Single],
        Before = [(CodeTokenKind.Constant, @"#[0-9a-fA-F]{3,8}\b")],
        After =
        [
            (CodeTokenKind.Keyword, @"@[\w-]+|!\s*important"), (CodeTokenKind.Number, @"(?<![\w#-])-?\d*\.?\d+(?:px|em|rem|%|vh|vw|vmin|vmax|ch|pt|cm|mm|in|s|ms|deg|rad|fr)?\b"), (CodeTokenKind.Property, @"-{0,2}[a-zA-Z][\w-]*(?=\s*:(?!:)[^{};]*[;}])"),
            (CodeTokenKind.Function, @"::?[a-zA-Z][\w-]*(?:\([^)]*\))?"), (CodeTokenKind.Type, @"[.#][a-zA-Z_][\w-]*"), (CodeTokenKind.Tag, @"\b(?:html|body|div|span|a|p|h[1-6]|ul|ol|li|table|tr|td|th|form|input|button|img|nav|header|footer|section|main|article|aside|label|select|textarea)\b(?=\s*[{,:.#\[>+~]|\s+[a-z.#])"),
        ],
        Signatures =
        [
            (@"[\w.#:\[\]=""'>\s,-]+\s*\{\s*(?:[\w-]+\s*:[^;{}]+;\s*)+\}", 8), (@"@media\b|@keyframes\b|@import\s+url|@font-face", 5), (@"\b(?:color|background(?:-color)?|margin|padding|display|font-size|font-family|border|width|height|position|flex|grid)\s*:\s*[^;{}]+;", 4), (@"\bvar\(--[\w-]+\)", 5), (@"#[0-9a-fA-F]{3,8}\s*;", 2), (@":\s*\d+(?:px|em|rem|%)\s*;", 3),
        ],
    };

    public static CodeLanguage Json { get; } = new("JSON", ["json", "jsonc", "json5"], [".json", ".jsonc", ".geojson", ".webmanifest"])
    {
        Constants = "true false null",
        Functions = false,
        LineComments = ["//"],
        BlockComments = [("/*", "*/")],
        Strings = [Double],
        Before = [(CodeTokenKind.Property, @"""(?:\\.|[^""\\\r\n])*""(?=\s*:)")],
        Signatures =
        [
            (@"^\s*[\[{][\s\S]*[\]}]\s*$", 2), (@"""[\w\-. $@]+""\s*:\s*(?:""|\d|\{|\[|true|false|null)", 4), (@"^\s*\{\s*""[\w\-. ]+""\s*:", 4), (@"^\s*\[\s*(?:\{|""|\d)", 2),
        ],
    };

    public static CodeLanguage Yaml { get; } = new("YAML", ["yaml", "yml"], [".yaml", ".yml"])
    {
        Constants = "true false null yes no on off True False Null ~",
        Functions = false,
        LineComments = ["#"],
        Strings = [Double, Single],
        Before = [(CodeTokenKind.Property, @"(?<=^[ \t-]*)[\w./""'][\w. /""'-]*?(?=\s*:(?:\s|$))"), (CodeTokenKind.Attribute, @"^---|^\.\.\.")],
        After = [(CodeTokenKind.Variable, @"[&*]\w+")],
        Signatures =
        [
            (@"^[ \t]*[\w.-]+:[ \t]+\S", 2), (@"^[ \t]*-[ \t]+[\w.-]+:[ \t]+\S", 3), (@"^---\s*$", 4), (@"^[ \t]*[\w.-]+:\s*$", 2), (@"^[ \t]*-[ \t]+\w", 1), (@"^(?:version|services|apiVersion|kind|metadata|name|on|jobs|steps|image):", 3),
        ],
    };

    public static CodeLanguage Bash { get; } = new("Bash", ["bash", "sh", "shell", "zsh"], [".sh", ".bash", ".zsh"])
    {
        Keywords = "if then else elif fi for while until do done case esac in function select time return exit break continue local export readonly declare unset source alias",
        Constants = "true false",
        Builtins = "echo cd ls cat grep sed awk find mkdir rm cp mv chmod chown sudo apt apt-get yum brew curl wget git docker kubectl npm pip tar ssh scp kill ps export test printf read set shift trap",
        Functions = false,
        LineComments = [],
        Strings = [Double, Single],
        Before = [(CodeTokenKind.Attribute, @"^#!.*"), (CodeTokenKind.Comment, @"(?<![\w$])#[^\r\n]*")],
        After = [(CodeTokenKind.Variable, @"\$\{[^}\r\n]*\}|\$\([^)\r\n]*\)|\$\w+|\$[@#?!$*0-9]"), (CodeTokenKind.Property, @"(?<=\s)--?[A-Za-z][\w-]*")],
        Signatures =
        [
            (@"^#!.*\b(?:ba|z)?sh\b", 10), (@"\b(?:echo|sudo|chmod|mkdir)\s+", 3), (@"^[ \t]*(?:fi|done|esac)\s*$", 5), (@"\$\{?\w+\}?", 1), (@"\bif\s+\[\[?\s", 6), (@"\b(?:apt(?:-get)?|yum|brew)\s+install\b", 5), (@"\|\s*(?:grep|awk|sed|sort|xargs)\b", 4), (@"\bthen\s*$", 4), (@"^\$\s+\w+", 2), (@"\bexport\s+\w+=", 4),
        ],
    };

    public static CodeLanguage PowerShell { get; } = new("PowerShell", ["powershell", "ps1", "pwsh", "posh"], [".ps1", ".psm1", ".psd1"])
    {
        IgnoreCase = true,
        Keywords = "begin break catch class continue data do dynamicparam else elseif end exit filter finally for foreach from function if in param process return switch throw trap try until using var while workflow",
        Constants = "true false null $true $false $null",
        Functions = false,
        LineComments = ["#"],
        BlockComments = [("<#", "#>")],
        Strings = [@"@""[\s\S]*?""@", @"@'[\s\S]*?'@", Double, Single],
        After =
        [
            (CodeTokenKind.Variable, @"\$\{[^}\r\n]*\}|\$[\w:]+"), (CodeTokenKind.Function, @"\b[A-Za-z]+-[A-Za-z][\w]*\b"), (CodeTokenKind.Operator, @"(?<=\s)-(?:eq|ne|gt|ge|lt|le|like|notlike|match|notmatch|contains|notcontains|in|notin|and|or|not|xor|is|isnot|as|replace|split|join|f)\b"), (CodeTokenKind.Property, @"(?<=\s)-[A-Za-z]\w*"),
        ],
        Signatures =
        [
            (@"\b(?:Get|Set|New|Remove|Write|Add|Import|Export|Invoke|Start|Stop)-[A-Z]\w+", 7), (@"\$\w+\s*=", 2), (@"\bparam\s*\(", 4), (@"\s-(?:eq|ne|gt|lt|like|match)\s", 4), (@"\$_\b|\$PSScriptRoot|\$env:\w+", 6), (@"\|\s*(?:Where-Object|ForEach-Object|Select-Object|Sort-Object)\b", 8), (@"\[(?:string|int|bool|switch)\]\s*\$", 5), (@"\bWrite-Host\b", 8),
        ],
    };

    /// <summary>Text without a language: no coloring.</summary>
    public static CodeLanguage Plain { get; } = new("Plain text", ["plain", "plaintext", "text", "txt"], [".txt", ".log"])
    {
        Functions = false,
        Numbers = false,
    };

    /// <summary>All the languages that have highlighting (without <see cref="Plain"/>).</summary>
    public static IReadOnlyList<CodeLanguage> All { get; } =
    [
        CSharp, Java, JavaScript, TypeScript, Python, C, Cpp, Go, Rust, Kotlin, Swift, Php, Ruby, Sql, Html, Xml, Css, Json, Yaml, Bash, PowerShell,
    ];

    /// <summary>Finds a language by name, alias ("c#", "js", "shell") or file extension (".py"); case does not matter. Null when it is not known.</summary>
    public static CodeLanguage? Find(string? nameOrExtension)
    {
        var key = nameOrExtension?.Trim();
        if (string.IsNullOrEmpty(key)) return null;
        if (key.StartsWith('.'))
        {
            return All.Concat([Plain]).FirstOrDefault(l => l.Extensions.Any(e => e.Equals(key, StringComparison.OrdinalIgnoreCase)));
        }
        return All.Concat([Plain]).FirstOrDefault(l => l.Name.Equals(key, StringComparison.OrdinalIgnoreCase) || l.Aliases.Any(a => a.Equals(key, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Finds a language from the extension of a file name.</summary>
    public static CodeLanguage? FromFileName(string? fileName)
    {
        var extension = System.IO.Path.GetExtension(fileName ?? string.Empty);
        return Find(extension);
    }
}
