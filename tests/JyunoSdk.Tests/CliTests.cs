using JyunoSdk.Cli;

namespace JyunoSdk.Tests;

// Ctrl+C 처리기와 현재 디렉토리를 함께 쓰므로 차례대로 실행
[CollectionDefinition("Cli" , DisableParallelization = true)]
public class CliCollection { }

[Collection("Cli")]
public class CliTests
{
    static (int Code, string Output, string Error) Run(string input , params string[] args)
    {
        StringWriter output = new(), error = new();
        int code = Program.Run(args , new StringReader(input) , output , error);
        return (code, output.ToString().Replace("\r\n" , "\n"), error.ToString().Replace("\r\n" , "\n"));
    }

    static string Folder() => Directory.CreateTempSubdirectory("jyuno-cli-").FullName;

    static string Write(string folder , string name , string code)
    {
        string path = Path.Combine(folder , name);
        File.WriteAllText(path , code);
        return path;
    }

    const string Sample = """
        using Jyuno
        import "lib.uno"
        int total = 0
        for i in Array.Range 5 {
            total += Twice i
        }
        Console.WriteLine total
        name = Console.ReadLine
        Console.WriteLine "hi " + name.Trim
        return 7
        """;

    [Theory]
    [InlineData("--interpret")]
    [InlineData("--jit")]
    public void RunsFileInBothModes(string mode)
    {
        string folder = Folder();
        Write(folder , "lib.uno" , "auto Twice, x { return x * 2 }\n");
        string main = Write(folder , "main.uno" , Sample);
        var (code, output, error) = Run(" jyuno \n" , "run" , main , mode);
        Assert.Equal("" , error);
        Assert.Equal("20\nhi jyuno\n" , output);
        Assert.Equal(7 , code);
        // run 없이 파일만 줘도 실행
        Assert.Equal(7 , Run("x\n" , main).Code);
    }

    [Fact]
    public void ImportPolicyCanBeChanged()
    {
        string folder = Folder();
        Write(folder , "lib.uno" , "auto Twice, x { return x * 2 }\n");
        string main = Write(folder , "main.uno" , Sample);
        var (code, _, error) = Run("" , main , "--no-import");
        Assert.Equal(1 , code);
        Assert.Contains("import가 허용되지 않았습니다" , error);

        string outside = Folder();
        string other = Write(outside , "other.uno" , $"using Jyuno\nimport \"{Path.Combine(folder , "lib.uno").Replace("\\" , "\\\\")}\"\nConsole.WriteLine (Twice 4)\n");
        Assert.Equal(1 , Run("" , other).Code);
        var any = Run("" , other , "--import-any");
        Assert.Equal(0 , any.Code);
        Assert.Equal("8\n" , any.Output);
    }

    [Fact]
    public void ReportsCompileAndRuntimeErrors()
    {
        string folder = Folder();
        string bad = Write(folder , "bad.uno" , "using Jyuno\nx = Foo 1\n");
        var compile = Run("" , "run" , bad);
        Assert.Equal(1 , compile.Code);
        Assert.Contains("bad.uno:2:5: 오류: 'Foo'이(가) 정의되지 않았습니다." , compile.Error);

        string thrown = Write(folder , "throw.uno" , "using Jyuno\nConsole.WriteLine 1\nthrow \"boom\"\n");
        var run = Run("" , thrown);
        Assert.Equal(1 , run.Code);
        Assert.Equal("1\n" , run.Output);
        Assert.Contains("throw.uno:3: 오류: 잡지 않은 throw: boom" , run.Error);

        string deep = Write(folder , "deep.uno" , "void F, int d { F d + 1 }\nF 0\n");
        var limit = Run("" , deep , "--call-depth" , "50");
        Assert.Equal(1 , limit.Code);
        Assert.Contains("50" , limit.Error);
    }

    [Fact]
    public void BuildsCSharp()
    {
        string folder = Folder();
        Write(folder , "lib.uno" , "auto Twice, x { return x * 2 }\n");
        string main = Write(folder , "my-game.uno" , Sample);
        var result = Run("" , "build" , main , "--cs" , "--namespace" , "Mods");
        Assert.Equal(0 , result.Code);
        string code = File.ReadAllText(Path.Combine(folder , "my-game.g.cs"));
        Assert.Contains("namespace Mods" , code);
        Assert.Contains("public sealed partial class MyGame" , code);
        Assert.Contains("\"lib.uno\"" , code);
        Assert.DoesNotContain(folder , code);

        string other = Path.Combine(folder , "out" , "Script.cs");
        Assert.Equal(0 , Run("" , "build" , main , "--native-cs" , "-o" , other , "--class" , "Plugin").Code);
        Assert.Contains("class Plugin" , File.ReadAllText(other));
    }

