using Jyuno;
using Jyuno.Language;

namespace JyunoSdk.Analysis;

/// <summary>
/// 내장 명령어 묶음. Jyuno의 <see cref="JyunoCommandSetup"/> 묶음과 같습니다. (<see cref="CommandGroupsExtensions.ToSetups"/>)
/// </summary>
[Flags]
public enum CommandGroups
{
    Essential = 0,
    Console = 1,
    Math = 2,
    File = 4,
    /// <summary>스크립트 파일 불러오기와 새 인터프리터 (runtime.*, interpret, Jyuno 1.8.0부터)</summary>
    Runtime = 8,
    /// <summary>시간 (datetime, timespan, Jyuno 1.9.0부터)</summary>
    DateTime = 16,
    Default = Essential | Console | Math | DateTime,
    All = Essential | Console | Math | File | Runtime | DateTime
}

public static class CommandGroupsExtensions
{
    /// <summary>묶음에 해당하는 Jyuno의 명령어 묶음들 (필수 명령어는 모든 런타임에 처음부터 있으므로 넣지 않음)</summary>
    public static IEnumerable<JyunoCommandSetup> ToSetups(this CommandGroups groups)
    {
        if (groups.HasFlag(CommandGroups.Console))
            yield return JyunoCommandSetup.Console;
        if (groups.HasFlag(CommandGroups.Math))
            yield return JyunoCommandSetup.Math;
        if (groups.HasFlag(CommandGroups.File))
            yield return JyunoCommandSetup.File;
        if (groups.HasFlag(CommandGroups.Runtime))
            yield return JyunoCommandSetup.Runtime;
        if (groups.HasFlag(CommandGroups.DateTime))
            yield return JyunoCommandSetup.DateTime;
    }

    /// <summary>필수 명령어와 이 묶음들의 명령어가 있는 런타임을 만듭니다.</summary>
    public static Runtime CreateRuntime(this CommandGroups groups)
    {
        Runtime runtime = new();
        runtime.AddCommands(groups.ToSetups());
        return runtime;
    }
}

public enum BuiltinKind
{
    Function,
    Variable,
    Constant
}

public sealed record BuiltinParameter(string Name , string Type , string? Description = null);

/// <summary>Jyuno가 기본으로 제공하는 함수/변수 하나</summary>
public sealed record Builtin(string Name , BuiltinKind Kind , CommandGroups Group , string Description , IReadOnlyList<BuiltinSignature> Signatures)
{
    public bool IsFunction => Kind is BuiltinKind.Function;
    /// <summary>Windows에서만 제공되는지 (console.title)</summary>
    public bool WindowsOnly { get; init; }
    /// <summary>문서가 없는 명령어 (Jyuno에 새로 추가되었지만 SDK에 아직 설명이 없는 경우)</summary>
    public bool Undocumented { get; init; }

    public string GroupName => Group switch {
        CommandGroups.Console => "console",
        CommandGroups.Math => "math",
        CommandGroups.File => "file",
        CommandGroups.Runtime => "runtime",
        CommandGroups.DateTime => "datetime",
        _ => "기본"
    };

    /// <summary>마크다운 설명 (hover, 자동 완성 문서)</summary>
    public string ToMarkdown()
    {
        System.Text.StringBuilder sb = new();
        sb.AppendLine("```jyuno");
        if (Signatures.Count is 0)
            sb.AppendLine(Name);
        foreach (var signature in Signatures)
            sb.AppendLine(signature.Label(Name));
        sb.AppendLine("```");
        sb.AppendLine(Description);
        sb.AppendLine();
        string kind = Kind switch {
            BuiltinKind.Function => "내장 함수",
            BuiltinKind.Constant => "내장 상수",
            _ => "내장 변수"
        };
        sb.Append($"*{kind} · {GroupName} 명령어*");
        if (Group is CommandGroups.File)
            sb.Append(" · 파일을 다룰수 있는 프로그램에서만 제공됨");
        if (Group is CommandGroups.Runtime)
            sb.Append(" · 런타임 명령어를 켠 프로그램에서만 제공됨");
        if (WindowsOnly)
            sb.Append(" · Windows에서만 제공됨");
        return sb.ToString();
    }
}

/// <summary>함수의 호출 형태 하나 (예: <c>add (any) (any) ...</c>)</summary>
public sealed record BuiltinSignature(IReadOnlyList<BuiltinParameter> Parameters , string? Returns = null , bool Variadic = false , string? Description = null)
{
    public string Label(string name)
    {
        System.Text.StringBuilder sb = new(name);
        foreach (var parameter in Parameters)
            sb.Append($" ({parameter.Name}:{parameter.Type})");
        if (Variadic)
            sb.Append(" ...");
        if (Returns is not null)
            sb.Append($" → {Returns}");
        return sb.ToString();
    }
}

/// <summary>
/// 내장 명령어 목록. 이름과 묶음은 참조한 Jyuno 라이브러리에서 직접 읽고, 설명은 SDK가 가지고 있습니다.
/// </summary>
public static class Builtins
{
    static BuiltinParameter P(string name , string type , string? description = null) => new(name , type , description);
    static BuiltinSignature S(string? returns , params BuiltinParameter[] parameters) => new(parameters , returns);
    static BuiltinSignature V(string? returns , params BuiltinParameter[] parameters) => new(parameters , returns , true);

