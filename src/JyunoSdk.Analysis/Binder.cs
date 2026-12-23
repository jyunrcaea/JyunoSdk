using Jyuno;
using Jyuno.Syntax;

namespace JyunoSdk.Analysis;

/// <summary>
/// 문법 트리에서 이름을 찾아 선언과 쓰인 곳을 잇습니다 (정의로 이동, 참조, 이름 바꾸기, 자동 완성).
/// 규칙은 Jyuno 2.0 언어 문서의 "변수 영역"과 "이름을 찾는 순서"를 따릅니다. 타입 검사와 오류는 Jyuno 컴파일러가 합니다.
/// </summary>
sealed class Binder
{
    readonly SourceText text;
    readonly SyntaxTokens tokens;
    readonly LibraryCatalog catalog;
    readonly AnalyzerOptions options;
    readonly string? file;
    // import한 파일을 읽는 중 (기호에 그 파일의 경로를 적음)
    readonly string? imported;
    readonly HashSet<string> loading;

    public readonly List<ScriptSymbol> Symbols = new();
    public readonly List<Occurrence> Occurrences = new();
    public readonly List<ScopeInfo> Scopes = new();
    public readonly List<(TextRange Range, string Namespace)> NamespaceRanges = new();
    public readonly List<string> Usings = new();
    /// <summary>import한 파일 (전체 경로, 읽지 못했으면 null 내용)</summary>
    public readonly List<(ImportStmt Statement, string Path, bool Found)> Imports = new();

    // 스크립트가 선언한 네임스페이스와 enum (전체 이름 → 기호)과 그 안의 함수, 상수, enum의 멤버 (최상위는 "")
    readonly Dictionary<string , ScriptSymbol> namespaces = new(StringComparer.Ordinal);
    readonly Dictionary<string , Dictionary<string , ScriptSymbol>> members = new(StringComparer.Ordinal) { [""] = new(StringComparer.Ordinal) };
    // 파일의 전역 변수와 최상위 상수
    readonly Dictionary<string , ScriptSymbol> globals = new(StringComparer.Ordinal);
    readonly Dictionary<FuncDecl , ScriptSymbol> functions = new();
    readonly Dictionary<VarDeclStmt , ScriptSymbol> declarations = new();
    readonly Dictionary<EnumDecl , ScriptSymbol> enums = new();

    public Binder(SourceText text , SyntaxTokens tokens , LibraryCatalog catalog , AnalyzerOptions options , string? file , HashSet<string>? loading = null)
    {
        imported = loading is null ? null : file;
        this.text = text;
        this.tokens = tokens;
        this.catalog = catalog;
        this.options = options;
        this.file = file;
        this.loading = loading ?? new(StringComparer.Ordinal);
        if (file is not null)
            this.loading.Add(file);
    }

    public IReadOnlyDictionary<string , ScriptSymbol> Globals => globals;
    public IReadOnlyDictionary<string , ScriptSymbol> ScriptNamespaces => namespaces;
    public IReadOnlyDictionary<string , ScriptSymbol> MembersOf(string ns) => members.TryGetValue(ns , out var m) ? m : new Dictionary<string , ScriptSymbol>();

    public void Bind(CompilationUnit unit)
    {
        Declare(unit);
        var top = new ScopeInfo(null , new TextRange(new(0 , 0) , text.Position(text.Length)) , null , false) { IsBody = true };
        Scopes.Add(top);
        ResolveStatements(unit.Statements , top , "" , topLevel: true);
        foreach (var occurrence in Occurrences)
            occurrence.Symbol?.Occurrences.Add(occurrence);
    }

    // ---------- 1. 선언 (함수, 네임스페이스, 상수, 전역 변수, import) ----------

    public void Declare(CompilationUnit unit)
    {
        List<(NameExpr Name, AssignStmt Statement)> assigned = new();
        DeclareStatements(unit.Statements , "" , assigned , true , new HashSet<string>());
        // 전역 변수: 최상위에서 처음 대입한 이름 중 함수, 네임스페이스, 라이브러리 이름이 아닌 것
        foreach (var (name, statement) in assigned)
        {
            if (globals.ContainsKey(name.Name) || LookupNamespaces(name.Name) is not null)
                continue;
            var symbol = Add(new ScriptSymbol(name.Name , ScriptSymbolKind.Global) {
                NameRange = NameRange(name) , File = imported , GuessedType = GuessType(statement.Value) ,
            });
            globals[name.Name] = symbol;
        }
    }

    void DeclareStatements(IReadOnlyList<Stmt> statements , string ns , List<(NameExpr, AssignStmt)> assigned , bool code , HashSet<string> blockNames)
    {
        foreach (var statement in statements)
            DeclareStatement(statement , ns , assigned , code , blockNames);
    }

