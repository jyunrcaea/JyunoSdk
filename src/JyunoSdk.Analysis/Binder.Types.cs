using Jyuno;
using Jyuno.Syntax;

namespace JyunoSdk.Analysis;

// class, struct, interface: 멤버를 모으고 상속을 이음. 규칙은 언어 문서의 "클래스, 구조체, 인터페이스"
sealed partial class Binder
{
    readonly Dictionary<TypeDecl , ScriptSymbol> types = new();
    readonly Dictionary<PropertyDecl , ScriptSymbol> properties = new();
    readonly HashSet<ScriptSymbol> completed = new();
    // 부모와 멤버를 정하는 중인 타입 (상속이 자기 자신으로 돌아오는지)
    readonly HashSet<ScriptSymbol> completing = new();
    // 타입 본문의 영역: 메서드에서 보이는 멤버, 연산자 오버로드에서 보이는 타입 매개변수, 생성자
    readonly Dictionary<ScriptSymbol , ScopeInfo> type_scopes = new();
    readonly Dictionary<ScriptSymbol , ScopeInfo> operator_scopes = new();

    void DeclareType(TypeDecl decl , string ns)
    {
        var keyword = tokens.At(decl.Pos);
        var name = keyword is null ? null : tokens.Next(keyword);
        var symbol = Add(new ScriptSymbol(decl.Name , decl.Kind switch {
            TypeDeclKind.Class => ScriptSymbolKind.Class,
            TypeDeclKind.Struct => ScriptSymbolKind.Struct,
            _ => ScriptSymbolKind.Interface
        }) {
            Namespace = ns , NameRange = name?.Kind is TokenKind.Identifier ? name.Range : null , File = imported , TypeDeclaration = decl ,
            BodyRange = keyword is null ? null : new TextRange(keyword.Range.Start , BlockRange(decl.Body).End) ,
            Source = this , DeclaringScope = top , DeclaringNamespace = ns ,
        });
        symbol.TypeParameters = DeclareTypeParameters(decl.TypeParams , symbol);
        types[decl] = symbol;
        // 같은 이름이 이미 있으면 컴파일 오류 (앞의 것을 씀)
        members[ns].TryAdd(decl.Name , symbol);
    }

    List<ScriptSymbol> DeclareTypeParameters(IReadOnlyList<TypeParamDecl> parameters , ScriptSymbol owner)
        => parameters.Select(p => Add(new ScriptSymbol(p.Name , ScriptSymbolKind.TypeParameter) {
            NameRange = TypeParameterRange(p) , File = imported , Owner = owner , Source = this ,
            ConstraintText = (p.Struct ? "struct " : "") + (p.Class ? "class " : "") + string.Concat(p.Constraints.Select(c => c + " ")) ,
        })).ToList();

    /// <summary>파일의 선언을 모두 모은 뒤: 타입마다 부모, 인터페이스, 멤버를 정함</summary>
    void CompleteTypes()
    {
        foreach (var type in types.Values)
            CompleteType(type);
        foreach (var type in types.Values)
            LinkFamilies(type);
    }

