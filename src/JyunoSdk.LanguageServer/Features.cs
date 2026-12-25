using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jyuno.Syntax;
using JyunoSdk.Analysis;

namespace JyunoSdk.LanguageServer;

public sealed partial class JyunoLanguageServer
{
    // LSP CompletionItemKind
    const int CompletionMethod = 2, CompletionFunction = 3, CompletionField = 5, CompletionVariable = 6, CompletionClass = 7, CompletionInterface = 8,
        CompletionModule = 9, CompletionProperty = 10, CompletionStruct = 22, CompletionEnum = 13, CompletionKeyword = 14, CompletionSnippet = 15, CompletionEnumMember = 20, CompletionConstant = 21, CompletionTypeParameter = 25;
    // LSP SymbolKind
    const int SymbolNamespace = 3, SymbolClass = 5, SymbolMethod = 6, SymbolProperty = 7, SymbolField = 8, SymbolEnum = 10, SymbolInterface = 11,
        SymbolFunction = 12, SymbolVariable = 13, SymbolConstant = 14, SymbolEnumMember = 22, SymbolStruct = 23, SymbolOperator = 25;

    public static readonly string[] SemanticTokenTypes = { "namespace" , "function" , "variable" , "parameter" , "keyword" , "type" , "string" , "number" , "comment" , "operator" , "property" , "method" , "enum" , "enumMember" , "class" , "struct" , "interface" , "typeParameter" };
    public static readonly string[] SemanticTokenModifiers = { "declaration" , "readonly" , "defaultLibrary" };

    #region 설명

    /// <summary>이름에 대한 마크다운 설명 (hover, 자동 완성)</summary>
    public static string? Describe(Occurrence occurrence , JyunoDocument? document = null)
    {
        if (occurrence.Symbol is ScriptSymbol symbol)
            return symbol.ToMarkdown();
        if (occurrence.Library is LibraryMember member)
            return member.ToMarkdown();
        if (occurrence.Namespace is NamespaceRef ns)
            return ns.IsEnum ? ns.Script!.ToMarkdown() : DescribeNamespace(ns , document);
        if (occurrence.IsValueMember)
        {
            var candidates = occurrence.SymbolCandidates.Select(c => c.ToMarkdown()).Concat(occurrence.Candidates.Select(c => c.ToMarkdown())).ToList();
            if (candidates.Count > 0)
                return string.Join("\n\n---\n\n" , candidates) + (candidates.Count > 1 ? "\n\n*값의 타입에 맞는 것을 부릅니다.*" : "");
            var value = LibraryCatalog.ValueMembers(null).FirstOrDefault(m => m.Name == occurrence.Name);
            if (value.Name is not null)
                return $"```jyuno\n{value.Type} {value.Name}\n```\n\n{value.Summary}";
            return $"```jyuno\n.{occurrence.Name}\n```\n\n*값의 멤버 (값의 타입에 따라 정해짐)*";
        }
        return null;
    }

    static string DescribeNamespace(NamespaceRef ns , JyunoDocument? document)
    {
        IEnumerable<string> names = Array.Empty<string>();
        if (document is not null)
            names = document.NamespaceMembers(ns.FullName).Select(m => m.Name);
        else if (ns.Library is LibraryNamespace library)
            names = library.Namespaces.Keys.Concat(library.Members.Keys);
        var list = names.Distinct().OrderBy(n => n , StringComparer.Ordinal).ToList();
        string text = $"```jyuno\nnamespace {ns.FullName}\n```";
        if (list.Count > 0)
            text += "\n\n" + string.Join(", " , list.Take(40).Select(n => $"`{n}`")) + (list.Count > 40 ? " …" : "");
        if (ns.Script is ScriptSymbol script && script.NameRange is TextRange range)
            text += $"\n\n*스크립트가 선언한 네임스페이스 · {range.Start.Line + 1}번째 줄*";
        else if (ns.Library is not null)
            text += "\n\n*라이브러리 네임스페이스*";
        return text;
    }

    static string Detail(Occurrence occurrence)
    {
        if (occurrence.Symbol is ScriptSymbol symbol)
            return Detail(symbol);
        if (occurrence.Library is LibraryMember member)
            return Detail(member);
        if (occurrence.Namespace is NamespaceRef ns)
            return ns.IsEnum ? ns.Script!.Declaration : "namespace " + ns.FullName;
        return occurrence.Name;
    }

    // 타입은 생성자를 부르는 모양 (선언 전체는 여러 줄)
    static string Detail(ScriptSymbol symbol) => symbol.Kind switch {
        ScriptSymbolKind.Class => "class " + symbol.ConstructorText,
        ScriptSymbolKind.Struct => "struct " + symbol.ConstructorText,
        ScriptSymbolKind.Interface => "interface " + symbol.ConstructorText,
        _ => symbol.Declaration
    };

