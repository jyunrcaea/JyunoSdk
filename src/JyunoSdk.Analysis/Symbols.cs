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
}

/// <summary>스크립트가 선언한 이름 하나 (함수, 네임스페이스, enum, 변수, 매개변수)</summary>
public sealed class ScriptSymbol
{
    internal ScriptSymbol(string name , ScriptSymbolKind kind)
    {
        Name = name;
        Kind = kind;
    }
    public string Name { get; }
    public ScriptSymbolKind Kind { get; }
    /// <summary>함수, 상수, 네임스페이스가 들어 있는 네임스페이스 (최상위는 빈 문자열). enum의 멤버면 enum의 전체 이름</summary>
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
    /// <summary>enum의 선언 전체 (<c>enum</c>부터 닫는 중괄호까지)</summary>
    public TextRange? BodyRange { get; internal set; }
    /// <summary>enum의 멤버들 (선언한 순서)</summary>
    public IReadOnlyList<ScriptSymbol> EnumMembers { get; internal set; } = Array.Empty<ScriptSymbol>();
    /// <summary>함수 선언</summary>
    public FuncDecl? Function { get; internal set; }
    /// <summary>지역 변수와 매개변수가 속한 함수 (람다 안이면 람다를 담은 함수)</summary>
    public ScriptSymbol? Owner { get; internal set; }
    /// <summary>람다의 매개변수와 지역 변수</summary>
    public bool InLambda { get; internal set; }
    /// <summary>매개변수의 순서 (0부터)</summary>
    public int ParameterIndex { get; internal set; } = -1;
    /// <summary>값의 대략적인 .NET 타입 (멤버 자동 완성에 씀, 모르면 null)</summary>
    public Type? GuessedType { get; internal set; }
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
                    string head = (Constexpr ? "constexpr " : "") + (Function?.ReturnType?.ToString() ?? "auto") + " " + FullName;
                    return head + string.Concat((Function?.Params ?? Array.Empty<Param>()).Select(p => ", " + ParameterText(p)));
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
                case ScriptSymbolKind.ForVariable:
                    return $"for {Name} in ...";
                case ScriptSymbolKind.CatchVariable:
                    return $"catch {Name}";
                default:
                    return (Constexpr ? "constexpr " : "") + (DeclaredType is not null ? $"{DeclaredType} {Name}" : Auto ? $"auto {Name}" : Name);
            }
        }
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
        ScriptSymbolKind.Parameter => InLambda ? "람다의 매개변수" : Constexpr ? "constexpr 매개변수 (인자는 상수만)" : "매개변수",
        ScriptSymbolKind.ForVariable => "for 변수",
        ScriptSymbolKind.CatchVariable => "catch 변수",
        _ => "이름"
    };

    public string ToMarkdown()
    {
        List<string> parts = new() { "```jyuno\n" + Declaration + "\n```" };
        if (!string.IsNullOrWhiteSpace(Documentation))
            parts.Add(Documentation);
        List<string> info = new() { KindText };
        if (Kind is ScriptSymbolKind.Global or ScriptSymbolKind.Local && DeclaredType is null && !Auto)
            info.Add("타입은 쓰이는 곳에서 추론");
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
    public bool IsDeclaration { get; internal set; }
    public bool IsWrite { get; internal set; }
    /// <summary>이름을 찾지 못함 (컴파일러가 오류를 냄)</summary>
    public bool Unresolved => Symbol is null && Library is null && Namespace is null && !IsValueMember;
    public override string ToString() => $"{Name} {Range} → {(object?)Symbol ?? (object?)Library?.FullName ?? Namespace?.FullName ?? (IsValueMember ? "(멤버)" : "?")}";
}

/// <summary>이름을 찾는 영역 (함수, 람다, for/catch 블록)</summary>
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
    /// <summary>이 영역이 속한 함수 (최상위면 null)</summary>
    public ScriptSymbol? Owner { get; }
    public bool IsLambda { get; }
    public Dictionary<string , ScriptSymbol> Names { get; } = new(StringComparer.Ordinal);
    /// <summary>함수나 람다의 본문 (지역 변수의 경계)</summary>
    public bool IsBody { get; internal init; }
}
