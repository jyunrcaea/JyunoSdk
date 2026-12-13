using System.Reflection;
using Jyuno;
using JyunoSdk.Analysis;
using JyunoSdk.LanguageServer;

namespace JyunoSdk.Cli;

public static class Program
{
    public static string SdkVersion { get; } = InformationalVersion(typeof(Program).Assembly);
    public static string JyunoVersion { get; } = InformationalVersion(typeof(Runtime).Assembly);

    static string InformationalVersion(Assembly assembly)
    {
        string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (version is null)
            return assembly.GetName().Version?.ToString(3) ?? "?";
        int plus = version.IndexOf('+');
        return plus < 0 ? version : version[..plus];
    }

    public const string Usage = @"사용법:
  jyuno                          대화형 프롬프트(REPL)를 실행합니다.
  jyuno <파일> [옵션]            스크립트 파일을 실행합니다.
  jyuno run <파일> [옵션]        스크립트 파일을 실행합니다.
  jyuno check <파일...> [옵션]   실행하지 않고 문법, 이름, 타입 오류를 검사합니다.
  jyuno format <파일...> [--write] [--spaces <n> | --tabs]
                                 중괄호 구조에 맞춰 들여쓰기를 정리합니다. (--write: 파일에 저장)
  jyuno build <파일> --cs [-o <파일.cs>] [--namespace <이름>] [--class <이름>]
                                 AOT(Native C#): 프로그램에 넣어 컴파일할 C# 코드를 만듭니다.
  jyuno build <파일> --js [-o <파일.js>] [--global-name <이름>]
                                 Native JS: Node.js나 브라우저에서 도는 JavaScript 파일을 만듭니다.
  jyuno build <파일> --aot [-o <폴더>] [-r <런타임 ID>] [--framework <net11.0>]
                                 NativeAOT 실행 파일을 만듭니다. (.NET SDK와 C/C++ 도구 필요, 기본 폴더 bin)
  jyuno lsp                      Jyuno 언어 서버(LSP)를 표준 입출력으로 실행합니다.
  jyuno --version                버전을 출력합니다.

옵션:
  --jit                          JIT 방식으로 실행합니다. (기본은 Interpret, 결과는 같음)
  --mode <interpret|jit>         실행 방식
  --libraries <묶음,...>         넣을 라이브러리 (console, math, random, time, thread, default, all, none)
                                 기본값은 all (default와 thread)
  --no-import                    import를 허용하지 않습니다.
  --import-any                   모든 경로의 import를 허용합니다. (기본: 스크립트 파일의 폴더와 그 하위)
  --host <이름,...>              (check) 프로그램이 넣는 함수 이름 (인자를 검사하지 않는 함수로 봄)
  --max-threads <n>              스크립트가 한번에 실행할 수 있는 스레드 수 (기본 16)
  --call-depth <n>               함수 호출 깊이의 상한 (기본 1000)";

    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        return Run(args , Console.In , Console.Out , Console.Error , interactive: !Console.IsInputRedirected);
    }

    /// <summary>명령어를 실행하고 종료 코드를 돌려줌 (테스트에서 표준 입출력 대신 씀)</summary>
    public static int Run(string[] args , TextReader input , TextWriter output , TextWriter error , bool interactive = false)
    {
        string command = args.Length > 0 ? args[0] : "repl";
        string[] rest = args.Length > 0 ? args[1..] : Array.Empty<string>();
        try
        {
            switch (command)
            {
                case "--version" or "-v" or "version":
                    output.WriteLine($"JyunoSdk {SdkVersion} (Jyuno {JyunoVersion})");
                    return 0;
                case "--help" or "-h" or "help":
                    output.WriteLine(Usage);
                    return 0;
                case "repl" or "prompt":
                {
                    var options = CliOptions.Parse(rest);
                    if (options.Files.Count > 0)
                        throw new UsageException("대화형 프롬프트는 파일을 받지 않습니다. 파일을 실행하려면 jyuno run <파일>");
                    return new Repl(input , output , error , options , interactive).Run();
                }
                case "run":
                    return RunFile(CliOptions.Parse(rest) , input , output , error);
                case "check":
                    return Check(CliOptions.Parse(rest) , output , error);
                case "format" or "fmt":
                    return Format(CliOptions.Parse(rest) , output , error);
                case "build":
                    return Build.Run(CliOptions.Parse(rest) , output , error);
                case "lsp" or "language-server":
                    // VS Code의 languageclient는 --stdio 등의 인자를 붙이므로 나머지 인자는 무시
                    return new JyunoLanguageServer(Console.OpenStandardInput() , Console.OpenStandardOutput() , error).Run();
                default:
                {
                    var options = CliOptions.Parse(args);
                    if (options.Files.Count is 0)
                        return new Repl(input , output , error , options , interactive).Run();
                    return RunFile(options , input , output , error);
                }
            }
        }
        catch (UsageException e)
        {
            error.WriteLine(e.Message);
            error.WriteLine();
            error.WriteLine(Usage);
            return 2;
        }
    }

