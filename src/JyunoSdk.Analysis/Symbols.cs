using Jyuno.Syntax;

namespace JyunoSdk.Analysis;

public enum ScriptSymbolKind
{
    Namespace,
    Function,
    /// <summary>파일 최상위의 변수</summary>
    Global,
    /// <summary><c>const</c></summary>
    Constant,
    /// <summary>함수나 람다의 지역 변수</summary>
    Local,
    Parameter,
    ForVariable,
    CatchVariable,
    /// <summary><c>enum</c> (이름을 찾을 때는 네임스페이스처럼 <c>Num.One</c>)</summary>
    Enum,
    /// <summary>enum의 멤버 (상수)</summary>
    EnumMember,
    Class,
    Struct,
    Interface,
    /// <summary>클래스와 구조체의 필드 (생성자 본문에서 선언하거나 처음 대입한 이름)</summary>
    Field,
    /// <summary>클래스와 구조체의 메서드, 인터페이스의 메서드 선언</summary>
    Method,
    /// <summary>프로퍼티와 인덱서 (<c>this[]</c>)</summary>
    Property,
    /// <summary>제네릭 타입과 함수의 타입 매개변수</summary>
    TypeParameter,
}

/// <summary>스크립트가 선언한 이름 하나 (함수, 네임스페이스, enum, 타입과 그 멤버, 변수, 매개변수)</summary>
public sealed class ScriptSymbol
{
    internal ScriptSymbol(string name , ScriptSymbolKind kind)
    {
        Name = name;
        Kind = kind;
    }
    public string Name { get; }
    public ScriptSymbolKind Kind { get; }
    /// <summary>함수, 상수, 타입, 네임스페이스가 들어 있는 네임스페이스 (최상위는 빈 문자열). enum의 멤버면 enum의, 타입의 멤버면 타입의 전체 이름</summary>
    public string Namespace { get; internal set; } = "";
    public string FullName => Namespace.Length is 0 ? Name : Namespace + "." + Name;
    /// <summary>선언한 곳의 이름 범위 (처음 대입한 곳). 없으면 null</summary>
    public TextRange? NameRange { get; internal set; }
    /// <summary>다른 파일(import)에서 선언했다면 그 파일의 전체 경로</summary>
    public string? File { get; internal set; }
    public bool IsImported => File is not null;
    /// <summary>적은 타입 (<c>int x</c>, 함수의 반환 타입, enum의 <c>base = int</c>). <c>auto</c>와 적지 않은 것은 null</summary>
    public TypeSyntax? DeclaredType { get; internal set; }
    public bool Auto { get; internal set; }
    /// <summary>constexpr 함수, <c>constexpr</c>로 선언한 상수, constexpr 매개변수</summary>
    public bool Constexpr { get; internal set; }
    /// <summary>enum, 타입, 프로퍼티의 선언 전체 (<c>enum</c>, <c>class</c>부터 닫는 중괄호까지)</summary>
    public TextRange? BodyRange { get; internal set; }
    /// <summary>enum의 멤버들 (선언한 순서)</summary>
    public IReadOnlyList<ScriptSymbol> EnumMembers { get; internal set; } = Array.Empty<ScriptSymbol>();
    /// <summary>함수와 메서드의 선언 (인터페이스의 메서드는 <see cref="Signature"/>)</summary>
    public FuncDecl? Function { get; internal set; }

    // ---------- 타입과 멤버 ----------

