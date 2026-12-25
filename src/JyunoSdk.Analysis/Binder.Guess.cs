using System.Reflection;
using Jyuno;
using Jyuno.Syntax;

namespace JyunoSdk.Analysis;

// 값의 타입을 짐작 (값의 멤버와 자동 완성용). 이름을 모두 찾은 뒤에 부름
sealed partial class Binder
{
    readonly Dictionary<Expr , TypeGuess?> guesses = new(ReferenceEqualityComparer.Instance);
    // 람다를 받는 자리의 함수 타입 (매개변수의 타입을 짐작)
    readonly Dictionary<LambdaExpr , Func<TypeGuess?>> lambda_targets = new(ReferenceEqualityComparer.Instance);

    public TypeGuess? GuessType(Expr? expr , ScopeInfo? scope , string ns)
    {
        if (expr is null)
            return null;
        if (guesses.TryGetValue(expr , out var known))
            return known;
        // 계산하는 중에 다시 물으면 (자기 자신을 부르는 함수) 모르는 것
        guesses[expr] = null;
        return guesses[expr] = Guess(expr , scope , ns);
    }

    TypeGuess? GuessAt(Expr? expr , SourcePos position , string ns) => GuessType(expr , ScopeAt(SourceText.Position(position)) , ns);

    // 변수, 필드의 타입: 적은 타입, 없으면 처음 넣은 값의 타입
    TypeGuess? ValueTypeAt(TypeSyntax? type , Expr? value , SourcePos position , string ns)
        => type is not null ? TypeOf(type , ScopeAt(SourceText.Position(position)) , ns) : GuessAt(value , position , ns);

    TypeGuess? Guess(Expr expr , ScopeInfo? scope , string ns)
    {
        switch (expr)
        {
            case LiteralExpr literal:
                return literal.Kind switch {
                    LiteralKind.String => new(typeof(string)),
                    LiteralKind.Char => new(typeof(char)),
                    LiteralKind.Bool => new(typeof(bool)),
                    LiteralKind.Integer => new(typeof(long)),
                    LiteralKind.Real => new(typeof(double)),
                    _ => null
                };
            // 2.0-preview.5부터 [1, 2]는 배열 (List<long> xs = [1, 2]처럼 타입을 적으면 리스트)
            case ListExpr list:
                return TypeGuess.ArrayOf(list.Items.Select(i => i is SpreadExpr spread ? GuessType(spread.Operand , scope , ns)?.Element : GuessType(i , scope , ns)).FirstOrDefault(t => t is not null));
            case DictExpr dictionary:
                return new(typeof(Dictionary<,>)) { Args = new[] {
                    dictionary.Keys.Select(k => GuessType(k , scope , ns)).FirstOrDefault(t => t is not null) ,
                    dictionary.Values.Select(v => GuessType(v , scope , ns)).FirstOrDefault(t => t is not null) } };
            case ArrayCreationExpr array:
                return TypeGuess.ArrayOf(TypeOf(array.Element , scope , ns));
            case LambdaExpr lambda when scope is not null:
            {
                var body = LambdaScope(lambda , scope , ns);
                return new(typeof(Delegate)) { Args = lambda.Params.Select(p => body.Names.GetValueOrDefault(p.Name)?.Guess).Append(BodyValue(lambda.Body , body , ns)).ToArray() };
            }
            case LambdaExpr:
                return new(typeof(Delegate));
            case FuncRefExpr:
                return new(typeof(Delegate));
            case CastExpr cast:
                return TypeOf(cast.Type , scope , ns);
            case AsExpr cast:
                return TypeOf(cast.Type , scope , ns);
            case ThisExpr:
                return ThisType(scope);
            case BaseExpr:
                return ThisType(scope) is TypeGuess self && self.Script!.BaseType is ScriptSymbol parent ? AsType(self , parent) : null;
            case ConditionalExpr conditional:
                return GuessType(conditional.WhenTrue , scope , ns) ?? GuessType(conditional.WhenFalse , scope , ns);
            case UnaryExpr unary:
            {
                var operand = GuessType(unary.Operand , scope , ns);
                return operand?.ScriptType is null ? operand : OperatorType(new[] { operand } , unary_operators.GetValueOrDefault(unary.Op));
            }
            case BinaryExpr binary:
                return BinaryType(binary , scope , ns);
            case SwitchExpr s:
                // 케이스의 값이 모두 같은 타입일 때만
                return s.Cases.Select(k => k.Body).OfType<ExprStmt>().Select(e => GuessType(e.Expr , scope , ns)).Distinct().ToList() is [TypeGuess only] ? only : null;
            case IndexExpr index:
                return IndexType(index , scope , ns);
            case CallExpr call:
                return CallType(call.Callee , call.Args , scope , ns);
            case NameExpr or MemberExpr:
                return CallType(expr , Array.Empty<Expr>() , scope , ns);
            default:
                return null;
        }
    }