    void CompleteType(ScriptSymbol type)
    {
        // import한 타입은 그 파일의 분석기가 이미 정함
        if (type.Source != this || !completed.Add(type))
            return;
        completing.Add(type);
        var decl = type.TypeDeclaration!;
        string ns = type.DeclaringNamespace;
        var implements = type.Kind is ScriptSymbolKind.Interface ? decl.Bases : decl.Body.Statements.OfType<ImplementsStmt>();
        List<ScriptSymbol> interfaces = new();
        foreach (var written in implements.SelectMany(i => i.Types))
        {
            if (FindType(written.Name , null , ns) is { Kind: ScriptSymbolKind.Interface } found && !interfaces.Contains(found))
            {
                CompleteType(found);
                if (!completing.Contains(found))
                    interfaces.Add(found);
            }
        }
        type.Interfaces = interfaces;
        // 부모는 생성자의 첫 문장
        var first = decl.Body.Statements.FirstOrDefault(s => s is not (FuncDecl or ImplementsStmt or PropertyDecl)) as BaseStmt;
        if (first is not null && FindType(QualifiedName(first.Type) , null , ns) is ScriptSymbol parent && parent.Kind == type.Kind)
        {
            CompleteType(parent);
            if (!completing.Contains(parent))
                type.BaseType = parent;
        }
        var range = BlockRange(decl.Body);
        var scope = new ScopeInfo(top , range , type , false) { Type = type };
        var operators = new ScopeInfo(top , range , type , false);
        Scopes.Add(scope);
        Scopes.Add(operators);
        type_scopes[type] = scope;
        operator_scopes[type] = operators;

        foreach (var inherited in type.Kind is ScriptSymbolKind.Interface ? type.Interfaces : type.BaseType is null ? Array.Empty<ScriptSymbol>() : new[] { type.BaseType })
            foreach (var (name, member) in inherited.MemberMap)
                type.MemberMap.TryAdd(name , member);
        List<ScriptSymbol> own = new();
        ScriptSymbol add(ScriptSymbol member)
        {
            member.ContainingType = type;
            member.Source = this;
            member.DeclaringScope ??= scope;
            member.DeclaringNamespace = ns;
            own.Add(Add(member));
            if (!member.IsNameless)
                type.MemberMap[member.Name] = member;
            return member;
        }
        foreach (var signature in decl.Signatures)
            add(new ScriptSymbol(signature.Name , signature.Property ? ScriptSymbolKind.Property : ScriptSymbolKind.Method) {
                Namespace = type.FullName , NameRange = SignatureNameRange(signature) , File = imported , Signature = signature , DeclaredType = signature.ReturnType ,
                GuessSource = () => TypeOf(signature.ReturnType , scope , ns) ,
            });
        foreach (var property in decl.Body.Statements.OfType<PropertyDecl>())
            properties[property] = add(new ScriptSymbol(property.Name , ScriptSymbolKind.Property) {
                Namespace = type.FullName , NameRange = PropertyNameRange(property) , BodyRange = PropertyRange(property) , File = imported ,
                PropertyDeclaration = property , DeclaredType = property.Type , IsPrivate = property.Private ,
                GuessSource = () => TypeOf(property.Type , scope , ns) ,
            });
        CollectFields(decl.Body.Statements , type , decl.Params.Select(p => p.Name).ToHashSet() , new HashSet<string>() , add);
        foreach (var method in decl.Body.Statements.OfType<FuncDecl>())
        {
            var symbol = FunctionSymbol(method , ScriptSymbolKind.Method , type.FullName);
            symbol.IsPrivate = method.Private;
            symbol.DeclaringScope = method.Operator is null ? scope : operators;
            add(symbol);
        }
        type.Members = own.OrderBy(m => m.NameRange?.Start ?? default).ToList();

        foreach (var parameter in type.TypeParameters)
        {
            scope.Names[parameter.Name] = parameter;
            operators.Names[parameter.Name] = parameter;
        }
        foreach (var (name, member) in type.MemberMap)
            scope.Names[name] = member;
        completing.Remove(type);
    }

