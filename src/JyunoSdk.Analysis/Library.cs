using System.Reflection;
using Jyuno;
using Jyuno.Library;

namespace JyunoSdk.Analysis;

/// <summary>Jyuno의 기본 라이브러리 묶음 (<see cref="JyunoLibrary"/>)</summary>
[Flags]
public enum JyunoLibraries
{
    /// <summary>항상 있는 것만 (String, Char, Convert, List, Array, 컬렉션, BigInt, Json, DateTime, StringBuilder, Base64, Hash, 시드 Random, Add, Sub)</summary>
    None = 0,
    Console = 1,
    Math = 2,
    Random = 4,
    /// <summary>Jyuno.Wait, DateTime.Now, Stopwatch</summary>
    Time = 8,
    /// <summary>Jyuno.Thread, Jyuno.Threading</summary>
    Thread = 16,
    /// <summary><see cref="JyunoLibrary.Default"/>와 같음 (Console, Math, Random, Time)</summary>
    Default = Console | Math | Random | Time,
    All = Default | Thread,
}

public static class JyunoLibrariesExtensions
{
    /// <summary>런타임에 넣을 Jyuno 라이브러리</summary>
    public static IEnumerable<JyunoLibrary> ToJyunoLibraries(this JyunoLibraries libraries)
    {
        if (libraries.HasFlag(JyunoLibraries.Console))
            yield return JyunoLibrary.Console;
        if (libraries.HasFlag(JyunoLibraries.Math))
            yield return JyunoLibrary.Math;
        if (libraries.HasFlag(JyunoLibraries.Random))
            yield return JyunoLibrary.Random;
        if (libraries.HasFlag(JyunoLibraries.Time))
            yield return JyunoLibrary.Time;
        if (libraries.HasFlag(JyunoLibraries.Thread))
            yield return JyunoLibrary.Thread;
    }

    /// <summary>쉼표로 나눈 이름 (console, math, random, time, thread, default, all, none)</summary>
    public static bool TryParse(string text , out JyunoLibraries libraries)
    {
        libraries = JyunoLibraries.None;
        foreach (string part in text.Split(',' , StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "console": libraries |= JyunoLibraries.Console; break;
                case "math": libraries |= JyunoLibraries.Math; break;
                case "random": libraries |= JyunoLibraries.Random; break;
                case "time" or "wait": libraries |= JyunoLibraries.Time; break;
                case "thread" or "threads" or "threading": libraries |= JyunoLibraries.Thread; break;
                case "default": libraries |= JyunoLibraries.Default; break;
                case "all": libraries |= JyunoLibraries.All; break;
                case "none" or "essential": break;
                default: return false;
            }
        }
        return true;
    }
}

public enum LibraryMemberKind { Function, Property, Constant }

/// <summary>라이브러리 함수의 오버로드 하나</summary>
public sealed class LibraryOverload
{
    internal LibraryOverload(string returnType , IReadOnlyList<LibraryParameter> parameters , MethodInfo? method , bool pure)
    {
        ReturnType = returnType;
        Parameters = parameters;
        Method = method;
        Pure = pure;
    }
    public string ReturnType { get; }
    /// <summary>스크립트가 넘기는 매개변수 (ExecContext는 뺌)</summary>
    public IReadOnlyList<LibraryParameter> Parameters { get; }
    public MethodInfo? Method { get; }
    public bool Pure { get; }
    /// <summary>인자 개수와 타입을 검사하지 않는 함수 (<see cref="Runtime.AddVariadicFunction"/>)</summary>
    public bool Variadic { get; init; }
    /// <summary>Jyuno 함수 선언 모양: <c>bool Contains, string s, string value</c></summary>
    public string Label(string name) => Variadic
        ? $"object? {name}, ..."
        : ReturnType + " " + name + string.Concat(Parameters.Select(p => ", " + p.Label));
    /// <summary>타입 매개변수의 제약 (<c>T: 숫자</c>)</summary>
    public IReadOnlyList<string> Constraints { get; init; } = Array.Empty<string>();
}

public sealed record LibraryParameter(string Name , string Type)
{
    public string Label => $"{Type} {Name}";
}

