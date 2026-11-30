using System.Diagnostics;
using JyunoSdk.NativeJs;

namespace JyunoSdk.Tests;

//시간 명령어 묶음(datetime, timespan, Jyuno 1.9.0)이 Native JS에서 인터프리터와 같은 결과를 내는지 비교 (0.9.0, node가 있을 때만)
//지역 시간 변환은 테스트를 돌리는 컴퓨터의 시간대를 씀 (인터프리터와 node가 같은 시간대를 봄)
[Collection("Console")]
public class NativeJsDateTimeTests
{
    static object[] P(string name , string code) => new object[] { name , Script.Lines(code) };

    public static IEnumerable<object[]> Programs() => new[] {
        P("d01_fields" , @"
d = datetime 2026 11 29 14 30 5 250
console.writeline (list d.year d.month d.day d.hour d.minute d.second d.millisecond d.kind d.dayofweek d.dayofyear d.ticks)
console.writeline d
console.writeline (datetime 2026 11 29 'UTC')
u = datetime 2026 11 29 1 2 3 'utc'
console.writeline u.kind
console.writeline (datetime 12345 'local')
console.writeline (datetime)
console.writeline (list datetime.unixepoch datetime.min datetime.max)
m = datetime.max
console.writeline (list m.ticks m.kind)
console.writeline (list (datetime 2026 1 1 0 0 0 1) (datetime 2026 1 1 0 0 0 10) (datetime 2026 1 1 0 0 0 100))"),
        P("d02_create_errors" , @"
func check
  param y
  param m
  param d
  try
    v = datetime y m d
    return v
  catch e
    return e
  tried
endfunc
console.writeline (check 2026 13 1)
console.writeline (check 2026 2 30)
console.writeline (check 0 1 1)
console.writeline (check 2026 1 1.5)
console.writeline (check 99999999999 1 1)
console.writeline (check 2026 '1' 1)
console.writeline (check 2024 2 29)
try
  x = datetime 2026 1 1 0 0 0 1000
catch e
  console.writeline e
tried
try
  x = datetime 2026 1 1 24 0 0
catch e
  console.writeline e
tried
try
  x = datetime 2026 1 1 'mars'
catch e
  console.writeline e
tried
try
  x = datetime 2026 1
catch e
  console.writeline e
tried
try
  x = datetime 3155378976000000000
catch e
  console.writeline e
tried
x = datetime 2026 1 1 1 1 1 1"),
        P("d03_add_methods" , @"
d = datetime 2026 11 29 14 30 5 250
console.writeline (list (d.adddays 1) (d.adddays 0.5) (d.adddays -1.25) (d.addhours 1.5) (d.addminutes -1) (d.addseconds 1.5))
console.writeline (list (d.addmilliseconds 1) (d.addmilliseconds 0.0003) (d.addmilliseconds 0.00005) (d.addmilliseconds 0.00015) (d.addticks 1))
console.writeline (list (d.addmonths 3) (d.addmonths -11) (d.addyears 4) (d.addyears -2025))
e = datetime 2024 2 29
console.writeline (list (e.addyears 1) (e.addyears 4) (e.addmonths 1))
f = datetime 2026 1 31
console.writeline (list (f.addmonths 1) (f.addmonths 13))
console.writeline (list (d.add (timespan 1 3 4 5)) (d.subtract (timespan 1 0 0)) (d.subtract (datetime 2026 1 1)))
console.writeline (list (d.date) (d.timeofday))
m = datetime.max
try
  x = m.adddays 1
catch err
  console.writeline err
tried
try
  x = d.adddays 'x'
catch err
  console.writeline err
tried
try
  x = d.adddays (0.0 / 0.0)
catch err
  console.writeline err
tried
try
  x = d.addticks 1.5
catch err
  console.writeline err
tried
try
  x = d.addmonths 120001
catch err
  console.writeline err
tried
try
  x = d.add 3
catch err
  console.writeline err
tried
try
  x = d.subtract 'x'
catch err
  console.writeline err
tried"),
        P("d04_kinds_and_local" , @"
d = datetime 2026 6 1 12 0 0
u = d.specifykind 'utc'
l = d.specifykind 'local'
console.writeline (list u.kind l.kind d.kind (u == l))
lu = l.touniversal
ul = u.tolocal
console.writeline (list lu.kind ul.kind (lu.tolocal == l) (ul.touniversal == u))
console.writeline (list (u.tounixtimeseconds) (u.tounixtimemilliseconds) ((l.tounixtimeseconds) == (lu.tounixtimeseconds)))
w = datetime 2026 1 15 8 0 0 'utc'
wl = w.tolocal
console.writeline (wl.touniversal)
x = datetime.fromunixtimemilliseconds 1764400000000
console.writeline (list x x.kind (x.tounixtimemilliseconds) (x.tounixtimeseconds))
y = datetime.fromunixtimemilliseconds -1500
console.writeline (list y (y.tounixtimeseconds) (y.tounixtimemilliseconds))
console.writeline (list (datetime.fromunixtimeseconds 100) (datetime.fromunixtimeseconds -62135596800) (datetime.fromunixtimeseconds 253402300799))
try
  x = datetime.fromunixtimeseconds 999999999999999
catch err
  console.writeline err
tried
try
  x = d.specifykind 'x'
catch err
  console.writeline err
tried"),
        P("d05_operators" , @"
d = datetime 2026 11 29
e = datetime 2026 12 25
t = e - d
console.writeline (list t t.days t.totalhours (d < e) (e == (d + t)) (e - t == d) (d >= e) (d != e) (d > e) (d <= e))
l = list (datetime 2026 1 3) (datetime 2025 1 1) (datetime 2026 1 1)
list.sort l
console.writeline l
console.writeline (list (add (datetime 2026 1 1) (timespan.fromhours 2)) (less d e) (equal d (datetime 2026 11 29 'utc')))
console.writeline (list (d == null) (d == (timespan)) (d == 3) (d != 'x') (list.contains l (datetime 2025 1 1)))
console.writeline (list ((datetime.max) - (datetime.min)) ('at ' + (string d)) (add 'at ' d))
try
  x = d < 3
catch err
  console.writeline err
tried
try
  x = d + 1
catch err
  console.writeline err
tried
try
  x = -d
catch err
  console.writeline err
tried
try
  x = d - 'x'
catch err
  console.writeline err
tried
try
  x = d * 2
catch err
  console.writeline err
tried
try
  x = (timespan 1) + d
catch err
  console.writeline err
tried
try
  x = (datetime.max) + (timespan 1)
catch err
  console.writeline err
tried"),
        P("d06_format" , @"
a = datetime 2026 11 29 14 30 5 250
b = datetime 2026 1 2 3 4 5 'utc'
c = datetime 5 6 7 8 9 10 7
f = a.addticks 1234
for v (list a b c f)
  for fmt (list 'd' 'D' 'f' 'F' 'g' 'G' 'm' 'o' 'r' 's' 't' 'T' 'u' 'y' 'yy y yyy yyyyy' 'M MM MMM MMMM' 'd dd ddd dddd' 'h hh H HH m mm s ss t tt')
    console.writeline (v.tostring fmt)
  end
  console.writeline (v.tostring 'f ff fff ffff fffff ffffff fffffff|F FF FFF FFFF FFFFF FFFFFF FFFFFFF')
  console.writeline (v.tostring ""g K 'lit' \\d %d"")
end
console.writeline (b.tostring 'U')
console.writeline (a.tostring)
for fmt (list '%' 'x' 'ffffffff' '""abc' '\\')
  try
    console.writeline (a.tostring fmt)
  catch err
    console.writeline err
  tried
end"),
        P("d07_timespan" , @"
t = timespan 1 2 3 4 5
n = -t
console.writeline (list t.days t.hours t.minutes t.seconds t.milliseconds t.ticks t.totalhours t.totaldays t.totalminutes t.totalseconds t.totalmilliseconds)
console.writeline (list n.days n.hours n.ticks n.totalhours)
console.writeline (list (timespan) (timespan 10) (timespan 1 2 3) (timespan 1 2 3 4) timespan.zero timespan.max timespan.min)
console.writeline (list (timespan.fromdays 1.5) (timespan.fromhours 2) (timespan.fromminutes 1.5) (timespan.fromseconds 0.25) (timespan.frommilliseconds 1) (timespan.fromticks 5))
console.writeline (list (timespan.frommilliseconds 0.00005) (timespan.frommilliseconds 0.00015) (timespan.fromseconds 0.00000015) (timespan.fromseconds -0.00000015))
console.writeline (list (timespan.fromhours 256204778.80152) (timespan 10675199 2 48 5 477))
console.writeline (list (t * 2) (t / 2) (t / (timespan.fromminutes 1)) (t.negate) (t.multiply 1.5) (n.duration) (t + (timespan 1 1 1)) (t - (timespan 1 1 1)))
console.writeline (list ((timespan 1) * 0.5) ((timespan 1) * 1.5) ((timespan 1) * 2.5) ((timespan -3) * 0.5) ((timespan 3) / 2) ((timespan -5) / 4) ((timespan 1 0 0) / 7))
console.writeline (list (t == (timespan 1 2 3 4 5)) (t < n) (t >= t) (t != n) (t == 3) (less n t) (t.divide (timespan 1 0 0)))
ts = list (timespan 3) (timespan -1) (timespan 2)
list.sort ts
console.writeline (list ts (list.max ts))
try
  x = timespan 1 2
catch err
  console.writeline err
tried
try
  x = t / 0
catch err
  console.writeline err
tried
try
  x = timespan.max + (timespan 1)
catch err
  console.writeline err
tried
try
  x = -timespan.min
catch err
  console.writeline err
tried
try
  x = timespan.max * 2
catch err
  console.writeline err
tried
try
  x = timespan 922337203685 0 0
catch err
  console.writeline err
tried
try
  x = timespan.fromdays (0.0 / 0.0)
catch err
  console.writeline err
tried
try
  x = timespan.fromdays 10675200
catch err
  console.writeline err
tried"),
        P("d08_timespan_format" , @"
t = timespan 1 2 3 4 5
n = -t
s = timespan.fromseconds 0.25
z = timespan.zero
for v (list t n s z timespan.max timespan.min)
  console.writeline (list (v.tostring) (v.tostring 'c') (v.tostring 'g') (v.tostring 'G'))
end
for fmt (list 'd\.hh\:mm\:ss\.fff' ""d'd 'h'h'"" 'dd hh mm ss' 'ddddddd' 'f ff fff ffff fffff ffffff fffffff' 'F FF FFF FFFF FFFFF FFFFFF FFFFFFF' '%d' 'h:m' 'hhh' '\\' '')
  try
    console.writeline (t.tostring fmt)
  catch err
    console.writeline err
  tried
end"),
        P("d09_timespan_parse" , @"
for s (list '1.02:03:04.5' '01:02' '1' '1:2:3' '1.2:3' '1:2:3:4' '-1:2' ' 1:2 ' '24:00' '00:60' '10675199.02:48:05.4775807' '10675199.02:48:05.4775808' '01:02:03.12345678' '0:0:0.9999999' '1:2:3:4.5' '1,02:03' 'x' '' '1:2:' '99:00' '23:60:00' '00:00:00.00000001')
  try
    console.writeline (list s (timespan.parse s) (timespan.tryparse s))
  catch err
    console.writeline err
  tried
end
for f (list 'c' 'g' 'G' 'hh\:mm' 'h\:m' '%h' 'dd\.hh\:mm\:ss' 'hh\:mm\:ss\.FFF' 'mm\:ss' ""'x'hh"" 'fff' 'q')
  for s (list '01:02' '1:2' '01:02:03' '1.02:03:04' '10:20:30.123' 'x05' '5' '123' '01:02:03.12')
    try
      console.writeline (list f s (timespan.parse s f))
    catch err
      console.writeline err
    tried
  end
end"),
        P("d10_datetime_parse" , @"
func show
  param v
  if v == null
    return 'null'
  end
  return (add (string v) ' ' v.kind)
endfunc
for s (list '2026-11-29' '2026-11-29 10:00' '2026-11-29T10:00:00Z' '2026-11-29T10:00:00.1234567' '2026-11-29T10:00:00.12345678' '2026-11-29T10:00:00+09:00' '2026-11-29T10:00:00-05:30' '2026-11-29T10:00:00 GMT' '2026-11-29T10:00:00+14:01' '2026-11-29T24:00:00' '11/29/2026' '11/29/2026 10:00:00 PM' '29/11/2026' '11/29' '11/2026' '2026/11' '29.11.2026' '11/29/49' '11/29/50' '1/2/3' 'Nov 29 2026' '29 Nov 2026' 'November 29, 2026' 'Sunday, November 29, 2026' 'Mon, 29 Nov 2026' 'Sun, 29 Nov 2026 14:30:05 GMT' 'Sun, 29 Nov 2026 14:30:05 +0900' 'Nov 2026' 'Sept 29 2026' '2026年11月29日' '2026년 11월 29일 10시 30분' 'A.D. 2026-11-29' '#2026-11-29#' '2026-11-29,10:00' '2026-13-01' '2026-02-30' '9999-12-31 23:59:59.9999999' '0001-01-01T00:00:00+01:00' '9999-12-31T23:59:59-01:00' 'garbage' '' '20261129' '12 noon' 'Monday' '2026-11-29T10:00:00.Z' '1 PM 2 PM')
  console.writeline (list s (show (datetime.tryparse s)))
end
try
  x = datetime.parse 'nope'
catch err
  console.writeline err
tried
for s (list '10:00' '10:30 PM' '12:00 AM' '10 AM')
  v = datetime.parse s
  console.writeline (list s v.hour v.minute v.kind ((v.date) == datetime.today))
end"),
        P("d11_datetime_parse_exact" , @"
func show
  param v
  if v == null
    return 'null'
  end
  return (add (string v) ' ' v.kind)
endfunc
for p (list (list '29/11/2026' 'dd/MM/yyyy') (list '2026' 'dd/MM/yyyy') (list '2026-11-29T10:00:00.0000000Z' 'o') (list '2026-11-29T10:00:00.0000000+09:00' 'o') (list 'Sun, 29 Nov 2026 14:30:05 GMT' 'r') (list 'Mon, 29 Nov 2026 14:30:05 GMT' 'r') (list '2026-11-29T14:30:05' 's') (list '2026-11-29 14:30:05Z' 'u') (list 'Sunday, 29 November 2026 14:30:05' 'U') (list '11/29/2026 14:30' 'g') (list 'November 29' 'm') (list '14:30' 't') (list 'x' 'x') (list '2026-1-29' 'yyyy-M-d') (list '49-11-29' 'yy-MM-dd') (list 'nov 29 2026' 'MMM dd yyyy') (list 'Sun Nov 29 2026' 'ddd MMM dd yyyy') (list 'Mon Nov 29 2026' 'ddd MMM dd yyyy') (list '10:30 PM' 'hh:mm tt') (list '22:30 AM' 'HH:mm tt') (list '10:30:00.12' 'HH:mm:ss.fff') (list '10:30:00' 'HH:mm:ss.FFF') (list '2026-11-29 +09:00' 'yyyy-MM-dd zzz') (list '2026-11-29 +15:00' 'yyyy-MM-dd zzz') (list '2026-11-29 Z' 'yyyy-MM-dd K') (list 'lit2026' ""'lit'yyyy"") (list '2026' '%') (list '2026' ""yyyy'"") (list '  2026-11-29' 'yyyy-MM-dd') (list '2026-11-29 2025' 'yyyy-MM-dd yyyy') (list '12345678' 'ffffffff') (list '2026-11-29T10:00:00' 'yyyy-MM-ddTHH:mm:ss') (list '' 'yyyy') (list '2026' '') (list '11月29日' 'MM月dd日'))
  text = p[0]
  format = p[1]
  try
    console.writeline (list text format (show (datetime.parse text format)))
  catch err
    console.writeline err
  tried
  console.writeline (show (datetime.tryparse text format))
end"),
        P("d12_globals" , @"
n = datetime.now
u = datetime.utcnow
t = datetime.today
console.writeline (list n.kind u.kind t.kind t.hour t.minute t.second (t == (n.date)) (n >= t))
d = u - (n.touniversal)
console.writeline (d.totalseconds < 1)
console.writeline (list (datetime.isleapyear 2024) (datetime.isleapyear 2026) (datetime.isleapyear 1900) (datetime.isleapyear 2000) (datetime.daysinmonth 2024 2) (datetime.daysinmonth 2026 2))
try
  x = datetime.daysinmonth 2026 13
catch err
  console.writeline err
tried
try
  x = datetime.daysinmonth 0 1
catch err
  console.writeline err
tried
try
  x = datetime.isleapyear 10000
catch err
  console.writeline err
tried
try
  x = datetime.isleapyear 'x'
catch err
  console.writeline err
tried
try
  x = datetime.daysinmonth 2026
catch err
  console.writeline err
tried
try
  datetime.now = 1
catch err
  console.writeline err
tried
k = datetime 2026 1 1
try
  k.year = 2000
catch err
  console.writeline err
tried"),
        P("d13_structs_and_functions" , @"
struct ev
  param name
  param at
endstruct
e = ev 'x' (datetime 2026 1 1)
f = e
console.writeline (list e (e == f) e.at.year)
g = ev 'y' (timespan 1 2 3)
console.writeline (list g g.at.hours)
struct pt
  param year
  param days
endstruct
p = pt 1 2
p.year = 5
console.writeline (list p p.year p.days)
func next
  param v
  return v.adddays 1
endfunc
console.writeline (next (datetime 2026 1 1))
console.writeline (list (datetime 2026 1 1) (timespan 1))
start = datetime 2026 1 1
count = 0
day = start
while day.year == 2026
  if day.dayofweek == 0
    count += 1
  end
  day = day.adddays 1
end
console.writeline count"),
        P("d14_uncaught_error" , @"
d = datetime 2026 1 1
x = 1
y = d.adddays 'x'
console.writeline y"),
        P("d15_uncaught_operator" , @"
func f
  param v
  return v + 1
endfunc
console.writeline (f (datetime 2026 1 1))"),
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public void MatchesInterpreter(string name , string[] lines) => new NativeJsTests().MatchesInterpreter(name , lines);

    static string Code(NativeJsOptions? options , params string[] lines)
    {
        var result = NativeJsCompiler.Compile(lines , options);
        Assert.True(result.Success , string.Join("\n" , result.Errors.Select(e => e.Message)));
        return result.Code!;
    }

    [Fact]
    public void RuntimeIsIncludedOnlyWhenUsed()
    {
        //datetime, timespan을 쓰지 않으면 시간 런타임이 들어가지 않음
        Assert.DoesNotContain("addDateTime(host)\n" , Code(null , "x = 1" , "console.writeline x").Replace("if (meta.datetime) addDateTime(host);" , ""));
        Assert.DoesNotContain("datetime: true" , Code(null , "x = 1"));
        foreach (string line in new[] { "d = datetime 2026 1 1" , "t = timespan.fromhours 1" , "n = datetime.now" , "x = datetime.tryparse 'x'" })
        {
            string code = Code(null , line);
            Assert.Contains("datetime: true" , code);
            Assert.Contains(NativeJsCompiler.RuntimeDateTimeSource , code);
        }
    }

    [Fact]
    public void WithoutDateTimeGroup_DateTimeIsUnknown()
    {
        //시간 명령어 묶음이 없는 런타임의 전역 목록이면 datetime은 알수없는 이름
        var globals = Script.NewRuntime(JyunoSdk.Analysis.CommandGroups.Console).GetGlobals();
        var result = NativeJsCompiler.Compile(new[] { "d = datetime 2026 1 1" } , new NativeJsOptions { Globals = globals });
        Assert.DoesNotContain("datetime: true" , result.Code ?? "");
    }

    [Fact]
    public void RunApiReturnsDateTimeValue()
    {
        string? node = NativeJsTests.FindNode();
        if (node is null)
            return;
        string file = Path.Combine(Path.GetTempPath() , $"jyuno-nativejs-datetime-{Guid.NewGuid():N}.js");
        File.WriteAllText(file , Code(null , "d = datetime 2026 11 29 1 2 3 'utc'" , "return (list d (d - (datetime 2026 11 28)))"));
        try
        {
            string js = "const p = require(process.argv[1]); const r = p.run();" +
                "process.stdout.write(JSON.stringify([r.status, p.runtime.str(r.value)]));";
            ProcessStartInfo info = new(node) { RedirectStandardOutput = true , RedirectStandardError = true };
            info.ArgumentList.Add("-e");
            info.ArgumentList.Add(js);
            info.ArgumentList.Add(file);
            using Process process = Process.Start(info)!;
            var stderr = process.StandardError.ReadToEndAsync();
            string stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0 , stderr.Result);
            Assert.Equal("[\"ok\",\"[2026-11-29 01:02:03, 1.01:02:03]\"]" , stdout);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
