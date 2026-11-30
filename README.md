# JyunoSdk

[Jyuno](https://github.com/jyunrcaea/Jyuno) 언어를 위한 SDK 입니다. (이전 이름: JyunoPrompt)

`jyuno` 명령어 하나로 다음을 제공합니다.

- **대화형 프롬프트(REPL)**: 한 줄씩 실행하고, `if`/`while`/`repeat`/`for`/`func` 블록도 여러 줄로 입력할수 있습니다.
- **스크립트 실행/검사/정리**: `jyuno run`, `jyuno check`, `jyuno format`
- **언어 서버(LSP)**: `jyuno lsp` — VS Code 등 LSP를 지원하는 편집기에서 진단, 자동 완성, 정의로 이동 등을 제공합니다.
- **Native JS**: `jyuno <파일> --native-js` — Jyuno 코드를 런타임이 포함된 JavaScript 파일로 변환합니다. 브라우저나 Node.js에서 .NET 없이 실행됩니다.

각 기능은 NuGet 라이브러리(`JyunoSdk.Analysis`, `JyunoSdk.LanguageServer`, `JyunoSdk.NativeJs`)로도 배포되므로, 다른 프로그램에서 패키지를 추가해서 쓸수 있습니다.

## 구성

| 프로젝트 | 설명 |
| --- | --- |
| `src/JyunoSdk.Analysis` | 실행하지 않고 Jyuno 코드를 분석하는 라이브러리 (위치가 있는 토큰, 블록 구조, 변수 영역, 이름 해석, 진단, 포맷팅, 내장 명령어 문서) |
| `src/JyunoSdk.LanguageServer` | Language Server Protocol 3.17 구현 (표준 입출력 JSON-RPC, 외부 의존성 없음) |
| `src/JyunoSdk.NativeJs` | Jyuno 코드를 JavaScript로 변환 (Native JS). 분석은 Jyuno 라이브러리의 `Jyuno.Analysis`를 사용 |
| `src/JyunoSdk.Cli` | `jyuno` 명령어 (REPL, run, check, format, lsp, --native-js) |
| `tests/JyunoSdk.Tests` | 테스트 |

Jyuno 인터프리터는 NuGet의 [`Jyuno`](https://www.nuget.org/packages/Jyuno) 패키지를 사용합니다. (버전은 `Directory.Build.props`의 `JyunoVersion`)

## 설치

### 실행 파일 (권장)
[Releases](https://github.com/jyunrcaea/JyunoSdk/releases)에서 운영체제에 맞는 `jyuno` 파일을 받으세요. .NET 설치 없이 실행됩니다.

### dotnet tool
```
dotnet tool install -g JyunoSdk
```
0.8.0부터 .NET 11 런타임이 필요합니다. (NuGet 라이브러리도 `net11.0`, 0.7.0까지는 .NET 8)

### 소스에서 빌드
.NET 11 SDK가 필요합니다. (0.8.0부터)
```
dotnet run --project src/JyunoSdk.Cli
```

## 사용법

```
jyuno                          대화형 프롬프트(REPL)를 실행합니다.
jyuno <파일> [옵션]            스크립트 파일을 실행합니다.
jyuno run <파일> [옵션]        스크립트 파일을 실행합니다.
jyuno <파일> --native-js [출력 파일]
                               실행하지 않고 JavaScript(Native JS)로 변환합니다.
                               (출력 파일을 생략하면 스크립트 이름의 확장자를 .js로 바꾼 파일)
jyuno check <파일...> [옵션]   스크립트를 실행하지 않고 문법/이름 문제를 검사합니다.
jyuno format <파일...> [--write] [--spaces <n>]
                               블록 구조에 맞춰 들여쓰기를 정리합니다.
jyuno lsp                      Jyuno 언어 서버(LSP)를 표준 입출력으로 실행합니다.
jyuno --version                버전을 출력합니다.

옵션:
  --file, -file                파일/디렉터리/경로를 다루는 명령어(file.*, directory.*, path.*)를 허용합니다.
  --runtime                    다른 스크립트 파일 불러오기와 새 인터프리터(runtime.*, interpret)를 허용합니다. (0.8.0부터)
  --commands <묶음,...>        사용할 명령어 묶음 (console, math, datetime, file, runtime, default, all)
  --host <이름,...>            (check) 프로그램이 따로 제공하는 함수/변수 이름
  --optimize, -O               (실행) 실험적 최적화(탈출 분석, 인라이닝)를 켭니다. (Jyuno 1.5.2부터)
  --native-js [출력 파일]      Native JS로 변환해서 저장합니다. (node 출력파일.js 로 실행)
  --no-memory-guard            (Native JS) 메모리 한도 검사를 위한 코드를 넣지 않습니다. (0.6.0부터)
```
실행 중 오류는 `파일:줄: 오류: 메시지`로 출력하고 종료 코드 1을 반환합니다. Ctrl+C를 누르면 실행 중인 줄이 끝난 뒤에 멈추고 종료 코드 130을 반환하며, 한번 더 누르면 바로 끝납니다. (0.5.1부터)

기본 명령어 묶음(`default`)은 콘솔, 수학, 시간(`datetime`, `timespan`, 0.9.0부터) 명령어입니다. 0.9.0부터 Jyuno 1.9.0의 명령어 묶음(`JyunoCommandSetup`)을 사용합니다.

### 런타임 명령어 (0.8.0부터)
`--runtime`(또는 `--commands default,runtime`)을 주면 Jyuno 1.8.0의 [런타임 명령어](https://github.com/jyunrcaea/Jyuno/wiki/런타임-명령어)를 쓸수 있습니다. 보안상 기본으로는 꺼져 있습니다. (스크립트가 다른 파일을 읽고 스레드를 만들수 있음)
```
$ jyuno run app.jyuno --runtime
lib/util.jyuno:6: 오류: boom
```
- `runtime.load "경로"`, `interpret "경로"`의 상대 경로는 현재 디렉터리가 아니라 실행한 스크립트 파일이 있는 디렉터리를 기준으로 찾습니다. (`Interpreter.ScriptPath`)
- `runtime.load`로 불러온 파일에서 난 오류는 그 파일과 그 파일 안의 줄로 알려줍니다. (`Interpreter.Locate`)
- `runtime.exit (값)`은 함수 안에서도 스크립트를 바로 끝내며, 오류가 아니므로 종료 코드는 0입니다.
- 대화형 프롬프트는 모든 명령어 묶음을 켜고 실행하므로 런타임 명령어도 쓸수 있습니다.

### 대화형 프롬프트
```
>>> x = add 1 2
>>> x
3
>>> func double
... param n
... return (mul n 2)
... endfunc
>>> double 21
42
>>> help math.pow
```
- `if`, `while`, `repeat`, `for`, `func`로 시작하면 블록이 `end`/`endfunc`로 닫힐 때까지 입력받은 다음 한번에 실행합니다. 블록 입력 중 `.cancel`을 입력하면 취소합니다.
- 결과가 `null`이 아니라면 출력합니다. 배열/리스트는 `[1, 'a', 2.0]`처럼 보여줍니다.
- `goto`는 프롬프트에서 쓸수 없습니다. (파일로 저장한 다음 `execute "파일"`로 실행하세요)

프롬프트에서만 제공되는 명령어:
- `exit` : 프롬프트를 나갑니다.
- `help` / `help (이름)` : 도움말, 또는 함수/키워드 설명을 봅니다. (예: `help add`, `help for`)
- `execute (파일 경로)` : 파일을 실행합니다.
- `history` : 지금까지 입력한 줄을 반환합니다.
- `eval (문자열)` : 문자열을 한 줄의 코드로 실행합니다.
- `.input`, `.return`, `.error` (변수) : 입력 표시(`>>> `), 결과 서식(`{0}`), 오류 서식(`오류: {0}`)을 바꿀수 있습니다.
- `.remove`, `.substitute` (변수) : 삭제/대입 연산 허용 여부
- 프롬프트에서는 파일 명령어(`file.*`, `directory.*`, `path.*`)를 포함한 모든 명령어를 쓸수 있습니다.

### 검사
```
$ jyuno check palindrome.jyuno
palindrome.jyuno:6:21: warning JY2001: 'text.at'은/는 정의되지 않은 함수/변수입니다.
오류 0개, 경고 1개
```
스크립트를 실행할 프로그램이 따로 추가하는 함수가 있다면 `--host text.at,other`로 알려주세요. 오류가 있으면 종료 코드 1을 반환합니다.
`--runtime`을 주면 `runtime.load "경로"`(문자열 상수 하나)로 불러오는 파일을 읽어서, 그 파일이 최상위에 만드는 함수/변수/구조체를 정의되지 않은 이름으로 보지 않습니다. 파일을 찾을수 없다면 JY2006 경고를 냅니다. (0.8.0부터)

## 언어 서버

`jyuno lsp`는 표준 입출력으로 [Language Server Protocol](https://microsoft.github.io/language-server-protocol/)을 주고받습니다. (`--stdio` 등 뒤에 붙는 인자는 무시합니다)

### 제공하는 기능
- **진단**: 문법 오류(닫히지 않은 문자열/괄호, end/endfunc/endttl/tried 짝, else/catch/break/param 위치, func/param/for/local 형식, 연산자 식), 정의되지 않은 이름, 무시되는 연산자/토큰, `goto`로 함수 안팎 이동 등
- **자동 완성**: 키워드, 블록 스니펫(`if … end`, `func … endfunc` 등), 지금 위치에서 보이는 변수/함수/파라미터, 내장 명령어(설명 포함)
- **hover**: 내장 명령어 설명, 사용자 함수 시그니처, 변수 종류(지역/파라미터/레이블/상수 등), 연산자(`+`, `&&`, `+=` 등) 설명
- **시그니처 도움말**: 내장 함수와 사용자 함수의 인자
- **정의로 이동, 참조 찾기, 같은 이름 강조, 이름 바꾸기**: Jyuno의 영역 규칙(함수 지역 변수, `local`, `for` 반복 변수, 바깥 변수 대입)을 따름
- **문서 심볼**(함수 안의 파라미터/지역 변수 포함), **접기**(블록), **포맷팅**(들여쓰기 정리)
- **의미 토큰**(semantic highlighting): `keyword`, `function`, `variable`, `parameter`, `string`, `number`, `operator`, `label` / 수식자 `declaration`, `readonly`, `defaultLibrary`
- **빠른 수정**: `return add 1 2` → `return (add 1 2)`

### 설정
`initializationOptions` 또는 `workspace/didChangeConfiguration`의 `jyuno` 항목으로 설정합니다.
```json
{
  "commands": ["console", "math"],
  "hostNames": ["text.at"],
  "undefinedNames": true
}
```
- `commands`: 스크립트를 실행할 프로그램이 제공하는 명령어 묶음. `"default"`(console, math), `"all"`, 또는 `["console", "math", "file", "runtime"]` 같은 배열 (기본값 `"default"`)
  - `runtime`이 있으면 `runtime.load "경로"`로 불러오는 파일을 문서 파일 기준으로 찾아서 읽고(편집기에 열려 있으면 저장하지 않은 내용), 그 파일이 최상위에 만드는 이름은 정의되지 않은 이름으로 경고하지 않습니다. hover에는 어느 파일에서 왔는지 보여줍니다. (0.8.0부터)
- `hostNames`: 프로그램이 `Runtime.AddFunction`/`AddVariable`로 추가하는 이름들
- `undefinedNames`: 정의되지 않은 이름을 경고할지 (기본값 `true`)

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
| JY1001 | 오류 | 토큰화 오류 (닫히지 않은 문자열, long 범위를 넘는 정수) |
| JY1002 | 오류 | 블록 구조 오류 (end/endfunc/endstruct/endttl/tried 짝, else, catch, break, param 위치, 값 없는 throw 위치) |
| JY1003 | 오류 | 닫히지 않은 괄호 |
| JY1004 | 오류 | 키워드 형식 오류 (func/struct/param/for/local) |
| JY1005 | 오류 | 줄 맨 앞이 아닌 곳에 쓴 키워드 |
| JY1006 | 오류 | goto로 함수 안팎을 넘나듦 |
| JY1007 | 오류 | 연산자 식 문법 오류 (값이 없는 연산자, 구조체 밖이나 다시 정의할수 없는 연산자 함수 등, Jyuno 1.6.0부터) |
| JY1008 | 오류 | 식이 끝난 뒤에 남은 값 (예: `x = 5 -3`, Jyuno 1.6.2부터 실행하면 오류) |
| JY2001 | 경고 | 정의되지 않은 함수/변수 |
| JY2002 | - | 0.10.0부터 보고하지 않음 (Jyuno 1.10.0부터 인자 자리의 함수 이름은 함수 값. 이전에는 괄호 없이 인자로 넘긴 함수를 경고) |
| JY2003 | 경고 | 실행되지 않고 무시되는 토큰 |
| JY2004 | 경고/오류 | if/while/repeat/goto/return/ttl/throw의 값이 없거나 둘 이상 |
| JY2005 | 경고 | 설정된 프로그램이 제공하지 않는 명령어 묶음 (예: file, runtime) |
| JY2006 | 경고 | `runtime.load`로 불러올 파일을 찾을수 없음 (0.8.0부터, 런타임 명령어 묶음이 있을 때) |

## Native JS
> 소개, 사용법, 제약, 동작 원리, 연구 결과(성능과 호환성 검증)는 [위키](https://github.com/jyunrcaea/JyunoSdk/wiki/Native-JS)에 자세히 정리되어 있습니다.

Jyuno 코드를 JavaScript로 변환합니다. 만들어진 파일에는 Jyuno 런타임(값, 연산, console/math 명령어, 쓴다면 파일 명령어)이 들어 있어서, 다른 파일 없이 Node.js나 브라우저에서 실행됩니다.
인터프리터와 같은 결과(출력, 반환값, 오류 메시지와 줄)를 내도록 차등 테스트로 검증했고, 반복문이나 함수 호출이 많은 코드에서 훨씬 빠릅니다.
0.5.0부터 Jyuno 1.6.0의 연산자(`+`, `==`, `&&`, `?:`, `x += 1` 등)와 구조체의 연산자 함수(`func +`)도 변환합니다. `&&`, `||`, `??`, `?:`는 인터프리터처럼 필요한 쪽만 계산합니다.
0.5.1부터 Jyuno 1.6.2의 동작(배열/리스트의 `[1, 2]` 문자열, 사칙연산 오류 메시지, 필드 이름으로 하는 구조체 비교, 문자열을 돌려주는 `console.read`)을 따릅니다.
0.6.0부터 Jyuno 1.7.0을 사용합니다. 0.7.0부터(Jyuno 1.7.1) 시간 제한 블록(`ttl` ~ `endttl`)과 예외 처리(`try` / `catch` / `tried`, `throw`)도 변환합니다. ttl을 쓰지 않는 프로그램은 전과 똑같은 코드로 변환됩니다. ([아래](#시간-제한과-예외-처리-070부터))
0.7.0부터 Jyuno 1.7.1의 파일, 디렉토리, 경로 명령어(`file.*`, `directory.*`, `path.*`)도 변환합니다. Node.js에서 인터프리터와 같은 결과를 냅니다. ([아래](#파일과-디렉토리-070부터))
0.8.0부터 Jyuno 1.8.0을 사용합니다. 런타임 명령어 중 `runtime.exit`와 `runtime.memorylimit`을 변환합니다. ([아래](#런타임-명령어-080부터-1))
0.9.0부터 Jyuno 1.9.0을 사용합니다. 시간 명령어(`datetime`, `timespan`)도 변환합니다. ([아래](#날짜와-시간-090부터))
0.10.0부터 Jyuno 1.10.1을 사용합니다. 함수 값(인자 자리의 함수 이름, `@이름`, 클로저, 구조체 함수 값)과 `array.sort`의 비교 함수, `array.map`, `array.filter`도 변환합니다. ([아래](#함수-값-0100부터))
```
jyuno hello.jyuno --native-js          # hello.js 생성
jyuno hello.jyuno --native-js out.js   # out.js 생성
node hello.js                          # 표준 입출력으로 실행
```

### 제약
변수와 함수를 미리 정해진 자리에 두고 직접 호출하도록 변환하기 때문에, 다음 코드는 변환하지 않고 오류로 알려줍니다.

| 제약 | 예 |
| --- | --- |
| 변수/함수 삭제를 쓸수 없음 | `x =` |
| 내장 함수/상수(`add`, `mul`, `console.writeline`, `true`, `math.pi` 등)와 프로그램이 제공하는 함수를 재정의/대입할수 없음 | `add = 1`, `func mul`, `5 = true`, `for add 'abc'` |
| goto로 블록(if, while, repeat, for, ttl) 안쪽으로 들어갈수 없음 | `goto inner` (inner가 if 안) |
| 블록 구조 오류(짝이 없는 end 등)는 실행 전에 알려줌 | |
| 구조체(`struct`) 생성자 안에서 다른 구조체를 정의할수 없음 | `struct a` 안의 `struct b` |
| 구조체 값을 담은 변수의 멤버 이름(`p.x`, `p.show`)을 `func`/`local`/`param`/`struct`로 다시 정의할수 없음 (실행 중 오류) | `p = point 1 2` 다음의 `func p.show` |
| (런타임 명령어를 켰을 때) 다른 인터프리터를 만들거나 다루는 명령어를 쓸수 없음 | `interpret "a.jyuno"`, `runtime.interpreters` |
| (런타임 명령어를 켰을 때) `runtime.load`로 다른 파일을 불러올수 없음 (맨 위에서 문자열 상수로 불러오는 것도 아직 지원하지 않음) | `runtime.load "lib.jyuno"` |

프로그램이 제공하는 변수(`console.title` 등)에 값을 대입하는건 허용됩니다. 계산된 goto 대상이 블록 안쪽이라면 실행 중에 `Native JS 제약` 오류가 납니다.

### 만들어진 코드 사용하기
만들어진 파일은 전역 변수 `JyunoProgram`(CommonJS라면 `module.exports`)을 정의합니다.
```js
const program = require('./hello.js');
const result = program.run({
  input: '입력\n',                         // console.readline/console.read가 읽을 문자열
  write: (text) => process.stdout.write(text), // 생략하면 result.output으로 모아서 돌려줌
  host: { 'text.upper': (args) => String(args[0]).toUpperCase() }, // 프로그램이 제공하는 함수
  memoryLimit: 256 * 1024 * 1024,          // 메모리 한도 (바이트, 기본 256MB, 0은 제한 없음, 0.6.0부터)
  files: { cwd: () => '/work' },           // 파일 명령어가 쓸 파일 시스템 (생략하면 Node.js의 fs와 process, 0.7.0부터)
});
// result: { status: 'ok' | 'error' | 'grammar', value, text, type, message, line, exceptionType, output }
// 잡히지 않은 throw로 끝나면 result.thrown에 던진 값 (0.7.0부터)
```
호스트 함수는 변환할 때도 그 이름을 알려줘야 합니다. (아래 라이브러리 예처럼 `Globals`에 넣지 않으면 "존재하지 않는 함수"로 변환됩니다)
호스트 함수에서 Jyuno 값을 다룰때는 `program.runtime`(`JList`, `JDouble`, `JStruct`, `JyunoError`, `str`, `typeName` 등)을 사용합니다. 호스트 함수가 받은 구조체 값은 복사본이며, `typeName`, `fieldNames`, `field('이름')`으로 읽을수 있습니다.

### 메모리 한도 (0.6.0부터)
브라우저나 Node.js에서 힙이 가득 차면(V8의 heap out of memory) 예외로 잡을수 없고 탭이나 프로세스가 통째로 죽습니다. 그래서 Native JS 런타임은 스크립트가 붙잡고 있는 값의 크기를 직접 어림하고, `memoryLimit`(기본 256MB)을 넘으면 `메모리 한도를 넘었습니다.` 오류(`status: 'error'`)로 멈춥니다. Jyuno 인터프리터의 `MemoryLimit`(1.7.0부터)과 같은 방식입니다.

- 런타임이 만든 값(리스트, 배열, 문자열, 구조체)의 크기를 더해 두었다가, 1MB 이상(그리고 지금 쓰는 양의 몇 배) 늘어날 때마다 살아 있는 값을 다시 잽니다. 그래서 실제로는 한도를 약 1MB 정도 넘을수 있습니다.
- 큰 배열이나 문자열(`array.new`, `array.range`, `mul '문자열' n`, `string.padleft` 등)은 만들기 전에 크기를 계산해서, 한도를 넘는다면 만들지 않고 오류를 냅니다. 이 확인은 `--no-memory-guard`로 변환해도 남아 있습니다.
- 크기는 어림값입니다. JavaScript는 같은 문자열인지 구별할수 없어서 같은 문자열을 여러 곳에서 쓰면 그만큼 여러번 셉니다(실제보다 크게 잼). 반대로 V8이 실제로 쓰는 양은 어림값의 최대 2배쯤 될수 있으니, 페이지나 프로세스의 힙 한도에 여유를 두고 정해 주세요.
- 메모리 한도는 무한 반복이나 아주 오래 걸리는 계산(예: 큰 구조체끼리의 비교)을 멈추지 않습니다. 스크립트가 `ttl`로 스스로 제한하지 않는 한, 시간 제한은 Worker를 끝내는 등 호스트가 맡아야 합니다.
- 반복문이 있는 함수와 for 문에 살아 있는 값을 알려주는 코드가 들어가서, 반복문이나 함수 호출이 아주 많은 코드는 조금 느려집니다. 신뢰하는 코드만 실행한다면 `--no-memory-guard`(라이브러리는 `NativeJsOptions.MemoryGuard = false`)로 변환하거나 `memoryLimit: 0`으로 실행하세요.

### 시간 제한과 예외 처리 (0.7.0부터)
Jyuno 1.7.0의 `ttl` ~ `endttl`과 `try` / `catch` / `tried`, `throw`를 인터프리터와 같은 결과(출력, 오류 메시지와 줄)로 변환합니다.

- **ttl을 쓰지 않는 프로그램은 바뀌지 않습니다.** 시간 확인 코드는 프로그램에 `ttl`이 있을 때만 들어가고, 그때도 ttl 밖에서 실행되는 코드는 전과 같은 일을 합니다. (함수마다 ttl 안에서 부를 사본이 하나 더 생김)
- ttl 안에서는 반복 한번, `goto`로 돌아가는 반복, 함수 호출마다 카운터를 줄이고, 다 쓰면 시계를 읽습니다. (약 0.05ms마다 읽도록 스스로 조절) 그래서 반복과 호출이 많은 코드는 ttl 안에서 0~25% 느려집니다.
- 인터프리터는 줄마다 시간을 확인하지만 Native JS는 반복과 호출에서만 확인하므로, 오래 걸리는 내장 계산(큰 정렬 등) 하나가 끝난 다음 반복 없이 이어지는 줄은 조금 더 실행될수 있습니다. 반복과 호출이 없는 코드는 원래 금방 끝나므로 결과에 거의 영향이 없습니다.
- `try`/`catch`는 JS의 try/catch로 바꿉니다. 들어가고 나오는 비용이 거의 없고, `throw`로 던지고 잡는 것은 인터프리터보다 약 10배, 내장 함수 오류를 잡는 것은 약 4배 빠릅니다.
- 메모리 한도, 호출 깊이, Native JS 제약 오류는 인터프리터의 `JyunoLimitException`처럼 `catch`로 잡을수 없습니다. 값 없는 `throw`는 처리중인 오류를 오류가 난 줄 그대로 다시 던집니다.
- `goto`로 `try` 본문이나 `catch` 본문 안쪽에 들어가려고 하면 인터프리터와 같은 오류(`catch`로 잡을수 있음)가 납니다. `goto`로 `ttl` 본문 안쪽에 들어가는 것은 변환하지 않습니다. (위 제약)

### 파일과 디렉토리 (0.7.0부터)
Jyuno 1.7.1의 경로(`path.*`), 파일(`file.*`), 디렉토리(`directory.*`) 명령어를 변환합니다. 인터프리터처럼 파일 명령어를 허용하고 변환해야 합니다. (명령줄은 `--file`, 라이브러리는 `runtime.AddCommands(JyunoCommandSetup.File)`을 한 `Runtime`의 `GetGlobals()`)
```
jyuno tool.jyuno --native-js --file    # tool.js 생성
node tool.js                           # 실제 파일을 읽고 씀
```

- **파일 명령어를 쓰지 않는 프로그램은 바뀌지 않습니다.** 파일 런타임은 변환한 코드가 이 명령어를 쓸 때만 들어갑니다.
- Node.js에서는 `fs`의 동기 API로 실제 파일을 다룹니다. 경로 계산은 .NET 8의 `System.IO.Path`를 옮겼고, 오류 메시지, 디렉토리 목록의 순서와 패턴(`*`, `?`), 시간 값, 읽기 전용 속성, 심볼릭 링크 처리까지 리눅스에서 인터프리터와 차등 테스트로 맞췄습니다. macOS는 같은 Unix 구현을 따르고, 윈도우는 .NET의 Windows 구현과 비슷하게 맞췄습니다. (드문 오류 메시지는 다를수 있음)
- `path.sep`, `path.pathsep` 같은 구분자 상수는 실행하는 환경(`process.platform`)의 값을 읽습니다.
- 브라우저처럼 `fs`가 없는 곳에서도 `path.*`의 경로 계산은 됩니다. 파일 작업은 `catch`로 잡을수 있는 `파일 작업을 하지 못했습니다: 이 환경에서는 파일 시스템을 쓸수 없습니다. (run의 files.fs)` 오류가 납니다.
- 시간은 밀리초까지 다룹니다. (`file.copy`는 수정한 시간을 밀리초까지 그대로 옮김)

`run`의 `files` 옵션으로 파일 시스템과 환경을 바꿀수 있습니다. 생략한 것은 Node.js의 `fs`와 `process`를 씁니다.
```js
program.run({
  files: {
    fs: myFs,                  // Node.js의 fs와 같은 동기 API(readFileSync, statSync, opendirSync 등)를 가진 객체
    platform: 'linux',         // 경로 규칙: 'win32', 'darwin', 'linux' 등
    cwd: () => '/work',        // 현재 디렉토리 (directory.now, 상대 경로의 기준)
    chdir: (path) => { /* directory.cd */ },
    env: { TMPDIR: '/tmp/' },  // path.temp가 읽는 환경 변수
  },
});
program.run({ files: false }); // 파일 명령어를 등록하지 않음 (인터프리터에서 허용하지 않은 것처럼 "존재하지 않는 함수" 오류)
```

### 런타임 명령어 (0.8.0부터)
인터프리터처럼 런타임 명령어를 허용하고 변환하면(명령줄은 `--runtime`, 라이브러리는 `runtime.AddCommands(JyunoCommandSetup.Runtime)`을 한 `Runtime`의 `GetGlobals()`) 다음 명령어를 쓸수 있습니다.
```
jyuno check.jyuno --native-js --runtime
```
- `runtime.exit (값)`: 함수, `ttl`, `try` 안에서도 프로그램을 바로 끝냅니다. `catch`로 잡을수 없고, `run()`은 최상위에서 `return`한 것처럼 `status: 'ok'`와 그 값을 돌려줍니다.
- `runtime.memorylimit`: `run`의 `memoryLimit`(기본 256MB, 0은 제한 없음)입니다. 읽기 전용이라 대입하면 인터프리터와 같은 오류가 납니다.
- `runtime.load`, `interpret`, `runtime.interpreters`는 변환하지 않고 오류로 알려줍니다. Jyuno 1.8.0은 스크립트 맨 위에서 `runtime.load "경로"`로 불러오는 파일(`ScriptAnalysis.HeaderLoads`)을 함께 변환할수 있게 해 두었지만, JyunoSdk는 아직 이를 지원하지 않습니다.
- 런타임 명령어를 쓰지 않는 프로그램은 전과 똑같은 코드로 변환됩니다.

### 날짜와 시간 (0.9.0부터)
Jyuno 1.9.0의 시간 명령어(`datetime`, `timespan`과 `datetime.now`, `datetime.parse`, `timespan.fromhours` 등)를 변환합니다. 기본 명령어 묶음에 들어 있으므로 따로 켤 필요가 없습니다.
```jyuno
start = datetime 2026 11 29 14 30 0
due = start.adddays 3
console.writeline (due.tostring 'yyyy-MM-dd ddd')   ← 2026-12-02 Wed
left = due - datetime.now
console.writeline left.totalhours
```
- 값, 필드, 함수, 연산자, 오류 메시지는 물론 C#의 서식(`tostring`의 표준/사용자 지정 형식)과 문자열 읽기(`datetime.parse`, `timespan.parse`, 형식을 준 ParseExact)를 .NET 구현 그대로 옮겼습니다. 생성, 계산, 서식, 문자열 읽기 약 1,900가지 경우를 12개 시간대에서 인터프리터와 차등 테스트로 맞췄습니다.
- 틱(100나노초)은 BigInt로 다루므로 정밀도가 인터프리터와 같습니다.
- 지역 시간(`'local'`, `tolocal`, `datetime.now`)은 실행하는 환경(Node.js, 브라우저)의 시간대를 씁니다. 서머타임이 시작하고 끝나는 시각, 두번 있는 시각의 처리도 .NET과 같습니다. JS와 운영체제의 시간대 데이터베이스 판이 다르면, 시간대 규칙이 바뀐 옛 날짜(대개 1970년 전)는 다를수 있습니다.
- `datetime.now`, `datetime.utcnow`는 JS 시계의 정밀도(Node.js는 마이크로초, 브라우저는 보통 0.1~1밀리초)까지만 읽습니다.
- 시간 명령어를 쓰지 않는 프로그램은 전과 똑같은 코드로 변환됩니다. 시간 명령어 묶음 없이 변환했다면 인터프리터처럼 "존재하지 않는 함수/변수/명령어" 오류입니다.

### 함수 값 (0.10.0부터)
Jyuno 1.10.0의 함수 값을 인터프리터와 같은 결과로 변환합니다. 함수 이름은 식 맨 앞에서는 호출되고, 함수 호출의 인자 자리에서는 호출하지 않은 함수 값으로 넘어갑니다. 식 맨 앞에서 값이 필요하면 `@이름`으로 씁니다.
```jyuno
func by_length
  param a
  param b
  return (length a) - (length b)
endfunc
words = list 'banana' 'kiwi' 'apple'
console.writeline (array.sort words by_length)   ← [kiwi, apple, banana]
console.writeline (array.map words string.toupper)  ← [KIWI, APPLE, BANANA]
f = @by_length
console.writeline (f 'ab' 'c')                    ← 1
```
- 함수 값은 JS 함수 그대로입니다. 스크립트 함수는 만든 곳의 변수를 붙잡는 클로저이고, `@c.inc`처럼 꺼낸 구조체 함수는 그 구조체 값에 묶입니다. 구조체 값을 복사하면 그 구조체 값에 묶인 함수 값(필드, 필드의 리스트에 담은 것)도 복사본에 다시 묶이고, `equal`은 같은 정의의 구조체 함수라면 같다고 봅니다.
- 같은 함수는 같은 함수 값(`@twice == @twice`)이고, 문자열로 바꾸면 `func 이름`, `struct 이름`입니다.
- 함수 값을 담은 변수는 식 맨 앞에서 (인자가 없어도) 호출됩니다. 그래서 함수 값을 쓰는 프로그램은 식 맨 앞에서 읽는 변수마다 함수인지 확인하는 코드가 들어갑니다.
- **함수 값을 쓰지 않는 프로그램(인자 자리나 `@`에 함수 이름이 없는 프로그램)은 전과 똑같은 코드로 변환됩니다.**
- 호스트 함수는 함수 값을 JS 함수로 받습니다. (`(...args) => 값`으로 호출)

### 라이브러리
```cs
using Jyuno;
using JyunoSdk.NativeJs;

var runtime = new Runtime();
runtime.AddCommands(JyunoCommandSetup.Default);  // Jyuno 1.9.0부터 new Runtime()에는 필수 명령어만 있음 (콘솔, 수학, 시간은 Default)
runtime.AddFunction("text.upper", args => args[0]?.ToString()?.ToUpperInvariant());
var result = NativeJsCompiler.Compile(File.ReadAllText("hello.jyuno"), new NativeJsOptions {
    Globals = runtime.GetGlobals(),  // 프로그램이 추가한 함수도 재정의할수 없는 이름으로 검사
    Name = "hello.jyuno",
});
if (result.Success) File.WriteAllText("hello.js", result.Code);
else foreach (var error in result.Errors) Console.WriteLine($"{error.Line + 1}: {error.Message}");
```

## 라이브러리로 사용하기
`JyunoSdk.Analysis`는 Jyuno 코드를 실행하지 않고 분석합니다.
```cs
using JyunoSdk.Analysis;

var document = JyunoDocument.Parse(File.ReadAllText("code.jyuno"), new AnalyzerOptions {
    Commands = CommandGroups.Default,
    HostNames = new[] { "text.at" },
    ScriptPath = "code.jyuno",  // runtime.load의 상대 경로 기준 (Commands에 CommandGroups.Runtime이 있을 때, 0.8.0부터)
});
foreach (var diagnostic in document.Diagnostics)
    Console.WriteLine(diagnostic);
```
토큰화 결과는 Jyuno의 `Parser.Tokenizer`와 항상 같도록 테스트로 검증합니다.

## 개발
```
dotnet test tests/JyunoSdk.Tests
```
NuGet 패키지 대신 로컬에서 고치고 있는 Jyuno 소스로 빌드하려면:
```
dotnet test tests/JyunoSdk.Tests -p:JyunoSource=../Jyuno/Jyuno.csproj
```
Jyuno에 새 내장 명령어가 추가되면 `src/JyunoSdk.Analysis/Builtins.cs`에 설명을 추가해야 합니다. (`BuiltinTests`가 알려줍니다)

## 위키
[위키](https://github.com/jyunrcaea/JyunoSdk/wiki) 문서는 [`docs/wiki`](docs/wiki)에 있습니다. master에 푸시하면 Wiki 워크플로우([`wiki.yml`](.github/workflows/wiki.yml))가 위키에 그대로 올립니다. 위키를 직접 고치면 다음 동기화 때 덮어써지니 이 폴더에서 고쳐 주세요.

## 릴리즈
``v1.2.3`` 형식의 태그를 푸시하면 GitHub Actions가 테스트 후 운영체제별 `jyuno` 실행 파일(Windows/Linux/macOS, x64/arm64)과 NuGet 패키지를 GitHub 릴리즈에 올리고, NuGet에 `JyunoSdk`(dotnet tool), `JyunoSdk.Analysis`, `JyunoSdk.LanguageServer`, `JyunoSdk.NativeJs`를 배포합니다.
```
git tag v0.1.0
git push origin v0.1.0
```
태그 대신 Actions 탭의 Release 워크플로우를 직접 실행(Run workflow)하고 버전을 입력해도 됩니다. 이때는 선택한 브랜치의 커밋에 `v(버전)` 태그가 만들어집니다.
NuGet 배포는 [Trusted Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)을 사용합니다. nuget.org의 Trusted Publishing 정책(저장소 ``jyunrcaea/JyunoSdk``, 워크플로우 ``release.yml``, 환경 ``production``)을 먼저 만들어야 합니다.
