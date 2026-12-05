using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Jyuno;
using JyunoSdk.Analysis;

namespace JyunoSdk.Cli;

/// <summary>
/// jyuno build: 스크립트를 실행하기 전에 코드로 바꿈.
/// --cs는 AOT(Native C#) 코드, --js는 Native JS 파일, --aot는 C# 코드로 NativeAOT 실행 파일을 만듦.
/// </summary>
static class Build
{
    public static int Run(CliOptions options , TextWriter output , TextWriter error)
    {
        if (options.Files.Count is not 1)
            throw new UsageException("만들 스크립트 파일 하나를 지정해야 합니다.");
        if (options.Target is null)
            throw new UsageException("무엇을 만들지 정해야 합니다. (--cs, --js, --aot)");
        string path = options.Files[0];
        if (!File.Exists(path))
        {
            error.WriteLine($"'{path}' 파일이 존재하지 않습니다.");
            return 1;
        }
        string full = Path.GetFullPath(path);
        string name = Path.GetFileNameWithoutExtension(full);
        Runtime runtime = options.CreateRuntime(Path.GetDirectoryName(full));
        string code;
        try
        {
            code = options.Target switch {
                "js" => runtime.GenerateJavaScriptFile(full , new JavaScriptOptions { GlobalName = options.GlobalName ?? "JyunoProgram" }),
                _ => runtime.GenerateCSharpFile(full , new CSharpOptions {
                    Namespace = options.Target == "aot" ? "JyunoApp" : options.Namespace ,
                    ClassName = options.Target == "aot" ? "Script" : options.ClassName ?? ClassName(name) ,
                    Public = options.Target != "aot"
                })
            };
        }
        catch (JyunoCompileException e)
        {
            foreach (var diagnostic in e.Errors)
                error.WriteLine($"{Program.Display(diagnostic.File , path)}:{diagnostic.Line}:{diagnostic.Column}: 오류: {diagnostic.Message}");
            return 1;
        }
        catch (JyunoException e)
        {
            error.WriteLine($"{Program.Display(e.File , path)}: 오류: {e.Message}");
            return 1;
        }

        if (options.Target is "cs" or "js")
        {
            string target = options.Output ?? Path.ChangeExtension(full , options.Target == "js" ? ".js" : ".g.cs");
            string? dir = Path.GetDirectoryName(Path.GetFullPath(target));
            if (dir is not null)
                Directory.CreateDirectory(dir);
            File.WriteAllText(target , code);
            output.WriteLine($"{Program.Display(Path.GetFullPath(target) , target)}을(를) 만들었습니다.");
            return 0;
        }

        // NativeAOT: 임시 프로젝트에 만든 C# 코드와 Main을 넣고 dotnet publish
        string outputDir = Path.GetFullPath(options.Output ?? "bin");
        string project = Path.Combine(Path.GetTempPath() , "jyuno-build" , Hash(full));
        CreateProject(project , name , code , options);
        output.WriteLine($"NativeAOT로 컴파일하는 중입니다... ({project})");
        var (exitCode, log) = Publish(project , outputDir , options.RuntimeId ?? RuntimeInformation.RuntimeIdentifier);
        if (exitCode != 0)
        {
            error.WriteLine(log.TrimEnd());
            error.WriteLine($"dotnet publish가 실패했습니다. (종료 코드 {exitCode}) NativeAOT에는 .NET SDK와 플랫폼의 C/C++ 도구(Linux는 clang, Windows는 Visual Studio의 C++ 데스크톱 개발)가 필요합니다.");
            return 1;
        }
        string exe = Path.Combine(outputDir , OperatingSystem.IsWindows() && (options.RuntimeId ?? "win").StartsWith("win" , StringComparison.Ordinal) ? name + ".exe" : name);
        output.WriteLine($"{Program.Display(exe , exe)}을(를) 만들었습니다.");
        return 0;
    }

    /// <summary>파일 이름으로 C# 클래스 이름 (글자와 숫자만, 숫자로 시작하지 않게)</summary>
    internal static string ClassName(string name)
    {
        var sb = new StringBuilder();
        bool upper = true;
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                sb.Append(upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            else
                upper = true;
        }
        if (sb.Length == 0 || char.IsDigit(sb[0]))
            sb.Insert(0 , "Script");
        return sb.ToString();
    }