/// <summary>라이브러리 네임스페이스의 함수, 프로퍼티, 상수</summary>
public sealed class LibraryMember
{
    internal LibraryMember(LibraryNamespace ns , string name , LibraryMemberKind kind)
    {
        Namespace = ns;
        Name = name;
        Kind = kind;
    }
    public LibraryNamespace Namespace { get; }
    public string Name { get; }
    public string FullName => Namespace.IsRoot ? Name : Namespace.FullName + "." + Name;
    public LibraryMemberKind Kind { get; }
    public List<LibraryOverload> Overloads { get; } = new();
    /// <summary>프로퍼티와 상수의 타입</summary>
    public string? Type { get; internal set; }
    public object? Value { get; internal set; }
    public bool ReadOnly { get; internal set; }
    /// <summary>프로그램(호스트)이 넣은 이름</summary>
    public bool Host { get; internal set; }
    /// <summary>constexpr 함수 (Jyuno.Add, Jyuno.Sub)</summary>
    public bool Constexpr { get; internal set; }
    /// <summary>값에 멤버로 부를 수 있음 (<c>s.Trim</c>)</summary>
    public bool Extension => Namespace.ExtendedTypes.Count > 0 && Kind is LibraryMemberKind.Function;
    public string? Summary => LibraryDocs.Summary(FullName);

    public string ToMarkdown()
    {
        var lines = new List<string>();
        switch (Kind)
        {
            case LibraryMemberKind.Function:
                lines.Add("```jyuno\n" + string.Join("\n" , Overloads.Select(o => (Constexpr ? "constexpr " : "") + o.Label(FullName))) + "\n```");
                break;
            case LibraryMemberKind.Constant:
                lines.Add($"```jyuno\nconst {Type} {FullName} = {Jyuno.Execution.Values.Show(Value)}\n```");
                break;
            default:
                lines.Add($"```jyuno\n{Type} {FullName}\n```");
                break;
        }
        if (Summary is string summary)
            lines.Add(summary);
        var constraints = Overloads.SelectMany(o => o.Constraints).Distinct().ToList();
        if (constraints.Count > 0)
            lines.Add("*" + string.Join(", " , constraints) + "*");
        string kind = Kind switch {
            LibraryMemberKind.Function => Host ? "프로그램이 넣은 함수" : "라이브러리 함수",
            LibraryMemberKind.Constant => "상수",
            _ => ReadOnly ? "읽기 전용 값" : "값"
        };
        if (Extension)
            kind += $" · 멤버로 부를 수 있음 (`x.{Name}`)";
        lines.Add($"*{kind}*");
        return string.Join("\n\n" , lines);
    }
}

/// <summary>라이브러리의 네임스페이스 (<c>Jyuno</c>, <c>Jyuno.String</c>, 호스트의 <c>Game</c> 등)</summary>
public sealed class LibraryNamespace
{
    internal LibraryNamespace(string name , LibraryNamespace? parent)
    {
        Name = name;
        Parent = parent;
    }
    public string Name { get; }
    public LibraryNamespace? Parent { get; }
    public bool IsRoot => Parent is null;
    public string FullName => Parent is null || Parent.IsRoot ? Name : Parent.FullName + "." + Name;
    public Dictionary<string , LibraryNamespace> Namespaces { get; } = new(StringComparer.Ordinal);
    public Dictionary<string , LibraryMember> Members { get; } = new(StringComparer.Ordinal);
    /// <summary>이 네임스페이스의 함수를 멤버로 부를 수 있는 값의 타입 (<see cref="JyunoExtendsAttribute"/>)</summary>
    public List<Type> ExtendedTypes { get; } = new();

    public LibraryNamespace GetOrAdd(string name)
    {
        if (!Namespaces.TryGetValue(name , out var ns))
            Namespaces[name] = ns = new LibraryNamespace(name , this);
        return ns;
    }

    public LibraryNamespace? Find(IEnumerable<string> path)
    {
        var ns = this;
        foreach (string part in path)
            if (!ns.Namespaces.TryGetValue(part , out ns))
                return null;
        return ns;
    }
}

/// <summary>
/// 런타임에 있는 라이브러리 이름의 목록 (자동 완성, 호버, 시그니처에 씀).
/// Jyuno 라이브러리의 정적 클래스와 프로그램이 넣는 정적 클래스를 <see cref="JyunoNamespaceAttribute"/>로 읽습니다.
/// </summary>
public sealed class LibraryCatalog
{
    public LibraryNamespace Root { get; } = new("" , null);
    /// <summary>라이브러리가 타입 이름으로 쓰게 한 것 (<c>Dictionary</c>, <c>DateTime</c>, <c>StringBuilder</c> 등)</summary>
    public HashSet<string> ScriptTypeNames { get; } = new(StringComparer.Ordinal);

