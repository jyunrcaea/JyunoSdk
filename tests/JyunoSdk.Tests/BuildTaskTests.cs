using Jyuno.Build;
using Microsoft.Build.Framework;

namespace JyunoSdk.Tests;

/// <summary>Jyuno.Build의 MSBuild 태스크 (프로젝트에서 패키지로 쓰는 것은 <see cref="PackageWorksInProject"/>)</summary>
public class BuildTaskTests
{
    sealed class Engine : IBuildEngine
    {
        public List<BuildErrorEventArgs> Errors { get; } = new();
        public bool ContinueOnError => false;
        public int LineNumberOfTaskNode => 0;
        public int ColumnNumberOfTaskNode => 0;
        public string ProjectFileOfTaskNode => "test.csproj";
        public bool BuildProjectFile(string file , string[] targets , System.Collections.IDictionary properties , System.Collections.IDictionary outputs) => throw new NotSupportedException();
        public void LogCustomEvent(CustomBuildEventArgs e) { }
        public void LogErrorEvent(BuildErrorEventArgs e) => Errors.Add(e);
        public void LogMessageEvent(BuildMessageEventArgs e) { }
        public void LogWarningEvent(BuildWarningEventArgs e) { }
    }

    sealed class Item : ITaskItem
    {
        readonly Dictionary<string , string> metadata = new(StringComparer.OrdinalIgnoreCase);
        public Item(string path , params (string Name, string Value)[] values)
        {
            ItemSpec = path;
            metadata["FullPath"] = Path.GetFullPath(path);
            foreach (var (name, value) in values)
                metadata[name] = value;
        }
        public string ItemSpec { get; set; }
        public System.Collections.ICollection MetadataNames => metadata.Keys;
        public int MetadataCount => metadata.Count;
        public string GetMetadata(string name) => metadata.TryGetValue(name , out var value) ? value : "";
        public void SetMetadata(string name , string value) => metadata[name] = value;
        public void RemoveMetadata(string name) => metadata.Remove(name);
        public void CopyMetadataTo(ITaskItem destination) => throw new NotSupportedException();
        public System.Collections.IDictionary CloneCustomMetadata() => new Dictionary<string , string>(metadata);
    }

    static string Folder() => Directory.CreateTempSubdirectory("jyuno-task-").FullName;

    static string Write(string folder , string name , string code)
    {
        string path = Path.Combine(folder , name);
        File.WriteAllText(path , code);
        return path;
    }

    static (bool Success, string[] Files, List<BuildErrorEventArgs> Errors) Run(string folder , params ITaskItem[] scripts)
    {
        var engine = new Engine();
        var task = new GenerateJyunoScripts { BuildEngine = engine , Scripts = scripts , OutputDirectory = Path.Combine(folder , "obj") , RootNamespace = "App" };
        return (task.Execute(), task.GeneratedFiles, engine.Errors);
    }

