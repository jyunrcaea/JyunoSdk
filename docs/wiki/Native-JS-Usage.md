# Native JS 사용하기

이 페이지는 JyunoSdk **0.5.0** (Jyuno **1.6.1**) 기준입니다. Native JS가 무엇인지는 [[소개|Native-JS]]를 먼저 보세요.

## 1. 명령어로 변환하기

```
jyuno <파일> --native-js [출력 파일]
```

| 예 | 결과 |
| --- | --- |
| `jyuno hello.jyuno --native-js` | `hello.js` 생성 |
| `jyuno hello.jyuno --native-js out.js` | `out.js` 생성 |
| `node hello.js` | 표준 입출력으로 실행 (`console.readline`은 표준 입력에서 읽음) |

- 변환할 때 코드를 **실행하지 않습니다.** 블록 구조 오류와 [[Native JS 제약|Native-JS-Restrictions]] 위반은 이때 줄 번호와 함께 알려주고, 종료 코드 1을 반환합니다.

```
$ jyuno bad.jyuno --native-js
bad.jyuno:2: 오류: Native JS 제약: 변수/함수 삭제('x =')를 쓸수 없습니다.
bad.jyuno:3: 오류: Native JS 제약: 내장 함수/상수 'add'을/를 대입할수 없습니다.
bad.jyuno:4: 오류: Native JS 제약: 내장 함수/상수 'mul'을/를 함수로 정의할수 없습니다.
bad.jyuno:10: 오류: Native JS 제약: goto로 블록(if, while, repeat, for, ttl) 안쪽으로 들어갈수 없습니다.
```

