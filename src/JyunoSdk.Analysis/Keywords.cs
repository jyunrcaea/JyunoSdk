namespace JyunoSdk.Analysis;

/// <summary>키워드 하나의 설명</summary>
/// <param name="Snippet">LSP 스니펫 (<c>$1</c>, <c>$0</c>), 블록을 여는 키워드만</param>
public sealed record KeywordInfo(string Name , string Summary , string? Example = null , string? Snippet = null)
{
    public string ToMarkdown()
    {
        string text = $"**{Name}** — {Summary}";
        if (Example is not null)
            text += $"\n\n```jyuno\n{Example}\n```";
        return text;
    }
}

/// <summary>Jyuno 2.0의 키워드와 기본 타입 이름</summary>
public static class Keywords
{
    /// <summary>.NET 기본 타입에 대응하는 키워드</summary>
    public static readonly IReadOnlyDictionary<string , Type> TypeNames = new Dictionary<string , Type> {
        ["sbyte"] = typeof(sbyte), ["byte"] = typeof(byte), ["short"] = typeof(short), ["ushort"] = typeof(ushort),
        ["int"] = typeof(int), ["uint"] = typeof(uint), ["long"] = typeof(long), ["ulong"] = typeof(ulong),
        ["float"] = typeof(float), ["double"] = typeof(double), ["decimal"] = typeof(decimal),
        ["char"] = typeof(char), ["bool"] = typeof(bool), ["string"] = typeof(string), ["object"] = typeof(object),
        ["bigint"] = typeof(System.Numerics.BigInteger),
    };

    /// <summary>키워드가 아니지만 타입 자리에 쓰는 이름</summary>
    public static readonly IReadOnlyList<string> GenericTypeNames = new[] {
        "List" , "Func" , "Action" , "Error" ,
        "Dictionary" , "HashSet" , "Queue" , "Stack" , "PriorityQueue" , "KeyValuePair" ,
        "DateTime" , "TimeSpan" , "Stopwatch" , "JsonValue" , "StringBuilder" , "Random" ,
    };

    /// <summary>라이브러리 타입 이름 → .NET 타입 (제네릭은 정의)</summary>
    public static readonly IReadOnlyDictionary<string , Type> LibraryTypes = new Dictionary<string , Type> {
        ["Dictionary"] = typeof(Dictionary<,>), ["HashSet"] = typeof(HashSet<>), ["Queue"] = typeof(Queue<>), ["Stack"] = typeof(Stack<>),
        ["PriorityQueue"] = typeof(Jyuno.Library.PriorityQueue<,>), ["KeyValuePair"] = typeof(KeyValuePair<,>),
        ["DateTime"] = typeof(DateTime), ["TimeSpan"] = typeof(TimeSpan), ["Stopwatch"] = typeof(System.Diagnostics.Stopwatch),
        ["JsonValue"] = typeof(Jyuno.Library.JsonValue), ["StringBuilder"] = typeof(System.Text.StringBuilder),
        ["Random"] = typeof(Jyuno.Library.SeededRandom),
    };

    public static bool IsTypeName(string word) => TypeNames.ContainsKey(word) || word is "void" or "auto";

    /// <summary>Jyuno 렉서의 키워드 (2.0)</summary>
    public static IReadOnlyCollection<string> All => Jyuno.Syntax.Lexer.Keywords;