    void DeclareStatement(Stmt statement , string ns , List<(NameExpr, AssignStmt)> assigned , bool code , HashSet<string> blockNames)
    {
        switch (statement)
        {
            case FuncDecl decl:
            {
                var symbol = Add(new ScriptSymbol(decl.Name , ScriptSymbolKind.Function) {
                    Namespace = ns , NameRange = FunctionNameRange(decl) , File = imported , Function = decl ,
                    DeclaredType = decl.ReturnType , Auto = decl.ReturnType is null , Constexpr = decl.Constexpr ,
                    GuessedType = TypeOf(decl.ReturnType) ,
                });
                functions[decl] = symbol;
                members[ns].TryAdd(decl.Name , symbol);
                break;
            }
            case NamespaceDecl decl:
            {
                string full = ns;
                for (int i = 0 ; i < decl.Name.Count ; i++)
                {
                    string parent = full;
                    full = full.Length is 0 ? decl.Name[i] : full + "." + decl.Name[i];
                    if (!namespaces.ContainsKey(full))
                    {
                        var symbol = Add(new ScriptSymbol(decl.Name[i] , ScriptSymbolKind.Namespace) {
                            Namespace = parent , NameRange = NamespacePartRanges(decl.Pos).ElementAtOrDefault(i).Range , File = imported ,
                        });
                        namespaces[full] = symbol;
                        members.TryAdd(full , new(StringComparer.Ordinal));
                    }
                }
                DeclareStatements(decl.Body.Statements , full , assigned , false , blockNames);
                break;
            }
            case EnumDecl decl:
                DeclareEnum(decl , ns);
                break;
            // 문장으로 쓴 switch: 케이스의 본문에서 처음 대입한 이름도 if처럼 바깥의 변수
            case ExprStmt { Expr: SwitchExpr s } when code:
                foreach (var body in s.Cases)
                    if (body.Body is not null)
                        DeclareStatement(body.Body , ns , assigned , code , blockNames);
                break;
            case VarDeclStmt decl when decl.Const || code:
            {
                var symbol = Add(new ScriptSymbol(decl.Name , decl.Const ? ScriptSymbolKind.Constant : ScriptSymbolKind.Global) {
                    Namespace = decl.Const ? ns : "" , NameRange = DeclarationNameRange(decl) , File = imported ,
                    DeclaredType = decl.Type , Auto = decl.Auto , Constexpr = decl.Constexpr , GuessedType = TypeOf(decl.Type) ?? GuessType(decl.Init) ,
                    ValueText = decl.Const && decl.Init is not null ? ValueSource(decl.Pos) : null ,
                });
                declarations[decl] = symbol;
                if (ns.Length > 0)
                    members[ns].TryAdd(decl.Name , symbol);
                else
                    globals.TryAdd(decl.Name , symbol);
                break;
            }
            case AssignStmt { Target: NameExpr { Global: false } name , Op: null } assign when code && !blockNames.Contains(name.Name):
                assigned.Add((name, assign));
                break;
            case IfStmt s when code:
                DeclareStatements(s.Then.Statements , ns , assigned , code , blockNames);
                if (s.Else is not null)
                    DeclareStatement(s.Else , ns , assigned , code , blockNames);
                break;
            case BlockStmt s when code:
                DeclareStatements(s.Statements , ns , assigned , code , blockNames);
                break;
            case WhileStmt s when code:
                DeclareStatements(s.Body.Statements , ns , assigned , code , blockNames);
                break;
            case RepeatStmt s when code:
                DeclareStatements(s.Body.Statements , ns , assigned , code , blockNames);
                break;
            case TtlStmt s when code:
                DeclareStatements(s.Body.Statements , ns , assigned , code , blockNames);
                break;
            case YieldStmt s when code:
                DeclareStatements(s.Body.Statements , ns , assigned , code , blockNames);
                break;
            case LockStmt s when code:
                DeclareStatements(s.Body.Statements , ns , assigned , code , blockNames);
                break;
            case ForStmt s when code:
                DeclareStatements(s.Body.Statements , ns , assigned , code , new HashSet<string>(blockNames) { s.Variable });
                break;
            case TryStmt s when code:
                DeclareStatements(s.Body.Statements , ns , assigned , code , blockNames);
                if (s.Catch is not null)
                    DeclareStatements(s.Catch.Statements , ns , assigned , code , s.CatchVariable is null ? blockNames : new HashSet<string>(blockNames) { s.CatchVariable });
                if (s.Finally is not null)
                    DeclareStatements(s.Finally.Statements , ns , assigned , code , blockNames);
                break;
            case UsingStmt s:
                Usings.Add(string.Join("." , s.Name));
                break;
            case ImportStmt s:
                LoadImport(s);
                break;
        }
    }

    // enum은 멤버가 모두 상수인 네임스페이스처럼 찾음
    void DeclareEnum(EnumDecl decl , string ns)
    {
        string full = ns.Length is 0 ? decl.Name : ns + "." + decl.Name;
        // 같은 이름이 이미 있으면 컴파일 오류 (앞의 것을 씀)
        if (namespaces.ContainsKey(full))
            return;
        var keyword = tokens.At(decl.Pos);
        var name = keyword is null ? null : tokens.Next(keyword);
        var close = EnumClose(decl);
        var symbol = Add(new ScriptSymbol(decl.Name , ScriptSymbolKind.Enum) {
            Namespace = ns , NameRange = name?.Kind is TokenKind.Identifier ? name.Range : null , File = imported , DeclaredType = decl.Base ,
            BodyRange = keyword is not null && close is not null ? new TextRange(keyword.Range.Start , close.Range.End) : null ,
        });
        namespaces[full] = symbol;
        members.TryAdd(full , new(StringComparer.Ordinal));
        enums[decl] = symbol;
        List<ScriptSymbol> list = new();
        // 값을 적지 않은 멤버: 앞의 값(정수 상수일 때만 앎) + 1
        long? next = 0;
        Type? type = TypeOf(decl.Base);
        foreach (var member in decl.Members)
        {
            var (range, value) = EnumMemberParts(member);
            if (member.Value is null)
                value = next?.ToString();
            var added = Add(new ScriptSymbol(member.Name , ScriptSymbolKind.EnumMember) {
                Namespace = full , NameRange = range , File = imported , DeclaredType = member.Type , ValueText = value ,
                GuessedType = type ?? TypeOf(member.Type) ?? (member.Value is null ? list.LastOrDefault()?.GuessedType ?? typeof(long) : GuessType(member.Value)) ,
            });
            members[full].TryAdd(member.Name , added);
            list.Add(added);
            next = value is not null && long.TryParse(value , out long number) && number < long.MaxValue ? number + 1 : null;
        }
        symbol.EnumMembers = list;
    }