- `node hello.js`로 실행했을 때 문법 오류나 실행 오류가 나면 `hello.jyuno:3: 오류: ...` 형식으로 표준 오류에 쓰고 종료 코드 1로 끝납니다.
- `--file`(또는 `--commands`)로 명령어 묶음을 고를수 있습니다. 파일 명령어(`path.*`, `file.*`, `directory.*`)는 0.7.0부터 변환합니다. ([아래](#7-파일과-디렉토리-070부터))

## 2. 만들어진 파일 구조

만들어진 파일은 한 개의 독립된 스크립트입니다.

```js
// hello.jyuno → Jyuno Native JS (JyunoSdk 0.5.0, Jyuno 1.6.1)
// Node.js: node <이 파일>.js  ·  브라우저/모듈: JyunoProgram.run({ input, write, host })
var JyunoProgram = (function () {
  // ① Jyuno 런타임 (값 표현, 연산, 내장 명령어, 오류 메시지)
  // ② 변환된 프로그램
  // ③ 줄 번호 대응표
})();
if (typeof module === 'object' && module && module.exports) module.exports = JyunoProgram;
if (typeof require === 'function' && typeof module === 'object' && require.main === module) JyunoProgram.main();
```

- **전역 변수** `JyunoProgram`을 만들고, CommonJS 환경이면 `module.exports`로도 내보냅니다.
- `node hello.js`처럼 **직접 실행**하면 `main()`이 표준 입출력으로 실행합니다. `require`로 불러오면 실행하지 않습니다.
- 생성 코드는 `eval`이나 `new Function`을 쓰지 않는 평범한 스크립트입니다.

## 3. JavaScript에서 실행하기

### `program.run(options)`

```js
const program = require('./hello.js');

const result = program.run({
  input: 'jyuno\n',                              // console.readline / console.read가 읽을 문자열
  write: (text) => process.stdout.write(text),    // 생략하면 result.output으로 모아서 돌려줌
});
```

| 옵션 | 설명 |
| --- | --- |
| `input` | `console.readline`/`console.read`가 읽을 문자열 |
| `readLine()`, `read()` | `input` 대신 직접 입력을 주는 함수. 입력이 끝나면 `readLine`은 `null`, `read`는 `-1` |
| `write(text)` | 출력 함수. 생략하면 출력을 모아서 `result.output`에 담음 |
| `clear()`, `title(text)` | `console.clear`, `console.title`을 처리할 함수 (생략 가능) |
| `host` | 프로그램이 제공하는 함수/변수 ([아래](#4-호스트-함수와-변수)) |
| `memoryLimit` | 메모리 한도 (바이트, 기본 256MB, `0`은 제한 없음, 0.6.0부터) |
| `files` | 파일 명령어가 쓸 파일 시스템과 환경, `false`면 파일 명령어를 등록하지 않음 ([아래](#7-파일과-디렉토리-070부터), 0.7.0부터) |

### 결과

```js
{ status: 'ok',    value: 5, text: '5', type: 'int', output: '안녕, JYUNO!\n' }
{ status: 'error', message: "'text.upper'은/는 존재하지 않는 함수/변수/명령어 입니다.", line: 1, exceptionType: null, output: '' }
```

| 필드 | 설명 |
| --- | --- |
| `status` | `'ok'`(정상 종료), `'error'`(실행 오류), `'grammar'`(문법 오류) |
| `value`, `text`, `type` | `return`한 값, 그 값을 Jyuno 방식으로 문자열로 바꾼 것(`[1, 'a', 2.0]` 등), 타입 이름(`int`, `double`, `string` …) |
| `message` | 오류 메시지 (C# 인터프리터와 같은 문장) |
| `line` | 오류가 난 줄 (**0부터**, 알수 없으면 `-1`) |
| `exceptionType` | .NET이었다면 날 예외 타입 이름 (`JyunoException`이면 `null`) |
| `thrown` | 잡히지 않은 `throw`로 끝났을 때 던진 값 (`message`는 그 값을 문자열로 바꾼 것, 0.7.0부터) |
| `output` | `write`를 주지 않았을 때 모은 출력 |

### 브라우저에서

```html
<script src="hello.js"></script>
<script>
  const result = JyunoProgram.run({
    input: '',
    write: (text) => document.querySelector('#out').textContent += text,
  });
</script>
```

> 💡 **웹 워커 안에서 실행하세요.** Jyuno 코드에 무한 반복이 있으면 그 스레드가 멈춥니다. 워커에서 실행하면 화면은 그대로이고, 시간이 넘으면 `worker.terminate()`로 멈출수 있습니다. [JyunoWeb](https://github.com/jyunrcaea/JyunoWeb/blob/main/wwwroot/js/jyuno-worker.js)이 이렇게 합니다.

## 4. 호스트 함수와 변수

C# 프로그램이 `runtime.AddFunction`으로 넣는 함수는 JS로 다시 만들어야 합니다. 이때 두 단계가 필요합니다.

1. **변환할 때** 그 이름이 프로그램이 제공하는 이름이라는 것을 알려줍니다. (아래 [C# 라이브러리](#5-c-라이브러리로-변환하기)의 `Globals`)
   변환기는 모르는 이름을 "존재하지 않는 함수"로 변환하므로, 이 단계를 빠뜨리면 실행할 때 `host`에 넣어도 찾지 못합니다.
2. **실행할 때** `host` 옵션으로 실제 구현을 넘깁니다.

```js
const result = program.run({
  input: 'jyuno\n',
  host: {
    'text.upper': (args) => String(args[0]).toUpperCase(),          // 함수
    'game.score': { kind: 'var', get: () => score, set: (v) => { score = v; } }, // 변수
    'game.version': { kind: 'const', value: '1.0' },                 // 상수
  },
});
```

- 함수는 인자 **배열**을 받아 값을 돌려줍니다. 돌려줄 값이 없으면 `null`.
- Jyuno 값을 다룰 때는 `program.runtime`을 사용합니다.

| `program.runtime` | 용도 |
| --- | --- |
| `JyunoError` | `throw new JyunoError('메시지')` → Jyuno 실행 오류 (스크립트의 `catch`로 잡을수 있음, 0.7.0부터) |
| `JDouble` | 정수 값을 가진 실수(`3.0`)를 정수 `3`과 구별하는 상자 |
| `JList`, `newArray`, `newList` | Jyuno 배열/리스트 |
| `str`, `describe`, `typeName` | 값을 문자열로, 출력용 표현으로, 타입 이름으로 |
| `tryInt`, `tryReal`, `truthy` | 정수/실수로 읽기, 참거짓 판정 |
| `JStruct` | 구조체 값 (`value instanceof JStruct`). `typeName`(구조체 이름), `fieldNames`(필드 이름, 만든 순서), `field('이름')`으로 읽음. 호스트 함수가 받은 구조체 값은 복사본 |

값 표현은 [[동작 원리|Native-JS-Internals#값-표현]]에 정리되어 있습니다.

## 5. C# 라이브러리로 변환하기

```
dotnet add package JyunoSdk.NativeJs
```

```cs
using Jyuno;
using JyunoSdk.NativeJs;

var runtime = new Runtime();
runtime.AddCommands(JyunoCommandSetup.Default);   // Jyuno 1.9.0부터 new Runtime()에는 필수 명령어만 있음 (Default: 콘솔, 수학, 시간)
runtime.AddFunction("text.upper", args => args[0]?.ToString()?.ToUpperInvariant());

var result = NativeJsCompiler.Compile(File.ReadAllText("hello.jyuno"), new NativeJsOptions {
    Globals = runtime.GetGlobals(),   // 프로그램이 추가한 이름도 알려줌 (재정의 검사에도 사용)
    Name = "hello.jyuno",             // 오류 메시지에 쓸 이름
});

if (result.Success)
    File.WriteAllText("hello.js", result.Code);
else
    foreach (var error in result.Errors)
        Console.WriteLine($"{error.Line + 1}: {error.Message}");
```

| API | 설명 |
| --- | --- |
| `NativeJsCompiler.Compile(string 또는 IReadOnlyList<string>, NativeJsOptions?)` | 변환. 코드를 실행하지 않음 |
| `NativeJsOptions.Globals` | 전역 이름 (기본: 기본 명령어 묶음(`JyunoCommandSetup.Default`: 콘솔, 수학, 0.9.0부터 시간)을 넣은 `Runtime`의 `GetGlobals()`) |
| `NativeJsOptions.BlockSubstitute` | 실행할 때 변수 대입을 막음 (`Interpreter.BlockSubstitute`와 같음) |
| `NativeJsOptions.Name` | 스크립트 이름 (기본 `script.jyuno`) |
| `NativeJsResult.Success` / `Code` / `Errors` | 성공 여부, 런타임을 포함한 JS 코드, 오류 목록(`GrammarError`, 줄은 0부터) |
| `NativeJsCompiler.RuntimeSource` | 생성 코드에 들어가는 JS 런타임 원본 |

변환에 쓰는 분석(구문 트리, 변수 영역, goto 대상, 제약 검사)은 Jyuno 라이브러리의 `Jyuno.Analysis`(`ScriptAnalysis.Analyze`, `CheckNativeJs`)에 있습니다. 다른 언어로의 변환기를 만들 때도 같은 분석을 쓸수 있습니다.

## 6. 인터프리터와 Native JS, 무엇을 쓸까요?

| 상황 | 추천 |
| --- | --- |
| C# 프로그램 안에서 플러그인 실행 | **인터프리터** (`Jyuno` 패키지) — 호스트 함수를 C#으로 그대로 씀 |
| 웹 페이지·웹 워커에서 실행 | **Native JS** — .NET 런타임 없이, 훨씬 빠르게 |
| Node.js 도구, 서버리스 함수 | **Native JS** |
| 삭제(`x =`), 내장 함수 재정의를 쓰는 코드 | **인터프리터** |
| 기준(정답) 동작이 필요할 때 | **인터프리터** — Native JS는 인터프리터와 같은 결과를 내도록 맞춘 구현 |

## 7. 파일과 디렉토리 (0.7.0부터)

Jyuno 1.7.1의 경로(`path.*`), 파일(`file.*`), 디렉토리(`directory.*`) 명령어도 변환합니다. 인터프리터처럼 **변환할 때 파일 명령어를 허용**해야 합니다.

```
jyuno tool.jyuno --native-js --file
node tool.js
```

```cs
var runtime = new Jyuno.Runtime();
runtime.AddCommands(Jyuno.JyunoCommandSetup.Default);
runtime.AddCommands(Jyuno.JyunoCommandSetup.File);   // 파일 명령어 묶음
var result = NativeJsCompiler.Compile(source, new NativeJsOptions { Globals = runtime.GetGlobals() });
```

- 파일 런타임은 변환한 코드가 이 명령어를 쓸 때만 들어갑니다. 쓰지 않는 프로그램은 전과 같은 코드입니다.
- Node.js에서는 `fs`의 동기 API로 실제 파일을 읽고 씁니다. 경로 계산은 .NET 8의 `System.IO.Path`를 그대로 옮겼고, 파일 작업의 오류 메시지는 인터프리터와 같은 `파일 작업을 하지 못했습니다: ...`입니다.
- `path.sep`, `path.altsep`, `path.pathsep`, `path.volsep`은 실행하는 환경의 값을 읽습니다. 그래서 변환한 파일 하나를 윈도우와 리눅스에서 모두 쓸수 있습니다.
- 브라우저처럼 `fs`가 없으면 `path.*`의 경로 계산만 되고, 파일 작업은 `catch`로 잡을수 있는 오류(`... 이 환경에서는 파일 시스템을 쓸수 없습니다. (run의 files.fs)`)가 납니다.

`run`의 `files` 옵션으로 파일 시스템과 환경을 바꿀수 있습니다. 생략한 것은 Node.js의 `fs`와 `process`를 씁니다.

| `files`의 속성 | 설명 |
| --- | --- |
| `fs` | Node.js의 `fs`와 같은 동기 API(`readFileSync`, `writeFileSync`, `statSync`, `lstatSync`, `opendirSync`, `renameSync` 등)를 가진 객체. `null`이면 파일 시스템 없음 |
| `platform` | 경로 규칙 (`'win32'`, `'darwin'`, `'linux'` 등, 기본은 `process.platform`) |
| `cwd()` | 현재 디렉토리 (`directory.now`, 상대 경로의 기준) |
| `chdir(path)` | `directory.cd`가 부르는 함수 |
| `env` | 환경 변수 (`path.temp`의 `TMPDIR`, 윈도우의 `TMP`/`TEMP` 등) |

```js
// 경로 계산만 쓰는 브라우저 예: 윈도우 경로 규칙으로
program.run({ files: { fs: null, platform: 'win32', cwd: () => 'C:\\work' } });
// 파일 명령어를 막기: 인터프리터에서 허용하지 않은 것처럼 "존재하지 않는 함수/변수/명령어" 오류
program.run({ files: false });
```

## 8. 런타임 명령어 (0.8.0부터)

Jyuno 1.8.0의 [런타임 명령어](https://github.com/jyunrcaea/Jyuno/wiki/런타임-명령어) 중 `runtime.exit`와 `runtime.memorylimit`을 변환합니다. 인터프리터처럼 **변환할 때 런타임 명령어를 허용**해야 합니다.

```
jyuno check.jyuno --native-js --runtime
node check.js
```

```cs
var runtime = new Jyuno.Runtime();
runtime.AddCommands(Jyuno.JyunoCommandSetup.Default);
runtime.AddCommands(Jyuno.JyunoCommandSetup.Runtime);   // 런타임 명령어 묶음
var result = NativeJsCompiler.Compile(source, new NativeJsOptions { Globals = runtime.GetGlobals() });
```

```jyuno
func check
    param ok
    if !ok
        runtime.exit 1
    end
endfunc
console.writeline runtime.memorylimit   ← run의 memoryLimit (기본 268435456)
check false
console.writeline "실행되지 않음"
```

- `runtime.exit (값)`: 함수, `ttl`, `try` 안에서도 프로그램을 바로 끝냅니다. `catch`로 잡히지 않고, `run()`은 최상위에서 `return`한 것처럼 `status: 'ok'`와 그 값(`value`)을 돌려줍니다. 값이 둘 이상이면 인터프리터와 같은 오류(`catch`로 잡을수 있음)가 납니다.
- `runtime.memorylimit`: `run`의 `memoryLimit`(바이트, 기본 256MB, 0이면 제한 없음)입니다. 인터프리터에서는 그 인터프리터의 `MemoryLimit`이므로, 같은 값을 보려면 같은 한도로 실행하세요. 읽기 전용이라 대입하면 `'runtime.memorylimit'은/는 읽기 전용이므로 값을 대입할수 없습니다.` 오류가 납니다.
- `runtime.load`, `interpret`, `runtime.interpreters`는 변환하지 않고 오류로 알려줍니다. ([[제약|Native-JS-Restrictions]]) Jyuno 1.8.0의 `ScriptAnalysis.HeaderLoads`는 스크립트 맨 위에서 문자열 상수로 불러오는 파일을 알려주므로 함께 변환할수 있지만, JyunoSdk는 아직 이를 지원하지 않습니다.
- 런타임 명령어는 변환한 코드가 이 명령어를 쓸 때만 등록됩니다. 쓰지 않는 프로그램은 전과 같은 코드입니다. 런타임 명령어를 허용하지 않고 변환했다면 인터프리터처럼 "존재하지 않는 함수/변수/명령어" 오류입니다.

## 9. 날짜와 시간 (0.9.0부터)

Jyuno 1.9.0의 시간 명령어(`datetime`, `timespan`)를 변환합니다. C#의 `DateTime`, `TimeSpan`과 같은 값으로, 기본 명령어 묶음에 들어 있으므로 따로 켤 필요가 없습니다.

```jyuno
start = datetime 2026 11 29 14 30 0
due = start.adddays 3
console.writeline (due.tostring 'yyyy-MM-dd ddd')   ← 2026-12-02 Wed
left = due - datetime.now                          ← timespan
console.writeline left.totalhours
t = timespan.parse '1.02:03:04.5'
console.writeline (t.tostring 'g')                  ← 1:2:03:04.5
```

| 무엇 | Native JS에서 |
| --- | --- |
| 값과 필드 (`year`, `kind`, `ticks`, `totalhours` 등) | 틱(100나노초)을 BigInt로 다뤄 인터프리터와 같은 정밀도. 값을 바꿀수 없고 함수는 새 값을 돌려줌 |
| 함수 (`adddays`, `addmonths`, `tolocal`, `tounixtimeseconds`, `multiply` 등) | .NET의 계산(반올림, 범위 검사, 오류 메시지)을 그대로 옮김 |
| 연산자 (`+`, `-`, `*`, `/`, `==`, `<` 등) | 인터프리터와 같은 조합만 되고, 나머지는 같은 오류 메시지 |
| 서식 (`tostring`의 `'o'`, `'r'`, `'yyyy-MM-dd'`, `'g'`, `'hh\:mm'` 등) | 표준/사용자 지정 서식을 InvariantCulture로, .NET 구현 그대로 |
| 읽기 (`datetime.parse`, `timespan.parse`, 형식을 주면 ParseExact) | .NET의 `DateTimeParse`, `TimeSpanParse`를 옮김: ISO 8601, `11/29/2026`, `Nov 29 2026`, `2026년 11월 29일`, `GMT`/`Z`/`+09:00` 같은 시간대, 오전/오후, 두 자리 연도(2049년까지) 등 |
| 지역 시간 (`'local'`, `tolocal`, `touniversal`, `datetime.now`, `datetime.today`) | 실행하는 환경(Node.js, 브라우저)의 시간대. 서머타임의 없는 시각과 두번 있는 시각도 .NET처럼 처리 |

- 생성, 계산, 서식, 문자열 읽기 약 1,900가지 경우를 12개 시간대(UTC, 서울, 뉴욕, 시드니, 런던, 더블린, 콜카타, 채텀 제도 등)에서 인터프리터와 차등 테스트로 맞췄습니다. (`NativeJsDateTimeTests`)
- 시간 런타임은 변환한 코드가 `datetime`이나 `timespan` 명령어를 쓸 때만 들어갑니다. 쓰지 않는 프로그램은 전과 같은 코드입니다. 시간 명령어 묶음 없이 변환했다면 인터프리터처럼 "존재하지 않는 함수/변수/명령어" 오류입니다.
- 알려진 차이(옛 날짜의 시간대, `datetime.now`의 정밀도)는 [[제약과 차이점|Native-JS-Restrictions#그-밖의-알려진-차이]]에 있습니다.

## 10. 함수 값 (0.10.0부터)

Jyuno 1.10.0의 함수 값을 변환합니다. F#처럼 함수 이름은 식 맨 앞(줄 맨 앞, `=` 뒤, 키워드 뒤, 괄호 안의 맨 앞, 연산자의 피연산자)에서는 호출되고, 함수 호출의 인자 자리에서는 호출하지 않은 함수 값으로 넘어갑니다. 식 맨 앞에서 값이 필요하면 `@이름`으로 씁니다.

```jyuno
func make_adder
  param n
  func add_n
    param x
    return x + n
  endfunc
  return @add_n
endfunc
add5 = make_adder 5
console.writeline (add5 10)                          ← 15
console.writeline (array.map (array 1 2 3) add5)     ← [6, 7, 8]
words = list 'banana' 'kiwi' 'apple'
console.writeline (array.sort words string.compare)  ← [apple, banana, kiwi]
```

| 무엇 | Native JS에서 |
| --- | --- |
| 스크립트 함수, 구조체 생성자 | 그 JS 함수 그대로 (문자열은 `func 이름`, `struct 이름`). 만든 곳의 변수를 붙잡는 클로저 |
| 내장 함수, 호스트 함수 (`string`, `string.compare`, `console.writeline` 등) | 인자 배열로 부르도록 감싼 함수. 같은 이름은 같은 함수 값 |
| 구조체 함수 (`@c.inc`, 구조체 안의 `@inc`) | 그 구조체 값에 묶은 함수. 같은 구조체 값의 같은 함수는 같은 함수 값 |
| 구조체 값 복사 (`d = c`) | 복사하는 구조체 값에 묶인 함수 값(필드, 필드의 리스트에 담은 것)은 복사본에 다시 묶음 |
| 비교 (`==`, `equal`) | 같은 함수인지. 구조체 값끼리 비교할때 각자에 묶인 함수 값은 같은 정의라면 같음 |
| `array.sort`의 비교 함수 | 앞이면 음수(같으면 0, 뒤면 양수) 또는 true. 같은 병합 정렬이라 호출 순서와 결과가 같음 |
| `array.map`, `array.filter` (`list.*`도) | 결과는 같은 종류(배열/리스트). map의 원소 타입은 결과로 정하고, filter는 원래 원소 타입 |

- 함수 값을 담은 변수는 식 맨 앞에서 (인자가 없어도) 호출됩니다. 그래서 함수 값을 쓰는 프로그램에는 식 맨 앞에서 읽는 변수마다 함수인지 확인하는 코드가 들어갑니다.
- **함수 값을 쓰지 않는 프로그램**(인자 자리나 `@` 뒤에 함수일수 있는 이름이 없는 프로그램)은 전과 똑같은 코드로 변환됩니다.
- 호스트 함수는 함수 값을 JS 함수로 받고, `fn(a, b)`처럼 인자를 하나씩 넘겨 부릅니다.
- 인터프리터의 차등 테스트(`NativeJsFunctionValueTests`, Jyuno의 `Differential/funcvalue`)로 출력, 오류 메시지와 줄이 같은지 확인했습니다.
