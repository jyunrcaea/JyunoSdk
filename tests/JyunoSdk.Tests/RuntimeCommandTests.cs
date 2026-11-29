using System.Diagnostics;
using System.Text.Json.Nodes;
using Jyuno;
using JyunoSdk.Analysis;
using JyunoSdk.Cli;
using JyunoSdk.LanguageServer;
using JyunoSdk.NativeJs;

namespace JyunoSdk.Tests;

//Jyuno 1.8.0의 런타임 명령어 (runtime.load, runtime.exit, runtime.memorylimit, runtime.interpreters, interpret, 0.8.0)
[Collection("Console")]
public class RuntimeCommandTests
{
    const CommandGroups WithRuntime = CommandGroups.Default | CommandGroups.Runtime;

    //─────────── 내장 명령어 문서, 묶음 ───────────

    [Fact]
    public void RuntimeGroup()
    {
        foreach (string name in new[] { "runtime.load" , "runtime.exit" , "runtime.memorylimit" , "runtime.interpreters" , "interpret" })
        {
            Assert.Equal(CommandGroups.Runtime , Builtins.All[name].Group);
            Assert.False(Builtins.All[name].Undocumented , name);
        }
        Assert.True(Builtins.All["runtime.load"].IsFunction);
        Assert.Equal(BuiltinKind.Variable , Builtins.All["runtime.memorylimit"].Kind);
        Assert.Equal("runtime" , Builtins.All["interpret"].GroupName);
        Assert.Contains("런타임 명령어를 켠 프로그램에서만" , Builtins.All["interpret"].ToMarkdown());
        Assert.DoesNotContain(Builtins.In(CommandGroups.Default) , b => b.Name is "runtime.load");
        Assert.Contains(Builtins.In(CommandGroups.All) , b => b.Name is "runtime.load");
        //CommandGroups는 Jyuno의 AddJyunoCommandType과 같은 값
        Assert.Equal((int)Runtime.AddJyunoCommandType.Runtime , (int)CommandGroups.Runtime);
        Assert.Equal((int)Runtime.AddJyunoCommandType.All , (int)CommandGroups.All);
    }

    [Fact]
    public void WarnsWithoutRuntimeGroup()
    {
        var document = JyunoDocument.Parse(new[] { "runtime.exit 1" });
        Assert.Equal(new[] { DiagnosticCodes.CommandGroup } , document.Diagnostics.Select(d => d.Code));
        Assert.Empty(JyunoDocument.Parse(new[] { "runtime.exit 1" } , new AnalyzerOptions { Commands = WithRuntime }).Diagnostics);
    }

    //─────────── 분석: runtime.load로 불러온 파일의 이름 ───────────

    static readonly string Root = Path.Combine(Path.GetTempPath() , "jyuno-sdk-load");
    static string At(params string[] parts) => Path.Combine(new[] { Root }.Concat(parts).ToArray());

    static JyunoDocument Analyze(Dictionary<string , string> files , string main , params string[] lines)
        => JyunoDocument.Parse(lines , new AnalyzerOptions {
            Commands = WithRuntime ,
            ScriptPath = main ,
            ReadScript = path => files.TryGetValue(path , out string? text) ? text : null
        });