    // 경로가 문자열 상수인 import: 그 파일의 함수, 네임스페이스, 전역 변수를 가져옴 (다른 파일의 선언만 읽음)
    void LoadImport(ImportStmt statement)
    {
        if (statement.Path is not LiteralExpr { Kind: LiteralKind.String } literal)
            return;
        string? path = ResolveImportPath(literal.Text);
        if (path is null)
            return;
        string? source = loading.Contains(path) ? null : options.ReadFile(path);
        Imports.Add((statement, path, source is not null));
        if (source is null || loading.Count > 32)
            return;
        var imported_text = new SourceText(source);
        var imported_tokens = SyntaxTokens.Scan(imported_text);
        var unit = Parser.Parse(source , path , new List<Diagnostic>() , catalog.ScriptTypeNames);
        var binder = new Binder(imported_text , imported_tokens , catalog , options , path , loading);
        binder.Declare(unit);
        foreach (var (name, symbol) in binder.namespaces)
            namespaces.TryAdd(name , symbol);
        foreach (var (ns, list) in binder.members)
        {
            members.TryAdd(ns , new(StringComparer.Ordinal));
            foreach (var (name, symbol) in list)
                members[ns].TryAdd(name , symbol);
        }
        foreach (var (name, symbol) in binder.globals)
            globals.TryAdd(name , symbol);
    }