    // 생성자 본문에서 선언하거나 처음 대입한 이름 (매개변수, for와 catch의 변수, 이미 있는 필드와 프로퍼티 빼고)
    void CollectFields(IReadOnlyList<Stmt> statements , ScriptSymbol type , HashSet<string> parameters , HashSet<string> hidden , Func<ScriptSymbol , ScriptSymbol> add)
    {
        bool exists(string name) => type.FindMember(name) is { Kind: ScriptSymbolKind.Field or ScriptSymbolKind.Property } || parameters.Contains(name);
        string ns = type.DeclaringNamespace;
        foreach (var statement in statements)
        {
            switch (statement)
            {
                case VarDeclStmt { Const: false } decl when !exists(decl.Name):
                    declarations[decl] = add(new ScriptSymbol(decl.Name , ScriptSymbolKind.Field) {
                        Namespace = type.FullName , NameRange = DeclarationNameRange(decl) , File = imported , DeclaredType = decl.Type , Auto = decl.Auto , IsPrivate = decl.Private ,
                        GuessSource = () => ValueTypeAt(decl.Type , decl.Init , decl.Pos , ns) ,
                    });
                    break;
                case AssignStmt { Target: NameExpr { Global: false } name , Op: null } assign when !exists(name.Name) && !hidden.Contains(name.Name):
                    add(new ScriptSymbol(name.Name , ScriptSymbolKind.Field) {
                        Namespace = type.FullName , NameRange = NameRange(name) , File = imported , IsPrivate = assign.Private ,
                        GuessSource = () => ValueTypeAt(null , assign.Value , name.Pos , ns) ,
                    });
                    break;
                default:
                    foreach (var (inner, variable) in InnerStatements(statement))
                        CollectFields(inner , type , parameters , variable is null ? hidden : new HashSet<string>(hidden) { variable } , add);
                    break;
            }
        }
    }

    /// <summary>문장 안의 블록들과 그 블록에서만 보이는 변수 (for와 catch의 변수). 함수와 람다의 본문은 뺌</summary>
    static IEnumerable<(IReadOnlyList<Stmt> Statements, string? Variable)> InnerStatements(Stmt statement)
    {
        switch (statement)
        {
            case BlockStmt s:
                yield return (s.Statements, null);
                break;
            case IfStmt s:
                yield return (s.Then.Statements, null);
                if (s.Else is not null)
                    yield return (new[] { s.Else }, null);
                break;
            case WhileStmt s:
                yield return (s.Body.Statements, null);
                break;
            case RepeatStmt s:
                yield return (s.Body.Statements, null);
                break;
            case TtlStmt s:
                yield return (s.Body.Statements, null);
                break;
            case YieldStmt s:
                yield return (s.Body.Statements, null);
                break;
            case LockStmt s:
                yield return (s.Body.Statements, null);
                break;
            case ForStmt s:
                yield return (s.Body.Statements, s.Variable);
                break;
            case TryStmt s:
                yield return (s.Body.Statements, null);
                if (s.Catch is not null)
                    yield return (s.Catch.Statements, s.CatchVariable);
                if (s.Finally is not null)
                    yield return (s.Finally.Statements, null);
                break;
            case ExprStmt { Expr: SwitchExpr s }:
                yield return (s.Cases.Where(k => k.Body is not null).Select(k => k.Body!).ToList(), null);
                break;
        }
    }

    // 다시 정의한 메서드와 부모의 것, 구현한 메서드와 인터페이스의 것을 이음 (이름을 함께 바꿔야 함)
    static void LinkFamilies(ScriptSymbol type)
    {
        static bool same(ScriptSymbol a , ScriptSymbol b) => a.Kind == b.Kind && !a.IsPrivate && !b.IsPrivate && a.Kind is ScriptSymbolKind.Method or ScriptSymbolKind.Property;
        foreach (var member in type.Members)
            if (!member.IsNameless && type.BaseType?.FindMember(member.Name) is ScriptSymbol inherited && same(member , inherited))
                ScriptSymbol.MergeFamily(inherited , member);
        foreach (var ancestor in type.Ancestors())
            if (ancestor.Kind is ScriptSymbolKind.Interface)
                foreach (var required in ancestor.Members)
                    if (type.FindMember(required.Name) is ScriptSymbol implementation && same(required , implementation))
                        ScriptSymbol.MergeFamily(required , implementation);
    }

    // ---------- 타입 이름 ----------

    /// <summary>타입을 적는 자리의 이름이 가리키는 것 (타입 매개변수 → 네임스페이스 안에서 밖으로 → 전역 → using. 변수와 멤버는 보지 않음)</summary>
    Target? LookupTypeName(string name , ScopeInfo? scope , string ns)
    {
        for (var s = scope ; s is not null ; s = s.Parent)
            if (s.Names.TryGetValue(name , out var local) && local.Kind is ScriptSymbolKind.TypeParameter)
                return new Target(local , null , null);
        for (string n = ns ; n.Length > 0 ; n = ParentOf(n))
            if (InNamespace(n , name) is Target inner)
                return inner;
        return LookupNamespaces(name);
    }