    TypeGuess? BinaryType(BinaryExpr binary , ScopeInfo? scope , string ns)
    {
        var left = GuessType(binary.Left , scope , ns);
        var right = GuessType(binary.Right , scope , ns);
        if (binary.Op is BinaryOp.Coalesce)
            return left ?? right;
        if (left?.ScriptType is not null || right?.ScriptType is not null)
        {
            if (OperatorType(new[] { left , right } , binary_operators.GetValueOrDefault(binary.Op)) is TypeGuess result)
                return result;
        }
        if (binary.Op is BinaryOp.Add && (left?.Net == typeof(string) || right?.Net == typeof(string)))
            return new(typeof(string));
        return binary.Op is BinaryOp.Lt or BinaryOp.Gt or BinaryOp.Le or BinaryOp.Ge or BinaryOp.Eq or BinaryOp.Ne or BinaryOp.AndAlso or BinaryOp.OrElse ? new(typeof(bool)) : null;
    }

    static readonly Dictionary<BinaryOp , string> binary_operators = new() {
        [BinaryOp.Add] = "+", [BinaryOp.Sub] = "-", [BinaryOp.Mul] = "*", [BinaryOp.Div] = "/", [BinaryOp.Rem] = "%", [BinaryOp.Shl] = "<<", [BinaryOp.Shr] = ">>",
        [BinaryOp.Lt] = "<", [BinaryOp.Gt] = ">", [BinaryOp.Le] = "<=", [BinaryOp.Ge] = ">=", [BinaryOp.Eq] = "==", [BinaryOp.Ne] = "!=",
        [BinaryOp.And] = "&", [BinaryOp.Or] = "|", [BinaryOp.Xor] = "^",
    };
    static readonly Dictionary<UnaryOp , string> unary_operators = new() { [UnaryOp.Negate] = "-", [UnaryOp.Not] = "!", [UnaryOp.Complement] = "~" };

    // 연산자 오버로드의 반환 타입 (매개변수의 타입이 맞는 것, 하나로 정해질 때만)
    TypeGuess? OperatorType(TypeGuess?[] operands , string? name)
    {
        if (name is null)
            return null;
        List<TypeGuess?> results = new();
        foreach (var f in Operators)
        {
            if (f.Function!.Operator != name || f.Parameters.Count != operands.Length)
                continue;
            Dictionary<object , TypeGuess?> env = new();
            bool fits = true;
            for (int i = 0 ; i < operands.Length && fits ; i++)
            {
                var wanted = f.Source!.ParameterGuess(f , i);
                Unify(wanted , operands[i] , env);
                if (wanted is null || operands[i] is null || wanted.Script is { Kind: ScriptSymbolKind.TypeParameter })
                    continue;
                fits = wanted.ScriptType is ScriptSymbol type ? operands[i]!.ScriptType?.IsA(type) == true : operands[i]!.ScriptType is null && (wanted.Net == typeof(string)) == (operands[i]!.Net == typeof(string));
            }
            if (fits)
                results.Add(Substitute(f.Guess , env));
        }
        return results.Distinct().ToList() is [TypeGuess only] ? only : null;
    }

    IEnumerable<ScriptSymbol> Operators => AllTypes.SelectMany(t => t.Members).Concat(functions.Values).Where(f => f.Function?.Operator is not null).Distinct();