    // Jyuno 라이브러리 묶음과 그 정적 클래스 (Jyuno.Library 네임스페이스)
    static readonly string[] essentials = {
        "StringLibrary" , "CharLibrary" , "ConvertLibrary" , "ListLibrary" , "ArrayLibrary" ,
        "DictionaryLibrary" , "KeyValuePairLibrary" , "HashSetLibrary" , "QueueLibrary" , "StackLibrary" , "PriorityQueueLibrary" ,
        "BigIntLibrary" , "JsonLibrary" , "JsonValueLibrary" , "DateTimeLibrary" , "TimeSpanLibrary" ,
        "StringBuilderLibrary" , "Base64Library" , "HashLibrary" , "SeededRandomLibrary" ,
    };
    static readonly (JyunoLibraries Library, string[] Classes)[] optional = {
        (JyunoLibraries.Console, new[] { "ConsoleLibrary" }),
        (JyunoLibraries.Math, new[] { "MathLibrary" }),
        (JyunoLibraries.Random, new[] { "RandomLibrary" , "ShuffleLibrary" , "GuidLibrary" }),
        (JyunoLibraries.Time, new[] { "TimeLibrary" , "ClockLibrary" , "StopwatchLibrary" }),
        (JyunoLibraries.Thread, new[] { "ThreadLibrary" , "ThreadingLibrary" }),
    };

    /// <summary>Jyuno 라이브러리의 정적 클래스 (이름으로 찾지 못한 것은 빠짐)</summary>
    public static IReadOnlyList<Type> LibraryTypes(JyunoLibraries libraries)
    {
        var assembly = typeof(Runtime).Assembly;
        List<Type> types = new();
        foreach (string name in essentials.Concat(optional.Where(o => libraries.HasFlag(o.Library)).SelectMany(o => o.Classes)))
            if (assembly.GetType("Jyuno.Library." + name) is Type type)
                types.Add(type);
        return types;
    }

    public static LibraryCatalog Create(JyunoLibraries libraries , IEnumerable<Type>? hostTypes = null , IEnumerable<string>? hostFunctions = null)
    {
        var catalog = new LibraryCatalog();
        catalog.AddPrelude();
        foreach (var type in LibraryTypes(libraries))
            catalog.AddType(type , host: false);
        foreach (var type in hostTypes ?? Array.Empty<Type>())
            catalog.AddType(type , host: true);
        foreach (string name in hostFunctions ?? Array.Empty<string>())
            catalog.AddVariadic(name);
        return catalog;
    }

    void AddPrelude()
    {
        var jyuno = Root.GetOrAdd("Jyuno");
        foreach (string name in new[] { "Add" , "Sub" })
        {
            var member = new LibraryMember(jyuno , name , LibraryMemberKind.Function) { Constexpr = true };
            member.Overloads.Add(new LibraryOverload("auto" , new[] { new LibraryParameter("x" , "auto") , new LibraryParameter("y" , "auto") } , null , true));
            jyuno.Members[name] = member;
        }
    }

    LibraryNamespace NamespaceOf(string fullName)
    {
        var ns = Root;
        foreach (string part in fullName.Split('.'))
            ns = ns.GetOrAdd(part);
        return ns;
    }

    /// <summary>프로그램이 <see cref="Runtime.AddVariadicFunction"/>로 넣는 이름 (<c>Game.Spawn</c>)</summary>
    public void AddVariadic(string fullName)
    {
        int dot = fullName.LastIndexOf('.');
        var ns = dot < 0 ? Root : NamespaceOf(fullName[..dot]);
        string name = fullName[(dot + 1)..];
        if (name.Length is 0 || ns.Members.ContainsKey(name))
            return;
        var member = new LibraryMember(ns , name , LibraryMemberKind.Function) { Host = true };
        member.Overloads.Add(new LibraryOverload("object?" , Array.Empty<LibraryParameter>() , null , false) { Variadic = true });
        ns.Members[name] = member;
    }