    public static readonly IReadOnlyDictionary<string , KeywordInfo> Info = new KeywordInfo[] {
        new("if" , "조건이 참이면 블록을 실행합니다. `else if`, `else`를 이어 쓸 수 있습니다." , "if x > 0 {\n    Console.WriteLine \"양수\"\n} else {\n    Console.WriteLine \"0 이하\"\n}" , "if ${1:조건} {\n\t$0\n}"),
        new("else" , "앞의 `if` 조건이 거짓일 때 실행할 블록입니다." , "} else if x == 0 {\n} else {\n}"),
        new("while" , "조건이 참인 동안 블록을 반복합니다." , "while i < 10 { i += 1 }" , "while ${1:조건} {\n\t$0\n}"),
        new("repeat" , "정수 횟수만큼 블록을 반복합니다." , "repeat 3 { Console.WriteLine \"hi\" }" , "repeat ${1:횟수} {\n\t$0\n}"),
        new("for" , "리스트, 배열, 문자열의 원소마다 블록을 실행합니다. 변수는 블록 안에만 있고 반복마다 새 변수입니다." , "for item in items {\n    Console.WriteLine item\n}" , "for ${1:item} in ${2:items} {\n\t$0\n}"),
        new("in" , "`for 변수 in 값`에서 반복할 값 앞에 씁니다."),
        new("break" , "가장 안쪽의 반복(while, repeat, for)을 빠져나갑니다."),
        new("continue" , "가장 안쪽 반복의 다음 바퀴로 넘어갑니다. switch의 `상수 => continue`는 다음 케이스로 이어집니다."),
        new("switch" , "값과 같은 상수의 케이스 하나를 고릅니다. 케이스는 `상수 => 식`이나 `상수 { 본문 }`이고, 상수가 없는 마지막 케이스는 기본값입니다. 값으로도 문장으로도 씁니다." , "name = switch x [\n    1 => \"one\"\n    2 => \"two\"\n    \"more\"\n]" , "switch ${1:값} [\n\t${2:상수} => $0\n]"),
        new("return" , "함수에서 값을 돌려주고 끝냅니다. 파일 최상위의 `return`은 실행 결과가 됩니다." , "return x + y"),
        new("throw" , "아무 값이나 오류로 던집니다. `catch` 안에서 값 없이 쓰면 같은 오류를 다시 던집니다." , "throw \"잘못된 값\""),
        new("try" , "블록에서 난 오류를 `catch`로 잡고, `finally`는 항상 실행합니다. 호스트 예외와 실행 한도는 잡을 수 없습니다." , "try {\n    Risky\n} catch e {\n    Console.WriteLine e.Message\n} finally {\n    Cleanup\n}" , "try {\n\t$1\n} catch ${2:e} {\n\t$0\n}"),
        new("catch" , "`try` 블록의 오류를 받습니다. 변수(`e`)의 `e.Message`, `e.Value`, `e.Line`을 읽을 수 있습니다."),
        new("finally" , "`try`가 끝날 때 항상 실행하는 블록입니다. 안에서는 `return`, `break`, `continue`를 쓸 수 없습니다."),
        new("ttl" , "주어진 초가 지나면 블록을 빠져나갑니다." , "ttl 0.5 {\n    HeavyWork\n}" , "ttl ${1:초} {\n\t$0\n}"),
        new("yield" , "이 블록을 실행하는 동안(부른 함수 안도) 스레드의 일시정지와 중지를 받습니다. 스레드가 없으면 아무 일도 하지 않습니다." , "yield {\n    Wait 1000\n}" , "yield {\n\t$0\n}"),
        new("lock" , "참조 값(리스트, 배열, 문자열 등)이나 프로그램 하나의 잠금으로 블록을 잠급니다. 같은 스레드는 다시 들어갈 수 있습니다." , "lock items {\n    items.Add 1\n}" , "lock ${1:대상} {\n\t$0\n}"),
        new("using" , "네임스페이스의 이름을 앞부분 없이 쓰게 합니다. 파일 맨 위에만 씁니다." , "using Jyuno"),
        new("import" , "다른 파일을 그 줄에서 불러와 실행합니다. 한 파일은 한번만 실행하고, 프로그램이 허용해야 합니다." , "import \"library.uno\""),
        new("namespace" , "함수, 타입, `enum`, 네임스페이스, 상수를 묶습니다. 같은 이름의 네임스페이스는 합쳐집니다." , "namespace Game {\n    void Start { }\n}" , "namespace ${1:Name} {\n\t$0\n}"),
        new("const" , "컴파일할 때 값이 정해지는 상수를 선언합니다." , "const long K = 42"),
        new("constexpr" , "컴파일할 때 정해지는 값입니다. 함수 앞에 쓰면 상수 인자로 부를 때 미리 계산하고, 상수 앞에 쓰면 컬렉션도 상수가 되고, 매개변수 앞에 쓰면 인자로 상수만 받습니다." , "constexpr long Square { long n => n * n }\nconstexpr fibo = [0, 1, 1, 2, 3, 5]\nauto AddConst { constexpr int x, constexpr y => x + y }"),
        new("enum" , "이름을 붙인 상수의 묶음입니다. `Num.One`처럼 읽고, 값은 숫자, char, bool, string입니다. `base = int`를 적으면 그 타입의 값만 넣을 수 있습니다." , "enum Num {\n    One = 1\n    Two = 2\n    4 = Four\n    Five\n}" , "enum ${1:Name} {\n\t$0\n}"),
        new("auto" , "변수는 오른쪽 값의 타입으로 바로 정하고, 함수는 매개변수와 반환 타입을 호출마다 정합니다." , "auto Add { x, y =>\n    return x + y\n}"),
        new("void" , "값을 반환하지 않는 함수입니다." , "void Hello {\n    Console.WriteLine \"hi\"\n}"),
        new("true" , "bool 참 값입니다."),
        new("false" , "bool 거짓 값입니다."),
        new("null" , "값이 없음을 나타냅니다. 물음표가 붙은 타입(`int?`, `string?`)에만 넣을 수 있습니다."),
        new("class" , "클래스를 선언합니다. 본문이 생성자이고, 메서드는 가상 함수입니다. `base = 부모 인자`로 상속합니다." , "class Animal { sound =>\n    string Sound = sound\n    void Speak { Console.WriteLine Sound }\n}" , "class ${1:Name} { ${2:args} =>\n\t$0\n}"),
        new("struct" , "구조체를 선언합니다. 대입하거나 넘길 때 복사되는 값 타입입니다." , "struct Point { x, y =>\n    int X = x\n    int Y = y\n}" , "struct ${1:Name} { ${2:args} =>\n\t$0\n}"),
        new("interface" , "인터페이스를 선언합니다. 메서드의 모양만 적고, 클래스가 `this IShape`로 구현합니다." , "interface IShape {\n    double Area\n}" , "interface ${1:Name} {\n\t$0\n}"),
        new("base" , "클래스 본문에서 `base = 부모 인자`로 부모 클래스를 만들고, 메서드 안에서 `base.M`으로 부모의 메서드를 부릅니다."),
        new("private" , "클래스와 구조체의 멤버를 그 타입 안에서만 쓰게 합니다." , "private int day = 1"),
        new("operator" , "클래스와 구조체 본문에서 연산자를 정의합니다." , "Vec2 operator+ { Vec2 a, Vec2 b => Vec2 (a.X + b.X) (a.Y + b.Y) }"),
        new("this" , "메서드와 생성자 안에서 지금 객체를 가리킵니다. 본문의 `this IA IB`는 구현(인터페이스는 상속)할 인터페이스입니다." , "class Dog {\n    this IShow\n    string Show { return \"dog\" }\n}"),
    }.Concat(TypeNames.Keys.Select(name => new KeywordInfo(name , $"기본 타입 `{name}` (.NET `{TypeNames[name].Name}`)" , $"{name} x"))).ToDictionary(k => k.Name);
}