    TypeGuess? IndexType(IndexExpr index , ScopeInfo? scope , string ns)
    {
        // Vec2[10]: 타입의 배열
        if (Callee(index.Target , scope , ns).Symbol is { } named && (named.IsType || named.Kind is ScriptSymbolKind.TypeParameter))
            return TypeGuess.ArrayOf(named.IsType ? ConstructedType(named , TypeArgumentsOf(index.Target) , Array.Empty<Expr>() , scope , ns) : new TypeGuess(null , named));
        var target = GuessType(index.Target , scope , ns);
        if (index.Items is [RangeExpr])
            return target;
        if (target?.ScriptType is ScriptSymbol type)
        {
            foreach (var ancestor in type.Ancestors())
                if (ancestor.Members.FirstOrDefault(m => m.PropertyDeclaration is { Indexer: true }) is ScriptSymbol indexer)
                    return Substitute(indexer.Guess , EnvOf(target , ancestor));
            return null;
        }
        return target?.Net == typeof(Dictionary<,>) ? target.Args.ElementAtOrDefault(1) : target?.Element;
    }

    // ---------- 부르는 것 ----------

    readonly record struct Called(ScriptSymbol? Symbol , LibraryMember? Library , TypeGuess? Receiver);

    // 이름이나 멤버가 가리키는 함수, 메서드, 타입, 변수 (Receiver는 점 앞의 값)
    Called Callee(Expr callee , ScopeInfo? scope , string ns)
    {
        switch (callee)
        {
            case NameExpr name:
            {
                var target = Lookup(name.Name , scope , ns , name.Global);
                // 타입 안에서 이름만 쓴 멤버는 this의 것
                return new Called(target?.Symbol , target?.Library , target?.Symbol is { IsMember: true } ? ThisType(scope) : null);
            }
            case MemberExpr member:
            {
                if (NamespaceOf(member.Target , scope , ns) is string space)
                {
                    var target = InNamespace(space , member.Name);
                    return new Called(target?.Symbol , target?.Library , null);
                }
                var (symbol, receiver, _) = FindValueMember(member , scope , ns);
                return new Called(symbol , null , receiver);
            }
            default:
                return default;
        }
    }

    TypeGuess? CallType(Expr callee , IReadOnlyList<Expr> args , ScopeInfo? scope , string ns)
    {
        if (callee is not (NameExpr or MemberExpr))
            return GuessType(callee , scope , ns)?.Return;
        var called = Callee(callee , scope , ns);
        if (called.Symbol is ScriptSymbol symbol)
        {
            if (symbol.IsType)
                return ConstructedType(symbol , TypeArgumentsOf(callee) , args , scope , ns);
            if (symbol.Kind is ScriptSymbolKind.TypeParameter)
                return null;
            var env = CallEnv(symbol , called.Receiver , TypeArgumentsOf(callee) , args , scope , ns , lambdas: true);
            var type = Substitute(symbol.Guess , env);
            // 변수와 필드에 담긴 함수 값을 부름
            return symbol.Kind is ScriptSymbolKind.Function or ScriptSymbolKind.Method || args.Count is 0 ? type : type?.Return;
        }
        if (called.Library is LibraryMember library)
            return LibraryType(new[] { library } , null , args , scope , ns);
        if (callee is MemberExpr member && called.Receiver?.Net is Type net)
        {
            var functions = catalog.ExtensionFunctions(net).Where(f => f.Name == member.Name).ToList();
            if (functions.Count > 0)
                return LibraryType(functions , called.Receiver , args , scope , ns);
            if (LibraryCatalog.ValueMembers(net).FirstOrDefault(m => m.Name == member.Name) is { Name: not null } value)
                return value.Type switch { "int" => new(typeof(int)), "string" => new(typeof(string)), "bool" => new(typeof(bool)), _ => null };
        }
        return null;
    }

    // 점으로 이은 이름이 네임스페이스라면 그 전체 이름
    string? NamespaceOf(Expr expr , ScopeInfo? scope , string ns) => expr switch {
        NameExpr name => Lookup(name.Name , scope , ns , name.Global)?.Namespace?.FullName,
        MemberExpr member when NamespaceOf(member.Target , scope , ns) is string space => InNamespace(space , member.Name)?.Namespace?.FullName,
        _ => null
    };