    //설명 (이름 → 종류, 설명, 호출 형태)
    static readonly Dictionary<string , (BuiltinKind Kind, string Description, BuiltinSignature[] Signatures)> docs = with_datetime_docs(with_runtime_docs(with_file_docs(with_more_docs(new() {
        ["null"] = (BuiltinKind.Constant , "값이 없음을 나타내는 상수입니다. Jyuno에서는 void 대신 null을 반환합니다." , Array.Empty<BuiltinSignature>()),
        ["true"] = (BuiltinKind.Constant , "참을 나타내는 상수입니다." , Array.Empty<BuiltinSignature>()),
        ["false"] = (BuiltinKind.Constant , "거짓을 나타내는 상수입니다." , Array.Empty<BuiltinSignature>()),
        ["int"] = (BuiltinKind.Function , "값을 정수(long)로 변환합니다. 인자가 없으면 0을 반환합니다." , new[] { S("int") , S("int" , P("value" , "any")) }),
        ["double"] = (BuiltinKind.Function , "값을 실수(double)로 변환합니다. 인자가 없으면 0.0을 반환합니다." , new[] { S("double") , S("double" , P("value" , "any")) }),
        ["string"] = (BuiltinKind.Function , "값을 문자열로 변환합니다. 인자가 없으면 빈 문자열을 반환합니다." , new[] { S("string") , S("string" , P("value" , "any")) }),
        ["bool"] = (BuiltinKind.Function , "값을 참/거짓으로 변환합니다. (null, false, 0, 빈 문자열은 false)" , new[] { S("bool" , P("value" , "any")) }),
        ["array"] = (BuiltinKind.Function , "주어진 인자를 원소로 하는 배열(C#의 T[])을 만듭니다. 원소 타입이 모두 같다면 그 타입의 배열이 됩니다." , new[] { V("array" , P("item" , "any")) }),
        ["list"] = (BuiltinKind.Function , "주어진 인자를 원소로 하는 리스트(C#의 List<T>)를 만듭니다." , new[] { V("list" , P("item" , "any")) }),
        ["length"] = (BuiltinKind.Function , "문자열의 글자 수, 또는 배열/리스트의 원소 개수를 반환합니다." , new[] { S("int" , P("value" , "string|array|list")) }),
        ["add"] = (BuiltinKind.Function , "주어진 인자를 모두 더합니다. 문자열이 하나라도 있다면 문자열로 이어붙이고, 첫 인자가 배열/리스트라면 나머지 인자를 이어붙인 새 배열/리스트를 반환합니다." , new[] { V("any" , P("a" , "any") , P("b" , "any")) , V("array|list" , P("collection" , "array|list") , P("item" , "any")) }),
        ["sub"] = (BuiltinKind.Function , "뺄셈. 문자열이라면 두번째 문자열을 모두 제거하고, 배열/리스트라면 두번째 인자에 있는 원소를 모두 제거한 새 배열/리스트(차집합)를 반환합니다." , new[] { S("int|double" , P("a" , "int|double") , P("b" , "int|double")) , S("string" , P("text" , "string") , P("remove" , "string")) , S("array|list" , P("collection" , "array|list") , P("remove" , "any")) }),
        ["mul"] = (BuiltinKind.Function , "주어진 인자를 모두 곱합니다. 첫 인자가 문자열이라면 문자열을 원하는 횟수만큼 반복합니다." , new[] { V("int|double" , P("a" , "int|double") , P("b" , "int|double")) , S("string" , P("text" , "string") , P("count" , "int")) }),
        ["div"] = (BuiltinKind.Function , "나눗셈. 첫 인자가 문자열이라면 두번째 인자를 구분자로 나눈 문자열 배열을 반환합니다. (C#의 a.Split(b))" , new[] { S("int|double" , P("a" , "int|double") , P("b" , "int|double")) , S("array" , P("text" , "string") , P("separator" , "string")) }),
        ["mod"] = (BuiltinKind.Function , "나머지를 구합니다." , new[] { S("int|double" , P("a" , "int|double") , P("b" , "int|double")) }),
        ["equal"] = (BuiltinKind.Function , "주어진 인자가 모두 같으면 true를 반환합니다. (1과 1.0은 같음)" , new[] { V("bool" , P("a" , "any") , P("b" , "any")) }),
        ["less"] = (BuiltinKind.Function , "a < b. 인자가 셋 이상이라면 모든 인자가 오름차순인지 검사합니다." , new[] { V("bool" , P("a" , "int|double|string") , P("b" , "int|double|string")) }),
        ["greater"] = (BuiltinKind.Function , "a > b. 인자가 셋 이상이라면 모든 인자가 내림차순인지 검사합니다." , new[] { V("bool" , P("a" , "int|double|string") , P("b" , "int|double|string")) }),
        ["and"] = (BuiltinKind.Function , "인자가 모두 정수라면 비트 AND, 그렇지 않으면 논리 AND입니다. (단락 평가를 하지 않음)" , new[] { V("int|bool" , P("a" , "any") , P("b" , "any")) }),
        ["or"] = (BuiltinKind.Function , "인자가 모두 정수라면 비트 OR, 그렇지 않으면 논리 OR입니다. (단락 평가를 하지 않음)" , new[] { V("int|bool" , P("a" , "any") , P("b" , "any")) }),
        ["not"] = (BuiltinKind.Function , "정수라면 비트 NOT(~a), 그렇지 않으면 논리 NOT(!a)입니다. 정수가 0인지 검사하려면 equal x 0 또는 not (bool x)를 사용하세요." , new[] { S("int|bool" , P("value" , "any")) }),

        ["console.write"] = (BuiltinKind.Function , "콘솔에 출력합니다. 인자가 둘 이상이면 C#의 Console.Write(format, args)처럼 서식 문자열을 사용합니다." , new[] { S(null , P("value" , "any")) , V(null , P("format" , "string") , P("arg" , "any")) }),
        ["console.writeline"] = (BuiltinKind.Function , "콘솔에 출력하고 줄을 바꿉니다. 인자가 둘 이상이면 서식 문자열을 사용합니다." , new[] { S(null) , S(null , P("value" , "any")) , V(null , P("format" , "string") , P("arg" , "any")) }),
        ["console.readline"] = (BuiltinKind.Function , "콘솔에서 한 줄을 입력받습니다." , new[] { S("string") }),
        ["console.read"] = (BuiltinKind.Function , "콘솔에서 한 글자를 입력받습니다." , new[] { S("char") }),
        ["console.clear"] = (BuiltinKind.Function , "콘솔 화면을 지웁니다." , new[] { S(null) }),
        ["console.title"] = (BuiltinKind.Variable , "콘솔 창의 제목입니다. (Windows에서만 제공)" , Array.Empty<BuiltinSignature>()),

        ["math.pi"] = (BuiltinKind.Constant , "원주율 π (3.14159...)" , Array.Empty<BuiltinSignature>()),
        ["math.tau"] = (BuiltinKind.Constant , "τ = 2π (6.28318...)" , Array.Empty<BuiltinSignature>()),
        ["math.nan"] = (BuiltinKind.Constant , "숫자가 아님(NaN). 어떤 값과 비교해도 false입니다." , Array.Empty<BuiltinSignature>()),
        ["math.abs"] = (BuiltinKind.Function , "절댓값을 구합니다." , new[] { S("int|double" , P("value" , "int|double")) }),
        ["math.sin"] = (BuiltinKind.Function , "사인 값을 구합니다. (라디안)" , new[] { S("double" , P("radian" , "double")) }),
        ["math.cos"] = (BuiltinKind.Function , "코사인 값을 구합니다. (라디안)" , new[] { S("double" , P("radian" , "double")) }),
        ["math.tan"] = (BuiltinKind.Function , "탄젠트 값을 구합니다. (라디안)" , new[] { S("double" , P("radian" , "double")) }),
        ["math.pow"] = (BuiltinKind.Function , "거듭제곱(밑^지수)을 구합니다." , new[] { S("double" , P("base" , "double") , P("exponent" , "double")) }),
        ["math.log"] = (BuiltinKind.Function , "상용로그(log10)를 구합니다. 두번째 인자가 있으면 그 값을 밑으로 하는 로그를 구합니다." , new[] { S("double" , P("value" , "double")) , S("double" , P("value" , "double") , P("base" , "double")) }),
        ["math.log2"] = (BuiltinKind.Function , "이진로그(log2)를 구합니다." , new[] { S("double" , P("value" , "double")) }),

        ["file.exist"] = (BuiltinKind.Function , "파일이 존재하는지 확인합니다." , new[] { S("bool" , P("path" , "string")) }),
        ["file.read"] = (BuiltinKind.Function , "파일 내용을 읽습니다. 파일이 없으면 null을 반환합니다." , new[] { S("string" , P("path" , "string")) }),
        ["file.write"] = (BuiltinKind.Function , "파일에 내용을 씁니다." , new[] { S(null , P("path" , "string") , P("content" , "string")) }),
        ["file.remove"] = (BuiltinKind.Function , "파일을 삭제합니다. 파일이 없었다면 false를 반환합니다." , new[] { S("bool" , P("path" , "string")) }),
        ["directory.now"] = (BuiltinKind.Function , "현재 작업 디렉터리 경로를 반환합니다." , new[] { S("string") }),
        ["directory.exist"] = (BuiltinKind.Function , "디렉터리가 존재하는지 확인합니다." , new[] { S("bool" , P("path" , "string")) }),
        ["directory.files"] = (BuiltinKind.Function , "디렉터리 안의 파일 경로 배열을 반환합니다. 경로를 생략하면 현재 디렉터리를 사용합니다." , new[] { S("array") , S("array" , P("path" , "string")) }),
        ["directory.list"] = (BuiltinKind.Function , "디렉터리 안의 하위 디렉터리 경로 배열을 반환합니다. 경로를 생략하면 현재 디렉터리를 사용합니다." , new[] { S("array") , S("array" , P("path" , "string")) }),
        ["directory.move"] = (BuiltinKind.Function , "디렉터리를 이동합니다." , new[] { S("bool" , P("source" , "string") , P("target" , "string")) }),
    }))));