    /// <summary>class, struct, interface의 선언</summary>
    public TypeDecl? TypeDeclaration { get; internal set; }
    /// <summary>인터페이스의 메서드와 프로퍼티의 선언</summary>
    public MethodSig? Signature { get; internal set; }
    /// <summary>클래스와 구조체의 프로퍼티와 인덱서의 선언</summary>
    public PropertyDecl? PropertyDeclaration { get; internal set; }
    public bool IsType => Kind is ScriptSymbolKind.Class or ScriptSymbolKind.Struct or ScriptSymbolKind.Interface;
    /// <summary>타입의 멤버 (필드, 메서드, 프로퍼티)</summary>
    public bool IsMember => Kind is ScriptSymbolKind.Field or ScriptSymbolKind.Method or ScriptSymbolKind.Property;
    /// <summary>인덱서 <c>this[]</c>, 연산자 오버로드 <c>operator+</c>처럼 이름으로 찾지 않는 선언</summary>
    public bool IsNameless => Function?.Operator is not null || PropertyDeclaration is { Indexer: true };
    public bool IsPrivate { get; internal set; }
    /// <summary>멤버를 선언한 타입</summary>
    public ScriptSymbol? ContainingType { get; internal set; }
    /// <summary>부모 클래스나 구조체 (<c>base =</c>)</summary>
    public ScriptSymbol? BaseType { get; internal set; }
    /// <summary>직접 구현하는 인터페이스 (인터페이스는 부모 인터페이스)</summary>
    public IReadOnlyList<ScriptSymbol> Interfaces { get; internal set; } = Array.Empty<ScriptSymbol>();
    /// <summary>타입이 직접 선언한 멤버 (선언한 순서)</summary>
    public IReadOnlyList<ScriptSymbol> Members { get; internal set; } = Array.Empty<ScriptSymbol>();
    /// <summary>제네릭 타입과 함수의 타입 매개변수</summary>
    public IReadOnlyList<ScriptSymbol> TypeParameters { get; internal set; } = Array.Empty<ScriptSymbol>();
    /// <summary>이름으로 찾는 멤버 (부모 것 포함, 다시 정의했으면 자식 것)</summary>
    internal Dictionary<string , ScriptSymbol> MemberMap { get; } = new(StringComparer.Ordinal);
    /// <summary>이름으로 쓸 수 있는 멤버 (부모 것 포함, 다시 정의했으면 자식 것)</summary>
    public IReadOnlyCollection<ScriptSymbol> AllMembers => MemberMap.Values;
    public ScriptSymbol? FindMember(string name) => MemberMap.GetValueOrDefault(name);
    /// <summary>이 타입이 <paramref name="other"/>이거나 그 자식(구현)인지</summary>
    public bool IsA(ScriptSymbol other) => Ancestors().Contains(other);

    /// <summary>이 타입과 부모, 구현하는 인터페이스 (가까운 것부터, 한번씩)</summary>
    public IReadOnlyList<ScriptSymbol> Ancestors()
    {
        List<ScriptSymbol> found = new() { this };
        for (int i = 0 ; i < found.Count ; i++)
        {
            if (found[i].BaseType is ScriptSymbol parent && !found.Contains(parent))
                found.Add(parent);
            foreach (var inherited in found[i].Interfaces)
                if (!found.Contains(inherited))
                    found.Add(inherited);
        }
        return found;
    }

    HashSet<ScriptSymbol>? family;
    /// <summary>
    /// 이름을 함께 바꿔야 하는 멤버들 (자신 포함): 부모의 메서드와 다시 정의한 것, 인터페이스의 메서드와 구현한 것. 멤버가 아니면 자신만
    /// </summary>
    public IReadOnlyCollection<ScriptSymbol> Family => family ??= new() { this };

    internal static void MergeFamily(ScriptSymbol a , ScriptSymbol b)
    {
        var all = (HashSet<ScriptSymbol>)a.Family;
        if (all.Contains(b))
            return;
        all.UnionWith(b.Family);
        foreach (var member in all)
            member.family = all;
    }

    /// <summary>선언을 읽은 분석기 (import한 파일의 기호는 그 파일의 것)</summary>
    internal Binder? Source { get; set; }
    /// <summary>선언을 둘러싼 영역과 네임스페이스 (함수, 타입)</summary>
    internal ScopeInfo? DeclaringScope { get; set; }
    internal string DeclaringNamespace { get; set; } = "";

    // ----------

    /// <summary>지역 변수와 매개변수가 속한 함수, 메서드, 타입(생성자) (람다 안이면 람다를 담은 함수)</summary>
    public ScriptSymbol? Owner { get; internal set; }
    /// <summary>람다의 매개변수와 지역 변수</summary>
    public bool InLambda { get; internal set; }
    /// <summary>매개변수의 순서 (0부터)</summary>
    public int ParameterIndex { get; internal set; } = -1;
    /// <summary>값(함수와 메서드는 반환값)의 대략적인 .NET 타입 (멤버 자동 완성에 씀, 모르면 null)</summary>
    public Type? GuessedType => Guess?.Net;
    /// <summary>값(함수와 메서드는 반환값)의 타입이 스크립트의 class, struct, interface면 그 타입 (모르면 null)</summary>
    public ScriptSymbol? GuessedScriptType => Guess?.Script is { IsType: true } type ? type : null;

