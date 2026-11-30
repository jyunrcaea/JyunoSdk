using System.Diagnostics;
using Jyuno;
using JyunoSdk.NativeJs;

namespace JyunoSdk.Tests;

//함수 값(Jyuno 1.10.0)이 Native JS에서 인터프리터와 같은 결과를 내는지 비교 (node가 있을 때만)
//인자 자리의 함수 이름은 값, 식 맨 앞은 호출, '@이름'은 어디서든 값
//Jyuno 1.10.1 이상이 필요: dotnet test -p:JyunoSource=../Jyuno/Jyuno.csproj
[Collection("Console")]
public class NativeJsFunctionValueTests
{
    const string Common = @"
func twice
  param n
  return n * 2
endfunc
func apply
  param fn
  param v
  return fn v
endfunc
func hello
  console.writeline 'hello'
endfunc
func bye
  console.writeline 'bye'
endfunc
";
    const string Counter = @"
struct counter
  n = 0
  func inc
    n += 1
    return n
  endfunc
  handler = @inc
  all = list @inc
endstruct
";
    const string Words = @"
words = list 'banana' 'kiwi' 'apple' 'fig' 'cherry'
func by_length
  param a
  param b
  return (length a) - (length b)
endfunc
func shorter
  param a
  param b
  return (length a) < (length b)
endfunc
";

    static object[] P(string name , string code) => new object[] { name , Script.Lines(Common + code) };