    //Jyuno 1.4.1~1.4.2에서 추가된 난수, 컬렉션(array.*, list.*), 문자열(string.*) 함수
    static Dictionary<string , (BuiltinKind Kind, string Description, BuiltinSignature[] Signatures)> with_more_docs(Dictionary<string , (BuiltinKind Kind, string Description, BuiltinSignature[] Signatures)> d)
    {
        void f(string name , string description , params BuiltinSignature[] signatures) => d[name] = (BuiltinKind.Function , description , signatures);
        const string range_rule = "인자가 없으면 0 이상 1 미만의 실수, max만 있으면 [0, max), min max가 있으면 [min, max)에서 뽑습니다. 인자가 모두 정수면 정수, 실수가 섞이면 실수를 반환합니다.";
        BuiltinSignature[] random = { S("double") , S("int|double" , P("max" , "int|double")) , S("int|double" , P("min" , "int|double") , P("max" , "int|double")) };
        f("math.random" , "빠른 난수(System.Random)를 뽑습니다. " + range_rule , random);
        f("math.csprng" , "암호학적으로 안전한 난수(RandomNumberGenerator)를 뽑습니다. 비밀번호, 토큰처럼 예측할수 없어야 하는 값에 사용하세요. " + range_rule , random);

        foreach (string kind in new[] { "array" , "list" })
        {
            string k = kind , made = kind is "array" ? "배열" : "리스트";
            BuiltinParameter c = P("collection" , "array|list");
            f($"{k}.sort" , "오름차순으로 정렬합니다. 두번째 인자가 참이면 내림차순입니다. 두번째 인자가 함수 값이라면 비교 함수로 정렬합니다. (Jyuno 1.10.0, 비교 함수는 a가 앞이면 음수/같으면 0/뒤면 양수 또는 a가 앞이면 true를 돌려주고, 세번째 인자가 참이면 내림차순) 같은 값의 순서는 유지(안정 정렬)하며, 원래 배열/리스트를 바꾸고 그대로 반환합니다." ,
                S("array|list" , c) , S("array|list" , c , P("descending" , "bool")) , S("array|list" , c , P("comparer" , "func" , "인자 두개(a b)를 받는 함수")) , S("array|list" , c , P("comparer" , "func") , P("descending" , "bool")));
            f($"{k}.map" , "원소마다 함수를 호출한 결과로 새 배열/리스트를 만듭니다. 첫 인자와 같은 종류(배열/리스트)이고, 원소 타입은 결과로 정합니다. (Jyuno 1.10.0)" , S("array|list" , c , P("function" , "func" , "인자 하나를 받는 함수")));
            f($"{k}.filter" , "함수가 참을 돌려준 원소만으로 같은 종류, 같은 원소 타입의 새 배열/리스트를 만듭니다. (Jyuno 1.10.0)" , S("array|list" , c , P("predicate" , "func" , "인자 하나를 받는 함수")));
            f($"{k}.reverse" , "순서를 뒤집습니다. 원래 배열/리스트를 바꾸고 그대로 반환합니다." , S("array|list" , c));
            f($"{k}.shuffle" , "순서를 무작위로 섞습니다. 원래 배열/리스트를 바꾸고 그대로 반환합니다." , S("array|list" , c));
            f($"{k}.contains" , "값과 같은(equal) 원소가 있으면 true를 반환합니다." , S("bool" , c , P("value" , "any")));
            f($"{k}.indexof" , "값과 같은(equal) 첫 원소의 인덱스를 반환합니다. 없으면 -1입니다." , S("int" , c , P("value" , "any")));
            f($"{k}.lastindexof" , "값과 같은(equal) 마지막 원소의 인덱스를 반환합니다. 없으면 -1입니다." , S("int" , c , P("value" , "any")));
            f($"{k}.count" , "값과 같은(equal) 원소의 개수를 반환합니다." , S("int" , c , P("value" , "any")));
            f($"{k}.slice" , "시작 인덱스부터 끝 인덱스 바로 앞까지(끝을 생략하면 마지막까지)의 원소로 새 배열/리스트를 만듭니다." , S("array|list" , c , P("start" , "int")) , S("array|list" , c , P("start" , "int") , P("end" , "int")));
            f($"{k}.join" , "원소를 문자열로 바꿔서 구분자(생략하면 빈 문자열)로 이어붙입니다." , S("string" , c) , S("string" , c , P("separator" , "string")));
            f($"{k}.new" , $"모든 원소가 값(생략하면 null)이고 길이가 length인 {made}을/를 만듭니다." , S(kind , P("length" , "int")) , S(kind , P("length" , "int") , P("value" , "any")));
            f($"{k}.copy" , "같은 종류, 같은 원소 타입의 새 배열/리스트로 복사합니다. (얕은 복사)" , S("array|list" , c));
            f($"{k}.distinct" , "중복된(equal) 원소를 제거한 새 배열/리스트를 반환합니다. 처음 나온 원소를 남깁니다." , S("array|list" , c));
            f($"{k}.binary_search" , "오름차순으로 정렬된 배열/리스트에서 값을 이진 탐색합니다. 찾으면 그 인덱스(같은 값이 여러개면 가장 앞), 없으면 들어갈 위치를 not으로 반전한 음수를 반환합니다." , S("int" , c , P("value" , "any")));
            f($"{k}.fill" , "모든 원소를 값으로 바꿉니다. 원래 배열/리스트를 바꾸고 그대로 반환합니다." , S("array|list" , c , P("value" , "any")));
            f($"{k}.min" , "가장 작은 원소를 반환합니다. (sort와 같은 기준, 빈 배열/리스트는 오류)" , S("any" , c));
            f($"{k}.max" , "가장 큰 원소를 반환합니다. (sort와 같은 기준, 빈 배열/리스트는 오류)" , S("any" , c));
            f($"{k}.sum" , "모든 원소(숫자)를 add와 같이 더합니다. 빈 배열/리스트는 0입니다." , S("int|double" , c));
            f($"{k}.range" , $"시작(생략하면 0)부터 끝 바로 앞까지 간격(생략하면 1)만큼 바뀌는 정수 {made}을/를 만듭니다." , S(kind , P("end" , "int")) , S(kind , P("start" , "int") , P("end" , "int")) , S(kind , P("start" , "int") , P("end" , "int") , P("step" , "int")));
        }
        BuiltinParameter l = P("list" , "list");
        f("list.push" , "리스트 끝에 값들을 추가하고 리스트를 반환합니다. (배열은 길이를 바꿀수 없어 오류)" , V("list" , l , P("value" , "any")));
        f("list.pop" , "마지막 원소를 제거하고, 그 원소를 반환합니다." , S("any" , l));
        f("list.insert" , "인덱스 위치에 값을 끼워넣고 리스트를 반환합니다." , S("list" , l , P("index" , "int") , P("value" , "any")));
        f("list.removeat" , "인덱스 위치의 원소를 제거하고, 그 원소를 반환합니다." , S("any" , l , P("index" , "int")));
        f("list.remove" , "값과 같은(equal) 첫 원소를 제거합니다. 제거했다면 true를 반환합니다." , S("bool" , l , P("value" , "any")));
        f("list.clear" , "모든 원소를 제거하고 리스트를 반환합니다." , S("list" , l));

        BuiltinParameter t = P("text" , "string");
        f("string.concat" , "값들을 문자열로 바꿔서 이어붙입니다. (C#의 string.Concat, null은 빈 문자열)" , V("string" , P("value" , "any")));
        f("string.join" , "값들을 구분자로 이어붙입니다. 값이 배열/리스트 하나라면 그 원소들을 이어붙입니다. (C#의 string.Join)" , V("string" , P("separator" , "string") , P("value" , "any")));
        f("string.format" , "C#의 string.Format처럼 {0}, {1:F2}, {0,5} 자리에 값을 넣습니다. {0}이 첫번째 값입니다." , V("string" , P("format" , "string") , P("arg" , "any")));
        f("string.compare" , "유니코드 순서로 비교해서 a가 앞이면 -1, 같으면 0, 뒤면 1을 반환합니다. (null은 가장 앞)" , S("int" , P("a" , "string") , P("b" , "string")));
        f("string.equals" , "두 문자열이 같은지 비교합니다. 세번째 인자가 참이면 대소문자를 무시합니다." , S("bool" , P("a" , "string") , P("b" , "string")) , S("bool" , P("a" , "string") , P("b" , "string") , P("ignoreCase" , "bool")));
        f("string.isnullorempty" , "값이 null 또는 빈 문자열이면 true를 반환합니다." , S("bool" , P("value" , "string")));
        f("string.isnullorwhitespace" , "값이 null이거나 공백 문자로만 이루어졌다면 true를 반환합니다." , S("bool" , P("value" , "string")));
        f("string.indexof" , "찾을 문자열이 처음 나오는 인덱스를 반환합니다. 없으면 -1입니다." , S("int" , t , P("value" , "string")) , S("int" , t , P("value" , "string") , P("start" , "int")));
        f("string.lastindexof" , "찾을 문자열이 마지막으로 나오는 인덱스를 반환합니다. 없으면 -1입니다." , S("int" , t , P("value" , "string")));
        f("string.contains" , "찾을 문자열이 있으면 true를 반환합니다. (대소문자 구별)" , S("bool" , t , P("value" , "string")));
        f("string.startswith" , "값으로 시작하면 true를 반환합니다." , S("bool" , t , P("value" , "string")));
        f("string.endswith" , "값으로 끝나면 true를 반환합니다." , S("bool" , t , P("value" , "string")));
        f("string.replace" , "바꿀 문자열을 모두 새 문자열로 바꿉니다. 새 문자열이 null이면 제거합니다." , S("string" , t , P("old" , "string") , P("new" , "string")));
        f("string.substring" , "시작 인덱스부터 길이만큼(생략하면 끝까지)의 문자열을 반환합니다." , S("string" , t , P("start" , "int")) , S("string" , t , P("start" , "int") , P("length" , "int")));
        f("string.insert" , "인덱스 위치에 값을 끼워넣은 문자열을 반환합니다." , S("string" , t , P("index" , "int") , P("value" , "string")));
        f("string.remove" , "시작 인덱스부터 개수만큼(생략하면 끝까지)의 글자를 제거한 문자열을 반환합니다." , S("string" , t , P("start" , "int")) , S("string" , t , P("start" , "int") , P("count" , "int")));
        f("string.toupper" , "대문자로 바꾼 문자열을 반환합니다. (문화권과 무관)" , S("string" , t));
        f("string.tolower" , "소문자로 바꾼 문자열을 반환합니다. (문화권과 무관)" , S("string" , t));
        f("string.trim" , "양쪽의 공백 문자(또는 두번째 인자에 있는 글자들)를 제거합니다." , S("string" , t) , S("string" , t , P("chars" , "string")));
        f("string.trimstart" , "앞쪽의 공백 문자(또는 두번째 인자에 있는 글자들)를 제거합니다." , S("string" , t) , S("string" , t , P("chars" , "string")));
        f("string.trimend" , "뒤쪽의 공백 문자(또는 두번째 인자에 있는 글자들)를 제거합니다." , S("string" , t) , S("string" , t , P("chars" , "string")));
        f("string.padleft" , "길이가 될때까지 앞쪽에 글자(생략하면 공백)를 채웁니다." , S("string" , t , P("width" , "int")) , S("string" , t , P("width" , "int") , P("char" , "string")));
        f("string.padright" , "길이가 될때까지 뒤쪽에 글자(생략하면 공백)를 채웁니다." , S("string" , t , P("width" , "int")) , S("string" , t , P("width" , "int") , P("char" , "string")));
        f("string.split" , "구분자로 나눈 문자열 배열을 반환합니다. 구분자를 생략하면 공백 문자마다 나눕니다." , S("array" , t) , S("array" , t , P("separator" , "string")));
        f("string.tochararray" , "한 글자씩 나눈 문자열 배열을 반환합니다." , S("array" , t));
        f("string.charcode" , "인덱스(생략하면 0) 위치 글자의 UTF-16 코드를 반환합니다." , S("int" , t) , S("int" , t , P("index" , "int")));
        f("string.fromcharcode" , "UTF-16 코드(0 ~ 65535)들로 문자열을 만듭니다." , V("string" , P("code" , "int")));
        return d;
    }