    public string? ResolveImportPath(string written)
    {
        try
        {
            string? directory = file is not null ? Path.GetDirectoryName(file) : options.ImportBase ?? Environment.CurrentDirectory;
            return Path.GetFullPath(Path.Combine(directory ?? "" , written));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    ScriptSymbol Add(ScriptSymbol symbol)
    {
        if (symbol.Kind is not (ScriptSymbolKind.Parameter or ScriptSymbolKind.ForVariable or ScriptSymbolKind.CatchVariable) && symbol.NameRange is TextRange range)
            symbol.Documentation = DocumentationBefore(range.Start.Line);
        Symbols.Add(symbol);
        return symbol;
    }

    // 줄 번호 → 그 줄에 홀로 있는 문서 주석 (/// 뒤의 글)
    Dictionary<int , string>? doc_lines;

    /// <summary>선언 바로 위 줄들에 이어 붙은 <c>///</c> 주석 (없으면 null)</summary>
    string? DocumentationBefore(int line)
    {
        if (doc_lines is null)
        {
            doc_lines = new();
            foreach (var comment in tokens.Comments)
            {
                if (comment.Block || comment.Range.Start.Line != comment.Range.End.Line)
                    continue;
                string body = text.Text[comment.Start..comment.End];
                if (!body.StartsWith("///" , StringComparison.Ordinal) || body.StartsWith("////" , StringComparison.Ordinal))
                    continue;
                int line_start = text.LineStart(comment.Range.Start.Line);
                if (!string.IsNullOrWhiteSpace(text.Text[line_start..comment.Start]))
                    continue;
                body = body[3..];
                if (body.StartsWith(' '))
                    body = body[1..];
                doc_lines[comment.Range.Start.Line] = body.TrimEnd();
            }
        }
        if (doc_lines.Count is 0)
            return null;
        int first = line;
        while (doc_lines.ContainsKey(first - 1))
            first--;
        if (first == line)
            return null;
        return string.Join("\n" , Enumerable.Range(first , line - first).Select(l => doc_lines[l])).Trim('\n');
    }

    // ---------- 2. 이름 찾기 ----------

    /// <summary>이름이 가리키는 것</summary>
    public readonly record struct Target(ScriptSymbol? Symbol , LibraryMember? Library , NamespaceRef? Namespace)
    {
        public bool Found => Symbol is not null || Library is not null || Namespace is not null;
    }

    /// <summary>이름을 찾는 순서: 지역 변수 → 지금 네임스페이스 → 바깥 네임스페이스 → 파일의 전역 이름 → 전역 네임스페이스 → using</summary>
    public Target? Lookup(string name , ScopeInfo? scope , string ns , bool global)
    {
        if (!global)
        {
            for (var s = scope ; s is not null ; s = s.Parent)
                if (s.Names.TryGetValue(name , out var local))
                    return new Target(local , null , null);
            for (string n = ns ; n.Length > 0 ; n = ParentOf(n))
                if (InNamespace(n , name) is Target inner)
                    return inner;
            if (globals.TryGetValue(name , out var g))
                return new Target(g , null , null);
        }
        return LookupNamespaces(name);
    }

    // 전역 네임스페이스, 그 다음 using (두 using에 같은 이름이 있으면 컴파일러가 오류를 내지만, 여기서는 앞의 것)
    Target? LookupNamespaces(string name)
    {
        if (InNamespace("" , name) is Target root)
            return root;
        foreach (string u in Usings)
            if (InNamespace(u , name) is Target t)
                return t;
        return null;
    }

    /// <summary>네임스페이스 안의 이름 (스크립트의 함수, 상수, 안쪽 네임스페이스와 라이브러리의 것)</summary>
    public Target? InNamespace(string ns , string name)
    {
        if (members.TryGetValue(ns , out var list) && list.TryGetValue(name , out var symbol))
            return new Target(symbol , null , null);
        var library = catalog.FindNamespace(ns);
        if (library?.Members.TryGetValue(name , out var member) == true)
            return new Target(null , member , null);
        string full = ns.Length is 0 ? name : ns + "." + name;
        var script_ns = namespaces.GetValueOrDefault(full);
        var library_ns = library?.Namespaces.GetValueOrDefault(name);
        if (script_ns is not null || library_ns is not null)
            return new Target(null , null , new NamespaceRef(full , script_ns , library_ns));
        return null;
    }

    static string ParentOf(string ns) => ns.LastIndexOf('.') is int dot and >= 0 ? ns[..dot] : "";

    /// <summary>네임스페이스의 이름들 (자동 완성)</summary>
    public IEnumerable<(string Name, Target Target)> NamespaceMembers(string ns)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        if (members.TryGetValue(ns , out var list))
            foreach (var (name, symbol) in list)
                if (seen.Add(name))
                    yield return (name, new Target(symbol , null , null));
        string prefix = ns.Length is 0 ? "" : ns + ".";
        foreach (var (full, symbol) in namespaces)
        {
            if (!full.StartsWith(prefix , StringComparison.Ordinal) || full.Length == prefix.Length || full.IndexOf('.' , prefix.Length) >= 0)
                continue;
            string name = full[prefix.Length..];
            if (seen.Add(name))
                yield return (name, new Target(null , null , new NamespaceRef(full , symbol , catalog.FindNamespace(full))));
        }
        if (catalog.FindNamespace(ns) is LibraryNamespace library)
        {
            foreach (var (name, member) in library.Members)
                if (seen.Add(name))
                    yield return (name, new Target(null , member , null));
            foreach (var (name, inner) in library.Namespaces)
                if (seen.Add(name))
                    yield return (name, new Target(null , null , new NamespaceRef(inner.FullName , namespaces.GetValueOrDefault(inner.FullName) , inner)));
        }
    }

    // ---------- 3. 쓰인 곳 ----------

    void ResolveStatements(IReadOnlyList<Stmt> statements , ScopeInfo scope , string ns , bool topLevel)
    {
        foreach (var statement in statements)
            ResolveStatement(statement , scope , ns , topLevel);
    }

    void ResolveBlock(BlockStmt? block , ScopeInfo scope , string ns , bool topLevel)
    {
        if (block is not null)
            ResolveStatements(block.Statements , scope , ns , topLevel);
    }

    void ResolveStatement(Stmt statement , ScopeInfo scope , string ns , bool topLevel)
    {
        switch (statement)
        {
            case FuncDecl decl:
            {
                if (!functions.TryGetValue(decl , out var function))
                    break;
                Record(function.Name , function.NameRange , new Target(function , null , null) , declaration: true);
                ResolveType(decl.ReturnType , scope , ns);
                var body = NewScope(scope , decl.Body , function , lambda: false , body: true);
                DeclareParameters(decl.Params , body , ns , function , lambda: false);
                CollectLocals(decl.Body.Statements , body , ns , new HashSet<string>());
                ResolveBlock(decl.Body , body , ns , false);
                break;
            }
            case NamespaceDecl decl:
            {
                string full = ns;
                foreach (var (part, range) in NamespacePartRanges(decl.Pos).Take(decl.Name.Count))
                {
                    full = full.Length is 0 ? part : full + "." + part;
                    if (namespaces.TryGetValue(full , out var symbol))
                        Record(part , range , new Target(null , null , new NamespaceRef(full , symbol , catalog.FindNamespace(full))) , declaration: true);
                }
                NamespaceRanges.Add((BlockRange(decl.Body), full));
                ResolveBlock(decl.Body , scope , full , topLevel);
                break;
            }
            case EnumDecl decl:
            {
                if (!enums.TryGetValue(decl , out var symbol))
                    break;
                Record(symbol.Name , symbol.NameRange , new Target(null , null , new NamespaceRef(symbol.FullName , symbol , null)) , declaration: true);
                if (symbol.BodyRange is TextRange body)
                    NamespaceRanges.Add((body, symbol.FullName));
                ResolveType(decl.Base , scope , ns);
                foreach (var (member, declared) in decl.Members.Zip(symbol.EnumMembers))
                {
                    ResolveType(member.Type , scope , ns);
                    // 값에서는 같은 enum의 멤버를 이름만으로 씀
                    if (member.Value is not null)
                        Resolve(member.Value , scope , symbol.FullName);
                    Record(declared.Name , declared.NameRange , new Target(declared , null , null) , declaration: true);
                }
                break;
            }
            case UsingStmt s:
            {
                string full = "";
                foreach (var (part, range) in NamespacePartRanges(s.Pos).Take(s.Name.Count))
                {
                    var target = full.Length is 0 ? InNamespace("" , part) : InNamespace(full , part);
                    full = full.Length is 0 ? part : full + "." + part;
                    Record(part , range , target);
                }
                break;
            }
            case ImportStmt s:
                Resolve(s.Path , scope , ns);
                break;
            case VarDeclStmt decl:
            {
                ResolveType(decl.Type , scope , ns);
                if (decl.Init is not null)
                    Resolve(decl.Init , scope , ns);
                ScriptSymbol? symbol = declarations.GetValueOrDefault(decl);
                if (symbol is null)
                {
                    var body = BodyOf(scope);
                    if (body.Names.TryGetValue(decl.Name , out var local) && local.NameRange == DeclarationNameRange(decl))
                        symbol = local;
                    else
                        symbol = Lookup(decl.Name , scope , ns , false)?.Symbol;
                }
                if (symbol is not null)
                    Record(decl.Name , DeclarationNameRange(decl) , new Target(symbol , null , null) , declaration: true , write: decl.Init is not null);
                break;
            }
            case AssignStmt s:
                Resolve(s.Value , scope , ns);
                Resolve(s.Target , scope , ns , write: true);
                break;
            case ExprStmt s:
                Resolve(s.Expr , scope , ns);
                break;
            case IfStmt s:
                Resolve(s.Condition , scope , ns);
                ResolveBlock(s.Then , scope , ns , topLevel);
                if (s.Else is not null)
                    ResolveStatement(s.Else , scope , ns , topLevel);
                break;
            case BlockStmt s:
                ResolveStatements(s.Statements , scope , ns , topLevel);
                break;
            case WhileStmt s:
                Resolve(s.Condition , scope , ns);
                ResolveBlock(s.Body , scope , ns , topLevel);
                break;
            case RepeatStmt s:
                Resolve(s.Count , scope , ns);
                ResolveBlock(s.Body , scope , ns , topLevel);
                break;
            case TtlStmt s:
                Resolve(s.Seconds , scope , ns);
                ResolveBlock(s.Body , scope , ns , topLevel);
                break;
            case YieldStmt s:
                ResolveBlock(s.Body , scope , ns , topLevel);
                break;
            case LockStmt s:
                if (s.Target is not null)
                    Resolve(s.Target , scope , ns);
                ResolveBlock(s.Body , scope , ns , topLevel);
                break;
            case ForStmt s:
            {
                Resolve(s.Source , scope , ns);
                var block = NewScope(scope , s.Body , scope.Owner , scope.IsLambda , body: false);
                var range = ForVariableRange(s);
                var variable = Add(new ScriptSymbol(s.Variable , ScriptSymbolKind.ForVariable) {
                    NameRange = range , File = imported , Owner = scope.Owner , InLambda = scope.IsLambda , GuessedType = ElementType(GuessType(s.Source)) ,
                });
                block.Names[s.Variable] = variable;
                Record(s.Variable , range , new Target(variable , null , null) , declaration: true , write: true);
                ResolveBlock(s.Body , block , ns , topLevel);
                break;
            }
            case TryStmt s:
            {
                ResolveBlock(s.Body , scope , ns , topLevel);
                if (s.Catch is not null)
                {
                    var block = NewScope(scope , s.Catch , scope.Owner , scope.IsLambda , body: false);
                    if (s.CatchVariable is not null)
                    {
                        var range = CatchVariableRange(s);
                        var variable = Add(new ScriptSymbol(s.CatchVariable , ScriptSymbolKind.CatchVariable) {
                            NameRange = range , File = imported , Owner = scope.Owner , InLambda = scope.IsLambda , GuessedType = typeof(JyunoError) ,
                        });
                        block.Names[s.CatchVariable] = variable;
                        Record(s.CatchVariable , range , new Target(variable , null , null) , declaration: true , write: true);
                    }
                    ResolveBlock(s.Catch , block , ns , topLevel);
                }
                ResolveBlock(s.Finally , scope , ns , topLevel);
                break;
            }
            case ReturnStmt s:
                if (s.Value is not null)
                    Resolve(s.Value , scope , ns);
                break;
            case ThrowStmt s:
                if (s.Value is not null)
                    Resolve(s.Value , scope , ns);
                break;
        }
    }

    ScopeInfo NewScope(ScopeInfo parent , BlockStmt block , ScriptSymbol? owner , bool lambda , bool body)
    {
        var scope = new ScopeInfo(parent , BlockRange(block) , owner , lambda) { IsBody = body };
        Scopes.Add(scope);
        return scope;
    }

    static ScopeInfo BodyOf(ScopeInfo scope)
    {
        var s = scope;
        while (!s.IsBody && s.Parent is not null)
            s = s.Parent;
        return s;
    }

    void DeclareParameters(IReadOnlyList<Param> parameters , ScopeInfo body , string ns , ScriptSymbol? owner , bool lambda)
    {
        for (int i = 0 ; i < parameters.Count ; i++)
        {
            var p = parameters[i];
            var range = ParameterRange(p);
            ResolveType(p.Type , body , ns);
            var symbol = Add(new ScriptSymbol(p.Name , ScriptSymbolKind.Parameter) {
                NameRange = range , File = imported , DeclaredType = p.Type , Constexpr = p.Constexpr , Owner = owner , InLambda = lambda , ParameterIndex = i , GuessedType = TypeOf(p.Type) ,
            });
            body.Names.TryAdd(p.Name , symbol);
            Record(p.Name , range , new Target(symbol , null , null) , declaration: true);
        }
    }

    // 함수(또는 람다) 안에서 처음 대입한 이름과 타입을 적은 선언은 그 본문 전체의 지역 변수
    void CollectLocals(IReadOnlyList<Stmt> statements , ScopeInfo body , string ns , HashSet<string> blockNames)
    {
        foreach (var statement in statements)
        {
            switch (statement)
            {
                case VarDeclStmt decl:
                    if (!body.Names.ContainsKey(decl.Name))
                    {
                        var local = Add(new ScriptSymbol(decl.Name , decl.Const ? ScriptSymbolKind.Constant : ScriptSymbolKind.Local) {
                            NameRange = DeclarationNameRange(decl) , File = imported , DeclaredType = decl.Type , Auto = decl.Auto , Constexpr = decl.Constexpr ,
                            Owner = body.Owner , InLambda = body.IsLambda , GuessedType = TypeOf(decl.Type) ?? GuessType(decl.Init) ,
                            ValueText = decl.Const && decl.Init is not null ? ValueSource(decl.Pos) : null ,
                        });
                        body.Names[decl.Name] = local;
                    }
                    break;
                case AssignStmt { Target: NameExpr { Global: false } name , Op: null } assign:
                    if (!blockNames.Contains(name.Name) && !body.Names.ContainsKey(name.Name) && Lookup(name.Name , body , ns , false) is null)
                    {
                        body.Names[name.Name] = Add(new ScriptSymbol(name.Name , ScriptSymbolKind.Local) {
                            NameRange = NameRange(name) , File = imported , Owner = body.Owner , InLambda = body.IsLambda , GuessedType = GuessType(assign.Value) ,
                        });
                    }
                    break;
                case ExprStmt { Expr: SwitchExpr s }:
                    CollectLocals(s.Cases.Where(k => k.Body is not null).Select(k => k.Body!).ToList() , body , ns , blockNames);
                    break;
                case IfStmt s:
                    CollectLocals(s.Then.Statements , body , ns , blockNames);
                    if (s.Else is not null)
                        CollectLocals(new[] { s.Else } , body , ns , blockNames);
                    break;
                case BlockStmt s:
                    CollectLocals(s.Statements , body , ns , blockNames);
                    break;
                case WhileStmt s:
                    CollectLocals(s.Body.Statements , body , ns , blockNames);
                    break;
                case RepeatStmt s:
                    CollectLocals(s.Body.Statements , body , ns , blockNames);
                    break;
                case TtlStmt s:
                    CollectLocals(s.Body.Statements , body , ns , blockNames);
                    break;
                case YieldStmt s:
                    CollectLocals(s.Body.Statements , body , ns , blockNames);
                    break;
                case LockStmt s:
                    CollectLocals(s.Body.Statements , body , ns , blockNames);
                    break;
                case ForStmt s:
                    CollectLocals(s.Body.Statements , body , ns , new HashSet<string>(blockNames) { s.Variable });
                    break;
                case TryStmt s:
                    CollectLocals(s.Body.Statements , body , ns , blockNames);
                    if (s.Catch is not null)
                        CollectLocals(s.Catch.Statements , body , ns , s.CatchVariable is null ? blockNames : new HashSet<string>(blockNames) { s.CatchVariable });
                    if (s.Finally is not null)
                        CollectLocals(s.Finally.Statements , body , ns , blockNames);
                    break;
            }
        }
    }

    Target? Resolve(Expr expr , ScopeInfo scope , string ns , bool write = false)
    {
        switch (expr)
        {
            case NameExpr name:
            {
                var target = Lookup(name.Name , scope , ns , name.Global);
                var range = NameRange(name);
                bool declaration = target?.Symbol?.NameRange is TextRange declared && declared == range && !target.Value.Symbol.IsImported;
                Record(name.Name , range , target , declaration: declaration , write: write);
                return target;
            }
            case MemberExpr member:
            {
                var owner = Resolve(member.Target , scope , ns);
                var range = MemberNameRange(member);
                if (owner?.Namespace is NamespaceRef space)
                {
                    var target = InNamespace(space.FullName , member.Name);
                    Record(member.Name , range , target , write: write);
                    return target;
                }
                var type = GuessType(member.Target);
                if (range is TextRange r)
                {
                    Occurrences.Add(new Occurrence(member.Name , r) {
                        IsValueMember = true , IsWrite = write ,
                        Candidates = catalog.ExtensionFunctions(type).Where(f => f.Name == member.Name).ToList() ,
                    });
                }
                return null;
            }
            case IndexExpr index:
                Resolve(index.Target , scope , ns);
                foreach (var item in index.Items)
                    Resolve(item , scope , ns);
                return null;
            case CallExpr call:
                var callee = Resolve(call.Callee , scope , ns);
                foreach (var arg in call.Args)
                    Resolve(arg , scope , ns);
                return callee is { Namespace: null } ? callee : null;
            case FuncRefExpr reference:
                Resolve(reference.Target , scope , ns);
                return null;
            case UnaryExpr unary:
                Resolve(unary.Operand , scope , ns);
                return null;
            case BinaryExpr binary:
                Resolve(binary.Left , scope , ns);
                Resolve(binary.Right , scope , ns);
                return null;
            case ConditionalExpr conditional:
                Resolve(conditional.Condition , scope , ns);
                Resolve(conditional.WhenTrue , scope , ns);
                Resolve(conditional.WhenFalse , scope , ns);
                return null;
            case CastExpr cast:
                ResolveType(cast.Type , scope , ns);
                Resolve(cast.Operand , scope , ns);
                return null;
            case AsExpr cast:
                Resolve(cast.Operand , scope , ns);
                ResolveType(cast.Type , scope , ns);
                return null;
            case ListExpr list:
                foreach (var item in list.Items)
                    Resolve(item , scope , ns);
                return null;
            case DictExpr dictionary:
                foreach (var (key, value) in dictionary.Keys.Zip(dictionary.Values))
                {
                    Resolve(key , scope , ns);
                    Resolve(value , scope , ns);
                }
                return null;
            case ArrayCreationExpr array:
                ResolveType(array.Element , scope , ns);
                foreach (var item in array.Items)
                    Resolve(item , scope , ns);
                return null;
            case SpreadExpr spread:
                Resolve(spread.Operand , scope , ns);
                return null;
            case RangeExpr range:
                if (range.Start is not null)
                    Resolve(range.Start , scope , ns);
                if (range.End is not null)
                    Resolve(range.End , scope , ns);
                return null;
            case FromEndExpr from_end:
                Resolve(from_end.Operand , scope , ns);
                return null;
            case SwitchExpr s:
                Resolve(s.Value , scope , ns);
                foreach (var item in s.Cases)
                {
                    if (item.Constant is not null)
                        Resolve(item.Constant , scope , ns);
                    if (item.Body is not null)
                        ResolveStatement(item.Body , scope , ns , false);
                }
                return null;
            case LambdaExpr lambda:
            {
                var body = NewScope(scope , lambda.Body , scope.Owner , lambda: true , body: true);
                DeclareParameters(lambda.Params , body , ns , scope.Owner , lambda: true);
                CollectLocals(lambda.Body.Statements , body , ns , new HashSet<string>());
                ResolveBlock(lambda.Body , body , ns , false);
                return null;
            }
            default:
                return null;
        }
    }

    // 타입 표기에 쓴 enum의 이름 (Num x, Game.Op[] ops, List<Num>). 다른 타입은 기록하지 않음
    void ResolveType(TypeSyntax? type , ScopeInfo scope , string ns)
    {
        if (type is null)
            return;
        foreach (var argument in type.Args)
            ResolveType(argument , scope , ns);
        if (Keywords.IsTypeName(type.Name) || tokens.At(type.Pos) is not SyntaxToken token)
            return;
        List<(string Name, TextRange Range, Target? Target)> parts = new();
        Target? found = null;
        foreach (string name in type.Name.Split('.'))
        {
            if (parts.Count > 0)
            {
                if (tokens.Next(token) is not { Kind: TokenKind.Dot } dot || tokens.Next(dot) is not SyntaxToken next)
                    return;
                token = next;
            }
            if (token.Kind is not TokenKind.Identifier || token.Token.Text != name)
                return;
            found = parts.Count is 0 ? Lookup(name , null , ns , false) : InNamespace(found!.Value.Namespace!.FullName , name);
            if (found?.Namespace is null)
                return;
            parts.Add((name, token.Range, found));
        }
        if (found?.Namespace is not { IsEnum: true })
            return;
        foreach (var (name, range, target) in parts)
            Record(name , range , target);
    }

    void Record(string name , TextRange? range , Target? target , bool declaration = false , bool write = false)
    {
        if (range is not TextRange r)
            return;
        Occurrences.Add(new Occurrence(name , r) {
            Symbol = target?.Symbol ,
            Library = target?.Library ,
            Namespace = target?.Namespace ,
            IsDeclaration = declaration ,
            IsWrite = write || declaration && target?.Symbol?.Kind is ScriptSymbolKind.Parameter or ScriptSymbolKind.ForVariable or ScriptSymbolKind.CatchVariable ,
        });
    }

    // ---------- 타입 짐작 (멤버 자동 완성용) ----------

    public Type? GuessType(Expr? expr) => expr switch {
        LiteralExpr { Kind: LiteralKind.String } => typeof(string),
        LiteralExpr { Kind: LiteralKind.Char } => typeof(char),
        LiteralExpr { Kind: LiteralKind.Bool } => typeof(bool),
        LiteralExpr { Kind: LiteralKind.Integer } => typeof(long),
        LiteralExpr { Kind: LiteralKind.Real } => typeof(double),
        // 2.0-preview.5부터 [1, 2]는 배열 (List<long> xs = [1, 2]처럼 타입을 적으면 리스트)
        ListExpr => typeof(Array),
        LambdaExpr => typeof(Delegate),
        CastExpr cast => TypeOf(cast.Type),
        BinaryExpr { Op: BinaryOp.Add } add when GuessType(add.Left) == typeof(string) || GuessType(add.Right) == typeof(string) => typeof(string),
        BinaryExpr { Op: BinaryOp.Lt or BinaryOp.Gt or BinaryOp.Le or BinaryOp.Ge or BinaryOp.Eq or BinaryOp.Ne or BinaryOp.AndAlso or BinaryOp.OrElse } => typeof(bool),
        CallExpr call => CallType(call.Callee),
        NameExpr or MemberExpr => CallType(expr),
        // 케이스의 값이 모두 같은 타입일 때만
        SwitchExpr s => s.Cases.Select(k => k.Body).OfType<ExprStmt>().Select(e => GuessType(e.Expr)).Distinct().ToList() is [Type only] ? only : null,
        _ => null
    };

    Type? CallType(Expr callee)
    {
        switch (callee)
        {
            case NameExpr name:
            {
                // 아직 이름 찾기 전일 수 있으므로 지역 변수는 보지 않음
                var target = Lookup(name.Name , null , "" , name.Global);
                return TargetType(target);
            }
            case MemberExpr member:
            {
                if (NamespaceOf(member.Target) is string ns)
                    return TargetType(InNamespace(ns , member.Name));
                var functions = catalog.ExtensionFunctions(GuessType(member.Target)).Where(f => f.Name == member.Name).ToList();
                var returns = functions.SelectMany(f => f.Overloads).Select(o => o.Method?.ReturnType).Select(Normalize).Distinct().ToList();
                if (returns.Count == 1)
                    return returns[0];
                if (functions.Count == 0 && LibraryCatalog.ValueMembers(GuessType(member.Target)).FirstOrDefault(m => m.Name == member.Name) is { Name: not null } value)
                    return value.Type switch { "int" => typeof(int) , "string" => typeof(string) , "bool" => typeof(bool) , _ => null };
                return null;
            }
            default:
                return null;
        }
    }

    // 점으로 이은 이름이 네임스페이스라면 그 전체 이름
    string? NamespaceOf(Expr expr)
    {
        switch (expr)
        {
            case NameExpr name:
                return Lookup(name.Name , null , "" , name.Global)?.Namespace?.FullName;
            case MemberExpr member when NamespaceOf(member.Target) is string ns:
                return InNamespace(ns , member.Name)?.Namespace?.FullName;
            default:
                return null;
        }
    }

    static Type? TargetType(Target? target)
    {
        if (target?.Symbol is ScriptSymbol symbol)
            return symbol.GuessedType;
        if (target?.Library is LibraryMember member)
        {
            var returns = member.Overloads.Select(o => o.Method?.ReturnType).Select(Normalize).Distinct().ToList();
            return returns.Count == 1 ? returns[0] : null;
        }
        return null;
    }

    static Type? Normalize(Type? type)
    {
        if (type is null || type == typeof(void) || type.IsGenericParameter)
            return null;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            return typeof(List<>);
        if (type.IsArray)
            return typeof(Array);
        return type;
    }

    static Type? ElementType(Type? collection) => collection == typeof(string) ? typeof(char) : null;

    public static Type? TypeOf(TypeSyntax? type)
    {
        if (type is null)
            return null;
        if (type.ArrayRank > 0)
            return typeof(Array);
        Type? core = type.Name switch {
            "List" => typeof(List<>),
            "Func" or "Action" => typeof(Delegate),
            "Error" => typeof(JyunoError),
            "Thread" => typeof(Jyuno.Execution.JyunoThread),
            _ => Keywords.TypeNames.GetValueOrDefault(type.Name) ?? Keywords.LibraryTypes.GetValueOrDefault(type.Name)
        };
        if (core is { IsValueType: true } && type.Nullable)
            return typeof(Nullable<>).MakeGenericType(core);
        return core;
    }

    // ---------- 이름의 범위 ----------

    /// <summary>선언의 값 원문 (<c>const int x = 값</c>)</summary>
    string? ValueSource(SourcePos declaration) => AssignOf(declaration) is SyntaxToken assign && tokens.Next(assign) is SyntaxToken start ? Source(start) : null;

    // 식의 원문: 시작 토큰부터 그 줄의 끝(주석 앞)이나 식이 끝나는 쉼표, 닫는 괄호, '='(enum의 '4 = Four') 앞까지
    string Source(SyntaxToken start)
    {
        int end = start.Start;
        int depth = 0;
        for (var t = start ; t is not null && t.Range.Start.Line == start.Range.Start.Line && t.Kind is not TokenKind.NewLine ; t = tokens.Next(t))
        {
            if (t.Kind is TokenKind.LBrace or TokenKind.LParen or TokenKind.LBracket)
                depth++;
            else if (depth == 0 && t.Kind is TokenKind.Comma or TokenKind.Assign or TokenKind.RBrace or TokenKind.RParen or TokenKind.RBracket)
                break;
            else if (t.Kind is TokenKind.RBrace or TokenKind.RParen or TokenKind.RBracket)
                depth--;
            end = t.End;
        }
        // 괄호가 다음 줄에 이어짐
        return text.Text[start.Start..end] + (depth > 0 ? " ..." : "");
    }

    // 선언의 '=' (괄호 안의 것은 빼고)
    SyntaxToken? AssignOf(SourcePos declaration)
    {
        int depth = 0;
        for (var t = tokens.At(declaration) ; t is not null ; t = tokens.Next(t))
        {
            if (t.Kind is TokenKind.LBrace or TokenKind.LParen or TokenKind.LBracket)
                depth++;
            else if (t.Kind is TokenKind.RBrace or TokenKind.RParen or TokenKind.RBracket && --depth < 0)
                return null;
            else if (t.Kind is TokenKind.Assign && depth == 0)
                return t;
        }
        return null;
    }

    TextRange? NameRange(NameExpr name)
    {
        var token = tokens.At(name.Pos);
        if (token?.Kind is TokenKind.ColonColon)
            token = tokens.Next(token);
        return token?.Kind is TokenKind.Identifier && token.Token.Text == name.Name ? token.Range : null;
    }

    TextRange? MemberNameRange(MemberExpr member)
    {
        var token = tokens.At(member.Pos);
        if (token?.Kind is TokenKind.Dot or TokenKind.QuestionDot)
            token = tokens.Next(token);
        return token?.Kind is TokenKind.Identifier && token.Token.Text == member.Name ? token.Range : null;
    }

    // 시작 토큰부터 이름이 같고 뒤가 맞는 식별자를 찾음
    TextRange? FindName(SourcePos from , string name , Func<SyntaxToken? , bool> followedBy , int limit = 64)
    {
        var token = tokens.At(from);
        for (int i = 0 ; token is not null && i < limit ; i++ , token = tokens.Next(token))
        {
            if (token.Kind is TokenKind.Identifier && token.Token.Text == name && followedBy(tokens.Next(token)))
                return token.Range;
            if (token.Kind is TokenKind.LBrace or TokenKind.NewLine && i > 0)
                break;
        }
        return null;
    }

    TextRange? FunctionNameRange(FuncDecl decl) => FindName(decl.Pos , decl.Name , next => next?.Kind is TokenKind.Comma or TokenKind.LBrace or TokenKind.Less || next is null);

    TextRange? ParameterRange(Param p) => FindName(p.Pos , p.Name , next => next?.Kind is TokenKind.Comma or TokenKind.LBrace or TokenKind.Arrow || next is null);

    TextRange? DeclarationNameRange(VarDeclStmt decl) => FindName(decl.Pos , decl.Name , next => next is null || next.Kind is TokenKind.Assign or TokenKind.NewLine or TokenKind.RBrace || next.Range.Start.Line > text.Position(text.Offset(decl.Pos)).Line);

    // enum의 멤버의 이름과 값: 'One = 1', 'const int One = 1', 값이 먼저인 '4 = One', 값이 없는 'One'
    (TextRange? Name, string? Value) EnumMemberParts(EnumMember member)
    {
        var name = tokens.At(member.Pos);
        string? value = null;
        if (member.Value is not null && AssignOf(member.Pos) is SyntaxToken assign)
        {
            var before = tokens.Previous(assign);
            bool name_first = before?.Kind is TokenKind.Identifier && before.Token.Text == member.Name && tokens.Previous(before)?.Kind is not TokenKind.Dot;
            var start = name_first ? tokens.Next(assign) : name;
            name = name_first ? before : tokens.Next(assign);
            value = start is null ? null : Source(start);
        }
        return (name?.Kind is TokenKind.Identifier && name.Token.Text == member.Name ? name.Range : null, value);
    }

    // enum 본문의 닫는 중괄호
    SyntaxToken? EnumClose(EnumDecl decl)
    {
        int depth = 0;
        for (var t = tokens.At(decl.Pos) ; t is not null ; t = tokens.Next(t))
        {
            if (t.Kind is TokenKind.LBrace)
                depth++;
            else if (t.Kind is TokenKind.RBrace && --depth <= 0)
                return depth == 0 ? t : null;
        }
        return null;
    }

    TextRange? ForVariableRange(ForStmt s)
    {
        var token = tokens.At(s.Pos);
        var name = token is null ? null : tokens.Next(token);
        return name?.Kind is TokenKind.Identifier && name.Token.Text == s.Variable ? name.Range : null;
    }

    TextRange? CatchVariableRange(TryStmt s)
    {
        var close = tokens.At(s.Body.End);
        var keyword = close is null ? null : tokens.Next(close);
        var name = keyword?.IsKeyword("catch") == true ? tokens.Next(keyword) : null;
        return name?.Kind is TokenKind.Identifier && name.Token.Text == s.CatchVariable ? name.Range : null;
    }

    // namespace A.B / using A.B 의 이름들
    List<(string Name, TextRange Range)> NamespacePartRanges(SourcePos keyword)
    {
        List<(string, TextRange)> parts = new();
        var token = tokens.At(keyword);
        token = token is null ? null : tokens.Next(token);
        while (token?.Kind is TokenKind.Identifier)
        {
            parts.Add((token.Token.Text, token.Range));
            var dot = tokens.Next(token);
            if (dot?.Kind is not TokenKind.Dot)
                break;
            token = tokens.Next(dot);
        }
        return parts;
    }

    TextRange BlockRange(BlockStmt block)
    {
        var open = tokens.At(block.Pos);
        var close = tokens.At(block.End);
        var start = open?.Range.Start ?? SourceText.Position(block.Pos);
        var end = close?.Range.End ?? SourceText.Position(block.End);
        return new TextRange(start , end < start ? start : end);
    }
}
