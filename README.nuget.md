# JyunoSdk

The SDK for the [Jyuno](https://github.com/jyunrcaea/Jyuno) language. (Formerly JyunoPrompt)  
[GitHub](https://github.com/jyunrcaea/JyunoSdk) · [Wiki](https://github.com/jyunrcaea/JyunoSdk/wiki) · [Website & Playground](https://jyunrcaea.github.io/JyunoWeb)

> **2.0 preview.** This version of the SDK is rebuilt for Jyuno 2.0 (brace blocks, namespaces, types).
> For Jyuno 1.x, use the 0.x versions of these packages.

A single `jyuno` command provides:

- **Interactive prompt (REPL)**: run code one line at a time; brace blocks can be entered over multiple lines.
- **Run, check and format scripts**: `jyuno run`, `jyuno check`, `jyuno format`
- **AOT (Native C#) and Native JS**: `jyuno build` turns a script into C# source, a NativeAOT executable or a JavaScript file.
- **Language server (LSP)**: `jyuno lsp` provides diagnostics, completion, go to definition, rename and more in VS Code and other editors that support LSP.

Each feature is also published as a NuGet library (`JyunoSdk.Analysis`, `JyunoSdk.LanguageServer`), so other programs can add the package and use it.

## Packages

| Package | Description |
| --- | --- |
| `JyunoSdk` | The `jyuno` command as a dotnet tool (REPL, run, check, format, lsp) |
| `Jyuno.Build` | MSBuild integration: compiles `.uno` scripts in a C# project to AOT (Native C#) code during the build |
| `JyunoSdk.Analysis` | Library that analyzes Jyuno code without running it (tokens with positions, name resolution, scopes, diagnostics, formatting, library docs) |
| `JyunoSdk.LanguageServer` | Language Server Protocol 3.17 implementation (JSON-RPC over standard I/O, no external dependencies) |

The Jyuno compiler and runtime come from the [`Jyuno`](https://www.nuget.org/packages/Jyuno) NuGet package. Syntax, name and type errors are reported by the Jyuno compiler itself, so the errors you see in the editor always match the ones you get when running.

## Installation

### Executable (recommended)
Download the `jyuno` file for your operating system from [Releases](https://github.com/jyunrcaea/JyunoSdk/releases). It runs without installing .NET.

### dotnet tool
```
dotnet tool install -g JyunoSdk --prerelease
```
Requires the .NET 11 runtime.

### Build from source
Requires the .NET 11 SDK.
```
dotnet run --project src/JyunoSdk.Cli
```

## Usage

```
jyuno                          Start the interactive prompt (REPL).
jyuno <file> [options]         Run a script file.
jyuno run <file> [options]     Run a script file.
jyuno check <file...> [options]
                               Check for syntax, name and type errors without running.
jyuno format <file...> [--write] [--spaces <n> | --tabs]
                               Re-indent to match the brace structure. (--write: save to the file)
jyuno build <file> --cs [-o <file.cs>] [--namespace <name>] [--class <name>]
                               AOT (Native C#): C# source to compile into your program.
jyuno build <file> --js [-o <file.js>] [--global-name <name>]
                               Native JS: a JavaScript file for Node.js or browsers.
jyuno build <file> --aot [-o <folder>] [-r <runtime id>] [--framework <net11.0>]
                               A NativeAOT executable. (needs the .NET SDK and C/C++ tools; default folder: bin)
jyuno lsp                      Run the Jyuno language server (LSP) over standard I/O.
jyuno --version                Print the version.

Options:
  --jit                          Run in JIT mode. (Interpret by default; the results are the same)
  --mode <interpret|jit>         Execution mode
  --libraries <group,...>        Libraries to add (console, math, random, time, thread, default, all, none)
                                 Default is all (default plus thread)
  --no-import                    Do not allow import.
  --import-any                   Allow import from any path. (Default: the script's folder and its subfolders)
  --host <name,...>              (check) Functions the host program adds (their arguments are not checked)
  --max-threads <n>              Maximum threads a script may run at once (default 16)
  --call-depth <n>               Maximum function call depth (default 1000)
```

### Running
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
- By default all libraries (`Console`, `Math`, `Random`, `Time`, `Thread`) are added, and `import "path"` is allowed only from the script's folder and its subfolders.
- Compile errors are all printed before running as `file:line:col: 오류: message`, with exit code 1.
- Runtime errors are printed as `file:line: 오류: message`, and an uncaught `throw` as `잡지 않은 throw: value`, with exit code 1.
- If the top level `return`s an integer, it becomes the exit code.
- Ctrl+C stops the script with exit code 130.

### Interactive prompt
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
- `using Jyuno` is already run, and variables and functions stay for later input.
- A line with an unclosed brace, or ending with an operator, continues on the next line.
- `.help [name]` (library docs), `.mode [interpret|jit]`, `.load <file>`, `.reset`, `.history`, `.cancel` (drop the block being typed), `.exit`

### Check
```
$ jyuno check bad.uno
bad.uno:1:5: error JY2001: 'Foo'이(가) 정의되지 않았습니다.
bad.uno:2:9: error JY2001: 'y'의 값: 'string'을(를) 'int'(으)로 바꿀수 없습니다.
오류 2개, 경고 0개
```
If the program that runs the script adds its own functions, pass them as `--host Log,Game.Spawn`. Exit code 1 when there are errors.

### Build (AOT and Native JS)
```
jyuno build game.uno --js          # game.js: `node game.js`, or JyunoProgram.run({ write, readLine, host }) in a browser
jyuno build game.uno --cs          # game.g.cs: add it to your program and call Game.Run(runtime)
jyuno build game.uno --aot -o out  # out/game: a native executable that runs without .NET
```
The output, error messages and line numbers are the same as `jyuno run`. Native JS does not support threads, `decimal`
or imports whose path is computed at run time. `--aot` publishes a temporary NativeAOT project that uses the `Jyuno.Build` package,
so it needs the .NET 11 SDK and the platform's C/C++ tools (clang on Linux, Visual Studio's C++ desktop workload on Windows).
NativeAOT cannot target another operating system, so `-r` only accepts runtime ids of the current one. Use `--framework net10.0` to pick the target framework.
With `--cs` and `--aot`, imports work like C/C++ includes: the path must be constant and the import must be at the top level of a file.
They also need every constant computation to be valid: `5 / 0` or `n / 0` is a build error with file and line (since Jyuno 2.0.0-preview.8).
Code generated by `--cs` needs the same `Jyuno` version, so regenerate it when you update Jyuno.

### MSBuild integration (Jyuno.Build)
```xml
<ItemGroup>
  <PackageReference Include="Jyuno.Build" Version="2.0.0-preview.9" />
  <JyunoScript Include="Scripts/game.uno" />
</ItemGroup>
```
Each `JyunoScript` is compiled to a C# class before the C# compiler runs: call `MyApp.Game.Run(runtime)` (root namespace and file name).
Script errors are build errors with file and line. Optional metadata: `Namespace`, `ClassName`, `Public`, `Libraries` (default `default`; add the same ones to the `Runtime`),
`Import` (`folder`, `any`, `none`) and `Host` (names added with `Runtime.AddVariadicFunction`). It also works in `PublishAot` projects. Building in Visual Studio needs MSBuild 18 or later.

## Language server

`jyuno lsp` speaks the [Language Server Protocol](https://microsoft.github.io/language-server-protocol/) over standard I/O. (Trailing arguments such as `--stdio` are ignored)

### Features
- **Diagnostics**: syntax, name and type errors from the Jyuno compiler. Errors in an `import`ed file are reported on the `import` line.
- **Completion**: locals, parameters, functions, types, namespaces, enums, keywords and snippets visible at the cursor (and, inside a `class` or `struct` body, its members including inherited ones). After `Console.` it lists namespace members, after `Num.` the members of an enum, after `s.`, `this.` or `pets[0].` the members for the value's type (`Length`, `Trim`, or the fields and methods of a script type), and after `:` functions to use as function values.
- **Hover**: library function signatures and docs, user function declarations (with `constexpr` parameters), types with their parents and members, enums and the values of their members, variable kinds and types, keyword docs
- **Signature help**: arguments of library and user functions, methods and constructors (with overloads)
- **Go to definition, find references, document highlight, rename**: follows the rules for locals, parameters, `for` and `catch` variables, lambdas, namespaces and `using`. Also jumps into `import`ed files.
  - For `class`, `struct` and `interface`: type names and type parameters, fields, properties, methods and constructor parameters inside the body, and members after a dot (`p.Name`, `this.Name`, `base.Play`, inherited members).
  - Overrides and interface methods are renamed together. When the document compiles, a rename is checked with the compiler: if it would cause an error or change what a name means, it is refused with the reason.
- **Document symbols** (by namespace, type and enum), **folding** (blocks, switch cases, comments, imports), **formatting** (re-indent)
- **Semantic tokens**: `namespace`, `function`, `variable`, `parameter`, `keyword`, `type`, `string`, `number`, `comment`, `operator`, `property`, `method`, `enum`, `enumMember`, `class`, `struct`, `interface`, `typeParameter` / modifiers `declaration`, `readonly`, `defaultLibrary`
- **Quick fix**: add a `using` when an undefined name exists in another namespace

### Settings
Set via `initializationOptions` or the `jyuno` section of `workspace/didChangeConfiguration`.
```json
{
  "libraries": ["console", "math"],
  "hostFunctions": ["Log", "Game.Spawn"],
  "compilerDiagnostics": true
}
```
- `libraries`: libraries the host program adds. A string such as `"default"`, `"all"` or `"console,math"`, or an array (default `"default"`: Console, Math, Random, Time)
- `hostFunctions`: function names the program adds with `Runtime.AddFunction` (arguments are not checked)
- `compilerDiagnostics`: whether to check names and types with the Jyuno compiler (default `true`; when off, only syntax errors are reported)

Files loaded with `import "path"` are resolved relative to the document, and unsaved contents are used when the file is open in the editor.

### Using it in an editor
For a VS Code extension, start `jyuno lsp` with [vscode-languageclient](https://www.npmjs.com/package/vscode-languageclient).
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
| JY1001 | Error | Syntax error (tokenizing, parsing) |
| JY2001 | Error | Compile error (undefined name, types, argument count, ...) |
| JY2002 | Error | Error in an `import`ed file |
| JY2003 | Error | Unexpected error during analysis |

## Using it as a library
`JyunoSdk.Analysis` analyzes Jyuno code without running it.
```cs
using JyunoSdk.Analysis;

var document = JyunoDocument.Analyze(File.ReadAllText("main.uno"), new AnalyzerOptions {
    Libraries = JyunoLibraries.Default,
    HostTypes = new[] { typeof(MyApi) },     // classes the program adds with Runtime.AddLibrary
    HostFunctions = new[] { "Log" },         // functions added with Runtime.AddFunction
}, path: "main.uno");                         // base for relative import paths

foreach (var diagnostic in document.Diagnostics)
    Console.WriteLine(diagnostic);           // 1:5: error JY2001: 'Foo'이(가) 정의되지 않았습니다.

var occurrence = document.OccurrenceAt(new TextPosition(3, 10));
Console.WriteLine(occurrence?.Symbol?.Declaration);
```
Positions are 0-based UTF-16 units, as in LSP. `document.References`, `document.VisibleNames`, `document.GuessType`, `Formatter.Format` and more are also available.
Library docs (signatures, purity, summaries) are built by `LibraryCatalog` from the Jyuno library classes via reflection, so new functions in Jyuno show up right away.

## License
MIT
