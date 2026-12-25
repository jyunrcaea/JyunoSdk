# JyunoSdk

[Jyuno](https://github.com/jyunrcaea/Jyuno) 언어를 위한 SDK 입니다. (이전 이름: JyunoPrompt)

> 이 분기(`next`)는 **Jyuno 2.0용 SDK 프리뷰**입니다. Jyuno 2.0의 문법(중괄호 블록, 네임스페이스, 타입)에 맞춰 새로 만들었습니다.
> Jyuno 1.x용 SDK는 `master` 분기와 NuGet의 0.x 버전을 쓰세요.

`jyuno` 명령어 하나로 다음을 제공합니다.

- **대화형 프롬프트(REPL)**: 한 줄씩 실행하고, 중괄호 블록은 여러 줄로 입력할수 있습니다.
- **스크립트 실행, 검사, 정리**: `jyuno run`, `jyuno check`, `jyuno format`
- **AOT(Native C#)와 Native JS**: `jyuno build`로 스크립트를 C# 코드, NativeAOT 실행 파일, JavaScript 파일로 만듭니다.
- **언어 서버(LSP)**: `jyuno lsp`. VS Code 등 LSP를 지원하는 편집기에서 진단, 자동 완성, 정의로 이동, 이름 바꾸기 등을 제공합니다.

각 기능은 NuGet 라이브러리(`JyunoSdk.Analysis`, `JyunoSdk.LanguageServer`)로도 배포되므로, 다른 프로그램에서 패키지를 추가해서 쓸수 있습니다.

> 1.x용 Native JS는 [위키](https://github.com/jyunrcaea/JyunoSdk/wiki/Native-JS)와 `master` 분기를 보세요. 2.0의 Native JS와 AOT는 아래 [만들기](#만들기-aot와-native-js)를 보세요.

## 구성

| 프로젝트 | 설명 |
| --- | --- |
| `src/JyunoSdk.Analysis` | 실행하지 않고 Jyuno 코드를 분석하는 라이브러리 (위치가 있는 토큰, 이름 해석, 영역, 진단, 포맷팅, 라이브러리 문서) |
| `src/JyunoSdk.LanguageServer` | Language Server Protocol 3.17 구현 (표준 입출력 JSON-RPC, 외부 의존성 없음) |
| `src/JyunoSdk.Cli` | `jyuno` 명령어 (REPL, run, check, format, build, lsp) |
| `src/Jyuno.Build` | MSBuild 통합: C# 프로젝트의 `.uno` 파일을 빌드 중에 AOT(Native C#) 코드로 바꿈 |
| `tests/JyunoSdk.Tests` | 테스트 |

Jyuno는 NuGet의 [`Jyuno`](https://www.nuget.org/packages/Jyuno) 패키지를 사용합니다. (버전은 `Directory.Build.props`의 `JyunoVersion`)
문법, 이름, 타입 오류는 Jyuno 컴파일러가 직접 알려주므로, 실행할 때와 편집기에서 보는 오류가 항상 같습니다.

## 설치

### 실행 파일 (권장)
[Releases](https://github.com/jyunrcaea/JyunoSdk/releases)에서 운영체제에 맞는 `jyuno` 파일을 받으세요. .NET 설치 없이 실행됩니다.

### dotnet tool
```
dotnet tool install -g JyunoSdk --prerelease
```
.NET 11 런타임이 필요합니다.

### 소스에서 빌드
.NET 11 SDK가 필요합니다.
```
dotnet run --project src/JyunoSdk.Cli
```

## 사용법

```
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
  --call-depth <n>               함수 호출 깊이의 상한 (기본 1000)
```

### 실행
```
$ cat hello.uno
using Jyuno

auto Add2 { x, y =>
    return x + y
}

int total = 0
for i in Array.Range 10 {
    total += Add2 i 1
}
Console.WriteLine total
$ jyuno hello.uno
55
```
- 기본으로 모든 라이브러리(`Console`, `Math`, `Random`, `Time`, `Thread`)를 넣고, `import "경로"`는 스크립트 파일이 있는 폴더와 그 하위 폴더만 허용합니다.
- 컴파일 오류는 실행하기 전에 `파일:줄:칸: 오류: 메시지`로 모두 출력하고 종료 코드 1을 반환합니다.
- 실행 중 오류는 `파일:줄: 오류: 메시지`로, 잡지 않은 `throw`는 `잡지 않은 throw: 값`으로 출력하고 종료 코드 1을 반환합니다.
- 최상위에서 정수를 `return`하면 그 값이 종료 코드가 됩니다.
- Ctrl+C를 누르면 실행을 멈추고 종료 코드 130을 반환합니다.

### 대화형 프롬프트
```
$ jyuno
>>> List<long> xs = [1, 2]
>>> xs.Add 3
>>> xs
[1, 2, 3]
>>> auto Twice { x =>
...     return x * 2
... }
>>> Twice 21
42
```
- `using Jyuno`가 미리 실행되어 있고, 변수와 함수는 다음 입력에서도 남아 있습니다.
- 중괄호가 닫히지 않았거나 연산자로 끝난 줄은 다음 줄로 이어집니다.
- `.help [이름]`(라이브러리 설명), `.mode [interpret|jit]`, `.load <파일>`, `.reset`, `.history`, `.cancel`(입력 중인 블록 취소), `.exit`

### 검사
```
$ jyuno check bad.uno
bad.uno:1:5: error JY2001: 'Foo'이(가) 정의되지 않았습니다.
bad.uno:2:9: error JY2001: 'y'의 값: 'string'을(를) 'int'(으)로 바꿀수 없습니다.
오류 2개, 경고 0개
```
스크립트를 실행할 프로그램이 따로 넣는 함수가 있다면 `--host Log,Game.Spawn`처럼 알려주세요. 오류가 있으면 종료 코드 1을 반환합니다.

### 만들기 (AOT와 Native JS)
스크립트를 실행하기 전에 코드로 바꿉니다. 결과(출력, 오류 메시지, 줄 번호)는 `jyuno run`과 같습니다. (Jyuno의 [AOT](https://github.com/jyunrcaea/Jyuno/tree/next#aot-native-c), [Native JS](https://github.com/jyunrcaea/Jyuno/tree/next#native-js) 문서)

```
$ jyuno build game.uno --js
game.js을(를) 만들었습니다.
$ node game.js                       # 표준 입출력으로 실행, 오류와 종료 코드는 jyuno run과 같음

$ jyuno build game.uno --cs --namespace Mods
game.g.cs을(를) 만들었습니다.          # 프로그램에 넣고 Mods.Game.Run(runtime)으로 실행

$ jyuno build game.uno --aot -o out
NativeAOT로 컴파일하는 중입니다...
out/game을(를) 만들었습니다.
$ ./out/game                         # .NET 없이 실행되는 실행 파일
```
- `--js`: 런타임이 들어 있는 JavaScript 파일 하나입니다. 브라우저에서는 `<script src="game.js">` 뒤에 `JyunoProgram.run({ write, readLine, host })`로 실행합니다 (`--global-name`으로 이름을 바꿈). 스레드, `decimal`, 실행 중에 경로를 정하는 `import`는 쓸 수 없습니다.
- `--cs`: 클래스 이름은 파일 이름(`my-game.uno` → `MyGame`)이고 `--class`로 바꿉니다. 만든 코드는 같은 버전의 `Jyuno` 패키지가 필요하므로, Jyuno를 올리면 코드도 다시 만드세요.
- `--aot`: 스크립트와 시작 코드를 임시 프로젝트에 넣고 `dotnet publish`로 NativeAOT 실행 파일을 만듭니다. (C# 코드는 아래의 [`Jyuno.Build`](#msbuild-통합-jyunobuild) 패키지가 만듦) .NET 11 SDK와 플랫폼의 C/C++ 도구(Linux는 clang, Windows는 Visual Studio의 "C++를 사용한 데스크톱 개발")가 필요합니다.
  - 같은 운영체제의 다른 CPU용은 `-r win-arm64`처럼 정합니다. NativeAOT는 다른 운영체제용으로 만들 수 없으므로, 그런 런타임 ID는 바로 오류입니다.
  - 대상 프레임워크는 `--framework net10.0`처럼 정합니다. (기본은 `jyuno`가 실행 중인 .NET 버전, net8.0 이상)
  - 트리밍/AOT 경고는 만든 뒤에 종류별 개수와 함께 모아서 보여주고, 전체 로그의 위치를 알려줍니다. Jyuno 2.0.0-preview.6부터는 Jyuno에서 나오는 경고가 없습니다.
- `--cs`와 `--aot`의 `import`는 C/C++의 include처럼 만들 때 그 파일을 함께 넣습니다. 경로가 상수이고 파일 최상위에 있어야 하며, 아니면 `파일:줄:칸: 오류:`로 알려줍니다.
- `--cs`와 `--aot`는 상수 계산이 모두 올바를 때만 만듭니다. `5 / 0`이나 `n / 0`처럼 언제나 오류가 나는 계산은 실행하지 않는 줄에 있어도 `파일:줄:칸: 오류:`로 알려줍니다. (Jyuno 2.0.0-preview.8부터)
- `--libraries`, `--no-import`, `--import-any`, `--max-threads`, `--call-depth`는 `jyuno run`과 같습니다. `--no-import`와 `--import-any`는 만들 때만 쓰고(실행 파일은 파일을 불러오지 않음), 나머지는 `--aot` 실행 파일에도 그대로 들어갑니다.

### MSBuild 통합 (Jyuno.Build)
C# 프로젝트에 `Jyuno.Build` 패키지를 넣으면 `JyunoScript`로 정한 `.uno` 파일을 C# 컴파일 전에 AOT 코드로 바꿔 함께 컴파일합니다. 같은 버전의 `Jyuno`는 의존성으로 따라옵니다.
```xml
<ItemGroup>
  <PackageReference Include="Jyuno.Build" Version="2.0.0-preview.8" />
  <JyunoScript Include="Scripts/game.uno" />
  <JyunoScript Include="Scripts/mod.uno" Namespace="Mods" ClassName="Plugin" Public="false" Libraries="console,math" Host="Game.Spawn" />
</ItemGroup>
```
```cs
var runtime = new Jyuno.Runtime().AddLibrary(Jyuno.JyunoLibrary.Default);
runtime.Out = Console.Out;
MyApp.Game.Run(runtime);      // RootNamespace와 파일 이름 (game.uno → Game)
```
| 메타데이터 | 기본값 | |
| --- | --- | --- |
| `Namespace` | `RootNamespace` | 만들 클래스의 네임스페이스 |
| `ClassName` | 파일 이름 (`my-game.uno` → `MyGame`) | 만들 클래스의 이름 |
| `Public` | `true` | `false`면 `internal` |
| `Libraries` | `default` | 스크립트가 쓰는 라이브러리 묶음. 실행할 때 `Runtime.AddLibrary`로 같은 것을 넣습니다. |
| `Import` | `folder` | 만들 때의 `import` 허용 범위 (`folder`: 스크립트 폴더와 하위, `any`, `none`) |
| `Host` | | 프로그램이 `Runtime.AddVariadicFunction`으로 넣는 함수 이름 (쉼표로 나눔, 인자는 검사하지 않음) |

- `import`만 하는 파일은 `JyunoScript`에 넣지 않아도 됩니다.
- 스크립트의 오류는 파일과 줄이 있는 빌드 오류입니다 (`JY2001` 컴파일 오류, `JY3001` AOT로 만들 수 없는 코드, `JY3002` 설정이나 파일 오류).
- `PublishAot` 프로젝트에서도 됩니다. 호스트 함수는 `Func`나 `Action`으로 넣어야 NativeAOT에서 동작합니다 (다른 델리게이트는 오류).
- 타입이 있는 호스트 함수나 클래스(`AddFunction`, `AddType`)는 태스크가 알 수 없어서 아직 쓸 수 없습니다. 이때는 `Runtime.GenerateCSharpFile`을 직접 부르고, 클래스는 `AddType(typeof(Api))`처럼 타입을 바로 넘겨야 트리밍이 멤버를 지우지 않습니다.
- Visual Studio에서 빌드하려면 MSBuild 18(Visual Studio 2026) 이상이 필요합니다. `dotnet build`는 .NET SDK의 버전만 맞으면 됩니다.

## 언어 서버

`jyuno lsp`는 표준 입출력으로 [Language Server Protocol](https://microsoft.github.io/language-server-protocol/)을 주고받습니다. (`--stdio` 등 뒤에 붙는 인자는 무시합니다)

### 제공하는 기능
- **진단**: Jyuno 컴파일러가 내는 문법, 이름, 타입 오류. `import`한 파일에 있는 오류는 `import` 줄에 알려줍니다.
- **자동 완성**: 지금 위치에서 보이는 지역 변수, 파라미터, 함수, 타입, 네임스페이스, `enum`, 키워드와 스니펫 (`class`와 `struct` 본문 안에서는 부모 것까지의 멤버도). `Console.` 뒤에는 네임스페이스 멤버, `Num.` 뒤에는 enum의 멤버, `s.`이나 `this.`, `pets[0].` 뒤에는 값의 타입에 맞는 멤버(`Length`, `Trim`, 스크립트 타입의 필드와 메서드), `:` 뒤에는 함수 값으로 쓸 함수
- **hover**: 라이브러리 함수의 시그니처와 설명, 사용자 함수의 선언(`constexpr` 매개변수 표시), 타입의 부모와 멤버, enum과 멤버의 값, 변수의 종류와 타입, 키워드 설명
- **시그니처 도움말**: 라이브러리 함수, 사용자 함수, 메서드, 생성자의 인자 (오버로드 포함)
- **정의로 이동, 참조 찾기, 같은 이름 강조, 이름 바꾸기**: 지역 변수, 파라미터, `for`와 `catch` 변수, 람다, 네임스페이스와 `using` 규칙을 따름. enum은 타입으로 쓴 곳(`Num n`)도 찾음. `import`한 파일의 정의로도 이동합니다.
  - `class`, `struct`, `interface`: 타입 이름과 타입 매개변수, 본문 안의 필드, 프로퍼티, 메서드, 생성자의 매개변수, 점 뒤의 멤버(`p.Name`, `this.Name`, `base.Play`, 상속한 멤버). 값의 타입은 선언, 생성자, 반환 타입, 리스트의 원소, 람다를 받는 함수, 제네릭의 타입 인자에서 알아냄
  - 다시 정의한 메서드와 인터페이스의 메서드는 이름을 함께 바꿉니다. 컴파일되는 문서면 바꾼 결과를 컴파일러로 확인해서, 오류가 생기거나 이름이 다른 것을 가리키게 되면 바꾸지 않고 까닭을 알려줍니다.
- **문서 심볼**(네임스페이스, 타입, enum별), **접기**(블록, switch의 케이스 목록, 주석, import), **포맷팅**(들여쓰기 정리)
- **의미 토큰**(semantic highlighting): `namespace`, `function`, `variable`, `parameter`, `keyword`, `type`, `string`, `number`, `comment`, `operator`, `property`, `method`, `enum`, `enumMember`, `class`, `struct`, `interface`, `typeParameter` / 수식자 `declaration`, `readonly`, `defaultLibrary`
- **빠른 수정**: 정의되지 않은 이름이 다른 네임스페이스에 있으면 `using` 추가

### 설정
`initializationOptions` 또는 `workspace/didChangeConfiguration`의 `jyuno` 항목으로 설정합니다.
```json
{
  "libraries": ["console", "math"],
  "hostFunctions": ["Log", "Game.Spawn"],
  "compilerDiagnostics": true
}
```
- `libraries`: 스크립트를 실행할 프로그램이 넣는 라이브러리. `"default"`, `"all"`, `"console,math"` 같은 문자열이나 배열 (기본값 `"default"`: Console, Math, Random, Time)
  컬렉션, `bigint`, Json, `DateTime` 계산, `StringBuilder`, Base64, Hash, 시드 `Random.New`는 항상 있습니다. `random`은 시드 없는 난수, `Guid.New`, `xs.Shuffle`이고 `time`은 `Wait`, `DateTime.Now`, `Stopwatch`입니다.
- `hostFunctions`: 프로그램이 `Runtime.AddFunction`으로 넣는 함수 이름 (인자를 검사하지 않음)
- `compilerDiagnostics`: Jyuno 컴파일러로 이름과 타입 오류를 검사할지 (기본값 `true`. 끄면 문법 오류만 알려줌)

`import "경로"`로 불러오는 파일은 문서 파일 기준으로 찾고, 편집기에 열려 있으면 저장하지 않은 내용을 씁니다.

### 편집기에서 사용하기
VS Code 확장은 [vscode-languageclient](https://www.npmjs.com/package/vscode-languageclient)로 `jyuno lsp`를 실행하면 됩니다.
```ts
const serverOptions = { command: "jyuno", args: ["lsp"] };
const clientOptions = { documentSelector: [{ language: "jyuno" }] };
new LanguageClient("jyuno", "Jyuno", serverOptions, clientOptions).start();
```
Neovim (0.11+):
```lua
vim.lsp.config('jyuno', { cmd = { 'jyuno', 'lsp' }, filetypes = { 'jyuno' } })
vim.lsp.enable('jyuno')
```

### 진단 코드
| 코드 | 심각도 | 설명 |
| --- | --- | --- |
| JY1001 | 오류 | 문법 오류 (토큰화, 파싱) |
| JY2001 | 오류 | 컴파일 오류 (정의되지 않은 이름, 타입, 인자 수 등) |
| JY2002 | 오류 | `import`한 파일에 있는 오류 |
| JY2003 | 오류 | 분석 중 예상하지 못한 오류 |

## 라이브러리로 사용하기
`JyunoSdk.Analysis`는 Jyuno 코드를 실행하지 않고 분석합니다.
```cs
using JyunoSdk.Analysis;

var document = JyunoDocument.Analyze(File.ReadAllText("main.uno"), new AnalyzerOptions {
    Libraries = JyunoLibraries.Default,
    HostTypes = new[] { typeof(MyApi) },     // 프로그램이 Runtime.AddLibrary로 넣는 클래스
    HostFunctions = new[] { "Log" },         // Runtime.AddFunction으로 넣는 함수
}, path: "main.uno");                         // import의 상대 경로 기준

foreach (var diagnostic in document.Diagnostics)
    Console.WriteLine(diagnostic);           // 1:5: error JY2001: 'Foo'이(가) 정의되지 않았습니다.

var occurrence = document.OccurrenceAt(new TextPosition(3, 10));
Console.WriteLine(occurrence?.Symbol?.Declaration);
```
위치는 LSP처럼 0부터 세고 UTF-16 단위입니다. `document.References`, `document.VisibleNames`, `document.GuessType`, `Formatter.Format` 등도 쓸수 있습니다.
라이브러리 설명(시그니처, 순수 함수 여부, 설명)은 `LibraryCatalog`이 Jyuno 라이브러리 클래스를 리플렉션으로 읽어서 만들기 때문에 Jyuno에 함수가 추가되면 바로 반영됩니다.

## 개발
```
dotnet test tests/JyunoSdk.Tests
```
NuGet 패키지 대신 로컬에서 고치고 있는 Jyuno 소스로 빌드하려면:
```
dotnet test tests/JyunoSdk.Tests -p:JyunoSource=../Jyuno/Jyuno.csproj
```
`jyuno build --aot`를 Jyuno 소스로 시험하려면 `--jyuno-source ../Jyuno/Jyuno.csproj`를 붙입니다. 아직 배포하지 않은 `Jyuno.Build`는 폴더에 패키지로 만들고 `--package-source`로 넘깁니다. NativeAOT 발행 테스트는 오래 걸려서 `JYUNO_TEST_AOT=1`일 때만, 패키지 테스트는 `JYUNO_PACKAGES`가 있을 때만 돕니다.
```
dotnet pack src/Jyuno.Build -c Release -o packages -p:JyunoSource=../Jyuno/Jyuno.csproj
jyuno build main.uno --aot --jyuno-source ../Jyuno/Jyuno.csproj --package-source packages
```
테스트에는 같은 값을 환경 변수 `JYUNO_SOURCE`(Jyuno.csproj)와 `JYUNO_PACKAGES`(패키지 폴더)로, 절대 경로로 넘깁니다. CI는 `JYUNO_REF`의 Jyuno 소스로 이 테스트를 6개 RID에서 돌립니다.

 Native JS 테스트는 `node`가 있으면 돕니다.
Jyuno에 새 라이브러리 함수가 추가되면 `src/JyunoSdk.Analysis/LibraryDocs.cs`에 한국어 설명을 추가해 주세요. (없어도 시그니처는 보입니다)

## 위키
[위키](https://github.com/jyunrcaea/JyunoSdk/wiki) 문서는 [`docs/wiki`](docs/wiki)에 있습니다. master에 푸시하면 Wiki 워크플로우([`wiki.yml`](.github/workflows/wiki.yml))가 위키에 그대로 올립니다. 위키를 직접 고치면 다음 동기화 때 덮어써지니 이 폴더에서 고쳐 주세요. 위키는 아직 1.x 기준입니다.

## 릴리즈
`v1.2.3` 형식의 태그를 푸시하면 GitHub Actions가 테스트 후 운영체제별 `jyuno` 실행 파일(Windows/Linux/macOS, x64/arm64)과 NuGet 패키지를 GitHub 릴리즈에 올리고, NuGet에 `JyunoSdk`(dotnet tool), `JyunoSdk.Analysis`, `JyunoSdk.LanguageServer`, `Jyuno.Build`를 배포합니다.

릴리즈 체크리스트:
1. `Directory.Build.props`의 `Version`(SDK)과 `JyunoVersion`(Jyuno)을 함께 올립니다. `jyuno build --aot`와 `Jyuno.Build`가 만든 코드는 같은 버전의 Jyuno가 필요합니다.
2. `.github/workflows/ci.yml`의 `JYUNO_REF`를 그 Jyuno 버전의 커밋으로 바꿉니다.
3. CI(모든 운영체제의 테스트와 6개 RID의 NativeAOT)가 통과하는지 봅니다.
4. 그 버전의 `Jyuno`가 NuGet에 올라온 뒤에 태그를 푸시합니다. (릴리즈 워크플로우는 NuGet의 Jyuno로 빌드함)
```
git tag v2.0.0-preview.8
git push origin v2.0.0-preview.8
```
태그 대신 Actions 탭의 Release 워크플로우를 직접 실행(Run workflow)하고 버전을 입력해도 됩니다. 이때는 선택한 브랜치의 커밋에 `v(버전)` 태그가 만들어집니다. `-`가 들어간 버전(예: `2.0.0-preview.2`)은 프리릴리즈로 올라갑니다.
NuGet 배포는 [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)을 사용합니다. nuget.org의 Trusted Publishing 정책(저장소 `jyunrcaea/JyunoSdk`, 워크플로우 `release.yml`, 환경 `production`)을 먼저 만들어야 합니다.