    static string Detail(LibraryMember member) => member.Kind is LibraryMemberKind.Function
        ? member.Overloads[0].Label(member.FullName) + (member.Overloads.Count > 1 ? $" (+{member.Overloads.Count - 1})" : "")
        : $"{member.Type} {member.FullName}";

    static int CompletionKind(ScriptSymbol symbol) => symbol.Kind switch {
        ScriptSymbolKind.Function => CompletionFunction,
        ScriptSymbolKind.Namespace => CompletionModule,
        ScriptSymbolKind.Constant => CompletionConstant,
        ScriptSymbolKind.EnumMember => CompletionEnumMember,
        ScriptSymbolKind.Class => CompletionClass,
        ScriptSymbolKind.Struct => CompletionStruct,
        ScriptSymbolKind.Interface => CompletionInterface,
        ScriptSymbolKind.Field => CompletionField,
        ScriptSymbolKind.Method => CompletionMethod,
        ScriptSymbolKind.Property => CompletionProperty,
        ScriptSymbolKind.TypeParameter => CompletionTypeParameter,
        _ => CompletionVariable
    };

    static int CompletionKind(Occurrence occurrence)
    {
        if (occurrence.Symbol is ScriptSymbol symbol)
            return CompletionKind(symbol);
        if (occurrence.Library is LibraryMember member)
            return member.Kind switch { LibraryMemberKind.Function => CompletionFunction , LibraryMemberKind.Constant => CompletionConstant , _ => CompletionProperty };
        return occurrence.Namespace is NamespaceRef ns ? ns.IsEnum ? CompletionEnum : CompletionModule : CompletionVariable;
    }

    #endregion

    #region 자동 완성

    JsonNode? Completion(JyunoDocument document , JsonNode p)
    {
        var position = ReadPosition(p);
        if (position.Line >= document.Text.LineCount || document.Tokens.InCommentOrString(position))
            return new JsonObject { ["isIncomplete"] = false , ["items"] = new JsonArray() };
        string line = document.Text.Line(position.Line);
        int column = Math.Min(position.Character , line.Length);
        int start = column;
        while (start > 0 && (char.IsLetterOrDigit(line[start - 1]) || line[start - 1] == '_'))
            start--;
        var range = Range(new TextRange(new TextPosition(position.Line , start) , new TextPosition(position.Line , column)));
        string before = line[..start];

        JsonArray items = new();
        HashSet<string> seen = new(StringComparer.Ordinal);
        void add(string label , int kind , string? detail , string? documentation , string sort , string? snippet = null)
        {
            if (snippet is null && !seen.Add(label))
                return;
            JsonObject item = new() {
                ["label"] = label ,
                ["kind"] = kind ,
                ["sortText"] = sort + label ,
                ["textEdit"] = new JsonObject { ["range"] = range.DeepClone() , ["newText"] = snippet ?? label } ,
            };
            if (snippet is not null)
                item["insertTextFormat"] = 2;
            if (detail is not null)
                item["detail"] = detail;
            if (documentation is not null)
                item["documentation"] = MarkupContent(documentation);
            items.Add(item);
        }
        void add_name(Occurrence name , string sort) => add(name.Name , CompletionKind(name) , Detail(name) , Describe(name) , sort);

        if (before.EndsWith('.'))
        {
            // 점 앞의 이름: 네임스페이스면 그 안의 이름, 값이면 그 값의 멤버
            var (chain, global) = ChainBefore(before[..^1]);
            var ns = chain.Count > 0 ? document.ResolveNamespace(chain , position , global) : null;
            if (ns is not null)
            {
                foreach (var member in document.NamespaceMembers(ns.FullName))
                    add_name(member , member.Namespace is not null ? "1" : "0");
            }
            else
            {
                // 스크립트의 class, struct, interface면 그 멤버 (라이브러리 함수는 멤버로 부를 수 없음)
                var (type, script) = document.GuessTypeBefore(new TextPosition(position.Line , start - (before.EndsWith("?.") ? 2 : 1)));
                void add_member(ScriptSymbol member , string sort) => add(member.Name , CompletionKind(member) , Detail(member) , member.ToMarkdown() , sort);
                if (script is not null)
                {
                    foreach (var member in document.MembersOf(script , position))
                        add_member(member , "0");
                    return new JsonObject { ["isIncomplete"] = false , ["items"] = items };
                }
                foreach (var value in LibraryCatalog.ValueMembers(type))
                    add(value.Name , CompletionProperty , $"{value.Type} {value.Name}" , value.Summary , "0");
                foreach (var function in document.Catalog.ExtensionFunctions(type))
                    add(function.Name , CompletionMethod , Detail(function) , function.ToMarkdown() , "1");
                // 타입을 모르면 스크립트의 타입이 선언한 멤버도 모두
                if (type is null)
                    foreach (var member in document.ScriptTypes.SelectMany(t => document.MembersOf(t , position)))
                        add_member(member , "2");
            }
            return new JsonObject { ["isIncomplete"] = false , ["items"] = items };
        }

        // :F (함수 값)은 함수만
        bool function_value = before.EndsWith(':') && !before.EndsWith("::");
        bool statement_start = before.Trim().Length is 0 || before.TrimEnd().EndsWith('{') || before.TrimEnd().EndsWith(';');
        foreach (var name in document.VisibleNames(position))
        {
            if (function_value && !(name.Symbol?.Kind is ScriptSymbolKind.Function or ScriptSymbolKind.Method or ScriptSymbolKind.Namespace || name.Library?.Kind is LibraryMemberKind.Function || name.Namespace is not null))
                continue;
            int rank = name.Symbol?.Kind is ScriptSymbolKind.Local or ScriptSymbolKind.Parameter or ScriptSymbolKind.ForVariable or ScriptSymbolKind.CatchVariable ? 0
                : name.Symbol is not null ? 1 : name.Namespace is not null ? 3 : 2;
            add_name(name , rank.ToString());
        }
        if (!function_value)
        {
            foreach (var (keyword, info) in Keywords.Info)
            {
                bool type = Keywords.IsTypeName(keyword);
                add(keyword , type ? CompletionTypeParameter : CompletionKeyword , type ? "타입" : "키워드" , info.ToMarkdown() , statement_start || type ? "4" : "5");
                if (snippet_support && statement_start && info.Snippet is string snippet)
                    add(keyword + " { }" , CompletionSnippet , "블록" , info.ToMarkdown() , "4" , snippet);
            }
            foreach (string name in Keywords.GenericTypeNames)
                add(name , CompletionTypeParameter , "타입" , null , "6");
        }
        return new JsonObject { ["isIncomplete"] = false , ["items"] = items };
    }