    //Jyuno 1.7.1에서 추가된 경로(path.*), 파일(file.*), 디렉토리(directory.*) 명령어
    static Dictionary<string , (BuiltinKind Kind, string Description, BuiltinSignature[] Signatures)> with_file_docs(Dictionary<string , (BuiltinKind Kind, string Description, BuiltinSignature[] Signatures)> d)
    {
        void f(string name , string description , params BuiltinSignature[] signatures) => d[name] = (BuiltinKind.Function , description , signatures);
        void c(string name , string description) => d[name] = (BuiltinKind.Constant , description , Array.Empty<BuiltinSignature>());
        BuiltinParameter path = P("path" , "string") , source = P("source" , "string") , target = P("target" , "string");
        const string time = "Unix 시간(1970-01-01 UTC부터의 밀리초) 정수로 반환합니다.";

        c("path.sep" , "운영체제의 경로 구분자입니다. (Windows는 \\, 그 밖에는 /)");
        c("path.altsep" , "운영체제의 보조 경로 구분자입니다. (/)");
        c("path.pathsep" , "환경 변수(PATH 등)에서 경로를 나누는 문자입니다. (Windows는 ;, 그 밖에는 :)");
        c("path.volsep" , "드라이브 볼륨 구분자입니다. (Windows는 :, 그 밖에는 /)");
        f("path.combine" , "경로 조각들을 하나로 합칩니다. 루트로 시작하는 조각이 있으면 그 앞의 조각은 버립니다. (C#의 Path.Combine)" , V("string" , path));
        f("path.join" , "경로 조각들을 루트 여부와 관계없이 구분자로 이어붙입니다. (C#의 Path.Join)" , V("string" , path));
        f("path.filename" , "확장자를 포함한 파일 이름을 반환합니다." , S("string" , path));
        f("path.filenamewithoutext" , "확장자를 뺀 파일 이름을 반환합니다." , S("string" , path));
        f("path.extension" , "'.'을 포함한 확장자를 반환합니다. 없으면 빈 문자열입니다." , S("string" , path));
        f("path.directory" , "디렉터리 부분을 반환합니다. 루트라면 null입니다." , S("string" , path));
        f("path.root" , "경로의 루트를 반환합니다. 상대 경로라면 빈 문자열입니다." , S("string" , path));
        f("path.full" , "절대 경로로 바꿉니다. 기준 경로를 생략하면 현재 디렉터리를 기준으로 합니다." , S("string" , path) , S("string" , path , P("base" , "string")));
        f("path.relative" , "기준 경로에서 대상 경로로 가는 상대 경로를 반환합니다. 기준 경로를 생략하면 현재 디렉터리를 기준으로 합니다." , S("string" , target) , S("string" , P("base" , "string") , target));
        f("path.changeext" , "확장자를 바꿉니다. 확장자가 null이면 확장자를 제거합니다." , S("string" , path , P("extension" , "string")));
        f("path.hasext" , "확장자가 있는지 확인합니다." , S("bool" , path));
        f("path.isrooted" , "경로가 루트로 시작하는지 확인합니다." , S("bool" , path));
        f("path.isfullyqualified" , "경로가 드라이브/루트까지 완전히 지정되었는지 확인합니다." , S("bool" , path));
        f("path.endsinsep" , "경로가 디렉터리 구분자로 끝나는지 확인합니다." , S("bool" , path));
        f("path.trimsep" , "경로 끝의 디렉터리 구분자 하나를 제거합니다. (루트는 그대로)" , S("string" , path));
        f("path.temp" , "시스템의 임시 디렉터리 경로를 반환합니다. (구분자로 끝남)" , S("string"));
        f("path.tempfile" , "임시 디렉터리에 빈 파일을 만들고 그 경로를 반환합니다." , S("string"));
        f("path.randomname" , "무작위 파일/디렉터리 이름을 만듭니다. (파일을 만들지 않음)" , S("string"));

        f("file.append" , "파일 끝에 내용을 이어 씁니다. 파일이 없으면 만듭니다." , S(null , path , P("content" , "string")));
        f("file.readlines" , "파일을 줄 단위로 읽어 문자열 배열로 반환합니다. 파일이 없으면 null을 반환합니다." , S("array" , path));
        f("file.writelines" , "배열/리스트(또는 여러 인자)의 값을 한 줄씩 파일에 씁니다. 이미 파일이 있으면 덮어씁니다." , S(null , path , P("lines" , "array|list")) , V(null , path , P("line" , "any")));
        f("file.appendlines" , "배열/리스트(또는 여러 인자)의 값을 한 줄씩 파일 끝에 추가합니다." , S(null , path , P("lines" , "array|list")) , V(null , path , P("line" , "any")));
        f("file.readbytes" , "파일을 바이트(0 ~ 255 정수) 배열로 읽습니다. 파일이 없으면 null을 반환합니다." , S("array" , path));
        f("file.writebytes" , "정수 배열/리스트(또는 여러 정수 인자, 0 ~ 255)를 파일에 씁니다. 이미 파일이 있으면 덮어씁니다." , S(null , path , P("bytes" , "array|list")) , V(null , path , P("byte" , "int")));
        f("file.appendbytes" , "정수 배열/리스트(또는 여러 정수 인자, 0 ~ 255)를 파일 끝에 추가합니다." , S(null , path , P("bytes" , "array|list")) , V(null , path , P("byte" , "int")));
        f("file.copy" , "파일을 복사합니다. 세번째 인자가 참이면 이미 있는 파일을 덮어씁니다." , S("bool" , source , target) , S("bool" , source , target , P("overwrite" , "bool")));
        f("file.move" , "파일을 이동하거나 이름을 바꿉니다. 세번째 인자가 참이면 이미 있는 파일을 덮어씁니다." , S("bool" , source , target) , S("bool" , source , target , P("overwrite" , "bool")));
        f("file.replace" , "대상 파일을 원본 파일로 바꿉니다. 백업 경로를 주면 원래 대상 파일을 그곳으로 옮깁니다." , S("bool" , source , target) , S("bool" , source , target , P("backup" , "string")));
        f("file.size" , "파일 크기(바이트)를 반환합니다." , S("int" , path));
        f("file.touch" , "파일이 없으면 빈 파일을 만들고, 있으면 수정 시각을 지금으로 바꿉니다." , S(null , path));
        f("file.createdtime" , "파일을 만든 시각을 " + time , S("int" , path));
        f("file.modifiedtime" , "파일을 마지막으로 수정한 시각을 " + time , S("int" , path));
        f("file.accessedtime" , "파일에 마지막으로 접근한 시각을 " + time , S("int" , path));
        f("file.isreadonly" , "파일이 읽기 전용인지 확인합니다." , S("bool" , path));
        f("file.setreadonly" , "파일의 읽기 전용 속성을 켜거나 끕니다." , S(null , path , P("readonly" , "bool")));

        BuiltinParameter pattern = P("pattern" , "string" , "* 와 ? 를 쓸수 있는 이름 패턴") , recursive = P("recursive" , "bool" , "하위 디렉터리까지 찾을지");
        BuiltinSignature[] listing = { S("array") , S("array" , path) , S("array" , path , pattern) , S("array" , path , pattern , recursive) };
        f("directory.files" , "디렉터리 안의 파일 경로 배열을 반환합니다. 경로를 생략하면 현재 디렉터리를 사용하고, 디렉터리가 없으면 false를 반환합니다." , listing);
        f("directory.list" , "디렉터리 안의 하위 디렉터리 경로 배열을 반환합니다. 경로를 생략하면 현재 디렉터리를 사용하고, 디렉터리가 없으면 false를 반환합니다." , listing);
        f("directory.entries" , "디렉터리 안의 파일과 하위 디렉터리 경로 배열을 반환합니다. 경로를 생략하면 현재 디렉터리를 사용하고, 디렉터리가 없으면 false를 반환합니다." , listing);
        f("directory.cd" , "현재 작업 디렉터리를 바꾸고 새 경로를 반환합니다. (프로세스 전체에 적용)" , S("string" , path));
        f("directory.create" , "디렉터리를(필요하면 상위 디렉터리까지) 만들고 전체 경로를 반환합니다." , S("string" , path));
        f("directory.remove" , "디렉터리를 삭제합니다. 두번째 인자가 참이면 안의 항목도 모두 삭제합니다. 디렉터리가 없었다면 false를 반환합니다." , S("bool" , path) , S("bool" , path , recursive));
        f("directory.copy" , "디렉터리와 안의 항목을 모두 복사합니다. 세번째 인자가 참이면 이미 있는 파일을 덮어씁니다." , S("bool" , source , target) , S("bool" , source , target , P("overwrite" , "bool")));
        f("directory.parent" , "상위 디렉터리의 전체 경로를 반환합니다. 루트라면 null입니다." , S("string" , path));
        f("directory.root" , "경로의 루트 디렉터리를 반환합니다." , S("string" , path));
        f("directory.isempty" , "디렉터리가 비어 있는지 확인합니다." , S("bool" , path));
        f("directory.createdtime" , "디렉터리를 만든 시각을 " + time , S("int" , path));
        f("directory.modifiedtime" , "디렉터리를 마지막으로 수정한 시각을 " + time , S("int" , path));
        f("directory.accessedtime" , "디렉터리에 마지막으로 접근한 시각을 " + time , S("int" , path));
        return d;
    }