    // 생성자를 부른 값의 타입 (타입 인자를 적지 않았으면 인자에서 추론)
    TypeGuess ConstructedType(ScriptSymbol type , IReadOnlyList<TypeSyntax> typeArgs , IReadOnlyList<Expr> args , ScopeInfo? scope , string ns)
    {
        if (type.TypeParameters.Count is 0)
            return new TypeGuess(null , type);
        var env = CallEnv(type , null , typeArgs , args , scope , ns , lambdas: true);
        return new TypeGuess(null , type) { Args = type.TypeParameters.Select(p => env.GetValueOrDefault(p)).ToArray() };
    }

    // 부를 때의 타입 매개변수 → 타입 (받는 값의 타입 인자, 적은 타입 인자, 인자에서 추론한 것)
    Dictionary<object , TypeGuess?> CallEnv(ScriptSymbol called , TypeGuess? receiver , IReadOnlyList<TypeSyntax> typeArgs , IReadOnlyList<Expr> args , ScopeInfo? scope , string ns , bool lambdas)
    {
        var env = called.ContainingType is ScriptSymbol containing ? EnvOf(receiver , containing) : new();
        foreach (var (parameter, written) in called.TypeParameters.Zip(typeArgs))
            env[parameter] = TypeOf(written , scope , ns);
        if (called.TypeParameters.Count > typeArgs.Count)
            for (int i = 0 ; i < args.Count && i < called.Parameters.Count ; i++)
                if (lambdas || args[i] is not LambdaExpr)
                    Unify(called.Source!.ParameterGuess(called , i) , GuessType(args[i] , scope , ns) , env);
        return env;
    }

    /// <summary>함수, 메서드, 생성자의 매개변수에 적은 타입 (이 분석기가 읽은 선언만)</summary>
    TypeGuess? ParameterGuess(ScriptSymbol called , int index)
    {
        var type = called.Parameters.ElementAtOrDefault(index)?.Type;
        var scope = called.Function is not null ? FunctionScope(called) : called.IsType ? type_scopes.GetValueOrDefault(called) : called.DeclaringScope;
        return TypeOf(type , scope , called.DeclaringNamespace);
    }

    /// <summary>인자 자리의 타입 (람다의 매개변수를 짐작). 다른 인자에서 타입 매개변수를 추론</summary>
    TypeGuess? ArgumentType(Target? target , TypeGuess? receiver , IReadOnlyList<TypeSyntax> typeArgs , IReadOnlyList<Expr> args , int index , ScopeInfo scope , string ns)
        => target?.Symbol is ScriptSymbol symbol ? ArgumentType(symbol , receiver , typeArgs , args , index , scope , ns) : null;

    TypeGuess? ArgumentType(ScriptSymbol called , TypeGuess? receiver , IReadOnlyList<TypeSyntax> typeArgs , IReadOnlyList<Expr> args , int index , ScopeInfo scope , string ns)
    {
        if (called.Kind is ScriptSymbolKind.Function or ScriptSymbolKind.Method || called.IsType)
            return Substitute(called.Source?.ParameterGuess(called , index) , CallEnv(called , receiver , typeArgs , args , scope , ns , lambdas: false));
        // 변수와 필드에 담긴 함수 값
        return called.Guess is { } type && type.Net == typeof(Delegate) && index < type.Args.Count - (type.Action ? 0 : 1) ? type.Args[index] : null;
    }

    TypeGuess? CallArgumentType(CallExpr call , int index , ScopeInfo scope , string ns)
    {
        var called = Callee(call.Callee , scope , ns);
        if (called.Symbol is ScriptSymbol symbol)
            return ArgumentType(symbol , called.Receiver , TypeArgumentsOf(call.Callee) , call.Args , index , scope , ns);
        var functions = called.Library is LibraryMember library ? new[] { library }
            : call.Callee is MemberExpr member && called.Receiver?.Net is Type net ? catalog.ExtensionFunctions(net).Where(f => f.Name == member.Name) : Array.Empty<LibraryMember>();
        int count = (call.Args[index] as LambdaExpr)?.Params.Count ?? 0;
        foreach (var overload in functions.SelectMany(f => f.Overloads))
        {
            var parameters = VisibleParameters(overload);
            int at = index + (called.Receiver is null ? 0 : 1);
            if (at >= parameters.Count)
                continue;
            var env = LibraryEnv(parameters , called.Receiver , call.Args , scope , ns , lambdas: false);
            if (FromNet(parameters[at].ParameterType , env) is { } type && type.Net == typeof(Delegate) && type.Args.Count - (type.Action ? 0 : 1) == count)
                return type;
        }
        return null;
    }