    Target? LookupQualified(string? name , ScopeInfo? scope , string ns)
    {
        if (name is null)
            return null;
        Target? found = null;
        bool first = true;
        foreach (string part in name.Split('.'))
        {
            found = first ? LookupTypeName(part , scope , ns) : found?.Namespace is NamespaceRef space ? InNamespace(space.FullName , part) : null;
            first = false;
        }
        return found;
    }

    ScriptSymbol? FindType(string? name , ScopeInfo? scope , string ns) => LookupQualified(name , scope , ns)?.Symbol is { IsType: true } type ? type : null;

    // 점으로 이은 이름 (Geo.Vec). 다른 식이면 null
    static string? QualifiedName(Expr expr) => expr switch {
        NameExpr name => name.Name,
        MemberExpr member when QualifiedName(member.Target) is string target => target + "." + member.Name,
        _ => null
    };

    // ---------- 영역 ----------

    // 함수, 메서드, 람다, 생성자, get/set, for/catch 블록의 영역 (한번 만들고, 그 안의 매개변수와 지역 변수도 이때 만듦)
    readonly Dictionary<object , ScopeInfo> scopes_of = new(ReferenceEqualityComparer.Instance);

    ScopeInfo FunctionScope(ScriptSymbol function)
    {
        var decl = function.Function!;
        if (scopes_of.TryGetValue(decl , out var known))
            return known;
        var scope = scopes_of[decl] = NewScope(function.DeclaringScope ?? top , decl.Body , function , lambda: false , body: true);
        foreach (var parameter in function.TypeParameters)
            scope.Names[parameter.Name] = parameter;
        DeclareParameters(decl.Params , scope , function.DeclaringNamespace , function , lambda: false , null);
        CollectLocals(decl.Body.Statements , scope , function.DeclaringNamespace , new HashSet<string>());
        return scope;
    }

    ScopeInfo ConstructorScope(ScriptSymbol type)
    {
        var decl = type.TypeDeclaration!;
        if (scopes_of.TryGetValue(decl , out var known))
            return known;
        var scope = scopes_of[decl] = NewScope(type_scopes[type] , decl.Body , type , lambda: false , body: true);
        DeclareParameters(decl.Params , scope , type.DeclaringNamespace , type , lambda: false , null);
        CollectLocals(decl.Body.Statements , scope , type.DeclaringNamespace , new HashSet<string>());
        return scope;
    }

    ScopeInfo AccessorScope(ScriptSymbol property , AccessorDecl accessor , bool setter)
    {
        if (scopes_of.TryGetValue(accessor , out var known))
            return known;
        var scope = scopes_of[accessor] = NewScope(property.DeclaringScope ?? top , accessor.Body , property , lambda: false , body: true);
        // set의 마지막 매개변수는 넣을 값 (타입을 적지 않으면 프로퍼티의 타입)
        DeclareParameters(accessor.Params , scope , property.DeclaringNamespace , property , lambda: false ,
            i => setter && i == accessor.Params.Count - 1 ? property.Guess : null);
        CollectLocals(accessor.Body.Statements , scope , property.DeclaringNamespace , new HashSet<string>());
        return scope;
    }

    ScopeInfo LambdaScope(LambdaExpr lambda , ScopeInfo parent , string ns)
    {
        if (scopes_of.TryGetValue(lambda , out var known))
            return known;
        var scope = scopes_of[lambda] = NewScope(parent , lambda.Body , parent.Owner , lambda: true , body: true);
        DeclareParameters(lambda.Params , scope , ns , parent.Owner , lambda: true , i => {
            var expected = lambda_targets.GetValueOrDefault(lambda)?.Invoke();
            int count = expected?.Net == typeof(Delegate) ? expected.Args.Count - (expected.Action ? 0 : 1) : 0;
            return i < count ? expected!.Args[i] : null;
        });
        CollectLocals(lambda.Body.Statements , scope , ns , new HashSet<string>());
        return scope;
    }