    /// <summary>오류 위치에 쓸 경로 (현재 디렉토리 아래면 상대 경로)</summary>
    internal static string Display(string? file , string fallback)
    {
        if (file is null)
            return fallback;
        string relative = Path.GetRelativePath(Environment.CurrentDirectory , file);
        return relative.StartsWith(".." , StringComparison.Ordinal) || Path.IsPathRooted(relative) ? file : relative;
    }

    static int RunFile(CliOptions options , TextReader input , TextWriter output , TextWriter error)
    {
        if (options.Files.Count is not 1)
            throw new UsageException("실행할 파일 하나를 지정해야 합니다.");
        string path = options.Files[0];
        if (!File.Exists(path))
        {
            error.WriteLine($"'{path}' 파일이 존재하지 않습니다.");
            return 1;
        }
        string full = Path.GetFullPath(path);
        Runtime runtime = options.CreateRuntime(Path.GetDirectoryName(full));
        runtime.In = input;
        runtime.Out = output;
        Script script;
        try
        {
            script = runtime.CompileFile(full , options.Mode);
        }
        catch (JyunoCompileException e)
        {
            foreach (var diagnostic in e.Errors)
                error.WriteLine($"{Display(diagnostic.File , path)}:{diagnostic.Line}:{diagnostic.Column}: 오류: {diagnostic.Message}");
            return 1;
        }
        catch (JyunoException e)
        {
            error.WriteLine($"{Display(e.File , path)}: 오류: {e.Message}");
            return 1;
        }

        // Ctrl+C: 처음에는 실행을 취소하고(반복과 함수 호출마다 확인), 한번 더 누르면 바로 끝냄
        using CancellationTokenSource cancel = new();
        ConsoleCancelEventHandler stop = (_ , e) => {
            if (cancel.IsCancellationRequested)
                return;
            e.Cancel = true;
            cancel.Cancel();
        };
        Console.CancelKeyPress += stop;
        try
        {
            object? result = script.Run(cancel.Token);
            output.Flush();
            return ExitCode(result);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            output.Flush();
            error.WriteLine($"{path}: 실행을 멈췄습니다.");
            return 130;
        }
        catch (JyunoException e)
        {
            output.Flush();
            string where = Display(e.File , path) + (e.Line > 0 ? $":{e.Line}" : "");
            string message = e is JyunoThrownException thrown ? $"잡지 않은 throw: {Repl.Show(thrown.Value)}" : e.Message;
            error.WriteLine($"{where}: 오류: {message}");
            return 1;
        }
        // 호스트(.NET)에서 난 예외도 스택 추적 대신 메시지만
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            output.Flush();
            error.WriteLine($"{path}: 오류: {e.GetType().Name}: {e.Message}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= stop;
        }
    }

    /// <summary>최상위 return의 값이 정수면 종료 코드</summary>
    static int ExitCode(object? result) => result switch {
        int i => i,
        long l => (int)Math.Clamp(l , int.MinValue , int.MaxValue),
        short s => s,
        sbyte b => b,
        byte b => b,
        ushort u => u,
        uint u => (int)Math.Min(u , int.MaxValue),
        ulong u => (int)Math.Min(u , (ulong)int.MaxValue),
        _ => 0
    };

