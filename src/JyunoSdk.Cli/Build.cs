using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Jyuno;
using Jyuno.Build;
using JyunoSdk.Analysis;

namespace JyunoSdk.Cli;

/// <summary>
/// jyuno build: 스크립트를 실행하기 전에 코드로 바꿈.
/// --cs는 AOT(Native C#) 코드, --js는 Native JS 파일, --aot는 Jyuno.Build 패키지를 쓰는 임시 프로젝트로 NativeAOT 실행 파일을 만듦.
/// </summary>
static class Build
{
    public static int Run(CliOptions options , TextWriter output , TextWriter error)
    {
        if (options.Files.Count is not 1)
            throw new UsageException("만들 스크립트 파일 하나를 지정해야 합니다.");
        if (options.Target is null)
            throw new UsageException("무엇을 만들지 정해야 합니다. (--cs, --js, --aot)");
        if (options.Target == "aot")
            CheckNativeOptions(options);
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
                    ClassName = options.Target == "aot" ? "Script" : options.ClassName ?? ScriptNames.ClassName(name) ,
                    Public = options.Target != "aot"
                })
            };
        }
        catch (JyunoException e)
        {
            foreach (var problem in ScriptErrors.From(e , full))
            {
                string where = Program.Display(problem.File , path) + (problem.Line > 0 ? $":{problem.Line}" : "") + (problem.Column > 0 ? $":{problem.Column}" : "");
                error.WriteLine($"{where}: 오류: {problem.Message}");
            }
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

        // NativeAOT: 스크립트를 JyunoScript로 넣은 임시 프로젝트를 dotnet publish (C# 코드는 Jyuno.Build 패키지가 빌드 중에 만듦)
        // 위에서 만든 코드는 쓰지 않고, 스크립트의 오류를 dotnet을 부르기 전에 알려주는 데만 씀
        string outputDir = Path.GetFullPath(options.Output ?? "bin");
        string project = Path.Combine(Path.GetTempPath() , "jyuno-build" , Hash(full));
        CreateProject(project , name , full , options);
        output.WriteLine($"NativeAOT로 컴파일하는 중입니다... ({project})");
        var (exitCode, log) = Publish(project , outputDir , options);
        string logFile = Path.Combine(project , "publish.log");
        File.WriteAllText(logFile , log);
        if (exitCode != 0)
        {
            // 트리밍 경고가 많으면 진짜 오류가 묻히므로 뺌 (전체는 로그 파일에)
            error.WriteLine(string.Join("\n" , log.Split('\n').Where(line => !trimWarning.IsMatch(line))).TrimEnd());
            error.WriteLine($"전체 로그: {logFile}");
            error.WriteLine($"dotnet publish가 실패했습니다. (종료 코드 {exitCode}) NativeAOT에는 .NET SDK와 플랫폼의 C/C++ 도구(Linux는 clang, Windows는 Visual Studio의 C++ 데스크톱 개발)가 필요합니다.");
            if (log.Contains("NETSDK1045" , StringComparison.Ordinal))
                error.WriteLine($"설치된 .NET SDK가 {Framework(options)}을(를) 지원하지 않습니다. --framework로 다른 버전을 정하거나 .NET SDK를 설치하세요.");
            return 1;
        }
        WriteTrimWarnings(TrimWarnings(log) , logFile , error);
        string exe = Path.Combine(outputDir , OperatingSystem.IsWindows() ? name + ".exe" : name);
        output.WriteLine($"{Program.Display(exe , exe)}을(를) 만들었습니다.");
        return 0;
    }

    /// <summary>dotnet을 부르기 전에 알 수 있는 잘못된 옵션</summary>
    static void CheckNativeOptions(CliOptions options)
    {
        if (options.Framework is string framework && !(Regex.Match(framework , @"^net(\d+)\.0$") is { Success: true } match && int.TryParse(match.Groups[1].Value , out int major) && major >= 8))
            throw new UsageException($"'{framework}'은(는) NativeAOT로 만들 수 있는 대상 프레임워크가 아닙니다. (net8.0 이상, 예: net11.0)");
        if (options.RuntimeId is string rid && TargetOS(rid) is string target && target != HostOS)
            throw new UsageException($"NativeAOT는 다른 운영체제용으로 만들 수 없습니다. ('{rid}'은(는) {target}에서 만들어야 합니다. 지금은 {HostOS})");
    }

    static string HostOS => OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";

    /// <summary>런타임 ID를 만들 수 있는 운영체제 (모르는 런타임 ID는 null: dotnet이 판단)</summary>
    internal static string? TargetOS(string runtimeId)
    {
        string os = runtimeId.Split('-')[0].ToLowerInvariant();
        // linux-bionic(Android)은 다른 운영체제에서도 NDK로 만들 수 있음
        if (runtimeId.StartsWith("linux-bionic" , StringComparison.OrdinalIgnoreCase))
            return null;
        return os switch {
            "win" => "Windows",
            "linux" => "Linux",
            "osx" => "macOS",
            _ => null
        };
    }

    static string Framework(CliOptions options) => options.Framework ?? $"net{Environment.Version.Major}.0";

    // ILC(NativeAOT 컴파일러)의 경고: 'Trim analysis warning IL2026:', 'AOT analysis warning IL3050:'와 어셈블리마다 하나로 묶은 IL2104, IL3053
    // '--jyuno-source'로 Jyuno를 빌드할 때 나는 C# 분석기의 경고('warning IL2026:')는 실행 파일에 들어가지 않는 코드도 세므로 뺌
    static readonly Regex trimWarning = new(@"\banalysis warning (IL\d{4})\s*:|\bwarning (IL2104|IL3053)\s*:");

    /// <summary>발행 로그의 트리밍/AOT 경고 (MSBuild는 같은 경고를 끝에 다시 보여주므로 하나로)</summary>
    internal static List<(string Code, string Text)> TrimWarnings(string log)
    {
        var warnings = new List<(string, string)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in log.Split('\n'))
        {
            var match = trimWarning.Match(line);
            if (!match.Success)
                continue;
            // 끝의 [프로젝트 경로]는 뺌
            string text = Regex.Replace(line.Trim() , @"\s*\[[^\[\]]*proj(::[^\[\]]*)?\]$" , "");
            if (seen.Add(text))
                warnings.Add((match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value, text));
        }
        return warnings;
    }

    internal static void WriteTrimWarnings(List<(string Code, string Text)> warnings , string logFile , TextWriter error)
    {
        const int shown = 5;
        if (warnings.Count == 0)
            return;
        string codes = string.Join(", " , warnings.GroupBy(w => w.Code).OrderByDescending(g => g.Count()).ThenBy(g => g.Key , StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}개"));
        error.WriteLine($"트리밍/AOT 경고 {warnings.Count}개 ({codes})");
        foreach (var (_, text) in warnings.Take(shown))
            error.WriteLine("  " + text);
        if (warnings.Count > shown)
            error.WriteLine($"  ... 외 {warnings.Count - shown}개");
        error.WriteLine($"  전체 로그: {logFile}");
    }

    static string Hash(string text)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes , 0 , 8).ToLowerInvariant();
    }

    static string Xml(string text) => System.Security.SecurityElement.Escape(text) ?? "";

    /// <summary>MSBuild 항목과 속성에서 뜻이 있는 글자를 그대로 쓰게 함 (<c>%</c>, <c>$</c>, <c>;</c> 등)</summary>
    static string Value(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text)
            sb.Append("%$@;*?'()".Contains(c) ? $"%{(int)c:X2}" : c.ToString());
        return Xml(sb.ToString());
    }

    static string Literal(string text) => "\"" + text.Replace("\\" , "\\\\").Replace("\"" , "\\\"") + "\"";

    /// <summary>NativeAOT 프로젝트 (스크립트를 넣은 csproj, Main)</summary>
    internal static void CreateProject(string folder , string name , string script , CliOptions options)
    {
        Directory.CreateDirectory(folder);
        // 2.0.0-preview.4까지의 jyuno가 같은 폴더에 만든 코드 (남아 있으면 클래스가 겹침)
        File.Delete(Path.Combine(folder , "Script.g.cs"));
        string jyuno = options.JyunoSource is string source
            ? $"""<ProjectReference Include="{Value(Path.GetFullPath(source))}" />"""
            : $"""<PackageReference Include="Jyuno" Version="{Xml(Program.JyunoVersion)}" />""";
        string feed = options.PackageSource is string packages
            ? $"<RestoreAdditionalProjectSources>{Value(Path.GetFullPath(packages))}</RestoreAdditionalProjectSources>"
            : "";
        var libraries = options.Libraries.ToJyunoLibraries().ToList();
        File.WriteAllText(Path.Combine(folder , "app.csproj") , $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <!-- jyuno build의 NativeAOT 프로젝트 -->
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>{Framework(options)}</TargetFramework>
                <AssemblyName>{Value(name)}</AssemblyName>
                <RootNamespace>JyunoApp</RootNamespace>
                <Nullable>disable</Nullable>
                <PublishAot>true</PublishAot>
                <InvariantGlobalization>true</InvariantGlobalization>
                <SatelliteResourceLanguages>en</SatelliteResourceLanguages>
                <DebugType>none</DebugType>
                <StripSymbols>true</StripSymbols>
                <!-- 경고를 어셈블리마다 하나로 묶지 않음 (jyuno build가 모아서 보여줌) -->
                <TrimmerSingleWarn>false</TrimmerSingleWarn>
                {feed}
              </PropertyGroup>
              <ItemGroup>
                {jyuno}
                <PackageReference Include="Jyuno.Build" Version="{Xml(Program.SdkVersion)}" />
              </ItemGroup>
              <ItemGroup>
                <JyunoScript Include="{Value(script)}" Namespace="JyunoApp" ClassName="Script" Public="false"
                             Libraries="{(libraries.Count == 0 ? "none" : string.Join("," , libraries.Select(l => l.Name.ToLowerInvariant())))}" Import="{options.Import}" Host="{Value(string.Join("," , options.Hosts))}" />
              </ItemGroup>
            </Project>
            """);

        // import한 파일은 만들 때 함께 들어가므로 실행 파일의 런타임에는 import 설정이 없음
        string addLibraries = libraries.Count == 0 ? "" : $"        runtime.AddLibrary({string.Join(" , " , libraries.Select(l => "global::Jyuno.JyunoLibrary." + l.Name))});\n";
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
            {{addLibraries}}        runtime.Out = stdout;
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

    static (int ExitCode, string Log) Publish(string project , string outputDir , CliOptions options)
    {
        var psi = new ProcessStartInfo("dotnet") {
            RedirectStandardOutput = true ,
            RedirectStandardError = true ,
            UseShellExecute = false ,
            WorkingDirectory = project ,
        };
        // 빌드 서버(MSBuild 노드, 컴파일러 서버)가 출력 파이프를 물려받으면 끝을 읽지 못하므로 쓰지 않음
        foreach (string arg in new[] { "publish" , "app.csproj" , "-c" , "Release" , "-r" , options.RuntimeId ?? RuntimeInformation.RuntimeIdentifier , "-o" , outputDir , "-nologo" , "-v" , "q" ,
                     "-nodeReuse:false" , "-p:UseSharedCompilation=false" , "--disable-build-servers" })
            psi.ArgumentList.Add(arg);
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        psi.Environment["DOTNET_NOLOGO"] = "1";
        psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
        // 로컬 폴더의 패키지는 같은 버전으로 다시 만들 수 있으므로, 컴퓨터의 패키지 폴더에 섞지 않고 매번 새로 풂
        if (options.PackageSource is string packages)
        {
            string cache = Path.Combine(Path.GetFullPath(packages) , ".cache");
            foreach (string id in new[] { "jyuno" , "jyuno.build" })
                if (Directory.Exists(Path.Combine(cache , id)))
                    Directory.Delete(Path.Combine(cache , id) , recursive: true);
            psi.Environment["NUGET_PACKAGES"] = cache;
        }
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