    // 점 앞의 이름 사슬 (Jyuno.String, ::Game.Items)
    static (List<string> Chain, bool Global) ChainBefore(string text)
    {
        List<string> parts = new();
        int end = text.Length;
        while (true)
        {
            int start = end;
            while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_'))
                start--;
            if (start == end)
                break;
            parts.Insert(0 , text[start..end]);
            if (start > 0 && text[start - 1] == '.')
            {
                end = start - 1;
                continue;
            }
            bool global = start >= 2 && text[start - 1] == ':' && text[start - 2] == ':';
            return (parts, global);
        }
        return (parts, false);
    }

    #endregion

    #region hover, 시그니처

    JsonNode? Hover(JyunoDocument document , JsonNode p)
    {
        var position = ReadPosition(p);
        if (document.OccurrenceAt(position) is Occurrence occurrence && Describe(occurrence , document) is string text)
            return new JsonObject { ["contents"] = MarkupContent(text) , ["range"] = Range(occurrence.Range) };
        if (document.Tokens.Touching(position) is SyntaxToken token && token.Kind is TokenKind.Keyword && Keywords.Info.TryGetValue(token.Token.Text , out var keyword))
            return new JsonObject { ["contents"] = MarkupContent(keyword.ToMarkdown()) , ["range"] = Range(token.Range) };
        return null;
    }

    static readonly HashSet<string> boundary_keywords = new() { "return" , "throw" , "if" , "while" , "repeat" , "ttl" , "lock" , "in" , "import" , "else" , "switch" };

