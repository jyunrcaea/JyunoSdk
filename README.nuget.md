# JyunoSdk

The SDK for the [Jyuno](https://github.com/jyunrcaea/Jyuno) language. (Formerly JyunoPrompt)  
[GitHub](https://github.com/jyunrcaea/JyunoSdk) · [Wiki](https://github.com/jyunrcaea/JyunoSdk/wiki) · [Website & Playground](https://jyunrcaea.github.io/JyunoWeb)

A single `jyuno` command provides:

- **Interactive prompt (REPL)**: run code one line at a time; `if`/`while`/`repeat`/`for`/`func` blocks can be entered over multiple lines.
- **Run/check/format scripts**: `jyuno run`, `jyuno check`, `jyuno format`
- **Language server (LSP)**: `jyuno lsp` provides diagnostics, completion, go to definition and more in VS Code and other editors that support LSP.
- **Native JS**: `jyuno <file> --native-js` translates Jyuno code into a JavaScript file that includes the runtime. It runs in a browser or Node.js without .NET.

Each feature is also published as a NuGet library (`JyunoSdk.Analysis`, `JyunoSdk.LanguageServer`, `JyunoSdk.NativeJs`), so other programs can add the package and use it.

## Packages

| Package | Description |
| --- | --- |
| `JyunoSdk` | The `jyuno` command as a dotnet tool (REPL, run, check, format, lsp, --native-js) |
| `JyunoSdk.Analysis` | Library that analyzes Jyuno code without running it (tokens with positions, block structure, variable scopes, name resolution, diagnostics, formatting, built-in command docs) |
| `JyunoSdk.LanguageServer` | Language Server Protocol 3.17 implementation (JSON-RPC over standard I/O, no external dependencies) |
| `JyunoSdk.NativeJs` | Translates Jyuno code to JavaScript (Native JS). Analysis uses `Jyuno.Analysis` from the Jyuno library |

The Jyuno interpreter comes from the [`Jyuno`](https://www.nuget.org/packages/Jyuno) NuGet package.

## Installation

### Executable (recommended)
Download the `jyuno` file for your operating system from [Releases](https://github.com/jyunrcaea/JyunoSdk/releases). It runs without installing .NET.

### dotnet tool
```
dotnet tool install -g JyunoSdk
```
Since 0.8.0, the .NET 11 runtime is required. (The NuGet libraries target `net11.0` too; up to 0.7.0, .NET 8)

### Build from source
Clone the [repository](https://github.com/jyunrcaea/JyunoSdk) and run (requires the .NET 11 SDK since 0.8.0):
```
dotnet run --project src/JyunoSdk.Cli
```

## Usage

```
jyuno                          Start the interactive prompt (REPL).
jyuno <file> [options]         Run a script file.
jyuno run <file> [options]     Run a script file.
jyuno <file> --native-js [output file]
                               Translate to JavaScript (Native JS) without running.
                               (If the output file is omitted, the script name with its extension changed to .js)
jyuno check <file...> [options]
                               Check a script for syntax/name problems without running it.
jyuno format <file...> [--write] [--spaces <n>]
                               Fix indentation to match the block structure.
jyuno lsp                      Run the Jyuno language server (LSP) over standard I/O.
jyuno --version                Print the version.

Options:
  --file, -file                Allow commands that work with files/directories/paths (file.*, directory.*, path.*).
  --runtime                    Allow loading other script files and new interpreters (runtime.*, interpret). (since 0.8.0)
  --commands <group,...>       Command groups to use (console, math, datetime, file, runtime, default, all)
  --host <name,...>            (check) Names of functions/variables provided separately by the program
  --optimize, -O               (run) Turn on experimental optimizations (escape analysis, inlining). (Jyuno 1.5.2+)
  --native-js [output file]    Translate to Native JS and save. (Run it with node <output file>.js)
  --no-memory-guard            (Native JS) Leave out the code for the memory limit check. (since 0.6.0)
```
A runtime error is printed as `file:line: 오류: message` and returns exit code 1. Ctrl+C stops after the running line and returns exit code 130; pressing it again exits immediately. (since 0.5.1)

The default command group (`default`) is the console, math and date/time (`datetime`, `timespan`, since 0.9.0) commands. Since 0.9.0, JyunoSdk uses the command groups of Jyuno 1.9.0 (`JyunoCommandSetup`).

### Runtime commands (since 0.8.0)
With `--runtime` (or `--commands default,runtime`), scripts can use the [runtime commands](https://github.com/jyunrcaea/Jyuno/wiki/Runtime-Commands) of Jyuno 1.8.0. They are off by default for security (scripts can read other files and create threads).
```
$ jyuno run app.jyuno --runtime
lib/util.jyuno:6: 오류: boom
```
- Relative paths in `runtime.load "path"` and `interpret "path"` are resolved from the directory of the script file that was run, not the current directory. (`Interpreter.ScriptPath`)
- An error in a file loaded with `runtime.load` is reported with that file and the line in that file. (`Interpreter.Locate`)
- `runtime.exit (value)` ends the script right away, even inside a function. It is not an error, so the exit code is 0.
- The interactive prompt runs with every command group on, so the runtime commands work there too.

### Interactive prompt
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
- Input that starts with `if`, `while`, `repeat`, `for` or `func` is collected until the block is closed with `end`/`endfunc`, then run all at once. Enter `.cancel` while entering a block to cancel it.
- Results that are not `null` are printed. Arrays/lists are shown like `[1, 'a', 2.0]`.
- `goto` can't be used in the prompt. (Save the code to a file and run it with `execute "file"`.)

Commands available only in the prompt:
- `exit`: leave the prompt.
- `help` / `help (name)`: show help, or the description of a function/keyword. (e.g. `help add`, `help for`)
- `execute (file path)`: run a file.
- `history`: return the lines entered so far.
- `eval (string)`: run a string as one line of code.
- `.input`, `.return`, `.error` (variables): change the input prompt (`>>> `), result format (`{0}`) and error format (`오류: {0}`).
- `.remove`, `.substitute` (variables): whether remove/assign operations are allowed
- All commands, including file commands (`file.*`, `directory.*`, `path.*`), can be used in the prompt.

### Check
```
$ jyuno check palindrome.jyuno
palindrome.jyuno:6:21: warning JY2001: 'text.at'은/는 정의되지 않은 함수/변수입니다.
오류 0개, 경고 1개
```
(Messages are currently printed in Korean. The example says `'text.at'` is an undefined function/variable; 0 errors, 1 warning.)  
If the program that runs the script adds its own functions, pass them with `--host text.at,other`. The exit code is 1 when there are errors.
With `--runtime`, files loaded with `runtime.load "path"` (a single string constant) are read, and the functions/variables/structs they create at the top level are not reported as undefined names. A file that can't be found gets a JY2006 warning. (since 0.8.0)

## Language server

`jyuno lsp` speaks the [Language Server Protocol](https://microsoft.github.io/language-server-protocol/) over standard I/O. (Trailing arguments such as `--stdio` are ignored.)

### Features
- **Diagnostics**: syntax errors (unclosed strings/parentheses, unmatched end/endfunc/endttl/tried, else/catch/break/param placement, func/param/for/local format, operator expressions), undefined names, ignored operators/tokens, `goto` jumping into or out of a function, etc.
- **Completion**: keywords, block snippets (`if … end`, `func … endfunc`, etc.), variables/functions/parameters visible at the current position, built-in commands (with descriptions)
- **Hover**: built-in command descriptions, user function signatures, variable kinds (local/parameter/label/constant, etc.), operators (`+`, `&&`, `+=`, etc.)
- **Signature help**: arguments of built-in and user functions
- **Go to definition, find references, highlight same name, rename**: follows Jyuno's scope rules (function locals, `local`, `for` loop variables, assigning to outer variables)
- **Document symbols** (including parameters/locals inside functions), **folding** (blocks), **formatting** (fix indentation)
- **Semantic tokens** (semantic highlighting): `keyword`, `function`, `variable`, `parameter`, `string`, `number`, `operator`, `label` / modifiers `declaration`, `readonly`, `defaultLibrary`
- **Quick fixes**: `return add 1 2` → `return (add 1 2)`

### Settings
Configure with the `jyuno` section of `initializationOptions` or `workspace/didChangeConfiguration`.
```json
{
  "commands": ["console", "math"],
  "hostNames": ["text.at"],
  "undefinedNames": true
}
```
- `commands`: command groups provided by the program that runs the script. `"default"` (console, math), `"all"`, or an array such as `["console", "math", "file", "runtime"]` (default `"default"`)
  - With `runtime`, files loaded with `runtime.load "path"` are found relative to the document's file and read (the unsaved text if the file is open in the editor), and the names they create at the top level are not reported as undefined. Hover shows which file a name comes from. (since 0.8.0)
- `hostNames`: names the program adds with `Runtime.AddFunction`/`AddVariable`
- `undefinedNames`: whether to warn about undefined names (default `true`)

### Using it in an editor
A VS Code extension can run `jyuno lsp` with [vscode-languageclient](https://www.npmjs.com/package/vscode-languageclient).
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

### Diagnostic codes
| Code | Severity | Description |
| --- | --- | --- |
| JY1001 | Error | Tokenization error (unclosed string, integer out of long range) |
| JY1002 | Error | Block structure error (end/endfunc/endstruct/endttl/tried pairs, else, catch, break, param placement, placement of a bare throw) |
| JY1003 | Error | Unclosed parenthesis |
| JY1004 | Error | Keyword format error (func/struct/param/for/local) |
| JY1005 | Error | Keyword used somewhere other than the start of a line |
| JY1006 | Error | goto jumps into or out of a function |
| JY1007 | Error | Operator expression syntax error (operator without a value, operator function outside a struct or for an operator that can't be redefined, etc., since Jyuno 1.6.0) |
| JY1008 | Error | Value left over after the expression ended (e.g. `x = 5 -3`, an error when run since Jyuno 1.6.2) |
| JY2001 | Warning | Undefined function/variable |
| JY2002 | - | No longer reported since 0.10.0 (since Jyuno 1.10.0 a function name in an argument position is a function value; it used to warn about functions passed as arguments without parentheses) |
| JY2003 | Warning | Token that is ignored and never run |
| JY2004 | Warning/Error | Missing or more than one value for if/while/repeat/goto/return/ttl/throw |
| JY2005 | Warning | Command group not provided by the configured program (e.g. file, runtime) |
| JY2006 | Warning | A file loaded with `runtime.load` can't be found (since 0.8.0, when the runtime command group is on) |

## Native JS
> The introduction, usage, restrictions, internals and research results (performance and compatibility verification) are covered in detail in the [wiki](https://github.com/jyunrcaea/JyunoSdk/wiki/Native-JS) (in Korean).

Translates Jyuno code to JavaScript. The generated file contains the Jyuno runtime (values, operations, console/math commands, and file commands if used), so it runs in Node.js or a browser with no other files.
Differential tests verify that it produces the same results as the interpreter (output, return value, error messages and lines), and it is much faster for code with many loops or function calls.
Since 0.5.0, the operators of Jyuno 1.6.0 (`+`, `==`, `&&`, `?:`, `x += 1`, etc.) and struct operator functions (`func +`) are translated too. `&&`, `||`, `??` and `?:` evaluate only the side they need, like the interpreter.
Since 0.5.1, it follows the behavior of Jyuno 1.6.2 (`[1, 2]` text for arrays/lists, arithmetic error messages, struct comparison by field name, and `console.read` returning a string).
Since 0.6.0, JyunoSdk uses Jyuno 1.7.0. Since 0.7.0 (Jyuno 1.7.1), Native JS also translates time-limit blocks (`ttl` ~ `endttl`) and exception handling (`try` / `catch` / `tried`, `throw`). Programs that don't use `ttl` are translated to exactly the same code as before. (See [below](#time-limits-and-exceptions-since-070))
Since 0.7.0, the file, directory and path commands of Jyuno 1.7.1 (`file.*`, `directory.*`, `path.*`) are translated too, and give the same results as the interpreter in Node.js. (See [below](#files-and-directories-since-070))
Since 0.8.0, JyunoSdk uses Jyuno 1.8.0. Of the runtime commands, `runtime.exit` and `runtime.memorylimit` are translated. (See [below](#runtime-commands-since-080-1))
Since 0.9.0, JyunoSdk uses Jyuno 1.9.0. The date/time commands (`datetime`, `timespan`) are translated too. (See [below](#dates-and-times-since-090))
Since 0.10.0, JyunoSdk uses Jyuno 1.10.1. Function values (function names in argument positions, `@name`, closures, struct method values), comparers for `array.sort`, `array.map` and `array.filter` are translated too. (See [below](#function-values-since-0100))
```
jyuno hello.jyuno --native-js          # creates hello.js
jyuno hello.jyuno --native-js out.js   # creates out.js
node hello.js                          # runs with standard I/O
```

### Restrictions
Because variables and functions are translated into fixed slots and called directly, the following code is not translated and is reported as an error.

| Restriction | Example |
| --- | --- |
| Removing variables/functions is not allowed | `x =` |
| Built-in functions/constants (`add`, `mul`, `console.writeline`, `true`, `math.pi`, etc.) and functions provided by the program can't be redefined/assigned to | `add = 1`, `func mul`, `5 = true`, `for add 'abc'` |
| goto can't jump into a block (if, while, repeat, for, ttl) | `goto inner` (inner is inside an if) |
| Block structure errors (an unmatched end, etc.) are reported before running | |
| A struct (`struct`) can't be defined inside another struct's constructor | `struct b` inside `struct a` |
| Member names of a variable holding a struct value (`p.x`, `p.show`) can't be redefined with `func`/`local`/`param`/`struct` (run-time error) | `func p.show` after `p = point 1 2` |
| (With the runtime commands on) Commands that create or handle other interpreters can't be used | `interpret "a.jyuno"`, `runtime.interpreters` |
| (With the runtime commands on) Other files can't be loaded with `runtime.load` (loading with a string constant at the top of the script isn't supported yet either) | `runtime.load "lib.jyuno"` |

Assigning a value to a variable provided by the program (such as `console.title`) is allowed. If a computed goto target is inside a block, a `Native JS 제약` (Native JS restriction) error is raised at run time.

### Using the generated code
The generated file defines the global variable `JyunoProgram` (or `module.exports` under CommonJS).
```js
const program = require('./hello.js');
const result = program.run({
  input: 'input\n',                        // string read by console.readline/console.read
  write: (text) => process.stdout.write(text), // if omitted, output is collected into result.output
  host: { 'text.upper': (args) => String(args[0]).toUpperCase() }, // functions provided by the program
  memoryLimit: 256 * 1024 * 1024,          // memory limit (bytes, default 256MB, 0 = no limit, since 0.6.0)
  files: { cwd: () => '/work' },           // file system used by file commands (defaults to Node.js fs and process, since 0.7.0)
});
// result: { status: 'ok' | 'error' | 'grammar', value, text, type, message, line, exceptionType, output }
// when the program ends with an uncaught throw, result.thrown is the thrown value (since 0.7.0)
```
Host functions must also be named at translation time. (If they are not put in `Globals` as in the library example below, they are translated as "nonexistent functions".)
To work with Jyuno values in host functions, use `program.runtime` (`JList`, `JDouble`, `JStruct`, `JyunoError`, `str`, `typeName`, etc.). A struct value passed to a host function is a copy; read it with `typeName`, `fieldNames` and `field('name')`.

### Memory limit (since 0.6.0)
When the heap fills up in a browser or Node.js (V8 "heap out of memory"), it cannot be caught as an exception and the whole tab or process dies. So the Native JS runtime estimates the size of the values a script holds, and stops with a `메모리 한도를 넘었습니다.` ("memory limit exceeded") error (`status: 'error'`) when it goes over `memoryLimit` (default 256MB). This works the same way as `MemoryLimit` in the Jyuno interpreter (since 1.7.0).

- The runtime adds up the size of the values it creates (lists, arrays, strings, structs) and re-measures the live values every time that grows by 1MB or more (and by a multiple of the current usage). So the actual usage can go about 1MB over the limit.
- Large arrays and strings (`array.new`, `array.range`, `mul 'text' n`, `string.padleft`, etc.) are sized before they are made, and are refused with an error if they would go over the limit. This check stays even with `--no-memory-guard`.
- The size is an estimate. JavaScript cannot tell whether two strings are the same object, so a string used in many places is counted once per place (an overestimate). On the other hand, what V8 really uses can be up to about 2x the estimate, so leave room below the heap limit of your page or process.
- The memory limit does not stop infinite loops or very long computations (e.g. comparing large structs). Unless the script limits itself with `ttl`, a time limit is up to the host, for example by terminating a Worker.
- Functions that contain loops, and for loops, get code that reports their live values, so code with very many loops or function calls gets somewhat slower. If you only run trusted code, translate with `--no-memory-guard` (`NativeJsOptions.MemoryGuard = false` in the library) or run with `memoryLimit: 0`.

### Time limits and exceptions (since 0.7.0)
Jyuno 1.7.0's `ttl` ~ `endttl` and `try` / `catch` / `tried`, `throw` are translated with the same results as the interpreter (output, error messages and lines).

- **Programs that don't use `ttl` don't change.** Time checks are added only when the program has a `ttl`, and even then code running outside a ttl does the same work as before. (Each function gets one more copy, which is called inside a ttl.)
- Inside a ttl, each loop iteration, each loop made with `goto` and each function call decrements a counter, and the clock is read when it runs out. (It adjusts itself to read the clock about every 0.05 ms.) So code with many loops and calls is 0–25% slower inside a ttl.
- The interpreter checks the time on every line, but Native JS checks it only on loops and calls, so after one long built-in computation (a large sort, etc.) a few more straight-line statements may run. Code without loops or calls finishes quickly anyway, so this rarely changes the result.
- `try`/`catch` becomes a JS try/catch. Entering and leaving costs almost nothing; throwing and catching with `throw` is about 10× faster than the interpreter, and catching a built-in error about 4× faster.
- Memory limit, call depth and Native JS restriction errors can't be caught with `catch`, like the interpreter's `JyunoLimitException`. A `throw` without a value rethrows the error being handled with its original line.
- Jumping with `goto` into a `try` body or a `catch` body is the same run-time error as in the interpreter (it can be caught). Jumping into a `ttl` body is not translated (see the restrictions above).

### Files and directories (since 0.7.0)
Translates the path (`path.*`), file (`file.*`) and directory (`directory.*`) commands of Jyuno 1.7.1. As with the interpreter, file commands must be allowed when translating. (`--file` on the command line; in the library, `GetGlobals()` of a `Runtime` after `runtime.AddCommands(JyunoCommandSetup.File)`)
```
jyuno tool.jyuno --native-js --file    # creates tool.js
node tool.js                           # reads and writes real files
```

- **Programs that don't use file commands are unchanged.** The file runtime is included only when the translated code uses these commands.
- In Node.js, real files are handled with the synchronous `fs` API. Path handling is ported from .NET 8's `System.IO.Path`, and error messages, directory listing order and patterns (`*`, `?`), times, the read-only attribute and symbolic link handling were matched to the interpreter with differential tests on Linux. macOS follows the same Unix implementation, and Windows is matched closely to .NET's Windows implementation. (Rare error messages may differ)
- Separator constants such as `path.sep` and `path.pathsep` read the values of the running environment (`process.platform`).
- Where there is no `fs`, such as in a browser, `path.*` path handling still works. File operations raise a `파일 작업을 하지 못했습니다: 이 환경에서는 파일 시스템을 쓸수 없습니다. (run의 files.fs)` ("file operation failed: no file system in this environment") error that `catch` can catch.
- Times are handled to the millisecond. (`file.copy` keeps the modified time to the millisecond)

The `files` option of `run` replaces the file system and environment. Anything omitted uses Node.js `fs` and `process`.
```js
program.run({
  files: {
    fs: myFs,                  // an object with the same synchronous API as Node.js fs (readFileSync, statSync, opendirSync, etc.)
    platform: 'linux',         // path rules: 'win32', 'darwin', 'linux', etc.
    cwd: () => '/work',        // current directory (directory.now, base of relative paths)
    chdir: (path) => { /* directory.cd */ },
    env: { TMPDIR: '/tmp/' },  // environment variables read by path.temp
  },
});
program.run({ files: false }); // doesn't register file commands ("does not exist" errors, as if the interpreter didn't allow them)
```

### Runtime commands (since 0.8.0)
When the runtime commands are allowed for translation, as in the interpreter (`--runtime` on the command line, or `GetGlobals()` of a `Runtime` after `runtime.AddCommands(JyunoCommandSetup.Runtime)` in the library), these commands can be used.
```
jyuno check.jyuno --native-js --runtime
```
- `runtime.exit (value)`: ends the program right away, even inside a function, `ttl` or `try`. It can't be caught with `catch`, and `run()` returns `status: 'ok'` with the value, as if it were returned at the top level.
- `runtime.memorylimit`: the `memoryLimit` of `run` (default 256MB, 0 for no limit). It is read-only, and assigning to it raises the same error as the interpreter.
- `runtime.load`, `interpret` and `runtime.interpreters` are not translated and are reported as errors. Jyuno 1.8.0 makes it possible to translate files loaded with `runtime.load "path"` at the top of the script (`ScriptAnalysis.HeaderLoads`) along with it, but JyunoSdk doesn't support this yet.
- Programs that don't use the runtime commands are translated to exactly the same code as before.

### Dates and times (since 0.9.0)
Translates the date/time commands of Jyuno 1.9.0 (`datetime`, `timespan`, and `datetime.now`, `datetime.parse`, `timespan.fromhours`, etc.). They are in the default command group, so there is nothing to turn on.
```jyuno
start = datetime 2026 11 29 14 30 0
due = start.adddays 3
console.writeline (due.tostring 'yyyy-MM-dd ddd')   ← 2026-12-02 Wed
left = due - datetime.now
console.writeline left.totalhours
```
- Values, fields, functions, operators and error messages, as well as C# formatting (standard and custom formats of `tostring`) and parsing (`datetime.parse`, `timespan.parse`, and ParseExact when a format is given), are ported from the .NET implementation. About 1,900 cases of construction, arithmetic, formatting and parsing were matched to the interpreter with differential tests in 12 time zones.
- Ticks (100 nanoseconds) are handled as BigInt, so the precision is the same as the interpreter.
- Local time (`'local'`, `tolocal`, `datetime.now`) uses the time zone of the running environment (Node.js, browser). The start and end of daylight saving time and ambiguous times are handled the same as .NET. If the time zone database versions of JS and the operating system differ, old dates whose zone rules changed (usually before 1970) may differ.
- `datetime.now` and `datetime.utcnow` read only as precisely as the JS clock (microseconds in Node.js, usually 0.1–1 millisecond in browsers).
- Programs that don't use the date/time commands are translated to exactly the same code as before. If translated without the date/time command group, they are "does not exist" errors, as in the interpreter.

### Function values (since 0.10.0)
Translates the function values of Jyuno 1.10.0 with the same results as the interpreter. A function name at the head of an expression is called, and in an argument position of a call it is passed as a function value without being called. To get the value at the head of an expression, write `@name`.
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
- Function values are plain JS functions. Script functions are closures over the variables where they were made, and struct methods taken out like `@c.inc` are bound to that struct value. Copying a struct value rebinds the function values bound to it (in fields, or in lists in fields) to the copy, and `equal` treats struct methods of the same definition as equal.
- The same function gives the same function value (`@twice == @twice`), and its string is `func name` or `struct name`.
- A variable holding a function value is called at the head of an expression (even without arguments), so programs that use function values get a check for functions on each variable read at the head of an expression.
- **Programs that don't use function values (no function name in an argument position or after `@`) are translated to exactly the same code as before.**
- Host functions receive function values as JS functions (call them as `(...args) => value`).

### Library
```cs
using Jyuno;
using JyunoSdk.NativeJs;

var runtime = new Runtime();
runtime.AddCommands(JyunoCommandSetup.Default);  // since Jyuno 1.9.0, new Runtime() has only the essential commands (Default is console, math and date/time)
runtime.AddFunction("text.upper", args => args[0]?.ToString()?.ToUpperInvariant());
var result = NativeJsCompiler.Compile(File.ReadAllText("hello.jyuno"), new NativeJsOptions {
    Globals = runtime.GetGlobals(),  // also treat functions added by the program as names that can't be redefined
    Name = "hello.jyuno",
});
if (result.Success) File.WriteAllText("hello.js", result.Code);
else foreach (var error in result.Errors) Console.WriteLine($"{error.Line + 1}: {error.Message}");
```

## Using it as a library
`JyunoSdk.Analysis` analyzes Jyuno code without running it.
```cs
using JyunoSdk.Analysis;

var document = JyunoDocument.Parse(File.ReadAllText("code.jyuno"), new AnalyzerOptions {
    Commands = CommandGroups.Default,
    HostNames = new[] { "text.at" },
    ScriptPath = "code.jyuno",  // base for relative paths in runtime.load (when Commands has CommandGroups.Runtime, since 0.8.0)
});
foreach (var diagnostic in document.Diagnostics)
    Console.WriteLine(diagnostic);
```
Tests verify that tokenization always matches Jyuno's `Parser.Tokenizer`.

## License
MIT