    [Fact]
    public void BuildsJavaScript()
    {
        string folder = Folder();
        Write(folder , "lib.uno" , "auto Twice, x { return x * 2 }\n");
        string main = Write(folder , "main.uno" , Sample);
        var result = Run("" , "build" , main , "--js");
        Assert.Equal(0 , result.Code);
        string js = Path.Combine(folder , "main.js");
        Assert.Contains("var JyunoProgram = (function" , File.ReadAllText(js));

        var node = Node(js , " jyuno \n");
        if (node is null)
            return;
        Assert.Equal("20\nhi jyuno\n" , node.Value.Output);
        Assert.Equal(7 , node.Value.Code);

        string threads = Write(folder , "t.uno" , "using Jyuno\nt = Thread { }\nt.Run\n");
        var unsupported = Run("" , "build" , threads , "--js");
        Assert.Equal(1 , unsupported.Code);
        Assert.Contains("Native JS에서는 스레드를 쓸수 없습니다." , unsupported.Error);
    }

    [Fact]
    public void BuildErrors()
    {
        string folder = Folder();
        string bad = Write(folder , "bad.uno" , "using Jyuno\nx = Foo 1\n");
        var compile = Run("" , "build" , bad , "--js");
        Assert.Equal(1 , compile.Code);
        Assert.Contains("bad.uno:2:5: 오류: 'Foo'이(가) 정의되지 않았습니다." , compile.Error);
        Assert.Equal(2 , Run("" , "build" , bad).Code);
        Assert.Equal(2 , Run("" , "build" , "--js").Code);
        Assert.Equal(1 , Run("" , "build" , Path.Combine(folder , "none.uno") , "--js").Code);
    }

    // NativeAOT 발행은 오래 걸리고 C/C++ 도구가 필요하므로 JYUNO_TEST_AOT=1일 때만 (JYUNO_SOURCE로 Jyuno.csproj를 줄 수 있음)
    [Fact]
    public void BuildsNativeExecutable()
    {
        if (Environment.GetEnvironmentVariable("JYUNO_TEST_AOT") != "1")
            return;
        string folder = Folder();
        Write(folder , "lib.uno" , "auto Twice, x { return x * 2 }\n");
        string main = Write(folder , "main.uno" , Sample);
        string output = Path.Combine(folder , "bin");
        var args = new List<string> { "build" , main , "--aot" , "-o" , output };
        if (Environment.GetEnvironmentVariable("JYUNO_SOURCE") is string source && source.Length > 0)
            args.AddRange(new[] { "--jyuno-source" , source });
        var result = Run("" , args.ToArray());
        Assert.True(result.Code == 0 , result.Error);
        string exe = Path.Combine(output , OperatingSystem.IsWindows() ? "main.exe" : "main");
        var run = Start(exe , "" , " jyuno \n" , folder);
        Assert.Equal("20\nhi jyuno\n" , run.Output);
        Assert.Equal(7 , run.Code);
    }

    static (int Code, string Output)? Node(string script , string input)
    {
        foreach (string node in new[] { Environment.GetEnvironmentVariable("JYUNO_NODE") ?? "node" , "/opt/node22/bin/node" })
        {
            try
            {
                return Start(node , $"\"{script}\"" , input , Path.GetDirectoryName(script)!);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // 다음 후보
            }
        }
        return null;
    }