    JsonNode? SignatureHelp(JyunoDocument document , JsonNode p)
    {
        var position = ReadPosition(p);
        if (document.Tokens.InCommentOrString(position))
            return null;
        var tokens = document.Tokens.All.Where(t => t.Range.End <= position).ToList();
        if (tokens.Count is 0)
            return null;
        // 커서에서 거꾸로 가며 호출의 시작(문장 시작, 여는 괄호, 대입 등)을 찾음
        int depth = 0;
        int head = 0;
        for (int i = tokens.Count - 1 ; i >= 0 ; i--)
        {
            var t = tokens[i];
            if (i < tokens.Count - 1 && depth == 0 && t.Range.End.Line < tokens[i + 1].Range.Start.Line && !ContinuesLine(t.Kind))
            {
                head = i + 1;
                break;
            }
            if (t.Kind is TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace)
                depth++;
            else if (t.Kind is TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace)
            {
                if (depth == 0)
                {
                    head = i + 1;
                    break;
                }
                depth--;
            }
            else if (depth == 0 && (IsAssignment(t.Kind) || t.Kind is TokenKind.Comma or TokenKind.Arrow or TokenKind.NewLine || t.Kind is TokenKind.Keyword && boundary_keywords.Contains(t.Token.Text)))
            {
                head = i + 1;
                break;
            }
        }
        if (head >= tokens.Count)
            return null;
        // 함수 이름: a.b.c
        int index = head;
        bool global = false;
        if (tokens[index].Kind is TokenKind.ColonColon)
        {
            global = true;
            index++;
        }
        List<string> chain = new();
        // this.Move 1 2, base.Play 3
        while (index < tokens.Count && (tokens[index].Kind is TokenKind.Identifier || chain.Count is 0 && (tokens[index].IsKeyword("this") || tokens[index].IsKeyword("base"))))
        {
            chain.Add(tokens[index].Token.Text);
            if (index + 1 < tokens.Count && tokens[index + 1].Kind is TokenKind.Dot && !tokens[index + 1].Token.SpaceBefore)
                index += 2;
            else
            {
                index++;
                break;
            }
        }
        if (chain.Count is 0)
            return null;
        var name = tokens[index - 1];
        // 타입 인자를 적은 호출: Box<int> 1
        if (index < tokens.Count && tokens[index].Kind is TokenKind.Less && !tokens[index].Token.SpaceBefore)
        {
            int angle = 0;
            for (int i = index ; i < tokens.Count ; i++)
            {
                angle += tokens[i].Kind switch { TokenKind.Less => 1, TokenKind.Greater => -1, TokenKind.GreaterGreater => -2, _ => 0 };
                if (angle <= 0)
                {
                    index = i + 1;
                    break;
                }
            }
        }
        // 인자 수: 공백 뒤에 오는 값의 시작 (연산자 뒤는 같은 인자)
        int args = 0;
        int nested = 0;
        for (int i = index ; i < tokens.Count ; i++)
        {
            var t = tokens[i];
            bool opener = t.Kind is TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace;
            if (nested == 0 && t.Token.SpaceBefore && !IsOperator(t.Kind) && (i == index || !IsOperator(tokens[i - 1].Kind)))
                args++;
            if (opener)
                nested++;
            else if (t.Kind is TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace)
                nested = Math.Max(0 , nested - 1);
        }
        int active = Math.Max(0 , args - 1);
        var last = tokens[^1];
        string between = document.Text.Text[document.Text.Offset(last.Range.End)..document.Text.Offset(position)];
        if (nested == 0 && between.Length > 0 && string.IsNullOrWhiteSpace(between) && !IsOperator(last.Kind))
            active = args;

        // 이름이 가리키는 함수
        List<(string Label, List<string> Parameters)> signatures = new();
        string? documentation = null;
        int offset = 0;
        Occurrence? target = null;
        if (chain.Count is 1)
            target = global ? null : document.Resolve(chain[0] , position);
        else if (document.ResolveNamespace(chain.Take(chain.Count - 1).ToList() , position , global) is NamespaceRef ns)
            target = document.NamespaceMembers(ns.FullName).FirstOrDefault(m => m.Name == chain[^1]);
        else if (document.Tokens.Previous(name) is SyntaxToken dot && document.GuessTypeBefore(dot.Range.Start) is var (type, script))
        {
            // 스크립트 타입의 메서드
            if (script?.FindMember(chain[^1]) is ScriptSymbol method)
                target = document.ReferenceTo(method);
            // 값의 멤버 호출 (s.Replace "a" "b"): 첫 매개변수는 그 값
            var functions = script is not null ? new() : document.Catalog.ExtensionFunctions(type).Where(f => f.Name == chain[^1]).ToList();
            foreach (var function in functions)
                foreach (var overload in function.Overloads)
                    signatures.Add((overload.Label(function.FullName), overload.Parameters.Select(x => x.Label).ToList()));
            documentation = functions.FirstOrDefault()?.Summary;
            offset = script is null ? 1 : 0;
        }
        if (target?.Library is LibraryMember member && member.Kind is LibraryMemberKind.Function)
        {
            foreach (var overload in member.Overloads)
                signatures.Add((overload.Label(member.FullName), overload.Parameters.Select(x => x.Label).ToList()));
            documentation = member.Summary;
        }
        else if (target?.Symbol is { } function && (function.Kind is ScriptSymbolKind.Function or ScriptSymbolKind.Method || function.IsType && function.Kind is not ScriptSymbolKind.Interface))
        {
            signatures.Add((function.IsType ? function.ConstructorText : function.Declaration, function.Parameters.Select(ScriptSymbol.ParameterText).ToList()));
            documentation = function.Documentation;
        }
        if (signatures.Count is 0)
            return null;
        active += offset;
        int best = signatures.FindIndex(s => s.Parameters.Count > active);
        JsonArray list = new();
        foreach (var (label, parameters) in signatures)
        {
            JsonObject signature = new() {
                ["label"] = label ,
                ["parameters"] = new JsonArray(parameters.Select(x => (JsonNode)new JsonObject { ["label"] = x }).ToArray()) ,
            };
            if (documentation is not null)
                signature["documentation"] = MarkupContent(documentation);
            list.Add(signature);
        }
        return new JsonObject {
            ["signatures"] = list ,
            ["activeSignature"] = Math.Max(0 , best) ,
            ["activeParameter"] = active ,
        };
    }