    static int Check(CliOptions options , TextWriter output , TextWriter error)
    {
        if (options.Files.Count is 0)
            throw new UsageException("검사할 파일을 지정해야 합니다.");
        int errors = 0, warnings = 0;
        foreach (string path in options.Files)
        {
            if (!File.Exists(path))
            {
                error.WriteLine($"'{path}' 파일이 존재하지 않습니다.");
                errors++;
                continue;
            }
            string full = Path.GetFullPath(path);
            var document = JyunoDocument.Analyze(File.ReadAllText(full) , options.AnalyzerOptions(Path.GetDirectoryName(full)) , full);
            foreach (var diagnostic in document.Diagnostics)
            {
                output.WriteLine($"{path}:{diagnostic}");
                if (diagnostic.Severity is DiagnosticSeverity.Error)
                    errors++;
                else if (diagnostic.Severity is DiagnosticSeverity.Warning)
                    warnings++;
            }
        }
        output.WriteLine($"오류 {errors}개, 경고 {warnings}개");
        return errors > 0 ? 1 : 0;
    }

    static int Format(CliOptions options , TextWriter output , TextWriter error)
    {
        if (options.Files.Count is 0)
            throw new UsageException("정리할 파일을 지정해야 합니다.");
        var format = new FormatOptions(options.Spaces ?? 4 , options.Tabs);
        foreach (string path in options.Files)
        {
            if (!File.Exists(path))
            {
                error.WriteLine($"'{path}' 파일이 존재하지 않습니다.");
                return 1;
            }
            string text = File.ReadAllText(path);
            string formatted = Formatter.Format(text , format);
            if (options.Write)
            {
                if (formatted != text)
                    File.WriteAllText(path , formatted);
            }
            else
                output.Write(formatted);
        }
        return 0;
    }
}

sealed class UsageException : Exception
{
    public UsageException(string message) : base(message) { }
}

/// <summary>명령어의 옵션</summary>
sealed class CliOptions
{
    public List<string> Files { get; } = new();
    public ExecutionMode Mode { get; private set; } = ExecutionMode.Interpret;
    public JyunoLibraries Libraries { get; private set; } = JyunoLibraries.All;
    /// <summary>none, folder(스크립트 폴더와 하위), any</summary>
    public string Import { get; private set; } = "folder";
    public List<string> Hosts { get; } = new();
    public bool Write { get; private set; }
    public int? Spaces { get; private set; }
    public bool Tabs { get; private set; }
    public int? MaxThreads { get; private set; }
    public int? CallDepth { get; private set; }
    /// <summary>build: cs, js, aot</summary>
    public string? Target { get; private set; }
    public string? Output { get; private set; }
    public string? Namespace { get; private set; }
    public string? ClassName { get; private set; }
    public string? GlobalName { get; private set; }
    public string? RuntimeId { get; private set; }
    /// <summary>build --aot: NuGet 패키지 대신 쓸 Jyuno.csproj (Jyuno를 고치면서 시험할 때)</summary>
    public string? JyunoSource { get; private set; }
    /// <summary>build --aot: Jyuno.Build(와 Jyuno) 패키지를 nuget.org와 함께 찾을 로컬 폴더 (배포하기 전에 시험할 때)</summary>
    public string? PackageSource { get; private set; }
    /// <summary>build --aot: 대상 프레임워크 (null이면 jyuno가 실행 중인 .NET 버전)</summary>
    public string? Framework { get; private set; }