    static string Hash(string text)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes , 0 , 8).ToLowerInvariant();
    }

    static string Xml(string text) => System.Security.SecurityElement.Escape(text) ?? "";

    static string Literal(string text) => "\"" + text.Replace("\\" , "\\\\").Replace("\"" , "\\\"") + "\"";

    /// <summary>NativeAOT 프로젝트 (만든 코드, Main, csproj)</summary>
    internal static void CreateProject(string folder , string name , string code , CliOptions options)
    {
        Directory.CreateDirectory(folder);
        string tfm = $"net{Environment.Version.Major}.0";
        string reference = options.JyunoSource is string source
            ? $"""<ProjectReference Include="{Xml(Path.GetFullPath(source))}" />"""
            : $"""<PackageReference Include="Jyuno" Version="{Xml(Program.JyunoVersion)}" />""";
        File.WriteAllText(Path.Combine(folder , "app.csproj") , $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <!-- jyuno build의 NativeAOT 프로젝트 -->
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>{tfm}</TargetFramework>
                <AssemblyName>{Xml(name)}</AssemblyName>
                <RootNamespace>JyunoApp</RootNamespace>
                <Nullable>disable</Nullable>
                <PublishAot>true</PublishAot>
                <InvariantGlobalization>true</InvariantGlobalization>
                <SatelliteResourceLanguages>en</SatelliteResourceLanguages>
                <DebugType>none</DebugType>
                <StripSymbols>true</StripSymbols>
              </PropertyGroup>
              <ItemGroup>
                {reference}
              </ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(folder , "Script.g.cs") , code);

        string libraries = string.Join(" , " , options.Libraries.ToJyunoLibraries().Select(l => "global::Jyuno.JyunoLibrary." + l.Name));
        string import = options.Import switch {
            "any" => "global::Jyuno.ImportPolicy.AllowAll",
            "folder" => "global::Jyuno.ImportPolicy.Directories(global::System.Environment.CurrentDirectory)",
            _ => "global::Jyuno.ImportPolicy.Disabled"
        };
        var settings = new StringBuilder();
        if (options.MaxThreads is int threads)
            settings.Append($"        runtime.MaxThreads = {threads};\n");
        if (options.CallDepth is int depth)
            settings.Append($"        runtime.CallDepthLimit = {depth};\n");
        File.WriteAllText(Path.Combine(folder , "Program.cs") , $$"""
            // jyuno build --aot가 만든 실행 파일의 시작점: jyuno 명령어로 실행할 때와 같은 출력, 오류, 종료 코드
            using System;
            using System.Threading;
            using Jyuno;

            static class Program
            {
                static int Main()
                {
                    Console.OutputEncoding = System.Text.Encoding.UTF8;
                    var stdout = new System.IO.StreamWriter(Console.OpenStandardOutput() , new System.Text.UTF8Encoding(false)) { AutoFlush = false };
                    var runtime = new Runtime();
                    runtime.AddLibrary({{libraries}});
                    runtime.Import = {{import}};
                    runtime.Out = stdout;
                    runtime.In = Console.In;
            {{settings}}        using var cancel = new CancellationTokenSource();
                    Console.CancelKeyPress += (_ , e) => {
                        if (cancel.IsCancellationRequested)
                            return;
                        e.Cancel = true;
                        cancel.Cancel();
                    };
                    try
                    {
                        object result = JyunoApp.Script.Run(runtime , cancel.Token);
                        stdout.Flush();
                        return result switch {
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
                    }
                    catch (OperationCanceledException) when (cancel.IsCancellationRequested)
                    {
                        stdout.Flush();
                        Console.Error.WriteLine({{Literal(name)}} + ": 실행을 멈췄습니다.");
                        return 130;
                    }
                    catch (JyunoException e)
                    {
                        stdout.Flush();
                        string where = (e.File ?? {{Literal(name + ".uno")}}) + (e.Line > 0 ? ":" + e.Line : "");
                        string message = e is JyunoThrownException thrown ? "잡지 않은 throw: " + global::Jyuno.Execution.Values.Show(thrown.Value) : e.Message;
                        Console.Error.WriteLine(where + ": 오류: " + message);
                        return 1;
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        stdout.Flush();
                        Console.Error.WriteLine({{Literal(name)}} + ": 오류: " + e.GetType().Name + ": " + e.Message);
                        return 1;
                    }
                }
            }
            """);
    }

    static (int ExitCode, string Log) Publish(string project , string outputDir , string runtimeId)
    {
        var psi = new ProcessStartInfo("dotnet") {
            RedirectStandardOutput = true ,
            RedirectStandardError = true ,
            UseShellExecute = false ,
            WorkingDirectory = project ,
        };
        // 빌드 서버(MSBuild 노드, 컴파일러 서버)가 출력 파이프를 물려받으면 끝을 읽지 못하므로 쓰지 않음
        foreach (string arg in new[] { "publish" , "app.csproj" , "-c" , "Release" , "-r" , runtimeId , "-o" , outputDir , "-nologo" , "-v" , "q" ,
                     "-nodeReuse:false" , "-p:UseSharedCompilation=false" , "--disable-build-servers" })
            psi.ArgumentList.Add(arg);
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        psi.Environment["DOTNET_NOLOGO"] = "1";
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        Process? started;
        try
        {
            started = Process.Start(psi);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return (1, $"dotnet을 실행할 수 없습니다: {e.Message}");
        }
        using var process = started ?? throw new InvalidOperationException("dotnet을 실행할 수 없습니다.");
        var stderr = process.StandardError.ReadToEndAsync();
        string stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdout + stderr.Result);
    }
}
