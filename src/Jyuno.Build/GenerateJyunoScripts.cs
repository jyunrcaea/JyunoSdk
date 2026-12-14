using System.Text;
using Microsoft.Build.Framework;

namespace Jyuno.Build;

/// <summary>
/// JyunoScript 항목을 AOT(Native C#) 코드로 바꾸는 MSBuild 태스크 (build/Jyuno.Build.targets가 CoreCompile 전에 부름).
/// 스크립트의 오류는 파일과 줄이 있는 빌드 오류로 알려줍니다.
/// </summary>
public sealed class GenerateJyunoScripts : ITask
{
    public IBuildEngine BuildEngine { get; set; } = null!;
    public ITaskHost? HostObject { get; set; }

    [Required]
    public ITaskItem[] Scripts { get; set; } = Array.Empty<ITaskItem>();
    /// <summary>만든 코드를 쓸 폴더 (obj 아래)</summary>
    [Required]
    public string OutputDirectory { get; set; } = "";
    /// <summary>Namespace 메타데이터가 없는 스크립트의 네임스페이스</summary>
    public string? RootNamespace { get; set; }

    /// <summary>만든 C# 파일 (Compile에 넣음)</summary>
    [Output]
    public string[] GeneratedFiles { get; set; } = Array.Empty<string>();

    public bool Execute()
    {
        bool success = true;
        // 파일 이름이 클래스 이름이고, Windows와 macOS의 파일 시스템은 대소문자를 가리지 않음
        var generated = new Dictionary<string , string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Scripts)
        {
            string script = item.GetMetadata("FullPath");
            if (!File.Exists(script))
            {
                success = Error("JY3002" , item.ItemSpec , 0 , 0 , $"'{item.ItemSpec}' 파일이 존재하지 않습니다.");
                continue;
            }
            try
            {
                var options = new CSharpOptions {
                    Namespace = Metadata(item , "Namespace") ?? (string.IsNullOrWhiteSpace(RootNamespace) ? null : RootNamespace) ,
                    ClassName = Metadata(item , "ClassName") ?? ScriptNames.ClassName(Path.GetFileNameWithoutExtension(script)) ,
                    Public = !string.Equals(Metadata(item , "Public") , "false" , StringComparison.OrdinalIgnoreCase)
                };
                string name = options.Namespace is null ? options.ClassName : options.Namespace + "." + options.ClassName;
                string target = Path.Combine(OutputDirectory , name + ".g.cs");
                if (generated.ContainsKey(target))
                {
                    success = Error("JY3002" , script , 0 , 0 , $"클래스 '{name}'을(를) 만드는 스크립트가 둘 이상입니다. ClassName이나 Namespace를 다르게 정하세요.");
                    continue;
                }
                generated.Add(target , script);
                string code = CreateRuntime(item , Path.GetDirectoryName(script)!).GenerateCSharpFile(script , options);
                WriteIfChanged(target , code);
            }
            catch (JyunoException e)
            {
                foreach (var error in ScriptErrors.From(e , script))
                    success = Error(error.Compile ? "JY2001" : "JY3001" , error.File ?? script , error.Line , error.Column , error.Message);
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
            {
                success = Error("JY3002" , script , 0 , 0 , e.Message);
            }
        }
        GeneratedFiles = generated.Keys.ToArray();
        return success;
    }

    static string? Metadata(ITaskItem item , string name)
    {
        string value = item.GetMetadata(name).Trim();
        return value.Length == 0 ? null : value;
    }

    static string[] Split(string? list) =>
        (list ?? "").Split(new[] { ',' , ';' } , StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();

    static Runtime CreateRuntime(ITaskItem item , string folder)
    {
        var runtime = new Runtime();
        runtime.AddLibrary(Libraries(Split(Metadata(item , "Libraries") ?? "default")));
        // 타입을 모르는 호스트 함수: 인자를 검사하지 않음 (실행할 때도 AddVariadicFunction으로 넣어야 함)
        foreach (string name in Split(Metadata(item , "Host")))
            runtime.AddVariadicFunction(name , _ => null);
        string import = Metadata(item , "Import") ?? "folder";
        runtime.Import = import.ToLowerInvariant() switch {
            "folder" => ImportPolicy.Directories(folder),
            "any" => ImportPolicy.AllowAll,
            "none" => ImportPolicy.Disabled,
            _ => throw new ArgumentException($"'{import}'은(는) 알 수 없는 import 범위입니다. (folder, any, none)")
        };
        runtime.ImportBase = folder;
        return runtime;
    }

    static JyunoLibrary[] Libraries(string[] names)
    {
        var libraries = new List<JyunoLibrary>();
        foreach (string name in names)
        {
            switch (name.ToLowerInvariant())
            {
                case "console": libraries.Add(JyunoLibrary.Console); break;
                case "math": libraries.Add(JyunoLibrary.Math); break;
                case "random": libraries.Add(JyunoLibrary.Random); break;
                case "time": libraries.Add(JyunoLibrary.Time); break;
                case "thread": libraries.Add(JyunoLibrary.Thread); break;
                case "default": libraries.AddRange(defaults); break;
                case "all": libraries.AddRange(defaults.Append(JyunoLibrary.Thread)); break;
                case "none": break;
                default: throw new ArgumentException($"'{name}'은(는) 알 수 없는 라이브러리 묶음입니다. (console, math, random, time, thread, default, all, none)");
            }
        }
        // 같은 묶음을 두번 넣지 않음
        return libraries.Distinct().ToArray();
    }

    static readonly JyunoLibrary[] defaults = { JyunoLibrary.Console , JyunoLibrary.Math , JyunoLibrary.Random , JyunoLibrary.Time };

    /// <summary>내용이 같으면 그대로 두어서 C# 컴파일을 다시 하지 않게 함</summary>
    static void WriteIfChanged(string path , string text)
    {
        if (File.Exists(path) && File.ReadAllText(path) == text)
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path , text , new UTF8Encoding(false));
    }

    bool Error(string code , string file , int line , int column , string message)
    {
        BuildEngine.LogErrorEvent(new BuildErrorEventArgs("Jyuno" , code , file , line , column , 0 , 0 , message , "" , nameof(GenerateJyunoScripts)));
        return false;
    }
}