    static bool IsAssignment(TokenKind kind) => kind is TokenKind.Assign or TokenKind.PlusAssign or TokenKind.MinusAssign or TokenKind.StarAssign
        or TokenKind.SlashAssign or TokenKind.PercentAssign or TokenKind.AmpAssign or TokenKind.PipeAssign or TokenKind.CaretAssign
        or TokenKind.LessLessAssign or TokenKind.GreaterGreaterAssign or TokenKind.QuestionQuestionAssign;

    static bool IsOperator(TokenKind kind) => kind is TokenKind.Plus or TokenKind.Minus or TokenKind.Star or TokenKind.Slash or TokenKind.Percent
        or TokenKind.Amp or TokenKind.Pipe or TokenKind.Caret or TokenKind.Less or TokenKind.Greater or TokenKind.LessEqual or TokenKind.GreaterEqual
        or TokenKind.EqualEqual or TokenKind.BangEqual or TokenKind.AmpAmp or TokenKind.PipePipe or TokenKind.QuestionQuestion
        or TokenKind.LessLess or TokenKind.GreaterGreater or TokenKind.Question or TokenKind.Colon or TokenKind.Dot or TokenKind.QuestionDot;

    static bool ContinuesLine(TokenKind kind) => IsOperator(kind) || IsAssignment(kind) || kind is TokenKind.Comma or TokenKind.Arrow or TokenKind.LParen or TokenKind.LBracket or TokenKind.Bang or TokenKind.Tilde;

    #endregion

    #region 정의, 참조, 강조

    JsonNode? Definition(JyunoDocument document , JsonNode p)
    {
        var occurrence = document.OccurrenceAt(ReadPosition(p));
        // 값의 타입을 몰라서 정하지 못한 멤버는 이름이 같은 것 모두
        var symbols = occurrence?.SymbolCandidates.Count > 0 ? occurrence.SymbolCandidates : (occurrence?.Symbol ?? occurrence?.Namespace?.Script) is ScriptSymbol symbol ? new[] { symbol } : Array.Empty<ScriptSymbol>();
        JsonArray locations = new();
        foreach (var target in symbols)
        {
            if (target.NameRange is not TextRange range)
                continue;
            string uri = target.File is string file && (document.Path is null || !string.Equals(file , document.Path , StringComparison.Ordinal))
                ? new Uri(file).AbsoluteUri
                : UriOf(p);
            locations.Add(Location(uri , range));
        }
        return locations.Count switch { 0 => null, 1 => locations[0]!.DeepClone(), _ => locations };
    }

    JsonNode? References(JyunoDocument document , JsonNode p)
    {
        if (document.OccurrenceAt(ReadPosition(p)) is not Occurrence occurrence)
            return null;
        bool declaration = p["context"]?["includeDeclaration"]?.GetValue<bool>() ?? true;
        string uri = UriOf(p);
        JsonArray locations = new();
        foreach (var o in document.ReferencesTo(occurrence))
            if (declaration || !o.IsDeclaration)
                locations.Add(Location(uri , o.Range));
        return locations;
    }

    JsonNode? DocumentHighlight(JyunoDocument document , JsonNode p)
    {
        if (document.OccurrenceAt(ReadPosition(p)) is not Occurrence occurrence)
            return null;
        JsonArray highlights = new();
        foreach (var o in document.ReferencesTo(occurrence))
            highlights.Add(new JsonObject { ["range"] = Range(o.Range) , ["kind"] = o.IsWrite ? 3 : 2 });
        return highlights;
    }

    #endregion

    #region 이름 바꾸기

    static readonly Regex identifier = new(@"^[\p{L}_][\p{L}\p{Nd}_]*$" , RegexOptions.CultureInvariant);

    JsonNode? PrepareRename(JyunoDocument document , JsonNode p)
    {
        var occurrence = document.OccurrenceAt(ReadPosition(p));
        if (document.RenameTarget(occurrence , out _) is null)
            return null;
        return new JsonObject { ["range"] = Range(occurrence!.Range) , ["placeholder"] = occurrence.Name };
    }

    JsonNode? Rename(JsonNode? p , out string? error)
    {
        error = null;
        string uri = UriOf(p!);
        if (!documents.TryGetValue(uri , out var text_document))
            return null;
        var document = text_document.Analyze(options , generation);
        var occurrence = document.OccurrenceAt(ReadPosition(p!));
        if (document.RenameTarget(occurrence , out error) is null)
            return null;
        string name = p!["newName"]!.GetValue<string>();
        if (!identifier.IsMatch(name) || Keywords.All.Contains(name))
        {
            error = $"'{name}'은(는) 이름으로 쓸 수 없습니다.";
            return null;
        }
        JsonArray edits = new();
        var result = document.Rename(occurrence! , name);
        if (!result.Ok)
        {
            error = result.Error;
            return null;
        }
        foreach (var range in result.Ranges)
            edits.Add(new JsonObject { ["range"] = Range(range) , ["newText"] = name });
        return new JsonObject { ["changes"] = new JsonObject { [uri] = edits } };
    }