    // 람다 인자에 받는 자리의 타입을 이어 둠 (매개변수의 타입은 필요할 때 짐작)
    void ExpectLambdas(IReadOnlyList<Expr> args , Func<int , TypeGuess?> expected)
    {
        for (int i = 0 ; i < args.Count ; i++)
        {
            int index = i;
            if (args[i] is LambdaExpr lambda)
                lambda_targets.TryAdd(lambda , () => expected(index));
        }
    }

    // ---------- 라이브러리 ----------

    // 스크립트가 넘기는 매개변수 (ExecContext와 TypeShape는 앞에 숨어 있음)
    static IReadOnlyList<ParameterInfo> VisibleParameters(LibraryOverload overload)
        => overload.Method?.GetParameters() is { } all ? all[Math.Max(0 , all.Length - overload.Parameters.Count)..] : Array.Empty<ParameterInfo>();

    Dictionary<object , TypeGuess?> LibraryEnv(IReadOnlyList<ParameterInfo> parameters , TypeGuess? receiver , IReadOnlyList<Expr> args , ScopeInfo? scope , string ns , bool lambdas)
    {
        Dictionary<object , TypeGuess?> env = new();
        int offset = receiver is null ? 0 : 1;
        if (receiver is not null && parameters.Count > 0)
            UnifyNet(parameters[0].ParameterType , receiver , env);
        for (int i = 0 ; i < args.Count && i + offset < parameters.Count ; i++)
            if (parameters[i + offset].ParameterType.ContainsGenericParameters && (lambdas || args[i] is not LambdaExpr))
                UnifyNet(parameters[i + offset].ParameterType , GuessType(args[i] , scope , ns) , env);
        return env;
    }

    // 오버로드의 반환 타입이 하나로 정해질 때만
    TypeGuess? LibraryType(IEnumerable<LibraryMember> functions , TypeGuess? receiver , IReadOnlyList<Expr> args , ScopeInfo? scope , string ns)
    {
        List<TypeGuess?> returns = new();
        foreach (var overload in functions.SelectMany(f => f.Overloads))
        {
            if (overload.Method is not MethodInfo method)
                returns.Add(null);
            else
                returns.Add(FromNet(method.ReturnType , method.ReturnType.ContainsGenericParameters ? LibraryEnv(VisibleParameters(overload) , receiver , args , scope , ns , lambdas: true) : new()));
        }
        var distinct = returns.Distinct().ToList();
        if (distinct.Count > 1)
            // 원소의 타입만 다르면 (모르는 것이 섞임) 더 아는 쪽
            return distinct.All(t => t?.Net is not null) && distinct.Select(t => t!.Net).Distinct().Count() is 1 ? distinct.MaxBy(t => t!.Args.Count(a => a is not null)) : null;
        return distinct.FirstOrDefault();
    }

    static TypeGuess? FromNet(Type type , Dictionary<object , TypeGuess?> env)
    {
        if (type == typeof(void))
            return null;
        if (type.IsGenericParameter)
            return env.GetValueOrDefault(type);
        if (type.IsArray)
            return TypeGuess.ArrayOf(FromNet(type.GetElementType()! , env));
        if (!type.IsGenericType)
            return type == typeof(Action) ? new(typeof(Delegate)) { Action = true } : new(type);
        if (Nullable.GetUnderlyingType(type) is Type inner && inner.ContainsGenericParameters)
            return FromNet(inner , env);
        if (Nullable.GetUnderlyingType(type) is not null)
            return new(type);
        var args = type.GetGenericArguments().Select(a => FromNet(a , env)).ToArray();
        if (typeof(Delegate).IsAssignableFrom(type))
            return new(typeof(Delegate)) { Args = args , Action = type.Name.StartsWith("Action" , StringComparison.Ordinal) };
        return new(type.GetGenericTypeDefinition()) { Args = args };
    }