    Func<TypeGuess?>? guess_source;
    TypeGuess? guess;
    // 타입을 정하는 식 (이름을 모두 찾은 뒤 처음 필요할 때 한번 계산. 계산하는 중에 다시 물으면 모르는 것)
    internal Func<TypeGuess?>? GuessSource { set => guess_source = value; }
    internal TypeGuess? Guess
    {
        get
        {
            if (guess_source is Func<TypeGuess?> source)
            {
                guess_source = null;
                guess = source();
            }
            return guess;
        }
    }

    /// <summary>상수의 값 (원문)</summary>
    public string? ValueText { get; internal set; }
    /// <summary>선언 바로 위의 <c>///</c> 문서 주석 (마크다운, 없으면 null)</summary>
    public string? Documentation { get; internal set; }
    public List<Occurrence> Occurrences { get; } = new();

    /// <summary>선언 모양 (<c>long Mul, int x, long y</c>, <c>int x</c>, <c>namespace Game</c>)</summary>
    public string Declaration
    {
        get
        {
            switch (Kind)
            {
                case ScriptSymbolKind.Namespace:
                    return "namespace " + FullName;
                case ScriptSymbolKind.Function:
                {
                    string head = (Constexpr ? "constexpr " : "") + (Function?.ReturnType?.ToString() ?? "auto") + " " + FullName + TypeParameterText;
                    return head + string.Concat(Parameters.Select(p => ", " + ParameterText(p)));
                }
                case ScriptSymbolKind.Constant:
                    return $"{(Constexpr ? "constexpr" : "const")} {DeclaredType?.ToString() ?? "auto"} {FullName}" + (ValueText is null ? "" : " = " + ValueText);
                case ScriptSymbolKind.Enum:
                {
                    const int shown = 12;
                    var items = EnumMembers.Take(shown).Select(m => m.ValueText is null ? m.Name : $"{m.Name} = {m.ValueText}");
                    if (DeclaredType is not null)
                        items = items.Prepend($"base = {DeclaredType}");
                    if (EnumMembers.Count > shown)
                        items = items.Append("...");
                    return $"enum {FullName} {{ {string.Join(", " , items)} }}";
                }
                case ScriptSymbolKind.EnumMember:
                    return FullName + (ValueText is null ? "" : " = " + ValueText);
                case ScriptSymbolKind.Class or ScriptSymbolKind.Struct or ScriptSymbolKind.Interface:
                    return TypeText(12);
                case ScriptSymbolKind.Field:
                    return Modifier + (DeclaredType is not null ? $"{DeclaredType} {FullName}" : Auto ? $"auto {FullName}" : FullName);
                case ScriptSymbolKind.Method:
                    return Modifier + (DeclaredType?.ToString() ?? "auto") + " " + FullName + TypeParameterText + string.Concat(Parameters.Select(p => ", " + ParameterText(p)));
                case ScriptSymbolKind.Property:
                    return $"{Modifier}{DeclaredType} {FullName}{AccessorText}";
                case ScriptSymbolKind.TypeParameter:
                    return ConstraintText + Name;
                case ScriptSymbolKind.ForVariable:
                    return $"for {Name} in ...";
                case ScriptSymbolKind.CatchVariable:
                    return $"catch {Name}";
                default:
                    return (Constexpr ? "constexpr " : "") + (DeclaredType is not null ? $"{DeclaredType} {Name}" : Auto ? $"auto {Name}" : Name);
            }
        }
    }

    /// <summary>함수, 메서드, 생성자(타입)의 매개변수</summary>
    public IReadOnlyList<Param> Parameters => Function?.Params ?? Signature?.Params ?? TypeDeclaration?.Params ?? Array.Empty<Param>();

    /// <summary>타입의 생성자를 부르는 모양 (<c>Cat, string name</c>)</summary>
    public string ConstructorText => FullName + TypeParameterText + string.Concat(Parameters.Select(p => ", " + ParameterText(p)));

    string Modifier => IsPrivate ? "private " : "";
    string TypeParameterText => TypeParameters.Count is 0 ? "" : "<" + string.Join(", " , TypeParameters.Select(p => p.Declaration)) + ">";
    /// <summary>타입 매개변수의 제약 (<c>INumber </c>, 없으면 빈 문자열)</summary>
    internal string ConstraintText { get; set; } = "";
    string AccessorText
    {
        get
        {
            if (Signature is MethodSig sig)
                return (sig.Getter ? ", get" : "") + (sig.Setter ? ", set" : "");
            static string one(AccessorDecl? accessor , string name) => accessor is null ? "" : ", " + (accessor.Private ? "private " : "") + name;
            return one(PropertyDeclaration?.Getter , "get") + one(PropertyDeclaration?.Setter , "set");
        }
    }