    //Jyuno 1.8.0의 런타임 명령어 (JyunoCommandSetup.Runtime)
    static Dictionary<string , (BuiltinKind Kind, string Description, BuiltinSignature[] Signatures)> with_runtime_docs(Dictionary<string , (BuiltinKind Kind, string Description, BuiltinSignature[] Signatures)> d)
    {
        const string relative = "상대 경로는 이 줄이 있는 스크립트 파일의 디렉터리를 기준으로 찾습니다. (불러온 파일 안이라면 그 파일, 프로그램이 스크립트 경로를 알려주지 않았다면 현재 작업 디렉터리)";
        BuiltinParameter path = P("path" , "string");
        d["runtime.load"] = (BuiltinKind.Function , "스크립트 파일을 불러와서 지금 인터프리터의 최상위 영역에서 실행합니다. 파일이 만든 함수/변수/구조체를 불러온 뒤에 그대로 쓸수 있고, 불러온 파일이 return한 값을 반환합니다. " + relative , new[] { S("any" , path) });
        d["runtime.exit"] = (BuiltinKind.Function , "함수나 불러온 파일 안에서도 지금 인터프리터를 바로 끝냅니다. 인터프리터는 최상위에서 return한 것처럼 값(생략하면 null)을 돌려줍니다. catch로 잡을수 없고 ttl 블록도 그대로 빠져나갑니다." , new[] { S(null) , S(null , P("value" , "any")) });
        d["runtime.memorylimit"] = (BuiltinKind.Variable , "지금 인터프리터의 메모리 한도입니다. (바이트, 0이면 제한 없음, 읽기 전용)" , Array.Empty<BuiltinSignature>());
        d["runtime.interpreters"] = (BuiltinKind.Variable , "같은 런타임의 인터프리터 목록입니다. (interpret 값의 리스트, 만든 순서, 읽기 전용)" , Array.Empty<BuiltinSignature>());
        d["interpret"] = (BuiltinKind.Function , "같은 런타임에 새 인터프리터를 만들고, 그 인터프리터를 가리키는 구조체 값을 반환합니다. (아직 실행하지 않음) " +
            "멤버: run(다른 스레드에서 실행 시작), running(실행중인지), error(오류 메시지, 성공이면 null), return(반환값), await(끝날 때까지 기다림), id(만든 순서), file(스크립트의 절대 경로). " + relative , new[] { S("struct" , path) });
        return d;
    }