    static void UnifyNet(Type parameter , TypeGuess? argument , Dictionary<object , TypeGuess?> env)
    {
        if (argument is null)
            return;
        if (parameter.IsGenericParameter)
        {
            env.TryAdd(parameter , argument);
            return;
        }
        if (parameter.IsArray)
        {
            UnifyNet(parameter.GetElementType()! , argument.Net == typeof(string) ? null : argument.Element , env);
            return;
        }
        if (!parameter.IsGenericType)
            return;
        var wanted = parameter.GetGenericArguments();
        if (typeof(Delegate).IsAssignableFrom(parameter))
        {
            if (argument.Net == typeof(Delegate) && argument.Args.Count >= wanted.Length)
                for (int i = 0 ; i < wanted.Length ; i++)
                    UnifyNet(wanted[i] , argument.Args[i] , env);
        }
        else if (wanted.Length is 1 && argument.Element is TypeGuess element)
            UnifyNet(wanted[0] , element , env);
        else if (argument.Net == parameter.GetGenericTypeDefinition())
            foreach (var (w, a) in wanted.Zip(argument.Args))
                UnifyNet(w , a , env);
    }

    // ---------- 스크립트의 타입 ----------

    static TypeGuess? ThisType(ScopeInfo? scope) => TypeAround(scope) is ScriptSymbol type
        ? new TypeGuess(null , type) { Args = type.TypeParameters.Select(p => new TypeGuess(null , p)).ToArray() } : null;

    // 값의 타입을 부모나 인터페이스로 본 것 (IntBox → Box<int>). 관계가 없으면 null
    static TypeGuess? AsType(TypeGuess type , ScriptSymbol wanted , int depth = 0)
    {
        if (type.Script == wanted)
            return type;
        if (type.ScriptType is not { } script || depth > 64)
            return null;
        var env = Env(script , type);
        foreach (var parent in script.Source?.ParentTypes(script) ?? Array.Empty<TypeGuess>())
            if (AsType(Substitute(parent , env)! , wanted , depth + 1) is TypeGuess found)
                return found;
        return null;
    }

    // base = Box<T> v, this ISource<T>
    IReadOnlyList<TypeGuess> ParentTypes(ScriptSymbol type)
    {
        if (parent_types.TryGetValue(type , out var known))
            return known;
        List<TypeGuess> parents = new();
        parent_types[type] = parents;
        var decl = type.TypeDeclaration!;
        var scope = type_scopes.GetValueOrDefault(type);
        TypeGuess with(ScriptSymbol parent , IReadOnlyList<TypeSyntax> args) => new(null , parent) { Args = args.Select(a => TypeOf(a , scope , type.DeclaringNamespace)).ToArray() };
        if (type.BaseType is ScriptSymbol inherited && decl.Body.Statements.OfType<BaseStmt>().FirstOrDefault() is BaseStmt written)
            parents.Add(with(inherited , TypeArgumentsOf(written.Type)));
        foreach (var name in decl.Bases.Concat(decl.Body.Statements.OfType<ImplementsStmt>()).SelectMany(i => i.Types))
            if (FindType(name.Name , null , type.DeclaringNamespace) is ScriptSymbol implemented && type.Interfaces.Contains(implemented))
                parents.Add(with(implemented , name.Args));
        return parents;
    }
    readonly Dictionary<ScriptSymbol , IReadOnlyList<TypeGuess>> parent_types = new();

    static Dictionary<object , TypeGuess?> Env(ScriptSymbol type , TypeGuess value)
    {
        Dictionary<object , TypeGuess?> env = new();
        foreach (var (parameter, argument) in type.TypeParameters.Zip(value.Args))
            env[parameter] = argument;
        return env;
    }

    /// <summary>받는 값의 타입 인자로 정한, 멤버를 선언한 타입의 타입 매개변수</summary>
    static Dictionary<object , TypeGuess?> EnvOf(TypeGuess? receiver , ScriptSymbol containing)
        => containing.TypeParameters.Count > 0 && receiver is not null && AsType(receiver , containing) is TypeGuess seen ? Env(containing , seen) : new();