    #endregion

    #region 문서 기호, 접기, 정리

    JsonNode? DocumentSymbols(JyunoDocument document , JsonNode p)
    {
        var own = document.Symbols.Where(s => !s.IsImported || s.File == document.Path).Where(s => s.NameRange is not null).ToList();
        var top = own.Where(s => s.Kind is ScriptSymbolKind.Namespace or ScriptSymbolKind.Function or ScriptSymbolKind.Global or ScriptSymbolKind.Constant
            or ScriptSymbolKind.Enum or ScriptSymbolKind.EnumMember && s.Owner is null || s.IsType || s.IsMember).ToList();
        int kind(ScriptSymbol s) => s.Kind switch {
            ScriptSymbolKind.Namespace => SymbolNamespace,
            ScriptSymbolKind.Function or ScriptSymbolKind.Method when s.Function?.Operator is not null => SymbolOperator,
            ScriptSymbolKind.Function => SymbolFunction,
            ScriptSymbolKind.Class => SymbolClass,
            ScriptSymbolKind.Struct => SymbolStruct,
            ScriptSymbolKind.Interface => SymbolInterface,
            ScriptSymbolKind.Field => SymbolField,
            ScriptSymbolKind.Method => SymbolMethod,
            ScriptSymbolKind.Property => SymbolProperty,
            ScriptSymbolKind.Constant => SymbolConstant,
            ScriptSymbolKind.Enum => SymbolEnum,
            ScriptSymbolKind.EnumMember => SymbolEnumMember,
            _ => SymbolVariable
        };
        TextRange full(ScriptSymbol s)
        {
            var range = s.NameRange!.Value;
            if (s.BodyRange is TextRange whole)
                return whole;
            if (s.Function?.Body is BlockStmt body && document.Tokens.At(body.End) is SyntaxToken close)
            {
                var start = document.Tokens.At(s.Function.Pos)?.Range.Start ?? range.Start;
                return new TextRange(start < range.Start ? start : range.Start , close.Range.End);
            }
            return range;
        }
        if (!hierarchical_symbols)
        {
            JsonArray flat = new();
            foreach (var s in top)
                flat.Add(new JsonObject {
                    ["name"] = s.Name ,
                    ["kind"] = kind(s) ,
                    ["location"] = Location(UriOf(p) , full(s)) ,
                    ["containerName"] = s.Namespace ,
                });
            return flat;
        }
        JsonObject node(ScriptSymbol s) => new() {
            ["name"] = s.Name ,
            ["detail"] = s.Kind is ScriptSymbolKind.Namespace ? "" : Detail(s) ,
            ["kind"] = kind(s) ,
            ["range"] = Range(full(s)) ,
            ["selectionRange"] = Range(s.NameRange!.Value) ,
            ["children"] = new JsonArray() ,
        };
        Dictionary<string , JsonObject> namespaces = new(StringComparer.Ordinal);
        JsonArray roots = new();
        static bool container(ScriptSymbol s) => s.Kind is ScriptSymbolKind.Namespace or ScriptSymbolKind.Enum || s.IsType;
        foreach (var s in top.Where(container).OrderBy(s => s.FullName.Count(c => c == '.')))
        {
            var item = node(s);
            namespaces[s.FullName] = item;
            (s.Namespace.Length > 0 && namespaces.TryGetValue(s.Namespace , out var parent) ? parent["children"]!.AsArray() : roots).Add(item);
        }
        foreach (var s in top.Where(s => !container(s)).OrderBy(s => s.NameRange!.Value.Start))
        {
            var item = node(s);
            (s.Namespace.Length > 0 && namespaces.TryGetValue(s.Namespace , out var parent) ? parent["children"]!.AsArray() : roots).Add(item);
        }
        return roots;
    }