    //Jyuno 1.9.0의 시간 명령어 (JyunoCommandSetup.DateTime)
    static Dictionary<string , (BuiltinKind Kind, string Description, BuiltinSignature[] Signatures)> with_datetime_docs(Dictionary<string , (BuiltinKind Kind, string Description, BuiltinSignature[] Signatures)> d)
    {
        const string members = "필드: year, month, day, hour, minute, second, millisecond, ticks, kind('local', 'utc', 'unspecified'), dayofweek(일요일 0), dayofyear. " +
            "함수: add, subtract, addyears, addmonths, adddays, addhours, addminutes, addseconds, addmilliseconds, addticks, date, timeofday, tolocal, touniversal, specifykind, tounixtimeseconds, tounixtimemilliseconds, tostring (형식). " +
            "연산자: datetime + timespan, datetime - datetime(→ timespan), datetime - timespan, ==, <, > 등. 값을 바꿀수 없고, 함수는 새 값을 돌려줍니다.";
        const string span_members = "필드: days, hours, minutes, seconds, milliseconds, ticks, totaldays, totalhours, totalminutes, totalseconds, totalmilliseconds. " +
            "함수: add, subtract, negate, duration, multiply, divide, tostring (형식). 연산자: + - (timespan끼리), * / (숫자), timespan / timespan(→ 실수), 단항 -, ==, < 등.";
        BuiltinParameter text = P("text" , "string"), format = P("format" , "string"), kind = P("kind" , "string" , "'local', 'utc', 'unspecified'");
        BuiltinParameter year = P("year" , "int"), month = P("month" , "int"), day = P("day" , "int"), hour = P("hour" , "int"), minute = P("minute" , "int"), second = P("second" , "int");
        d["datetime"] = (BuiltinKind.Function , "날짜와 시각(C#의 DateTime) 값을 만듭니다. 인자가 없으면 0001-01-01 00:00:00이고, 마지막에 종류를 넣을수 있습니다. (기본 'unspecified') " + members ,
            new[] { S("datetime") , S("datetime" , P("ticks" , "int")) , S("datetime" , year , month , day) , S("datetime" , year , month , day , hour , minute , second) , S("datetime" , year , month , day , hour , minute , second , P("millisecond" , "int")) , S("datetime" , year , month , day , kind) });
        d["datetime.now"] = (BuiltinKind.Variable , "지금 이 컴퓨터의 시각입니다. (종류 'local', 읽기 전용)" , Array.Empty<BuiltinSignature>());
        d["datetime.utcnow"] = (BuiltinKind.Variable , "지금 UTC 시각입니다. (종류 'utc', 읽기 전용)" , Array.Empty<BuiltinSignature>());
        d["datetime.today"] = (BuiltinKind.Variable , "오늘 날짜의 0시입니다. (종류 'local', 읽기 전용)" , Array.Empty<BuiltinSignature>());
        d["datetime.min"] = (BuiltinKind.Variable , "가장 이른 시각 0001-01-01 00:00:00입니다. (읽기 전용)" , Array.Empty<BuiltinSignature>());
        d["datetime.max"] = (BuiltinKind.Variable , "가장 늦은 시각 9999-12-31 23:59:59.9999999입니다. (읽기 전용)" , Array.Empty<BuiltinSignature>());
        d["datetime.unixepoch"] = (BuiltinKind.Variable , "유닉스 시간의 기준 1970-01-01 00:00:00 UTC입니다. (읽기 전용)" , Array.Empty<BuiltinSignature>());
        d["datetime.parse"] = (BuiltinKind.Function , "문자열을 날짜/시각으로 읽습니다. 형식을 주면 그 형식(C#의 ParseExact)으로만 읽고, 문화권과 관계없이 읽으며 'Z'나 시간대가 붙어 있다면 종류를 살립니다. 읽을수 없으면 오류입니다." , new[] { S("datetime" , text) , S("datetime" , text , format) });
        d["datetime.tryparse"] = (BuiltinKind.Function , "datetime.parse와 같지만 읽을수 없으면 null을 반환합니다." , new[] { S("datetime|null" , text) , S("datetime|null" , text , format) });
        d["datetime.fromunixtimeseconds"] = (BuiltinKind.Function , "유닉스 시간(초)을 UTC 시각으로 바꿉니다." , new[] { S("datetime" , P("seconds" , "int")) });
        d["datetime.fromunixtimemilliseconds"] = (BuiltinKind.Function , "유닉스 시간(밀리초)을 UTC 시각으로 바꿉니다." , new[] { S("datetime" , P("milliseconds" , "int")) });
        d["datetime.isleapyear"] = (BuiltinKind.Function , "윤년인지 확인합니다." , new[] { S("bool" , year) });
        d["datetime.daysinmonth"] = (BuiltinKind.Function , "그 달의 날 수를 반환합니다." , new[] { S("int" , year , month) });
        d["timespan"] = (BuiltinKind.Function , "시간 간격(C#의 TimeSpan) 값을 만듭니다. 인자가 없으면 0입니다. " + span_members ,
            new[] { S("timespan") , S("timespan" , P("ticks" , "int")) , S("timespan" , P("hours" , "int") , P("minutes" , "int") , P("seconds" , "int")) , S("timespan" , P("days" , "int") , P("hours" , "int") , P("minutes" , "int") , P("seconds" , "int")) , S("timespan" , P("days" , "int") , P("hours" , "int") , P("minutes" , "int") , P("seconds" , "int") , P("milliseconds" , "int")) });
        d["timespan.zero"] = (BuiltinKind.Variable , "길이가 0인 시간 간격입니다. (읽기 전용)" , Array.Empty<BuiltinSignature>());
        d["timespan.min"] = (BuiltinKind.Variable , "가장 짧은(음수) 시간 간격입니다. (읽기 전용)" , Array.Empty<BuiltinSignature>());
        d["timespan.max"] = (BuiltinKind.Variable , "가장 긴 시간 간격입니다. (읽기 전용)" , Array.Empty<BuiltinSignature>());
        foreach (var (unit , name) in new[] { ("days" , "일") , ("hours" , "시간") , ("minutes" , "분") , ("seconds" , "초") , ("milliseconds" , "밀리초") , ("ticks" , "틱(100나노초)") })
            d["timespan.from" + unit] = (BuiltinKind.Function , $"{name} 단위의 양을 시간 간격으로 바꿉니다. 실수는 가장 가까운 틱으로 반올림합니다." , new[] { S("timespan" , P(unit , unit is "ticks" ? "int" : "int|double")) });
        d["timespan.parse"] = (BuiltinKind.Function , "문자열을 시간 간격으로 읽습니다. ('[-][일.]시:분[:초[.소수]]', 형식을 주면 C#의 ParseExact) 읽을수 없으면 오류입니다." , new[] { S("timespan" , text) , S("timespan" , text , format) });
        d["timespan.tryparse"] = (BuiltinKind.Function , "timespan.parse와 같지만 읽을수 없으면 null을 반환합니다." , new[] { S("timespan|null" , text) , S("timespan|null" , text , format) });
        return d;
    }

