using System.Runtime.CompilerServices;
using Jyuno;

namespace JyunoSdk.Analysis;

/// <summary>분석 설정. 스크립트를 실행할 프로그램의 런타임과 같게 맞추면 진단이 정확합니다.</summary>
public sealed record AnalyzerOptions
{
    public static AnalyzerOptions Default { get; } = new();

    /// <summary>런타임에 넣을 Jyuno 라이브러리 (기본값: Console, Math, Random, Time)</summary>
    public JyunoLibraries Libraries { get; init; } = JyunoLibraries.Default;

    /// <summary>프로그램이 넣는 정적 클래스 (<see cref="Runtime.AddType"/>)</summary>
    public IReadOnlyList<Type> HostTypes { get; init; } = Array.Empty<Type>();

    /// <summary>
    /// 프로그램이 넣는 함수 이름 (<c>Game.Spawn</c>). 타입을 모르므로 인자를 검사하지 않는 함수로 보고 검사합니다.
    /// 타입까지 검사하려면 <see cref="HostTypes"/>나 <see cref="ConfigureRuntime"/>를 쓰세요.
    /// </summary>
    public IReadOnlyList<string> HostFunctions { get; init; } = Array.Empty<string>();

    /// <summary>런타임을 직접 설정 (<see cref="Runtime.AddFunction"/> 등). 자동 완성 목록에는 <see cref="HostTypes"/>와 <see cref="HostFunctions"/>만 보입니다.</summary>
    public Action<Runtime>? ConfigureRuntime { get; init; }

    /// <summary>
    /// import한 파일을 읽는 함수 (전체 경로 → 내용, 읽을 수 없으면 null). 기본값은 디스크에서 읽음.
    /// 언어 서버는 편집기에 열린(저장하지 않은) 내용을 먼저 줍니다.
    /// </summary>
    public Func<string , string?> ReadFile { get; init; } = ReadFromDisk;

    /// <summary>import를 어디까지 허용할지 검사 (null이면 모두 허용). 실행할 때의 <see cref="Runtime.Import"/>와 맞춥니다.</summary>
    public Func<ImportRequest , bool>? AllowImport { get; init; }

    /// <summary>파일 경로가 없는 코드의 import 기준 디렉토리 (null이면 현재 디렉토리)</summary>
    public string? ImportBase { get; init; }

    /// <summary>컴파일러로 이름과 타입을 검사 (끄면 문법 오류만)</summary>
    public bool CompilerDiagnostics { get; init; } = true;

    public static string? ReadFromDisk(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>이 설정의 라이브러리와 호스트 이름을 넣은 런타임 (실행에도 씀)</summary>
    public Runtime CreateRuntime()
    {
        var runtime = new Runtime();
        runtime.AddLibrary(Libraries.ToJyunoLibraries().ToArray());
        foreach (var type in HostTypes)
            runtime.AddType(type);
        foreach (string name in HostFunctions)
        {
            try
            {
                runtime.AddVariadicFunction(name , _ => null);
            }
            catch (ArgumentException)
            {
                // 이름이 이미 네임스페이스이거나 쓸 수 없는 이름
            }
        }
        ConfigureRuntime?.Invoke(runtime);
        return runtime;
    }

    // 분석에 쓰는 런타임과 라이브러리 목록 (설정마다 한번 만듦)
    static readonly ConditionalWeakTable<AnalyzerOptions , Runtime> runtimes = new();
    static readonly ConditionalWeakTable<AnalyzerOptions , LibraryCatalog> catalogs = new();

    internal Runtime AnalysisRuntime() => runtimes.GetValue(this , options => {
        var runtime = options.CreateRuntime();
        runtime.ImportBase = options.ImportBase;
        runtime.Import = ImportPolicy.Loader(request => {
            if (options.AllowImport is not null && !options.AllowImport(request))
                return null;
            return options.ReadFile(request.FullPath);
        });
        return runtime;
    });

    /// <summary>자동 완성과 호버에 쓰는 라이브러리 목록</summary>
    public LibraryCatalog Catalog => catalogs.GetValue(this , options => LibraryCatalog.Create(options.Libraries , options.HostTypes , options.HostFunctions));

    public bool Equals(AnalyzerOptions? other) => ReferenceEquals(this , other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}