    JsonNode? FoldingRanges(JyunoDocument document , JsonNode p)
    {
        JsonArray ranges = new();
        foreach (var block in document.Blocks())
            if (block.End.Line > block.Start.Line + 0 && block.End.Line - 1 > block.Start.Line - 1 && block.End.Line > block.Start.Line)
                ranges.Add(new JsonObject { ["startLine"] = block.Start.Line , ["endLine"] = Math.Max(block.Start.Line , block.End.Line - 1) });
        // 여러 줄 주석과 이어진 한 줄 주석
        var comments = document.Tokens.Comments;
        for (int i = 0 ; i < comments.Count ; i++)
        {
            var comment = comments[i];
            if (comment.Block)
            {
                if (comment.Range.IsMultiLine)
                    ranges.Add(new JsonObject { ["startLine"] = comment.Range.Start.Line , ["endLine"] = comment.Range.End.Line , ["kind"] = "comment" });
                continue;
            }
            int j = i;
            while (j + 1 < comments.Count && !comments[j + 1].Block && comments[j + 1].Range.Start.Line == comments[j].Range.Start.Line + 1)
                j++;
            if (j > i)
                ranges.Add(new JsonObject { ["startLine"] = comment.Range.Start.Line , ["endLine"] = comments[j].Range.Start.Line , ["kind"] = "comment" });
            i = j;
        }
        // 이어진 using, import 줄
        var heads = document.Syntax.Statements.Where(s => s is UsingStmt or ImportStmt).Select(s => s.Pos.Line - 1).ToList();
        for (int i = 0 ; i < heads.Count ; i++)
        {
            int j = i;
            while (j + 1 < heads.Count && heads[j + 1] == heads[j] + 1)
                j++;
            if (j > i)
                ranges.Add(new JsonObject { ["startLine"] = heads[i] , ["endLine"] = heads[j] , ["kind"] = "imports" });
            i = j;
        }
        return ranges;
    }

    JsonNode? Formatting(JyunoDocument document , JsonNode p)
    {
        int tab = p["options"]?["tabSize"]?.GetValue<int>() ?? 4;
        bool spaces = p["options"]?["insertSpaces"]?.GetValue<bool>() ?? true;
        string text = document.Text.Text;
        string formatted = Formatter.Format(text , new FormatOptions(tab , !spaces));
        if (formatted == text)
            return new JsonArray();
        var end = document.Text.Position(text.Length);
        return new JsonArray(new JsonObject {
            ["range"] = Range(new TextRange(new TextPosition(0 , 0) , end)) ,
            ["newText"] = formatted ,
        });
    }

    #endregion

    #region 의미 토큰