    static (int Code, string Output) Start(string file , string arguments , string input , string folder)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(file , arguments) {
            RedirectStandardInput = true , RedirectStandardOutput = true , UseShellExecute = false , WorkingDirectory = folder ,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.StandardInput.Write(input);
        p.StandardInput.Close();
        string output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, output.Replace("\r\n" , "\n"));
    }

    [Fact]
    public void LibrariesOption()
    {
        string folder = Folder();
        string threads = Write(folder , "t.uno" , "using Jyuno\nt = Thread { Console.Write \"in thread\" }\nt.Run\nt.Join\n");
        Assert.Equal("in thread" , Run("" , threads).Output);
        var without = Run("" , threads , "--libraries" , "default");
        Assert.Equal(1 , without.Code);
        Assert.Contains("'Thread'" , without.Error);
        Assert.Equal(2 , Run("" , threads , "--libraries" , "bogus").Code);
    }

    [Fact]
    public void ChecksFiles()
    {
        string folder = Folder();
        string good = Write(folder , "good.uno" , "using Jyuno\nConsole.WriteLine 1\n");
        string bad = Write(folder , "bad.uno" , "using Jyuno\nConsole.WriteLine x\nGame.Spawn 1\n");
        var result = Run("" , "check" , good , bad);
        Assert.Equal(1 , result.Code);
        Assert.Contains("bad.uno:2:19: error JY2001: 'x'이(가) 정의되지 않았습니다." , result.Output);
        Assert.Contains("오류 2개, 경고 0개" , result.Output);
        var hosted = Run("" , "check" , bad , "--host" , "Game.Spawn");
        Assert.Contains("오류 1개" , hosted.Output);
        Assert.Equal(0 , Run("" , "check" , good).Code);
    }

    [Fact]
    public void FormatsFiles()
    {
        string folder = Folder();
        string path = Write(folder , "f.uno" , "void F {\nx = 1\n}\n");
        var printed = Run("" , "format" , path , "--spaces" , "2");
        Assert.Equal("void F {\n  x = 1\n}\n" , printed.Output);
        Assert.Equal("void F {\nx = 1\n}\n" , File.ReadAllText(path));
        Run("" , "format" , path , "--write");
        Assert.Equal("void F {\n    x = 1\n}\n" , File.ReadAllText(path));
    }

    [Fact]
    public void UsageErrors()
    {
        Assert.Equal(2 , Run("" , "run").Code);
        Assert.Equal(2 , Run("" , "run" , "a.uno" , "--bogus").Code);
        Assert.Equal(2 , Run("" , "--mode" , "fast" , "a.uno").Code);
        Assert.Equal(1 , Run("" , "run" , "missing.uno").Code);
        var version = Run("" , "--version");
        Assert.StartsWith("JyunoSdk 2." , version.Output);
        Assert.Contains("(Jyuno 2." , version.Output);
    }
}

[Collection("Cli")]
public class ReplTests
{
    static (string Output, string Error) Repl(string input , params string[] args)
    {
        StringWriter output = new(), error = new();
        Program.Run(new[] { "repl" }.Concat(args).ToArray() , new StringReader(input) , output , error);
        return (output.ToString().Replace("\r\n" , "\n"), error.ToString().Replace("\r\n" , "\n"));
    }

    [Fact]
    public void EvaluatesSnippets()
    {
        var (output, error) = Repl("x = 20\nx + 1\n\"a\\tb\"\n'c'\n[1, 2]\nConsole.WriteLine \"hi\"\nMath.Sqrt 16.0\n");
        Assert.Equal("" , error);
        Assert.Equal("21\n\"a\\tb\"\n'c'\n[1, 2]\nhi\n4\n" , output);
    }

    [Fact]
    public void ReadsMultiLineInput()
    {
        var (output, error) = Repl("auto F, a {\n  if a > 1 {\n    return a * 2\n  }\n  return 0\n}\nF 4\ny = 1 +\n  2\ny\nxs = [1,\n 2]\nxs.Count\n/* 주석\n*/ 5\n");
        Assert.Equal("" , error);
        Assert.Equal("8\n3\n2\n5\n" , output);
    }

    [Fact]
    public void ReportsErrorsAndContinues()
    {
        var (output, error) = Repl("z = Foo\nthrow \"boom\"\nn = 1 / 0\nok = 1\nok\n");
        Assert.Contains("오류: 1:5: 'Foo'이(가) 정의되지 않았습니다." , error);
        Assert.Contains("오류: 잡지 않은 throw: \"boom\"" , error);
        Assert.Contains("0으로 나눌수 없습니다" , error);
        Assert.Equal("1\n" , output);
    }

    [Fact]
    public void Commands()
    {
        var (output, error) = Repl(".help Console.WriteLine\n.help for\n.help Sqrt\nx = 1\n.mode jit\nx\n.mode\n.history\nexit\nunreached\n");
        Assert.Contains("값을 출력하고 줄을 바꿉니다." , output);
        Assert.Contains("for — " , output);
        Assert.Contains("'Sqrt'" , output);
        Assert.Contains("실행 방식을 Jit(으)로 바꾸고 새로 시작했습니다." , output);
        // 새로 시작했으므로 x가 없음
        Assert.Contains("'x'이(가) 정의되지 않았습니다." , error);
        Assert.Contains("실행 방식: Jit" , output);
        Assert.DoesNotContain("unreached" , output + error);
    }

    [Fact]
    public void CancelsMultiLineInput()
    {
        var (output, error) = Repl("void F {\n.cancel\nx = 3\nx\n");
        Assert.Equal("" , error);
        Assert.Equal("3\n" , output);
    }
}