    /// <summary>위치를 감싸는 가장 안쪽의 영역 (깊이가 같으면 더 좁은 것: 생성자 안의 메서드)</summary>
    public ScopeInfo? ScopeAt(TextPosition position)
    {
        ScopeInfo? found = null;
        int found_depth = -1;
        foreach (var scope in Scopes)
        {
            if (!(scope.Range.Start < position && position <= scope.Range.End || scope.Parent is null))
                continue;
            int depth = 0;
            for (var s = scope.Parent ; s is not null ; s = s.Parent)
                depth++;
            if (depth > found_depth || depth == found_depth && scope.Range.Start > found!.Range.Start)
                (found, found_depth) = (scope, depth);
        }
        return found;
    }

    static ScriptSymbol? TypeAround(ScopeInfo? scope)
    {
        for (var s = scope ; s is not null ; s = s.Parent)
            if (s.Type is not null)
                return s.Type;
        return null;
    }

    // ---------- 쓰인 곳 ----------

    void ResolveTypeDeclaration(TypeDecl decl)
    {
        if (!types.TryGetValue(decl , out var type) || !type_scopes.TryGetValue(type , out var scope))
            return;
        string ns = type.DeclaringNamespace;
        Record(type.Name , type.NameRange , new Target(type , null , null) , declaration: true);
        ResolveTypeParameters(decl.TypeParams , type , scope , ns);
        foreach (var implements in decl.Bases)
            foreach (var written in implements.Types)
                ResolveType(written , scope , ns);
        foreach (var signature in decl.Signatures)
        {
            var member = type.Members.FirstOrDefault(m => m.Signature == signature);
            ResolveType(signature.ReturnType , scope , ns);
            Record(signature.Name , member?.NameRange , member is null ? null : new Target(member , null , null) , declaration: true);
            // 매개변수의 이름은 이 선언에만 있음
            var parameters = new ScopeInfo(scope , scope.Range , member , false);
            DeclareParameters(signature.Params , parameters , ns , member , lambda: false , null);
            RecordParameters(signature.Params , parameters , ns);
        }
        if (type.Kind is ScriptSymbolKind.Interface)
            return;
        var constructor = ConstructorScope(type);
        RecordParameters(decl.Params , constructor , ns);
        ResolveBlock(decl.Body , constructor , ns , false);
    }

    void ResolveTypeParameters(IReadOnlyList<TypeParamDecl> parameters , ScriptSymbol owner , ScopeInfo scope , string ns)
    {
        foreach (var (written, symbol) in parameters.Zip(owner.TypeParameters))
        {
            foreach (var constraint in written.Constraints)
                ResolveType(constraint , scope , ns);
            Record(symbol.Name , symbol.NameRange , new Target(symbol , null , null) , declaration: true);
        }
    }

    void ResolveProperty(PropertyDecl decl)
    {
        if (!properties.TryGetValue(decl , out var property))
            return;
        string ns = property.DeclaringNamespace;
        ResolveType(decl.Type , property.DeclaringScope! , ns);
        if (!decl.Indexer)
            Record(property.Name , property.NameRange , new Target(property , null , null) , declaration: true);
        foreach (var accessor in new[] { decl.Getter , decl.Setter })
        {
            if (accessor is null)
                continue;
            var body = AccessorScope(property , accessor , accessor == decl.Setter);
            RecordParameters(accessor.Params , body , ns);
            ResolveBlock(accessor.Body , body , ns , false);
        }
    }