    JsonNode? SemanticTokens(JyunoDocument document , JsonNode p)
    {
        List<(int Line, int Start, int Length, int Type, int Modifiers)> items = new();
        int type(string name) => Array.IndexOf(SemanticTokenTypes , name);
        const int declaration = 1, @readonly = 2, library = 4;
        Dictionary<TextPosition , Occurrence> occurrences = new();
        foreach (var o in document.Occurrences)
            occurrences.TryAdd(o.Range.Start , o);
        foreach (var token in document.Tokens.All)
        {
            int t = -1, m = 0;
            switch (token.Kind)
            {
                case TokenKind.Keyword:
                    t = Keywords.IsTypeName(token.Token.Text) ? type("type") : type("keyword");
                    break;
                case TokenKind.Integer or TokenKind.Real:
                    t = type("number");
                    break;
                case TokenKind.String or TokenKind.Char:
                    t = type("string");
                    break;
                case TokenKind.Identifier:
                    if (occurrences.TryGetValue(token.Range.Start , out var o))
                    {
                        if (o.Symbol is ScriptSymbol s)
                        {
                            t = s.Kind switch {
                                ScriptSymbolKind.Namespace => type("namespace"),
                                ScriptSymbolKind.Function => type("function"),
                                ScriptSymbolKind.Parameter => type("parameter"),
                                ScriptSymbolKind.EnumMember => type("enumMember"),
                                ScriptSymbolKind.Class => type("class"),
                                ScriptSymbolKind.Struct => type("struct"),
                                ScriptSymbolKind.Interface => type("interface"),
                                ScriptSymbolKind.Field or ScriptSymbolKind.Property => type("property"),
                                ScriptSymbolKind.Method => type("method"),
                                ScriptSymbolKind.TypeParameter => type("typeParameter"),
                                _ => type("variable")
                            };
                            if (s.Kind is ScriptSymbolKind.Constant or ScriptSymbolKind.EnumMember || s.Kind is ScriptSymbolKind.Parameter && s.Constexpr)
                                m |= @readonly;
                        }
                        else if (o.Library is LibraryMember member)
                        {
                            t = member.Kind is LibraryMemberKind.Function ? type("function") : type("property");
                            if (member.Kind is LibraryMemberKind.Constant || member.ReadOnly)
                                m |= @readonly;
                            if (!member.Host)
                                m |= library;
                        }
                        else if (o.Namespace is NamespaceRef ns)
                        {
                            t = type(ns.IsEnum ? "enum" : "namespace");
                            if (ns.Script is null)
                                m |= library;
                        }
                        else if (o.IsValueMember)
                        {
                            t = o.Candidates.Count > 0 ? type("method") : type("property");
                            if (o.Candidates.Count > 0)
                                m |= library;
                        }
                        if (o.IsDeclaration)
                            m |= declaration;
                    }
                    else if (Keywords.GenericTypeNames.Contains(token.Token.Text))
                        t = type("type");
                    // 프로퍼티의 get과 set
                    else if (token.Token.Text is "get" or "set" && document.Tokens.Previous(token) is { } previous && (previous.Kind is TokenKind.Comma || previous.IsKeyword("private")))
                        t = type("keyword");
                    break;
                case TokenKind.NewLine or TokenKind.LParen or TokenKind.RParen or TokenKind.LBracket or TokenKind.RBracket
                    or TokenKind.LBrace or TokenKind.RBrace or TokenKind.Comma or TokenKind.Dot:
                    break;
                default:
                    t = type("operator");
                    break;
            }
            if (t >= 0)
                items.Add((token.Range.Start.Line, token.Range.Start.Character, token.End - token.Start, t, m));
        }
        foreach (var comment in document.Tokens.Comments)
        {
            for (int line = comment.Range.Start.Line ; line <= comment.Range.End.Line ; line++)
            {
                int start = line == comment.Range.Start.Line ? comment.Range.Start.Character : 0;
                int end = line == comment.Range.End.Line ? comment.Range.End.Character : document.Text.Line(line).Length;
                if (end > start)
                    items.Add((line, start, end - start, type("comment"), 0));
            }
        }
        items.Sort((a , b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Start.CompareTo(b.Start));
        JsonArray data = new();
        int previous_line = 0, previous_start = 0;
        foreach (var (line, start, length, t, m) in items)
        {
            if (length <= 0)
                continue;
            int delta_line = line - previous_line;
            int delta_start = delta_line == 0 ? start - previous_start : start;
            if (delta_line == 0 && delta_start < 0)
                continue;
            data.Add(delta_line);
            data.Add(delta_start);
            data.Add(length);
            data.Add(t);
            data.Add(m);
            previous_line = line;
            previous_start = start;
        }
        return new JsonObject { ["data"] = data };
    }

    #endregion

    #region 빠른 수정

    static readonly Regex undefined_name = new(@"^'(?<name>[^']+)'이\(가\) 정의되지 않았습니다\." , RegexOptions.CultureInvariant);

    JsonNode? CodeActions(JyunoDocument document , JsonNode p)
    {
        JsonArray actions = new();
        string uri = UriOf(p);
        var requested = ReadRange(p["range"]!);
        foreach (var diagnostic in document.Diagnostics)
        {
            if (diagnostic.Range.End < requested.Start || diagnostic.Range.Start > requested.End)
                continue;
            var match = undefined_name.Match(diagnostic.Message);
            if (!match.Success)
                continue;
            string name = match.Groups["name"].Value;
            // 이 이름을 가진 라이브러리 네임스페이스를 using하면 해결됨
            foreach (string ns in NamespacesContaining(document.Catalog.Root , name).Where(n => !document.Usings.Contains(n)).Take(3))
            {
                var at = UsingInsertPosition(document);
                actions.Add(new JsonObject {
                    ["title"] = $"using {ns} 추가" ,
                    ["kind"] = "quickfix" ,
                    ["isPreferred"] = ns == "Jyuno" ,
                    ["diagnostics"] = new JsonArray(new JsonObject {
                        ["range"] = Range(diagnostic.Range) ,
                        ["severity"] = (int)diagnostic.Severity ,
                        ["code"] = diagnostic.Code ,
                        ["source"] = "jyuno" ,
                        ["message"] = diagnostic.Message ,
                    }) ,
                    ["edit"] = new JsonObject {
                        ["changes"] = new JsonObject {
                            [uri] = new JsonArray(new JsonObject {
                                ["range"] = Range(new TextRange(at , at)) ,
                                ["newText"] = $"using {ns}\n" ,
                            }) ,
                        } ,
                    } ,
                });
            }
        }
        return actions;
    }

    static IEnumerable<string> NamespacesContaining(LibraryNamespace root , string name)
    {
        Stack<LibraryNamespace> stack = new();
        stack.Push(root);
        List<string> found = new();
        while (stack.Count > 0)
        {
            var ns = stack.Pop();
            if (!ns.IsRoot && (ns.Members.ContainsKey(name) || ns.Namespaces.ContainsKey(name)))
                found.Add(ns.FullName);
            foreach (var inner in ns.Namespaces.Values)
                stack.Push(inner);
        }
        return found.OrderBy(n => n.Count(c => c == '.')).ThenBy(n => n , StringComparer.Ordinal);
    }

    // 마지막 using 다음 줄 (없으면 맨 위)
    static TextPosition UsingInsertPosition(JyunoDocument document)
    {
        var last = document.Syntax.Statements.OfType<UsingStmt>().LastOrDefault();
        return last is null ? new TextPosition(0 , 0) : new TextPosition(last.Pos.Line , 0);
    }

    #endregion
}