    static readonly Lazy<IReadOnlyDictionary<string , Builtin>> all = new(Load);

    /// <summary>모든 내장 명령어 (모든 묶음)</summary>
    public static IReadOnlyDictionary<string , Builtin> All => all.Value;

    public static bool TryGet(string name , out Builtin builtin) => All.TryGetValue(name , out builtin!);

    /// <summary>주어진 묶음에서 제공되는 내장 명령어</summary>
    public static IEnumerable<Builtin> In(CommandGroups groups) => All.Values.Where(b => b.Group is CommandGroups.Essential || groups.HasFlag(b.Group));

    static IReadOnlyDictionary<string , Builtin> Load()
    {
        Dictionary<string , Builtin> result = new();
        //묶음 하나만 추가한 런타임의 전역 이름에서 읽음 (필수 명령어는 모든 런타임에 있으므로 먼저 넣은 필수 명령어로 남음)
        void add(CommandGroups group)
        {
            foreach (var (name , global) in group.CreateRuntime().GetGlobals())
            {
                if (result.ContainsKey(name))
                    continue;
                BuiltinKind kind = global.Kind switch { Jyuno.Analysis.GlobalKind.Function => BuiltinKind.Function , Jyuno.Analysis.GlobalKind.Constant => BuiltinKind.Constant , _ => BuiltinKind.Variable };
                if (docs.TryGetValue(name , out var doc))
                    result[name] = new(name , doc.Kind , group , doc.Description , doc.Signatures);
                else
                    result[name] = new(name , kind , group , "Jyuno 내장 명령어입니다." , Array.Empty<BuiltinSignature>()) { Undocumented = true };
            }
        }
        foreach (CommandGroups group in new[] { CommandGroups.Essential , CommandGroups.Console , CommandGroups.Math , CommandGroups.File , CommandGroups.Runtime , CommandGroups.DateTime })
            add(group);
        //console.title은 Windows에서만 추가되지만, 다른 운영체제에서도 문서는 보여줌
        if (!result.ContainsKey("console.title"))
        {
            var doc = docs["console.title"];
            result["console.title"] = new("console.title" , doc.Kind , CommandGroups.Console , doc.Description , doc.Signatures) { WindowsOnly = true };
        }
        else
        {
            result["console.title"] = result["console.title"] with { WindowsOnly = true };
        }
        return result;
    }

    /// <summary>문서에는 있지만 참조한 Jyuno에는 없는 이름 (테스트용)</summary>
    public static IEnumerable<string> DocumentedNames => docs.Keys;
}