    /// <summary><see cref="Runtime.AddType"/>와 같은 규칙으로 정적 클래스를 읽음</summary>
    public void AddType(Type type , bool host = true)
    {
        string nsName = type.GetCustomAttribute<JyunoNamespaceAttribute>()?.Name ?? type.Name;
        var ns = NamespaceOf(nsName);
        foreach (var ext in type.GetCustomAttributes<JyunoExtendsAttribute>())
            if (!ns.ExtendedTypes.Contains(ext.Type))
                ns.ExtendedTypes.Add(ext.Type);
        // 제네릭이 아닌 타입 이름은 파서가 선언(`DateTime d`)으로 읽도록 넘김 (Jyuno 런타임과 같은 규칙)
        foreach (var named in type.GetCustomAttributes<JyunoTypeAttribute>())
            if (!named.Type.IsGenericTypeDefinition)
                ScriptTypeNames.Add(named.Name ?? named.Type.Name);
        bool pure_class = type.GetCustomAttribute<PureAttribute>() is not null;
        var nullability = new NullabilityInfoContext();
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            if (method.IsSpecialName || method.GetCustomAttribute<HiddenAttribute>() is not null)
                continue;
            var parameters = method.GetParameters();
            if (parameters.Any(p => p.ParameterType.IsByRef || p.IsOut || p.ParameterType.IsPointer))
                continue;
            // 실행 문맥(ExecContext)과 타입 모양(TypeShape, Json.Deserialize)은 스크립트가 넘기지 않음
            var visible = parameters.Length > 0 && parameters[0].ParameterType == typeof(Jyuno.Execution.ExecContext) ? parameters[1..] : parameters;
            if (visible.Length > 0 && visible[0].ParameterType == typeof(TypeShape))
                visible = visible[1..];
            List<string> constraints = new();
            if (method.IsGenericMethodDefinition)
            {
                foreach (var g in method.GetGenericArguments())
                {
                    if (g.GetCustomAttribute<NumericAttribute>() is not null)
                        constraints.Add($"{g.Name}: 숫자 타입");
                    else if (g.GetCustomAttribute<IntegralAttribute>() is not null)
                        constraints.Add($"{g.Name}: 정수 타입");
                }
            }
            var overload = new LibraryOverload(
                TypeNames.Show(method.ReturnType , safe(() => nullability.Create(method.ReturnParameter))) ,
                visible.Select(p => new LibraryParameter(p.Name ?? "arg" , TypeNames.Show(p.ParameterType , safe(() => nullability.Create(p))))).ToArray() ,
                method ,
                pure_class || method.GetCustomAttribute<PureAttribute>() is not null) { Constraints = constraints };
            if (!ns.Members.TryGetValue(method.Name , out var member) || member.Kind is not LibraryMemberKind.Function)
                ns.Members[method.Name] = member = new LibraryMember(ns , method.Name , LibraryMemberKind.Function) { Host = host };
            member.Overloads.RemoveAll(o => o.Parameters.Select(p => p.Type).SequenceEqual(overload.Parameters.Select(p => p.Type)));
            member.Overloads.Add(overload);
        }
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            bool constant = field.IsLiteral || field.IsInitOnly && pure_class;
            ns.Members[field.Name] = new LibraryMember(ns , field.Name , constant ? LibraryMemberKind.Constant : LibraryMemberKind.Property) {
                Type = TypeNames.Show(field.FieldType , safe(() => nullability.Create(field))) ,
                Value = constant ? field.GetValue(null) : null ,
                ReadOnly = field.IsInitOnly || field.IsLiteral ,
                Host = host ,
            };
        }
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Static))
        {
            if (property.GetIndexParameters().Length > 0 || property.GetMethod is not { IsPublic: true })
                continue;
            ns.Members[property.Name] = new LibraryMember(ns , property.Name , LibraryMemberKind.Property) {
                Type = TypeNames.Show(property.PropertyType , safe(() => nullability.Create(property))) ,
                ReadOnly = property.SetMethod is not { IsPublic: true } ,
                Host = host ,
            };
        }
    }

    static NullabilityInfo? safe(Func<NullabilityInfo> create)
    {
        try
        {
            return create();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>점으로 나눈 전체 이름의 네임스페이스</summary>
    public LibraryNamespace? FindNamespace(string fullName) => fullName.Length is 0 ? Root : Root.Find(fullName.Split('.'));

    /// <summary>멤버로 부를 수 있는 함수가 있는 네임스페이스들</summary>
    public IEnumerable<LibraryNamespace> ExtensionNamespaces()
    {
        Stack<LibraryNamespace> stack = new();
        stack.Push(Root);
        while (stack.Count > 0)
        {
            var ns = stack.Pop();
            if (ns.ExtendedTypes.Count > 0)
                yield return ns;
            foreach (var inner in ns.Namespaces.Values)
                stack.Push(inner);
        }
    }

    /// <summary>값의 타입(대략)에 멤버로 부를 수 있는 함수. 타입을 모르면 모든 확장 함수</summary>
    public IEnumerable<LibraryMember> ExtensionFunctions(Type? valueType)
    {
        foreach (var ns in ExtensionNamespaces())
        {
            if (valueType is not null && !ns.ExtendedTypes.Any(t => Matches(t , valueType)))
                continue;
            foreach (var member in ns.Members.Values)
                if (member.Kind is LibraryMemberKind.Function && member.Overloads.Any(o => o.Parameters.Count > 0))
                    yield return member;
        }
    }

    static bool Matches(Type extended , Type value)
    {
        if (extended == value)
            return true;
        if (extended == typeof(Array))
            return value.IsArray || value == typeof(Array);
        if (extended.IsGenericTypeDefinition)
            return value.IsGenericType && value.GetGenericTypeDefinition() == extended || value == extended;
        return extended.IsAssignableFrom(value);
    }

    /// <summary>값 타입이 바로 가진 멤버 (<c>s.Length</c>, <c>list.Count</c>, <c>e.Message</c>)</summary>
    public static IEnumerable<(string Name, string Type, string Summary)> ValueMembers(Type? valueType)
    {
        if (valueType is null || valueType == typeof(string))
            yield return ("Length" , "int" , "문자열의 길이");
        if (valueType is null || valueType.IsArray || valueType == typeof(Array))
            yield return ("Length" , "int" , "배열의 길이");
        if (valueType is null || valueType.IsGenericType && valueType.GetGenericTypeDefinition() == typeof(List<>) || valueType == typeof(List<>))
            yield return ("Count" , "int" , "리스트의 원소 개수");
        if (valueType is null || valueType == typeof(JyunoError))
        {
            yield return ("Message" , "string" , "오류 메시지");
            yield return ("Value" , "object?" , "throw로 던진 값 (그 외의 오류는 메시지)");
            yield return ("Line" , "int" , "오류가 난 줄");
        }
        if (valueType is not null && Nullable.GetUnderlyingType(valueType) is not null)
        {
            yield return ("HasValue" , "bool" , "값이 있는지");
            yield return ("Value" , "T" , "값 (null이면 오류)");
        }
    }
}

/// <summary>.NET 타입을 Jyuno의 타입 표기로</summary>
public static class TypeNames
{
    static readonly Dictionary<Type , string> keywords = Keywords.TypeNames.ToDictionary(p => p.Value , p => p.Key);

    public static string Show(Type type , NullabilityInfo? nullability = null)
    {
        if (type == typeof(void))
            return "void";
        if (Nullable.GetUnderlyingType(type) is Type inner)
            return Show(inner) + "?";
        string name = Core(type , nullability);
        if (!type.IsValueType && !type.IsGenericParameter && nullability?.ReadState is NullabilityState.Nullable)
            name += "?";
        return name;
    }

    static string Core(Type type , NullabilityInfo? nullability)
    {
        if (keywords.TryGetValue(type , out var keyword))
            return keyword;
        if (type.IsArray)
            return Show(type.GetElementType()! , nullability?.ElementType) + "[]";
        if (type.IsGenericParameter)
            return type.Name;
        if (type == typeof(JyunoError))
            return "Error";
        if (type == typeof(Jyuno.Execution.JyunoThread))
            return "Thread";
        if (type == typeof(SeededRandom))
            return "Random";
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var args = type.GetGenericArguments();
            string name = definition == typeof(List<>) ? "List"
                : definition.FullName?.StartsWith("System.Func`" , StringComparison.Ordinal) == true ? "Func"
                : definition.FullName?.StartsWith("System.Action`" , StringComparison.Ordinal) == true ? "Action"
                : definition.Name.Split('`')[0];
            var inner = nullability?.GenericTypeArguments;
            return name + "<" + string.Join(", " , args.Select((a , i) => Show(a , inner is not null && i < inner.Length ? inner[i] : null))) + ">";
        }
        if (type == typeof(Action))
            return "Action";
        return type.Name;
    }
}