    [Fact]
    public void GeneratesCode()
    {
        string folder = Folder();
        Write(folder , "lib.uno" , "auto Twice { x => return x * 2 }\n");
        string game = Write(folder , "my-game.uno" , "using Jyuno\nimport \"lib.uno\"\nConsole.WriteLine (Twice 2)\nGame.Spawn 1 \"a\"\n");
        string other = Write(folder , "other.uno" , "using Jyuno\nt = Thread { }\nt.Run\n");
        var items = new[] { new Item(game , ("Host" , "Game.Spawn")) , new Item(other , ("Libraries" , "all") , ("Namespace" , "Mods") , ("ClassName" , "Plugin") , ("Public" , "false")) };
        var result = Run(folder , items);
        Assert.Empty(result.Errors);
        Assert.True(result.Success);
        Assert.Equal(new[] { "App.MyGame.g.cs" , "Mods.Plugin.g.cs" } , result.Files.Select(Path.GetFileName));
        Assert.Contains("public sealed partial class MyGame" , File.ReadAllText(result.Files[0]));
        Assert.Contains("internal sealed partial class Plugin" , File.ReadAllText(result.Files[1]));

        // 내용이 같으면 다시 쓰지 않음 (C# 컴파일을 건너뜀)
        var old = new DateTime(2020 , 1 , 1 , 0 , 0 , 0 , DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(result.Files[0] , old);
        Assert.True(Run(folder , items).Success);
        Assert.Equal(old , File.GetLastWriteTimeUtc(result.Files[0]));
    }

    [Fact]
    public void ReportsErrorsWithPositions()
    {
        string folder = Folder();
        string bad = Write(folder , "bad.uno" , "using Jyuno\nx = Foo 1\n");
        string dynamic = Write(folder , "dynamic.uno" , "using Jyuno\npath = \"bad.uno\"\nimport path\n");
        var result = Run(folder , new Item(bad) , new Item(dynamic) , new Item(Path.Combine(folder , "none.uno")) , new Item(bad , ("Libraries" , "bogus") , ("ClassName" , "Bogus")));
        Assert.False(result.Success);
        Assert.Equal(new[] { "JY2001" , "JY3001" , "JY3002" , "JY3002" } , result.Errors.Select(e => e.Code));
        Assert.Equal((bad, 2, 5) , (result.Errors[0].File, result.Errors[0].LineNumber, result.Errors[0].ColumnNumber));
        Assert.Equal((dynamic, 3, 1) , (result.Errors[1].File, result.Errors[1].LineNumber, result.Errors[1].ColumnNumber));
    }

    [Fact]
    public void RejectsDuplicateClasses()
    {
        string folder = Folder();
        string one = Write(folder , "a-b.uno" , "x = 1\n"), two = Write(folder , "a_b.uno" , "x = 1\n");
        Assert.True(Run(folder , new Item(one) , new Item(two)).Success);
        Assert.Contains("둘 이상" , Assert.Single(Run(folder , new Item(one) , new Item(one)).Errors).Message);
    }

    // 만든 패키지를 프로젝트에서 씀: JYUNO_PACKAGES(Jyuno.Build 패키지가 있는 폴더)가 있을 때만. 아직 배포하지 않은 Jyuno는 JYUNO_SOURCE로
    [Fact]
    public void PackageWorksInProject()
    {
        if (Environment.GetEnvironmentVariable("JYUNO_PACKAGES") is not { Length: > 0 } packages)
            return;
        string folder = Folder();
        string jyuno = Environment.GetEnvironmentVariable("JYUNO_SOURCE") is { Length: > 0 } source ? $"<ProjectReference Include=\"{Path.GetFullPath(source)}\" />" : "";
        Write(folder , "lib.uno" , "auto Twice { x => return x * 2 }\n");
        Write(folder , "app.csproj" , $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net11.0</TargetFramework>
                <RestoreAdditionalProjectSources>{Path.GetFullPath(packages)}</RestoreAdditionalProjectSources>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Jyuno.Build" Version="{JyunoSdk.Cli.Program.SdkVersion}" />
                {jyuno}
                <JyunoScript Include="game.uno" />
              </ItemGroup>
            </Project>
            """);
        Write(folder , "Program.cs" , """
            var runtime = new Jyuno.Runtime().AddLibrary(Jyuno.JyunoLibrary.Default);
            runtime.Out = System.Console.Out;
            app.Game.Run(runtime);
            """);
        Write(folder , "game.uno" , "using Jyuno\nimport \"lib.uno\"\nConsole.WriteLine (Twice 21)\n");
        string cache = Path.Combine(Path.GetFullPath(packages) , ".cache-test");
        foreach (string id in new[] { "jyuno" , "jyuno.build" })
            if (Directory.Exists(Path.Combine(cache , id)))
                Directory.Delete(Path.Combine(cache , id) , true);
        (int Code, string Output) dotnet(params string[] args)
        {
            var psi = new System.Diagnostics.ProcessStartInfo("dotnet" , args) { RedirectStandardOutput = true , UseShellExecute = false , WorkingDirectory = folder };
            psi.Environment["NUGET_PACKAGES"] = cache;
            psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
            using var p = System.Diagnostics.Process.Start(psi)!;
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, output);
        }
        var build = dotnet("build" , "-o" , "out" , "-nodeReuse:false" , "-p:UseSharedCompilation=false");
        Assert.True(build.Code == 0 , build.Output);
        Assert.Equal("42" , dotnet(Path.Combine("out" , "app.dll")).Output.Trim());

        // 스크립트의 오류는 파일과 줄이 있는 빌드 오류
        Write(folder , "lib.uno" , "auto Twice { x => return x * 2 }\ny = Foo\n");
        build = dotnet("build" , "-o" , "out" , "-nodeReuse:false" , "-p:UseSharedCompilation=false");
        Assert.NotEqual(0 , build.Code);
        Assert.Contains("lib.uno(2,5): " , build.Output);
        Assert.Contains("JY2001" , build.Output);
    }
}