    public static IEnumerable<object[]> Programs() => new[] {
        //──────── 인자 자리와 식 맨 앞 ────────
        P("ArgumentPosition" , @"
console.writeline (apply twice 3)
console.writeline (apply twice (twice 3))
apply console.writeline 'host'
console.writeline (apply string.toupper 'up')
console.writeline (apply length 'four')"),
        P("HeadPosition_StillCalls" , @"
func seven
  return 7
endfunc
x = seven
console.writeline x
l = list
console.writeline (length l)
y = twice 4
console.writeline y
if seven == 7
  console.writeline 'head'
end
console.writeline (string seven)"),
        P("At_ReadsValue" , @"
f = @twice
console.writeline (f 5)
g = @f
console.writeline (g 6)
console.writeline (string @twice)
x = 5
y = @x
console.writeline y
console.writeline (@x + 1)
local z = @twice
console.writeline (z 7)"),
        P("VariableHoldingFunction_IsCalledAtHead" , @"
f = @hello
f
handlers = list hello bye
for h handlers
  h
end
first = handlers 0
first
g = @twice
console.writeline (g 4)
v = g 5
console.writeline v
console.writeline ((g 3) + 1)"),
        P("ParameterHoldingFunction" , @"
func call0
  param fn
  return fn
endfunc
func seven
  return 7
endfunc
func apply2
  param fn
  param a
  param b
  return fn (fn a b) b
endfunc
func add_pair
  param a
  param b
  return a + b
endfunc
console.writeline (call0 seven)
console.writeline (call0 @seven)
console.writeline (call0 5)
console.writeline (apply2 add_pair 1 2)
console.writeline (apply2 add 1 2)"),
        P("Reassign" , @"
f = @twice
f = 3
console.writeline f
f = @hello
f
f = list 1 2
console.writeline (f 1)
func twice
  param n
  return n * 3
endfunc
console.writeline (twice 4)"),
        P("RedefinedFunction_KeepsOldValue" , @"
f = @twice
func twice
  param n
  return n * 3
endfunc
console.writeline (f 4)
console.writeline (twice 4)"),
        //──────── 비교, 문자열, 연산 ────────
        P("Equality" , @"
f = @twice
console.writeline (@twice == @twice)
console.writeline (@twice == @apply)
console.writeline (equal f twice)
console.writeline (@f == @twice)
console.writeline (@f != @apply)
l = list twice hello
console.writeline ((l 0) == @twice)
console.writeline (@console.writeline == @console.writeline)
console.writeline (@array.sort == @array.sort)
console.writeline (array.indexof l hello)
console.writeline (list.contains l bye)"),
        P("ToString" , @"
struct person
  param name
endstruct
console.writeline (string twice)
console.writeline (string @console.writeline)
console.writeline (string person)
console.writeline (string (list twice person))
console.writeline (string @string.toupper)
console.writeline (string @array.sort)
console.writeline twice
console.writeline (string.format '{0}!' twice)
console.writeline (list.join (list twice bye) ', ')"),
        P("Condition" , @"
f = @twice
if @f
  console.writeline 'yes'
end
console.writeline (!@f)
console.writeline (bool twice)"),
        P("Throw_FunctionValue" , @"
func thrower
  throw @thrower
endfunc
try
  thrower
catch e
  console.writeline (@e == @thrower)
tried"),
        //──────── 클로저 ────────
        P("Closure_KeepsDefiningScope" , @"
func make_adder
  param n
  func add_n
    param x
    return x + n
  endfunc
  return @add_n
endfunc
add5 = make_adder 5
add7 = make_adder 7
console.writeline (add5 10)
console.writeline (add7 10)
console.writeline (add5 1)
console.writeline (@add5 == @add7)
console.writeline (string add5)"),
        P("Closure_SharesOuterVariable" , @"
func make_counter
  count = 0
  func next
    count += 1
    return count
  endfunc
  return @next
endfunc
a = make_counter
b = make_counter
a
a
console.writeline (a)
console.writeline (b)"),
        P("Recursion_ThroughValue" , @"
func fact
  param n
  if n < 2
    return 1
  end
  return n * (apply fact (n - 1))
endfunc
console.writeline (fact 10)"),
        //──────── 구조체 ────────
        P("StructMethodValue_IsBound" , Counter + @"
c = counter
inc = @c.inc
inc
inc
console.writeline c.n
d = c
inc
console.writeline c.n
console.writeline d.n
console.writeline (string inc)
console.writeline (@c.inc == @c.inc)
console.writeline (@c.inc == @d.inc)"),
        P("StructCopy_RebindsSelfBoundValues" , Counter + @"
c = counter
c.handler
c.handler
console.writeline c.n
h = c.all 0
h
console.writeline c.n
d = c
d.handler
g = d.all 0
g
console.writeline c.n
console.writeline d.n
console.writeline (@d.handler == @d.inc)
console.writeline (@d.handler == @c.inc)
console.writeline (c == d)
d.n = c.n
console.writeline (c == d)
console.writeline (string c)"),
        P("StructField_HoldingOutsideFunction" , @"
struct holder
  param f
endstruct
x = holder twice
y = x
console.writeline (x == y)
console.writeline (@x.f == @y.f)
console.writeline (x.f 4)
console.writeline (string x)
z = holder bye
console.writeline (x == z)"),
        P("StructMethod_ReturnsOwnMethod" , @"
struct box
  param v
  func get
    return v
  endfunc
  func getter
    return @get
  endfunc
  func scale
    param x
    return x * v
  endfunc
endstruct
b = box 3
g = b.getter
console.writeline (g)
console.writeline (array.map (array 1 2 3) b.scale)
k = box 10
console.writeline (array.map (array 1 2) @k.scale)"),
        P("StructInCollection_WithMethodValues" , Counter + @"
cs = list counter counter
first = cs 0
first.handler
console.writeline first.n
console.writeline ((cs 0) == (cs 1))
console.writeline (array.map (array 1 2) counter)"),
        P("StructConstructorValue" , @"
struct pt
  param x
endstruct
make = @pt
p = make 4
console.writeline p.x
console.writeline (@pt == @make)
console.writeline (string (apply pt 7))"),
        //──────── 함수를 받는 내장 함수 ────────
        P("Sort_WithNumberComparer" , Words + @"
array.sort words by_length
console.writeline (list.join words ',')
array.sort words by_length true
console.writeline (list.join words ',')"),
        P("Sort_WithBoolComparer" , Words + @"
list.sort words shorter
console.writeline (list.join words ',')
list.sort words shorter true
console.writeline (list.join words ',')"),
        P("Sort_WithHostComparer" , Words + @"
array.sort words string.compare
console.writeline (list.join words ',')"),
        P("Sort_ReturnsSameCollection" , @"
func desc
  param a
  param b
  return b - a
endfunc
a = array 3 1 2
b = array.sort a desc
console.writeline (list.join a ',')
console.writeline (@a == @b)
try
  a 0 'x'
catch e
  console.writeline e
tried"),
        P("Sort_WithoutFunction_IsUnchanged" , @"
a = list 3 1 2
array.sort a 1
console.writeline (list.join a ',')
array.sort a false
console.writeline (list.join a ',')"),
        P("Sort_InvalidComparerResult" , @"
func bad_null
  param a
  param b
  return null
endfunc
func bad_text
  param a
  param b
  return 'x'
endfunc
func bad_nan
  param a
  param b
  return math.nan
endfunc
func doubles
  param a
  param b
  return 0.5 - 1
endfunc
for f (list bad_null bad_text bad_nan)
  try
    array.sort (list 2 1) f
  catch e
    console.writeline e
  tried
end
console.writeline (array.sort (list 1 2 3) doubles)"),
        P("Sort_ComparerChangingLength" , @"
l = list 3 1 2
func grow
  param a
  param b
  list.push l 0
  return a - b
endfunc
try
  array.sort l grow
catch e
  console.writeline e
tried"),
        P("Sort_ComparerError_Propagates" , @"
func boom
  param a
  param b
  throw 'boom'
endfunc
try
  array.sort (list 2 1) boom
catch e
  console.writeline e
tried"),
        P("Map_InfersElementType" , @"
func sq
  param x
  return x * x
endfunc
a = array.map (array 1 2 3) sq
b = array.map (array 1.5 2.5) int
c = list.map (list 'a' 'bb') length
d = array.map (array 1 2) string
e = list.map (list) sq
console.writeline (list a b c d e)
try
  list.push c 'x'
catch err
  console.writeline err
tried
list.push e 'x'
console.writeline e
console.writeline (list.map (array 1 2) sq)"),
        P("Map_WithStructConstructor" , @"
struct pt
  param x
endstruct
ps = array.map (array 1 2) pt
console.writeline (string ps)
ps 0 (pt 9)
console.writeline (string ps)"),
        P("Map_CallsInOrder_WithSnapshot" , @"
l = list 1 2 3
func f
  param x
  console.writeline x
  list.push l 0
  return x
endfunc
m = array.map l f
console.writeline (length l)
console.writeline (length m)"),
        P("Filter_KeepsElementType" , @"
func odd
  param x
  return x % 2 == 1
endfunc
func short
  param s
  return (length s) < 2
endfunc
a = array.filter (array.range 6) odd
b = list.filter (list 'a' 'bb' 'c') short
console.writeline (list a b)
try
  list.push b 3
catch e
  console.writeline e
tried
console.writeline (array.filter (list 1 'a' 3) odd)"),
        P("NestedBuiltinCalls" , @"
func sum_lengths
  param l
  return array.sum (array.map l length)
endfunc
console.writeline (array.map (list (list 'a' 'bb') (list 'ccc')) sum_lengths)"),
        //──────── ttl, try와 함께 ────────
        P("Ttl_WithFunctionValues" , @"
func deep
  param n
  if n == 0
    return 0
  end
  return 1 + (apply deep (n - 1))
endfunc
ttl 5000
  console.writeline (apply twice 21)
  console.writeline (deep 50)
  console.writeline (array.map (array 1 2 3) twice)
endttl
f = @deep
ttl 5000
  console.writeline (f 10)
endttl"),
        P("DateTimeMethodValue" , @"
d = datetime 2024 1 31
f = @d.addmonths
console.writeline (string (f 1))
console.writeline (string f)
console.writeline (@d.addmonths == @d.addmonths)"),
    };

    //함수 값과 관련된 오류 (메시지와 줄이 인터프리터와 같은지)
    public static IEnumerable<object[]> Errors() => new[] {
        "x = @twice + 1" , "x = less @twice @apply" , "apply missing 1" , "f = @missing" ,
        "array.map (array 1) 5" , "array.filter (array 1)" , "array.map 5 twice" , "array.sort (list 1 2) twice" ,
        "x = @twice < @apply" ,
    }.Select((code , i) => new object[] { $"function_value_error{i}" , Script.Lines(Common + code) });

    [Theory]
    [MemberData(nameof(Programs))]
    [MemberData(nameof(Errors))]
    public void MatchesInterpreter(string name , string[] lines) => new NativeJsTests().MatchesInterpreter(name , lines);

    [Fact]
    public void ProgramsWithoutFunctionValuesAreUnchanged()
    {
        //함수 값을 쓰지 않으면(인자 자리에 함수 이름이 없으면) 함수 값용 코드를 만들지 않음
        var result = NativeJsCompiler.Compile(Script.Lines(Common + "struct box\n  n = 1\n  func inc\n    n += 1\n  endfunc\nendstruct\nc = box\nc.inc\nconsole.writeline (twice c.n)\nhello"));
        Assert.True(result.Success);
        string body = result.Code![result.Code!.IndexOf("class $T" , StringComparison.Ordinal)..];
        Assert.DoesNotContain("$fx" , body);
        Assert.DoesNotContain("$rvm" , body);
        Assert.DoesNotContain("$fvb" , body);
    }

    [Fact]
    public void RunApi_HostReceivesFunctionValues()
    {
        //호스트 함수는 함수 값을 JS 함수로 받아서 인자를 하나씩 넘겨 부르고, 돌려준 함수 값의 text는 'func 이름', type은 'func'
        string? node = NativeJsTests.FindNode();
        if (node is null)
            return;
        Runtime runtime = Script.NewRuntime();
        runtime.AddFunction("host.call2" , args => null);
        var result = NativeJsCompiler.Compile(Script.Lines(Common + "console.writeline (host.call2 twice 5)\nreturn @twice") ,
            new NativeJsOptions { Globals = runtime.GetGlobals() });
        Assert.True(result.Success , string.Join("\n" , result.Errors.Select(e => e.Message)));
        string file = Path.Combine(Path.GetTempPath() , $"jyuno-nativejs-fv-{Guid.NewGuid():N}.js");
        File.WriteAllText(file , result.Code);
        try
        {
            string js = "const p = require(process.argv[1]);" +
                "const r = p.run({ host: { 'host.call2': (a) => a[0](a[0](a[1])) } });" +
                "process.stdout.write(JSON.stringify([r.status, r.output, r.text, r.type]));";
            ProcessStartInfo info = new(node) { RedirectStandardOutput = true , RedirectStandardError = true };
            info.ArgumentList.Add("-e");
            info.ArgumentList.Add(js);
            info.ArgumentList.Add(file);
            using Process process = Process.Start(info)!;
            var stderr = process.StandardError.ReadToEndAsync();
            string stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0 , stderr.Result);
            Assert.Equal("[\"ok\",\"20\\n\",\"func twice\",\"func\"]" , stdout);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void FunctionValuesCompile()
    {
        //Jyuno 1.10.1부터 함수 값은 Native JS 제약이 아님
        var result = NativeJsCompiler.Compile(Script.Lines(Common + "console.writeline (apply twice 3)\nf = @hello\nf"));
        Assert.True(result.Success , string.Join("\n" , result.Errors.Select(e => e.Message)));
        Assert.Contains("$fx" , result.Code);
    }
}