    public static CliOptions Parse(string[] args)
    {
        CliOptions options = new();
        for (int i = 0 ; i < args.Length ; i++)
        {
            string arg = args[i];
            string value() => ++i < args.Length ? args[i] : throw new UsageException($"'{arg}' 다음에 값이 필요합니다.");
            int number()
            {
                string text = value();
                return int.TryParse(text , out int n) && n > 0 ? n : throw new UsageException($"'{arg}' 다음에는 양의 정수가 와야 합니다.");
            }
            switch (arg.ToLowerInvariant())
            {
                case "--jit":
                    options.Mode = ExecutionMode.Jit;
                    break;
                case "--interpret":
                    options.Mode = ExecutionMode.Interpret;
                    break;
                case "--mode":
                    options.Mode = value().ToLowerInvariant() switch {
                        "jit" => ExecutionMode.Jit,
                        "interpret" or "interpreter" => ExecutionMode.Interpret,
                        string other => throw new UsageException($"'{other}'은(는) 알 수 없는 실행 방식입니다. (interpret, jit)")
                    };
                    break;
                case "--libraries" or "--library" or "--lib":
                {
                    string list = value();
                    options.Libraries = JyunoLibrariesExtensions.TryParse(list , out var libraries)
                        ? libraries
                        : throw new UsageException($"'{list}'에 알 수 없는 라이브러리 묶음이 있습니다. (console, math, random, time, thread, default, all, none)");
                    break;
                }
                case "--no-import":
                    options.Import = "none";
                    break;
                case "--import-any":
                    options.Import = "any";
                    break;
                case "--import":
                    options.Import = "folder";
                    break;
                case "--host":
                    options.Hosts.AddRange(value().Split(',' , StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    break;
                case "--write" or "-w":
                    options.Write = true;
                    break;
                case "--spaces":
                    options.Spaces = number();
                    break;
                case "--tabs":
                    options.Tabs = true;
                    break;
                case "--max-threads":
                    options.MaxThreads = number();
                    break;
                case "--call-depth":
                    options.CallDepth = number();
                    break;
                case "--cs" or "--native-cs" or "--csharp":
                    options.Target = "cs";
                    break;
                case "--js" or "--native-js" or "--javascript":
                    options.Target = "js";
                    break;
                case "--aot" or "--native":
                    options.Target = "aot";
                    break;
                case "-o" or "--output" or "--out":
                    options.Output = value();
                    break;
                case "--namespace":
                    options.Namespace = value();
                    break;
                case "--class":
                    options.ClassName = value();
                    break;
                case "--global-name":
                    options.GlobalName = value();
                    break;
                case "-r" or "--runtime":
                    options.RuntimeId = value();
                    break;
                case "-f" or "--framework":
                    options.Framework = value().ToLowerInvariant();
                    break;
                case "--package-source":
                    options.PackageSource = value();
                    break;
                case "--jyuno-source":
                    options.JyunoSource = value();
                    break;
                default:
                    if (arg.StartsWith('-') && arg.Length > 1 && !File.Exists(arg))
                        throw new UsageException($"'{arg}'은(는) 알 수 없는 옵션입니다.");
                    options.Files.Add(arg);
                    break;
            }
        }
        return options;
    }

    /// <summary>실행에 쓸 런타임 (folder는 import를 허용할 기준 폴더)</summary>
    public Runtime CreateRuntime(string? folder)
    {
        var runtime = new AnalyzerOptions { Libraries = Libraries , HostFunctions = Hosts }.CreateRuntime();
        runtime.Import = Import switch {
            "any" => ImportPolicy.AllowAll,
            "folder" => ImportPolicy.Directories(folder ?? Environment.CurrentDirectory),
            _ => ImportPolicy.Disabled
        };
        runtime.ImportBase = folder;
        if (MaxThreads is int threads)
            runtime.MaxThreads = threads;
        if (CallDepth is int depth)
            runtime.CallDepthLimit = depth;
        return runtime;
    }

    /// <summary>검사에 쓸 설정 (import 허용 범위는 실행과 같게)</summary>
    public AnalyzerOptions AnalyzerOptions(string? folder)
    {
        string root = Path.GetFullPath(folder ?? Environment.CurrentDirectory);
        string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return new AnalyzerOptions {
            Libraries = Libraries ,
            HostFunctions = Hosts ,
            ImportBase = folder ,
            AllowImport = Import switch {
                "any" => null,
                "folder" => request => request.FullPath.StartsWith(prefix , comparison),
                _ => _ => false
            } ,
        };
    }
}