    // 타입의 모양: 부모, 인터페이스, public 멤버를 선언하는 문법 그대로 (본문은 뺌)
    string TypeText(int shown)
    {
        string keyword = Kind switch { ScriptSymbolKind.Class => "class", ScriptSymbolKind.Struct => "struct", _ => "interface" };
        List<string> lines = new();
        if (BaseType is not null)
            lines.Add("base = " + BaseType.FullName);
        if (Interfaces.Count > 0)
            lines.Add("this " + string.Join(" " , Interfaces.Select(i => i.FullName)));
        var visible = Members.Where(m => !m.IsPrivate).ToList();
        foreach (var m in visible.Take(shown))
        {
            string type = m.DeclaredType?.ToString() ?? "auto";
            lines.Add(m.Kind switch {
                ScriptSymbolKind.Method => $"{type} {m.Name}{m.TypeParameterText}" + (m.Parameters.Count is 0 ? "" : $" {{ {string.Join(", " , m.Parameters.Select(ParameterText))} }}"),
                ScriptSymbolKind.Property => $"{type} {m.Name}{m.AccessorText}",
                _ => m.DeclaredType is null ? m.Name : $"{type} {m.Name}"
            });
        }
        if (visible.Count > shown)
            lines.Add("...");
        string head = $"{keyword} {FullName}{TypeParameterText} {{" + (Parameters.Count is 0 ? "" : $" {string.Join(", " , Parameters.Select(ParameterText))} =>");
        return lines.Count is 0 ? head + " }" : head + "\n" + string.Concat(lines.Select(l => $"    {l}\n")) + "}";
    }

    /// <summary>매개변수의 모양 (<c>x</c>, <c>int x</c>, <c>constexpr int x</c>)</summary>
    public static string ParameterText(Param p) => (p.Constexpr ? "constexpr " : "") + (p.Type is null ? p.Name : $"{p.Type} {p.Name}");

    public string KindText => Kind switch {
        ScriptSymbolKind.Namespace => "네임스페이스",
        ScriptSymbolKind.Function => Constexpr ? "constexpr 함수" : "함수",
        ScriptSymbolKind.Global => "전역 변수",
        ScriptSymbolKind.Constant => "상수",
        ScriptSymbolKind.Enum => "enum",
        ScriptSymbolKind.EnumMember => $"enum '{Namespace}'의 멤버",
        ScriptSymbolKind.Local => InLambda ? "람다의 지역 변수" : "지역 변수",
        ScriptSymbolKind.Parameter => InLambda ? "람다의 매개변수" : Constexpr ? "constexpr 매개변수 (인자는 상수만)" : Owner?.IsType == true ? "생성자의 매개변수" : "매개변수",
        ScriptSymbolKind.ForVariable => "for 변수",
        ScriptSymbolKind.CatchVariable => "catch 변수",
        ScriptSymbolKind.Class => "클래스",
        ScriptSymbolKind.Struct => "구조체",
        ScriptSymbolKind.Interface => "인터페이스",
        ScriptSymbolKind.Field => IsPrivate ? "private 필드" : "필드",
        ScriptSymbolKind.Method => Signature is not null ? "인터페이스의 메서드" : IsPrivate ? "private 메서드" : "메서드",
        ScriptSymbolKind.Property => Signature is not null ? "인터페이스의 프로퍼티" : IsPrivate ? "private 프로퍼티" : "프로퍼티",
        ScriptSymbolKind.TypeParameter => "타입 매개변수",
        _ => "이름"
    };