    [Fact]
    public void LoadedNamesAreDefined()
    {
        Dictionary<string , string> files = new() {
            [At("lib" , "greet.uno")] = "runtime.load \"inner.uno\"\nfunc greet\n  param name\n  local temp = 1\n  return 'hi ' + name\nendfunc\ncount = 3",
            [At("lib" , "inner.uno")] = "struct point\n  param x\nendstruct",
        };
        var document = Analyze(files , At("main.uno") , "runtime.load \"lib/greet.uno\"" , "console.writeline (greet 'a')" , "p = point count" , "console.writeline temp");
        //temp는 함수 안의 지역 변수이므로 불러온 파일이 최상위에 만드는 이름이 아님
        var diagnostics = document.Diagnostics.ToList();
        Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.UndefinedName , diagnostics[0].Code);
        Assert.Contains("'temp'" , diagnostics[0].Message);
        var load = Assert.Single(document.Loads);
        Assert.True(load.Found);
        Assert.Equal(At("lib" , "greet.uno") , load.FullPath);
        Assert.Equal(new[] { "count" , "greet" , "point" } , load.Names.Order(StringComparer.Ordinal));
        var greet = document.Names.First(n => n.Name is "greet");
        Assert.Same(load , greet.LoadedFrom);
        Assert.Contains("runtime.load로 불러온 'lib/greet.uno'" , JyunoLanguageServer.Describe(document , greet));
    }

    [Fact]
    public void MissingAndCyclicLoads()
    {
        Dictionary<string , string> files = new() {
            [At("a.uno")] = "runtime.load \"b.uno\"\nfrom_a = 1",
            [At("b.uno")] = "runtime.load \"a.uno\"\nfrom_b = 2",
        };
        var document = Analyze(files , At("a.uno") , "runtime.load \"b.uno\"" , "runtime.load \"missing.uno\"" , "console.writeline from_b" , "x = runtime.load 'b.uno'");
        Assert.Equal(new[] { DiagnosticCodes.LoadFile } , document.Diagnostics.Select(d => d.Code));
        Assert.Equal(1 , document.Diagnostics[0].Line);
        Assert.Equal(3 , document.Loads.Count);
        Assert.False(document.Loads[1].Found);
        //런타임 명령어 묶음이 없다면 파일을 읽지 않음
        var without = JyunoDocument.Parse(new[] { "runtime.load \"b.uno\"" } , new AnalyzerOptions { ReadScript = _ => throw new InvalidOperationException() });
        Assert.Empty(without.Loads);
    }

    [Fact]
    public void LanguageServerOptions()
    {
        var options = JyunoLanguageServer.ReadOptions(new JsonObject { ["commands"] = new JsonArray("console" , "runtime") } , AnalyzerOptions.Default);
        Assert.Equal(CommandGroups.Console | CommandGroups.Runtime , options.Commands);
        Assert.Equal(CommandGroups.All , JyunoLanguageServer.ReadOptions(new JsonObject { ["commands"] = "all" } , AnalyzerOptions.Default).Commands);
        string file = Path.Combine(Path.GetTempPath() , "x.jyuno");
        Assert.Equal(file , TextDocument.PathOf(new Uri(file).AbsoluteUri));
        Assert.Null(TextDocument.PathOf("untitled:Untitled-1"));
    }

    //─────────── jyuno 명령어 ───────────

    static (int Code, string Output, string Error) Cli(params string[] args)
    {
        StringWriter output = new(), error = new();
        TextWriter original_out = Console.Out, original_error = Console.Error;
        Console.SetOut(output);
        Console.SetError(error);
        try
        {
            return (Program.Main(args) , output.ToString() , error.ToString());
        }
        finally
        {
            Console.SetOut(original_out);
            Console.SetError(original_error);
        }
    }

    [Fact]
    public void CliRunsLoadedFilesNextToScript()
    {
        string dir = Path.Combine(Path.GetTempPath() , $"jyuno-runtime-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir , "lib"));
        try
        {
            File.WriteAllText(Path.Combine(dir , "lib" , "util.uno") , "func twice\n  param x\n  return x * 2\nendfunc\nfunc boom\n  throw 'boom'\nendfunc\nreturn 'loaded'");
            string main = Path.Combine(dir , "main.uno");
            File.WriteAllText(main , "v = runtime.load \"lib/util.uno\"\nconsole.writeline v\nconsole.writeline (twice 21)\nboom");
            //런타임 명령어는 --runtime을 줘야 쓸수 있음
            var denied = Cli("run" , main);
            Assert.Equal(1 , denied.Code);
            Assert.Contains("'runtime.load'은/는 존재하지 않는" , denied.Error);
            //상대 경로는 현재 디렉터리가 아니라 스크립트 파일 기준, 오류 위치는 불러온 파일과 그 파일의 줄
            var result = Cli("run" , main , "--runtime");
            Assert.Equal(1 , result.Code);
            Assert.Equal("loaded\n42\n" , result.Output.Replace("\r\n" , "\n"));
            Assert.Contains($"util.uno:6: 오류: boom" , result.Error);
            Assert.Equal(result.Error , Cli("run" , main , "--commands" , "default,runtime").Error);
            //check도 불러온 파일의 함수를 알고 있음
            var check = Cli("check" , main , "--runtime");
            Assert.Equal(0 , check.Code);
            Assert.Contains("오류 0개, 경고 0개" , check.Output);
            //runtime.exit: 함수 안에서도 바로 끝남 (오류가 아님)
            File.WriteAllText(main , "func stop\n  runtime.exit 7\nendfunc\nstop\nconsole.writeline 'not here'");
            var exit = Cli("run" , main , "--runtime");
            Assert.Equal((0 , "" , "") , exit);
        }
        finally
        {
            Directory.Delete(dir , true);
        }
    }

    //─────────── Native JS ───────────

    static readonly IReadOnlyDictionary<string , Jyuno.Analysis.GlobalName> runtime_globals = new Runtime(Runtime.AddJyunoCommandType.Default | Runtime.AddJyunoCommandType.Runtime).GetGlobals();
    const long JsMemoryLimit = 256L * 1024 * 1024;

    public static IEnumerable<object[]> ExitPrograms() => new[] {
        new object[] { "x01_exit_in_function_try_ttl" , "\"end 3\"" , Script.Lines(@"
func f
  param n
  try
    ttl 5
      if n == 3
        runtime.exit ('end ' + n)
      end
    endttl
  catch e
    console.writeline ('caught ' + e)
  tried
  return n
endfunc
i = 0
while i < 10
  f i
  console.writeline i
  i += 1
end
console.writeline 'not here'") },
        new object[] { "x02_exit_errors_and_memorylimit" , "null" , Script.Lines(@"
console.writeline runtime.memorylimit
try
  runtime.exit 1 2
catch e
  console.writeline e
tried
try
  runtime.memorylimit = 5
catch e
  console.writeline e
tried
runtime.exit") },
        new object[] { "x03_exit_in_struct_method" , "[3, 3]" , Script.Lines(@"
struct counter
  param limit
  n = 0
  func tick
    n += 1
    if n >= limit
      runtime.exit (list n limit)
    end
  endfunc
endstruct
c = counter 3
repeat 10
  c.tick
  console.writeline c.n
end") },
        new object[] { "x04_exit_value_like_return" , "5" , Script.Lines(@"
console.writeline 'a'
return 5
runtime.exit 6") },
    };

    [Theory]
    [MemberData(nameof(ExitPrograms))]
    public void ExitMatchesInterpreter(string name , string value_text , string[] lines)
    {
        string? node = NativeJsTests.FindNode();
        if (node is null)
            return;
        //인터프리터 (Native JS의 기본 메모리 한도와 같게 해서 runtime.memorylimit 값을 맞춤)
        StringWriter expected = new();
        TextWriter original = Console.Out;
        Console.SetOut(expected);
        object? value;
        try
        {
            using Interpreter interpreter = new Runtime(Runtime.AddJyunoCommandType.Default | Runtime.AddJyunoCommandType.Runtime).Create(lines);
            interpreter.MemoryLimit = JsMemoryLimit;
            value = interpreter.Run();
        }
        finally
        {
            Console.SetOut(original);
        }
        //Native JS
        var result = NativeJsCompiler.Compile(lines , new NativeJsOptions { Globals = runtime_globals , Name = name + ".jyuno" });
        Assert.True(result.Success , string.Join("\n" , result.Errors.Select(e => e.Message)));
        Assert.Contains("runtime: true" , result.Code![result.Code!.LastIndexOf("}, {")..]);
        var (status , output , text) = RunJs(node , result.Code!);
        Assert.Equal("ok" , status);
        Assert.Equal(expected.ToString().Replace("\r\n" , "\n") , output);
        //Run()의 반환값과 run()의 value (text는 플레이그라운드 표시, 문자열은 따옴표로 감쌈)
        Assert.Equal(value_text , value switch { null => "null" , string s => $"\"{s}\"" , System.Collections.IList l => $"[{string.Join(", " , l.Cast<object?>())}]" , _ => value.ToString() });
        Assert.Equal(value_text , text);
    }

    //run()의 결과: 상태, 출력, 반환값 설명
    static (string Status, string Output, string Text) RunJs(string node , string code)
    {
        string file = Path.Combine(Path.GetTempPath() , $"jyuno-nativejs-runtime-{Guid.NewGuid():N}.js");
        File.WriteAllText(file , code);
        try
        {
            string js = "const p = require(process.argv[1]); const r = p.run();" +
                "process.stdout.write(JSON.stringify([r.status, r.output, r.status === 'ok' ? r.text : r.message]));";
            ProcessStartInfo info = new(node) { RedirectStandardOutput = true , RedirectStandardError = true };
            info.StandardOutputEncoding = System.Text.Encoding.UTF8;
            info.ArgumentList.Add("-e");
            info.ArgumentList.Add(js);
            info.ArgumentList.Add(file);
            using Process process = Process.Start(info)!;
            var stderr = process.StandardError.ReadToEndAsync();
            string stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0 , stderr.Result);
            var array = JsonNode.Parse(stdout)!.AsArray();
            return (array[0]!.GetValue<string>() , array[1]!.GetValue<string>() , array[2]?.GetValue<string>() ?? "null");
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void NativeJsRestrictions()
    {
        NativeJsOptions options = new() { Globals = runtime_globals };
        //맨 위의 runtime.load: Jyuno는 허용하지만, 파일을 함께 변환하는 것은 아직 지원하지 않음
        var header = NativeJsCompiler.Compile(new[] { "// lib" , "runtime.load \"lib.uno\"" , "x = 1" } , options);
        Assert.False(header.Success);
        var error = Assert.Single(header.Errors);
        Assert.Equal(1 , error.Line);
        Assert.Contains("아직 지원하지 않습니다" , error.Message);
        //맨 위가 아닌 runtime.load, interpret, runtime.interpreters (Jyuno의 Native JS 제약)
        var others = NativeJsCompiler.Compile(new[] { "x = 1" , "runtime.load 'a.uno'" , "r = interpret 'b.uno'" , "l = runtime.interpreters" } , options);
        Assert.Equal(new[] { 1 , 2 , 3 } , others.Errors.Select(e => e.Line));
        //런타임 명령어가 없는 런타임으로 변환하면 그냥 알수 없는 이름 (인터프리터처럼 실행할때 오류)
        Assert.True(NativeJsCompiler.Compile(new[] { "runtime.load \"lib.uno\"" }).Success);
        //런타임 명령어를 쓰지 않으면 생성 코드에 runtime 표시가 없음
        string plain = NativeJsCompiler.Compile(new[] { "console.writeline 1" } , options).Code!;
        Assert.DoesNotContain("runtime: true" , plain);
    }
}
