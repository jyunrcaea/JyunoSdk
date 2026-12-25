using Jyuno;
using Jyuno.Syntax;

namespace JyunoSdk.Analysis;

public enum DiagnosticSeverity { Error = 1 , Warning = 2 , Information = 3 , Hint = 4 }

/// <summary>문서의 문제 하나</summary>
/// <param name="Code">JY1001 문법 오류, JY2001 이름과 타입 오류(컴파일러), JY2002 import한 파일의 오류, JY2003 분석 실패</param>
public sealed record AnalysisDiagnostic(DiagnosticSeverity Severity , string Code , string Message , TextRange Range)
{
    /// <summary><c>줄:칸: error JY2001: 메시지</c> (줄과 칸은 1부터)</summary>
    public override string ToString()
        => $"{Range.Start.Line + 1}:{Range.Start.Character + 1}: {Severity.ToString().ToLowerInvariant()} {Code}: {Message}";
}

/// <summary>
/// Jyuno 2.0 문서 하나를 실행하지 않고 분석한 결과: 토큰, 문법 트리, Jyuno 컴파일러의 진단, 이름과 그 이름이 쓰인 곳.
/// </summary>
public sealed class JyunoDocument
{
    JyunoDocument(SourceText text , AnalyzerOptions options , string? path)
    {
        Text = text;
        Options = options;
        Path = path;
    }

    public SourceText Text { get; }
    public AnalyzerOptions Options { get; }
    /// <summary>문서의 파일 경로 (없으면 null)</summary>
    public string? Path { get; }
    public SyntaxTokens Tokens { get; private set; } = null!;
    /// <summary>Jyuno 파서의 문법 트리 (오류가 난 문장은 빠짐)</summary>
    public CompilationUnit Syntax { get; private set; } = null!;
    public IReadOnlyList<AnalysisDiagnostic> Diagnostics { get; private set; } = Array.Empty<AnalysisDiagnostic>();
    /// <summary>이 문서와 import한 파일이 선언한 이름</summary>
    public IReadOnlyList<ScriptSymbol> Symbols { get; private set; } = Array.Empty<ScriptSymbol>();
    /// <summary>문서에 나온 이름들 (위치 순서)</summary>
    public IReadOnlyList<Occurrence> Occurrences { get; private set; } = Array.Empty<Occurrence>();
    public IReadOnlyList<ScopeInfo> Scopes { get; private set; } = Array.Empty<ScopeInfo>();
    public IReadOnlyList<string> Usings { get; private set; } = Array.Empty<string>();
    public LibraryCatalog Catalog => Options.Catalog;
    /// <summary>컴파일 오류가 없음 (문법, 이름, 타입)</summary>
    public bool Compiles { get; private set; }

    Binder binder = null!;
    IReadOnlyList<(TextRange Range, string Namespace)> namespace_ranges = Array.Empty<(TextRange, string)>();

    /// <summary>문서를 분석합니다.</summary>
    /// <param name="path">문서의 파일 경로 (import의 기준, 오류 위치). 없으면 null</param>
    public static JyunoDocument Analyze(string text , AnalyzerOptions? options = null , string? path = null)
    {
        options ??= AnalyzerOptions.Default;
        if (path is not null)
            path = System.IO.Path.GetFullPath(path);
        var document = new JyunoDocument(new SourceText(text ?? "") , options , path);
        document.Run();
        return document;
    }

    void Run()
    {
        List<Diagnostic> syntax_errors = new();
        Tokens = SyntaxTokens.Scan(Text);
        Syntax = Parser.Parse(Text.Text , Path , syntax_errors , Catalog.ScriptTypeNames);
        binder = new Binder(Text , Tokens , Catalog , Options , Path);
        try
        {
            binder.Bind(Syntax);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // 이름 찾기가 실패해도 진단은 보여줌
            binder = new Binder(Text , Tokens , Catalog , Options , Path);
        }
        Symbols = binder.Symbols;
        Occurrences = binder.Occurrences.OrderBy(o => o.Range.Start).ToList();
        Scopes = binder.Scopes;
        Usings = binder.Usings;
        namespace_ranges = binder.NamespaceRanges;

        List<AnalysisDiagnostic> diagnostics = new();
        foreach (var error in syntax_errors)
            diagnostics.Add(new AnalysisDiagnostic(DiagnosticSeverity.Error , "JY1001" , error.Message , RangeAt(error.Pos)));
        if (syntax_errors.Count is 0 && Options.CompilerDiagnostics)
            Compile(diagnostics);
        Compiles = diagnostics.Count is 0;
        Diagnostics = diagnostics.OrderBy(d => d.Range.Start).ToList();
    }