    // base = Geo.Box<int> v
    void ResolveBase(BaseStmt statement , ScopeInfo scope , string ns)
    {
        void name(Expr expr)
        {
            if (expr is MemberExpr member)
                name(member.Target);
            Record(expr is MemberExpr m ? m.Name : ((NameExpr)expr).Name , expr is MemberExpr m2 ? MemberNameRange(m2) : NameRange((NameExpr)expr) , LookupQualified(QualifiedName(expr) , null , ns));
        }
        if (QualifiedName(statement.Type) is not null)
        {
            name(statement.Type);
            ResolveTypeArguments(statement.Type , scope , ns);
        }
        foreach (var arg in statement.Args)
            Resolve(arg , scope , ns);
        ExpectLambdas(statement.Args , i => ArgumentType(LookupQualified(QualifiedName(statement.Type) , null , ns) , null , TypeArgumentsOf(statement.Type) , statement.Args , i , scope , ns));
    }

    static IReadOnlyList<TypeSyntax> TypeArgumentsOf(Expr expr) => expr switch {
        NameExpr { TypeArgs: { } args } => args,
        MemberExpr { TypeArgs: { } args } => args,
        _ => Array.Empty<TypeSyntax>()
    };

    void ResolveTypeArguments(Expr expr , ScopeInfo scope , string ns)
    {
        foreach (var argument in TypeArgumentsOf(expr))
            ResolveType(argument , scope , ns);
    }

    // 값의 멤버: 다른 이름을 모두 찾은 뒤에 값의 타입을 짐작해서 찾음
    readonly List<(MemberExpr Member, TextRange Range, ScopeInfo Scope, string Namespace, bool Write)> value_members = new();

    void ResolveValueMembers()
    {
        foreach (var (member, range, scope, ns, write) in value_members)
        {
            var (symbol, receiver, known) = FindValueMember(member , scope , ns);
            if (symbol is not null)
            {
                Record(member.Name , range , new Target(symbol , null , null) , write: write);
                continue;
            }
            Occurrences.Add(new Occurrence(member.Name , range) {
                IsValueMember = true , IsWrite = write ,
                Candidates = known && receiver?.Net is null ? Array.Empty<LibraryMember>() : catalog.ExtensionFunctions(receiver?.Net).Where(f => f.Name == member.Name).ToList() ,
                SymbolCandidates = known ? Array.Empty<ScriptSymbol>() : MembersNamed(member.Name , TypeAround(scope)) ,
            });
        }
    }

    /// <summary>
    /// 값의 멤버가 가리키는 스크립트 타입의 멤버. Known은 값의 타입을 안다는 뜻 (그러면 Symbol이 null이어도 다른 타입의 멤버는 아님)
    /// </summary>
    (ScriptSymbol? Symbol, TypeGuess? Receiver, bool Known) FindValueMember(MemberExpr member , ScopeInfo? scope , string ns)
    {
        var receiver = GuessType(member.Target , scope , ns);
        if (receiver?.ScriptType is ScriptSymbol type)
            return (type.FindMember(member.Name), receiver, true);
        if (receiver?.Script is { Kind: ScriptSymbolKind.TypeParameter } parameter)
        {
            // 제약으로 적은 스크립트의 인터페이스
            foreach (var constraint in parameter.Source?.ConstraintsOf(parameter) ?? Array.Empty<ScriptSymbol>())
                if (constraint.FindMember(member.Name) is ScriptSymbol required)
                    return (required, receiver, true);
        }
        else if (receiver?.Net is Type net && net != typeof(object))
            return (null, receiver, true);
        // 타입을 모름: 이 이름의 멤버를 가진 스크립트 타입이 하나뿐이고 (다시 정의한 것은 하나로 봄) 라이브러리에도 없으면 그것
        var named = MembersNamed(member.Name , TypeAround(scope));
        if (named.Count > 0 && named.All(m => m.Family == named[0].Family) && !IsLibraryValueMember(member.Name))
            return (named[0], null, false);
        return (null, null, false);
    }

    HashSet<string>? library_members;
    bool IsLibraryValueMember(string name)
        => (library_members ??= LibraryCatalog.ValueMembers(null).Select(m => m.Name).Concat(catalog.ExtensionFunctions(null).Select(f => f.Name)).ToHashSet()).Contains(name);

    /// <summary>이 문서와 import한 파일이 선언한 모든 타입</summary>
    public IEnumerable<ScriptSymbol> AllTypes => members.Values.SelectMany(m => m.Values).Where(s => s.IsType).Distinct();