    static TypeGuess? Substitute(TypeGuess? type , Dictionary<object , TypeGuess?> env)
    {
        if (type is null || env.Count is 0)
            return type;
        if (type.Script is { Kind: ScriptSymbolKind.TypeParameter } parameter)
            return env.TryGetValue(parameter , out var value) ? value : type;
        return type.Args.Count is 0 ? type : type with { Args = type.Args.Select(a => Substitute(a , env)).ToArray() };
    }

    static void Unify(TypeGuess? parameter , TypeGuess? argument , Dictionary<object , TypeGuess?> env)
    {
        if (parameter is null || argument is null)
            return;
        if (parameter.Script is { Kind: ScriptSymbolKind.TypeParameter } name)
        {
            env.TryAdd(name , argument);
            return;
        }
        if (parameter.Script is ScriptSymbol wanted)
            argument = AsType(argument , wanted);
        else if (parameter.Net != argument.Net && !(parameter.Args.Count is 1 && argument.Args.Count is 1))
            return;
        if (argument is not null)
            foreach (var (p, a) in parameter.Args.Zip(argument.Args))
                Unify(p , a , env);
    }

    // ---------- 타입 표기 ----------

    TypeGuess? TypeOf(TypeSyntax? type , ScopeInfo? scope , string ns)
    {
        if (type is null)
            return null;
        if (type.ArrayRank > 0)
            return TypeGuess.ArrayOf(TypeOf(new TypeSyntax { Name = type.Name , Args = type.Args , Nullable = type.Nullable , ArrayRank = type.ArrayRank - 1 , Pos = type.Pos } , scope , ns));
        var args = type.Args.Select(a => TypeOf(a , scope , ns)).ToArray();
        if (!Keywords.IsTypeName(type.Name) && LookupQualified(type.Name , scope , ns) is Target target)
        {
            if (target.Symbol is { } symbol && (symbol.IsType || symbol.Kind is ScriptSymbolKind.TypeParameter))
                return new TypeGuess(null , symbol) { Args = args };
            // enum 값은 멤버의 타입
            if (target.Namespace is { IsEnum: true } found)
                return found.Script!.EnumMembers.FirstOrDefault()?.Guess;
        }
        return NetTypeOf(type) is Type net ? new TypeGuess(net) { Args = args , Action = type.Name is "Action" } : null;
    }

    static Type? NetTypeOf(TypeSyntax type)
    {
        Type? core = type.Name switch {
            "List" => typeof(List<>),
            "Func" or "Action" => typeof(Delegate),
            "Error" => typeof(JyunoError),
            "Thread" => typeof(Jyuno.Execution.JyunoThread),
            _ => Keywords.TypeNames.GetValueOrDefault(type.Name) ?? Keywords.LibraryTypes.GetValueOrDefault(type.Name)
        };
        if (core is { IsValueType: true , IsGenericTypeDefinition: false } && type.Nullable)
            return typeof(Nullable<>).MakeGenericType(core);
        return core;
    }

    // ---------- 함수의 반환 타입 ----------

    TypeGuess? ReturnType(ScriptSymbol function)
    {
        var scope = FunctionScope(function);
        return function.Function!.ReturnType is TypeSyntax written ? TypeOf(written , scope , function.DeclaringNamespace) : BodyValue(function.Function.Body , scope , function.DeclaringNamespace);
    }

    // 반환 타입을 적지 않은 함수와 람다: 식 하나인 본문의 값이나 return의 값
    TypeGuess? BodyValue(BlockStmt body , ScopeInfo scope , string ns)
    {
        if (body.Statements is [ExprStmt only])
            return GuessType(only.Expr , scope , ns);
        return Returns(body.Statements).Select(r => GuessAt(r.Value , r.Pos , ns)).FirstOrDefault(t => t is not null);
    }

    static IEnumerable<ReturnStmt> Returns(IReadOnlyList<Stmt> statements)
        => statements.SelectMany(s => s is ReturnStmt { Value: not null } found ? new[] { found } : InnerStatements(s).SelectMany(i => Returns(i.Statements)));
}