    public string ToMarkdown()
    {
        List<string> parts = new() { "```jyuno\n" + Declaration + "\n```" };
        if (!string.IsNullOrWhiteSpace(Documentation))
            parts.Add(Documentation);
        List<string> info = new() { KindText };
        if (Kind is ScriptSymbolKind.Global or ScriptSymbolKind.Local or ScriptSymbolKind.Field or ScriptSymbolKind.Parameter or ScriptSymbolKind.ForVariable && DeclaredType is null && GuessedScriptType is ScriptSymbol type)
            info.Add($"값의 타입은 '{type.FullName}'");
        else if (Kind is ScriptSymbolKind.Global or ScriptSymbolKind.Local or ScriptSymbolKind.Field && DeclaredType is null && !Auto)
            info.Add("타입은 쓰이는 곳에서 추론");
        var related = Family.Where(m => m != this && m.ContainingType is not null).Select(m => $"'{m.FullName}'").Order(StringComparer.Ordinal).ToList();
        if (related.Count > 0)
            info.Add((Kind is ScriptSymbolKind.Property ? "같은 프로퍼티: " : "같은 메서드: ") + string.Join(", " , related));
        if (Owner is not null)
            info.Add(InLambda ? $"'{Owner.FullName}' 안의 람다" : $"'{Owner.FullName}' 안");
        else if (InLambda)
            info.Add("람다 안");
        if (ParameterIndex >= 0)
            info.Add($"{ParameterIndex + 1}번째 인자");
        if (File is not null)
            info.Add($"'{Path.GetFileName(File)}'에서 import");
        if (NameRange is TextRange range)
            info.Add($"{range.Start.Line + 1}번째 줄에서 선언");
        parts.Add("*" + string.Join(" · " , info) + "*");
        return string.Join("\n\n" , parts);
    }

    public override string ToString() => $"{Kind} {FullName}";
}

/// <summary>네임스페이스 (스크립트가 선언한 것과 라이브러리의 것을 합침) 또는 enum (<see cref="Script"/>의 종류가 <see cref="ScriptSymbolKind.Enum"/>)</summary>
public sealed record NamespaceRef(string FullName , ScriptSymbol? Script , LibraryNamespace? Library)
{
    public string Name => FullName.Contains('.') ? FullName[(FullName.LastIndexOf('.') + 1)..] : FullName;
    public bool IsEnum => Script?.Kind is ScriptSymbolKind.Enum;
}

/// <summary>문서에 나온 이름 하나와 그 이름이 가리키는 것</summary>
public sealed class Occurrence
{
    internal Occurrence(string name , TextRange range)
    {
        Name = name;
        Range = range;
    }
    public string Name { get; }
    public TextRange Range { get; }
    public ScriptSymbol? Symbol { get; internal set; }
    public LibraryMember? Library { get; internal set; }
    public NamespaceRef? Namespace { get; internal set; }
    /// <summary>값의 멤버 (<c>s.Trim</c>, <c>list.Count</c>). 타입을 알아야 정해지므로 후보만 있음</summary>
    public bool IsValueMember { get; internal set; }
    /// <summary>값의 멤버일 때 이름이 같은 라이브러리 함수들 (값 타입을 대략 알면 그 타입의 것만)</summary>
    public IReadOnlyList<LibraryMember> Candidates { get; internal set; } = Array.Empty<LibraryMember>();
    /// <summary>값의 타입을 몰라서 하나로 정하지 못한 멤버일 때, 이름이 같은 스크립트 타입의 멤버들</summary>
    public IReadOnlyList<ScriptSymbol> SymbolCandidates { get; internal set; } = Array.Empty<ScriptSymbol>();
    public bool IsDeclaration { get; internal set; }
    public bool IsWrite { get; internal set; }
    /// <summary>이름을 찾지 못함 (컴파일러가 오류를 냄)</summary>
    public bool Unresolved => Symbol is null && Library is null && Namespace is null && !IsValueMember;
    public override string ToString() => $"{Name} {Range} → {(object?)Symbol ?? (object?)Library?.FullName ?? Namespace?.FullName ?? (IsValueMember ? "(멤버)" : "?")}";
}

/// <summary>이름을 찾는 영역 (타입 본문, 함수, 람다, for/catch 블록)</summary>
public sealed class ScopeInfo
{
    internal ScopeInfo(ScopeInfo? parent , TextRange range , ScriptSymbol? owner , bool lambda)
    {
        Parent = parent;
        Range = range;
        Owner = owner;
        IsLambda = lambda;
    }
    public ScopeInfo? Parent { get; }
    public TextRange Range { get; }
    /// <summary>이 영역이 속한 함수, 메서드, 프로퍼티, 타입 (최상위면 null)</summary>
    public ScriptSymbol? Owner { get; }
    /// <summary>타입 본문의 영역이면 그 타입 (이름은 그 타입의 멤버와 타입 매개변수)</summary>
    public ScriptSymbol? Type { get; internal init; }
    public bool IsLambda { get; }
    public Dictionary<string , ScriptSymbol> Names { get; } = new(StringComparer.Ordinal);
    /// <summary>함수나 람다의 본문 (지역 변수의 경계)</summary>
    public bool IsBody { get; internal init; }
}