    // 이름이 같은 멤버 (조상의 것이 앞, 여기서 쓸 수 없는 private은 뺌)
    ILookup<string , ScriptSymbol>? members_by_name;
    IReadOnlyList<ScriptSymbol> MembersNamed(string name , ScriptSymbol? inside)
    {
        members_by_name ??= AllTypes.SelectMany(t => t.Members).Where(m => !m.IsNameless).ToLookup(m => m.Name);
        return members_by_name[name].Where(m => !m.IsPrivate || m.ContainingType == inside)
            .OrderBy(m => m.ContainingType!.Ancestors().Count).ThenBy(m => m.NameRange?.Start ?? default).ToList();
    }

    IEnumerable<ScriptSymbol> ConstraintsOf(ScriptSymbol parameter)
    {
        var owner = parameter.Owner;
        var written = owner?.TypeDeclaration?.TypeParams ?? owner?.Function?.TypeParams;
        if (owner is null || written is null)
            yield break;
        foreach (var constraint in written.Where(p => p.Name == parameter.Name).SelectMany(p => p.Constraints))
            if (FindType(constraint.Name , null , owner.DeclaringNamespace) is ScriptSymbol type)
                yield return type;
    }

    // ---------- 이름의 범위 ----------

    // 타입 매개변수의 이름: 제약(IOrder<T>) 뒤, 쉼표나 닫는 꺾쇠 앞
    TextRange? TypeParameterRange(TypeParamDecl parameter)
    {
        int depth = 0;
        var token = tokens.At(parameter.Pos);
        for (int i = 0 ; token is not null && i < 64 ; i++ , token = tokens.Next(token))
        {
            if (token.Kind is TokenKind.Less)
                depth++;
            else if (token.Kind is TokenKind.Greater or TokenKind.GreaterGreater)
                depth -= token.Kind is TokenKind.Greater ? 1 : 2;
            else if (depth is 0 && token.Kind is TokenKind.Identifier && token.Token.Text == parameter.Name && tokens.Next(token)?.Kind is TokenKind.Comma or TokenKind.Greater)
                return token.Range;
            if (depth < 0)
                break;
        }
        return null;
    }

    TextRange? SignatureNameRange(MethodSig signature)
    {
        int line = tokens.At(signature.Pos)?.Range.Start.Line ?? 0;
        return FindName(signature.Pos , signature.Name , next => next is null || next.Kind is TokenKind.Comma or TokenKind.LBrace or TokenKind.NewLine or TokenKind.RBrace || next.Range.Start.Line > line);
    }

    // 인덱서는 this[]
    TextRange? PropertyNameRange(PropertyDecl decl)
    {
        if (!decl.Indexer)
            return FindName(decl.Pos , decl.Name , next => next?.Kind is TokenKind.Comma);
        var token = tokens.At(decl.Pos);
        for (int i = 0 ; token is not null && i < 64 ; i++ , token = tokens.Next(token))
            if (token.IsKeyword("this") && tokens.Next(token) is SyntaxToken open && tokens.Next(open) is { Kind: TokenKind.RBracket } close)
                return new TextRange(token.Range.Start , close.Range.End);
        return null;
    }

    TextRange? PropertyRange(PropertyDecl decl)
    {
        if (tokens.At(decl.Pos) is not SyntaxToken start)
            return null;
        var end = new[] { decl.Getter , decl.Setter }.Where(a => a is not null).Select(a => BlockRange(a!.Body).End).DefaultIfEmpty(start.Range.End).Max();
        return new TextRange(start.Range.Start , end);
    }

    // operator+
    TextRange? OperatorNameRange(FuncDecl decl)
    {
        var token = tokens.At(decl.Pos);
        for (int i = 0 ; token is not null && i < 64 ; i++ , token = tokens.Next(token))
            if (token.IsKeyword("operator") && tokens.Next(token) is SyntaxToken symbol)
                return new TextRange(token.Range.Start , symbol.Range.End);
        return null;
    }
}