    // Jyuno 컴파일러로 검사 (실행하지 않음, Interpret 방식은 함수를 처음 부를 때까지 바꾸지 않음)
    void Compile(List<AnalysisDiagnostic> diagnostics)
    {
        try
        {
            Options.AnalysisRuntime().Compile(Text.Text , Path , ExecutionMode.Interpret);
        }
        catch (JyunoCompileException e)
        {
            HashSet<string> imported_reported = new(StringComparer.Ordinal);
            foreach (var error in e.Errors)
            {
                if (error.File is null || Path is not null && SamePath(error.File , Path))
                {
                    diagnostics.Add(new AnalysisDiagnostic(DiagnosticSeverity.Error , "JY2001" , error.Message , RangeAt(error.Pos)));
                    continue;
                }
                // import한 파일의 오류는 그 파일을 불러온 줄에 (파일마다 하나)
                if (!imported_reported.Add(error.File))
                    continue;
                var import = binder.Imports.FirstOrDefault(i => SamePath(i.Path , error.File));
                var range = import.Statement is not null ? StatementRange(import.Statement) : new TextRange(new(0 , 0) , new(0 , 0));
                string name = System.IO.Path.GetFileName(error.File);
                diagnostics.Add(new AnalysisDiagnostic(DiagnosticSeverity.Error , "JY2002" , $"import한 '{name}'에 오류가 있습니다: {error.Line}:{error.Column}: {error.Message}" , range));
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            diagnostics.Add(new AnalysisDiagnostic(DiagnosticSeverity.Error , "JY2003" , $"분석할 수 없습니다: {e.Message}" , new TextRange(new(0 , 0) , new(0 , 0))));
        }
    }

    static bool SamePath(string a , string b) => string.Equals(a , b , OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // Jyuno 오류 위치의 범위: 그 자리의 토큰 (점이면 뒤의 이름까지, 없으면 줄 끝까지)
    TextRange RangeAt(SourcePos position)
    {
        if (Tokens.At(position) is SyntaxToken token)
        {
            if (token.Kind is TokenKind.Dot or TokenKind.QuestionDot or TokenKind.ColonColon or TokenKind.Colon && Tokens.Next(token) is { Kind: TokenKind.Identifier } name)
                return new TextRange(token.Range.Start , name.Range.End);
            return token.Range;
        }
        var start = Text.Position(Text.Offset(position));
        int line_end = Text.LineEnd(start.Line);
        var end = Text.Position(line_end);
        // 줄 끝에서 난 오류는 앞 토큰을 가리킴
        if (start >= end && Tokens.Before(start) is SyntaxToken before && before.Range.End.Line == start.Line)
            return before.Range;
        return new TextRange(start , end < start ? start : end);
    }

    TextRange StatementRange(Stmt statement)
    {
        var start = Tokens.At(statement.Pos);
        if (start is null)
            return RangeAt(statement.Pos);
        var end = start;
        for (var t = Tokens.Next(start) ; t is not null && t.Range.Start.Line == start.Range.Start.Line && t.Kind is not TokenKind.NewLine ; t = Tokens.Next(t))
            end = t;
        return new TextRange(start.Range.Start , end.Range.End);
    }

    // ---------- 위치로 찾기 ----------

    /// <summary>위치의 이름 (커서가 이름 끝에 있어도 찾음)</summary>
    public Occurrence? OccurrenceAt(TextPosition position)
    {
        Occurrence? found = null;
        foreach (var occurrence in Occurrences)
        {
            if (occurrence.Range.Start > position)
                break;
            if (occurrence.Range.Touches(position))
                found = occurrence;
        }
        return found;
    }

    /// <summary>위치를 감싸는 가장 안쪽의 영역 (타입 본문, 함수, 람다, for/catch 블록)</summary>
    public ScopeInfo? ScopeAt(TextPosition position) => binder.ScopeAt(position);

    /// <summary>위치를 감싸는 네임스페이스 (최상위는 빈 문자열)</summary>
    public string NamespaceAt(TextPosition position)
    {
        string found = "";
        foreach (var (range, ns) in namespace_ranges)
            if (range.Start < position && position <= range.End && ns.Length >= found.Length)
                found = ns;
        return found;
    }

    /// <summary>위치에서 이름이 가리키는 것 (이름을 찾는 순서대로)</summary>
    public Occurrence? Resolve(string name , TextPosition position)
    {
        var target = binder.Lookup(name , ScopeAt(position) , NamespaceAt(position) , false);
        if (target is null)
            return null;
        return new Occurrence(name , new TextRange(position , position)) { Symbol = target.Value.Symbol , Library = target.Value.Library , Namespace = target.Value.Namespace };
    }

    /// <summary>점으로 이은 이름(<c>Jyuno.String</c>, <c>Game.Items</c>)이 네임스페이스라면 그 네임스페이스</summary>
    public NamespaceRef? ResolveNamespace(IReadOnlyList<string> parts , TextPosition position , bool global = false)
    {
        if (parts.Count is 0)
            return null;
        var first = global ? binder.InNamespace("" , parts[0]) : binder.Lookup(parts[0] , ScopeAt(position) , NamespaceAt(position) , false);
        var ns = first?.Namespace;
        for (int i = 1 ; i < parts.Count && ns is not null ; i++)
            ns = binder.InNamespace(ns.FullName , parts[i])?.Namespace;
        return ns;
    }

    /// <summary>점으로 이은 이름의 값이 가리키는 스크립트 기호 (멤버 자동 완성의 타입 짐작)</summary>
    public ScriptSymbol? ResolveSymbol(string name , TextPosition position) => Resolve(name , position)?.Symbol;

    /// <summary>네임스페이스 안의 이름들</summary>
    public IEnumerable<Occurrence> NamespaceMembers(string ns)
        => binder.NamespaceMembers(ns).Select(m => new Occurrence(m.Name , default) { Symbol = m.Target.Symbol , Library = m.Target.Library , Namespace = m.Target.Namespace });

    /// <summary>위치에서 이름만 써서 부를 수 있는 것 (지역 변수, 네임스페이스, 전역 이름, 전역 네임스페이스, using)</summary>
    public IReadOnlyList<Occurrence> VisibleNames(TextPosition position)
    {
        List<Occurrence> names = new();
        HashSet<string> seen = new(StringComparer.Ordinal);
        void add(string name , ScriptSymbol? symbol , LibraryMember? library , NamespaceRef? ns)
        {
            if (seen.Add(name))
                names.Add(new Occurrence(name , default) { Symbol = symbol , Library = library , Namespace = ns });
        }
        for (var scope = ScopeAt(position) ; scope is not null ; scope = scope.Parent)
        {
            foreach (var (name, symbol) in scope.Names)
            {
                // 지역 변수는 선언한 줄부터 (함수 전체에서 쓸 수 있지만 보통 그 뒤에서 씀)
                if (symbol.Kind is ScriptSymbolKind.Local && symbol.NameRange is TextRange declared && declared.Start > position)
                    continue;
                add(name , symbol , null , null);
            }
        }
        for (string ns = NamespaceAt(position) ; ns.Length > 0 ; ns = ns.Contains('.') ? ns[..ns.LastIndexOf('.')] : "")
            foreach (var member in NamespaceMembers(ns))
                add(member.Name , member.Symbol , member.Library , member.Namespace);
        foreach (var (name, symbol) in binder.Globals)
            add(name , symbol , null , null);
        foreach (var member in NamespaceMembers(""))
            add(member.Name , member.Symbol , member.Library , member.Namespace);
        foreach (string u in Usings)
            foreach (var member in NamespaceMembers(u))
                add(member.Name , member.Symbol , member.Library , member.Namespace);
        return names;
    }

    /// <summary>기호가 이 문서에서 쓰인 곳 (선언 포함). 메서드와 프로퍼티는 다시 정의한 것과 인터페이스의 것도 (<see cref="ScriptSymbol.Family"/>)</summary>
    public IReadOnlyList<Occurrence> References(ScriptSymbol symbol) => Occurrences.Where(o => o.Symbol is not null && symbol.Family.Contains(o.Symbol)).ToList();

    /// <summary>이름과 같은 것을 가리키는 곳들 (참조 찾기, 강조, 이름 바꾸기)</summary>
    public IReadOnlyList<Occurrence> ReferencesTo(Occurrence occurrence)
    {
        if (occurrence.Symbol is ScriptSymbol symbol)
            return References(symbol);
        if (occurrence.Library is LibraryMember member)
            return Occurrences.Where(o => o.Library == member).ToList();
        if (occurrence.Namespace is NamespaceRef ns)
            return Occurrences.Where(o => o.Namespace?.FullName == ns.FullName).ToList();
        return new[] { occurrence };
    }

    /// <summary>이름을 바꿀 수 있는 기호 (이 문서가 선언한 것만). 바꿀 수 없으면 null과 그 까닭</summary>
    public ScriptSymbol? RenameTarget(Occurrence? occurrence , out string? error)
    {
        var symbol = occurrence?.Symbol ?? occurrence?.Namespace?.Script;
        error = occurrence is { SymbolCandidates.Count: > 0 }
            ? $"값의 타입을 알 수 없어서 어느 '{occurrence.Name}'인지 정할 수 없습니다. 멤버를 선언한 곳에서 바꾸세요."
            : "이 문서에서 선언한 이름만 바꿀 수 있습니다.";
        if (symbol is null || symbol.IsNameless || IsElsewhere(symbol) || occurrence!.Namespace is { Library: not null })
            return null;
        if (symbol.Family.FirstOrDefault(IsElsewhere) is ScriptSymbol other)
        {
            error = $"'{System.IO.Path.GetFileName(other.File)}'이(가) 선언한 '{other.FullName}'과(와) 이름이 같아야 해서 바꿀 수 없습니다.";
            return null;
        }
        error = null;
        return symbol;
    }

    bool IsElsewhere(ScriptSymbol symbol) => symbol.IsImported && symbol.File != Path;

    /// <summary>이름을 바꿀 곳들. 컴파일되던 문서면 바꾼 뒤에도 컴파일되고 같은 것을 가리키는지 확인합니다 (문서는 바꾸지 않음).</summary>
    public RenameResult Rename(Occurrence occurrence , string name) => Renamer.Rename(this , occurrence , name);

    /// <summary>이 문서와 import한 파일이 선언한 class, struct, interface</summary>
    public IEnumerable<ScriptSymbol> ScriptTypes => binder.AllTypes;

    TypeGuess? Guess(Expr expr , TextPosition position) => binder.GuessType(expr , ScopeAt(position) , NamespaceAt(position));

    /// <summary>값의 멤버 앞에 있는 값의 대략적인 타입 (<c>s.</c>의 s)</summary>
    public Type? GuessType(Expr expr) => Guess(expr , SourceText.Position(expr.Pos))?.Net;

    /// <summary>값의 타입이 스크립트의 class, struct, interface면 그 타입 (모르면 null)</summary>
    public ScriptSymbol? GuessScriptType(Expr expr) => Guess(expr , SourceText.Position(expr.Pos))?.ScriptType;

    /// <summary>
    /// 점 바로 앞에서 끝나는 값의 대략적인 타입 (<c>this.</c>, <c>p.Next.</c>, <c>xs[0].</c>, <c>(Foo 1).</c>). 쓰는 중이라 문법 트리에 없어도 됩니다.
    /// </summary>
    /// <param name="dot">점의 위치</param>
    /// <returns>스크립트의 타입이면 Script, .NET 타입이면 Net. 모르면 둘 다 null</returns>
    public (Type? Net, ScriptSymbol? Script) GuessTypeBefore(TextPosition dot)
    {
        if (ReceiverBefore(dot) is not (int start, int end))
            return default;
        string code = Text.Text[start..end];
        // 'base'만은 식이 아니라서 부모 타입을 바로 봄
        if (code is "base")
            return Guess(new BaseExpr() , dot) is { } parent ? (parent.Net, parent.ScriptType) : default;
        var unit = Parser.Parse(code , Path , new List<Diagnostic>() , Catalog.ScriptTypeNames);
        return unit.Statements is [ExprStmt only] && Guess(only.Expr , dot) is { } guess ? (guess.Net, guess.ScriptType) : default;
    }

    // 점 앞의 값의 원문: 이름, 괄호, 인덱스, 문자열을 점으로 이은 것
    (int Start, int End)? ReceiverBefore(TextPosition dot)
    {
        var token = Tokens.Before(dot);
        if (token is null)
            return null;
        int end = token.End;
        while (true)
        {
            if (token.Kind is TokenKind.RParen or TokenKind.RBracket)
            {
                var close = token.Kind;
                var open = close is TokenKind.RParen ? TokenKind.LParen : TokenKind.LBracket;
                int depth = 0;
                for ( ; token is not null ; token = Tokens.Previous(token))
                    if (token.Kind == close)
                        depth++;
                    else if (token.Kind == open && --depth is 0)
                        break;
                if (token is null)
                    return null;
                // xs[0]: 대괄호 앞에 붙은 값까지
                if (open is TokenKind.LBracket && !token.Token.SpaceBefore && Tokens.Previous(token) is { Kind: TokenKind.Identifier or TokenKind.RBracket or TokenKind.RParen or TokenKind.Keyword } target)
                {
                    token = target;
                    continue;
                }
            }
            else if (token.Kind is not (TokenKind.Identifier or TokenKind.String or TokenKind.Char) && !token.IsKeyword("this") && !token.IsKeyword("base"))
                return null;
            if (Tokens.Previous(token) is { Kind: TokenKind.Dot or TokenKind.QuestionDot } link && link.Range.Start.Line == token.Range.Start.Line && !link.Token.SpaceBefore && Tokens.Previous(link) is SyntaxToken before)
            {
                token = before;
                continue;
            }
            return (token.Start, end);
        }
    }

    /// <summary>기호를 가리키는 이름 (설명에 씀, 위치는 없음)</summary>
    public Occurrence ReferenceTo(ScriptSymbol symbol) => new(symbol.Name , default) { Symbol = symbol };

    /// <summary>위치에서 값의 멤버로 쓸 수 있는 멤버 (private은 그 타입 안에서만)</summary>
    public IEnumerable<ScriptSymbol> MembersOf(ScriptSymbol type , TextPosition position)
    {
        ScriptSymbol? inside = null;
        for (var scope = ScopeAt(position) ; scope is not null && inside is null ; scope = scope.Parent)
            inside = scope.Owner is { IsType: true } owner ? owner : scope.Owner?.ContainingType;
        return type.AllMembers.Where(m => !m.IsPrivate || m.ContainingType == inside);
    }

    /// <summary>중괄호 블록과 switch의 케이스 목록의 범위 (접기)</summary>
    public IEnumerable<TextRange> Blocks()
    {
        Stack<SyntaxToken> open = new();
        foreach (var token in Tokens.All)
        {
            if (token.Kind is TokenKind.LBrace or TokenKind.LBracket)
                open.Push(token);
            else if (token.Kind is TokenKind.RBracket && open.Count > 0 && open.Peek().Kind is TokenKind.LBracket)
            {
                var start = open.Pop();
                if (start.Token.SwitchCases)
                    yield return new TextRange(start.Range.Start , token.Range.End);
            }
            else if (token.Kind is TokenKind.RBrace)
            {
                // 닫지 않은 대괄호는 건너뜀
                while (open.Count > 0 && open.Peek().Kind is not TokenKind.LBrace)
                    open.Pop();
                if (open.Count > 0)
                    yield return new TextRange(open.Pop().Range.Start , token.Range.End);
            }
        }
    }
}
