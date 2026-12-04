using System.Collections;
using System.Text;
using Jyuno;
using Jyuno.Syntax;
using JyunoSdk.Analysis;

namespace JyunoSdk.Cli;

/// <summary>
/// 대화형 프롬프트. 입력한 조각을 Jyuno 2.0의 <see cref="ReplSession"/>으로 실행하고, 마지막 문장이 값이면 보여줍니다.
/// 중괄호나 괄호가 열려 있거나 연산자로 끝난 줄은 다음 줄을 더 받습니다.
/// </summary>
sealed class Repl
{
    readonly TextReader input;
    readonly TextWriter output;
    readonly TextWriter error;
    readonly CliOptions options;
    readonly bool interactive;
    readonly List<string> history = new();
    ExecutionMode mode;
    ReplSession session = null!;
    CancellationTokenSource? running;

    public Repl(TextReader input , TextWriter output , TextWriter error , CliOptions options , bool interactive)
    {
        this.input = input;
        this.output = output;
        this.error = error;
        this.options = options;
        this.interactive = interactive;
        mode = options.Mode;
        Reset();
    }

    const string Help = @"Jyuno 2.0 대화형 프롬프트
  한 줄씩 실행합니다. 중괄호나 괄호가 열려 있으면 닫힐 때까지 더 입력받습니다.
  앞에서 만든 변수와 함수를 뒤에서 쓸 수 있고, 마지막 문장이 값이면 그 값을 보여줍니다.
  시작할 때 'using Jyuno'를 실행해서 Console.WriteLine, Math.Sqrt처럼 쓸 수 있습니다.

명령어:
  .help [이름]       도움말, 또는 함수나 키워드의 설명 (예: .help Console.WriteLine, .help for)
  .exit              끝냅니다. (exit도 됨)
  .reset             변수와 함수를 모두 지우고 새로 시작합니다.
  .mode [interpret|jit]
                     실행 방식을 보거나 바꿉니다. (바꾸면 새로 시작)
  .load <파일>       파일을 읽어 지금 세션에서 실행합니다.
  .history           지금까지 입력한 조각을 보여줍니다.
  .cancel            여러 줄 입력 중에 쓰면 그 입력을 버립니다.
  실행 중에 Ctrl+C를 누르면 그 조각을 멈춥니다.";

    void Reset()
    {
        var runtime = options.CreateRuntime(Environment.CurrentDirectory);
        runtime.In = input;
        runtime.Out = output;
        session = runtime.CreateRepl(mode);
        session.Execute("using Jyuno");
    }

    public int Run()
    {
        if (interactive)
        {
            output.WriteLine($"Jyuno {Program.JyunoVersion} 대화형 프롬프트 (JyunoSdk {Program.SdkVersion}, {mode})");
            output.WriteLine(".help 도움말, .exit 끝내기");
        }
        ConsoleCancelEventHandler stop = (_ , e) => {
            // 실행 중이면 그 조각만 멈춤, 입력을 기다리는 중이면 기본 동작(끝내기)
            if (running is { IsCancellationRequested: false } cancel)
            {
                e.Cancel = true;
                cancel.Cancel();
            }
        };
        Console.CancelKeyPress += stop;
        try
        {
            StringBuilder buffer = new();
            while (true)
            {
                if (interactive)
                {
                    output.Write(buffer.Length is 0 ? ">>> " : "... ");
                    output.Flush();
                }
                string? line = input.ReadLine();
                if (line is null)
                {
                    if (buffer.Length > 0)
                        Submit(buffer.ToString());
                    return 0;
                }
                if (buffer.Length is 0)
                {
                    string trimmed = line.Trim();
                    if (trimmed.Length is 0)
                        continue;
                    if (trimmed is "exit" or ".exit" or ".quit")
                        return 0;
                    if (trimmed.StartsWith('.') && trimmed.Length > 1 && char.IsLetter(trimmed[1]))
                    {
                        Command(trimmed);
                        continue;
                    }
                }
                else if (line.Trim() is ".cancel")
                {
                    buffer.Clear();
                    continue;
                }
                buffer.Append(line).Append('\n');
                string code = buffer.ToString();
                if (!IsComplete(code))
                    continue;
                buffer.Clear();
                Submit(code);
            }
        }
        finally
        {
            Console.CancelKeyPress -= stop;
        }
    }

    /// <summary>조각이 끝났는지 (괄호가 모두 닫혔고, 연산자로 끝나지 않았고, 여러 줄 주석이 닫힘)</summary>
    public static bool IsComplete(string code)
    {
        List<Diagnostic> diagnostics = new();
        var tokens = Lexer.Tokenize(code , null , diagnostics);
        if (diagnostics.Any(d => d.Message.Contains("/*")))
            return false;
        int depth = 0;
        Token? last = null;
        foreach (var token in tokens)
        {
            switch (token.Kind)
            {
                case TokenKind.LParen or TokenKind.LBracket or TokenKind.LBrace:
                    depth++;
                    break;
                case TokenKind.RParen or TokenKind.RBracket or TokenKind.RBrace:
                    depth--;
                    break;
            }
            if (token.Kind is not (TokenKind.NewLine or TokenKind.End))
                last = token;
        }
        if (depth > 0)
            return false;
        // 렉서처럼 연산자나 쉼표로 끝난 줄은 다음 줄에 이어짐
        return last is null || !Continues(last.Kind);
    }

    static bool Continues(TokenKind kind) => kind is TokenKind.Comma or TokenKind.Dot or TokenKind.QuestionDot or TokenKind.ColonColon or TokenKind.Arrow
        or TokenKind.Plus or TokenKind.Minus or TokenKind.Star or TokenKind.Slash or TokenKind.Percent
        or TokenKind.Amp or TokenKind.Pipe or TokenKind.Caret or TokenKind.Tilde or TokenKind.Bang
        or TokenKind.Less or TokenKind.Greater or TokenKind.LessEqual or TokenKind.GreaterEqual
        or TokenKind.EqualEqual or TokenKind.BangEqual or TokenKind.AmpAmp or TokenKind.PipePipe
        or TokenKind.QuestionQuestion or TokenKind.LessLess or TokenKind.GreaterGreater or TokenKind.Question or TokenKind.Colon
        or TokenKind.Assign or TokenKind.PlusAssign or TokenKind.MinusAssign or TokenKind.StarAssign
        or TokenKind.SlashAssign or TokenKind.PercentAssign or TokenKind.AmpAssign or TokenKind.PipeAssign
        or TokenKind.CaretAssign or TokenKind.LessLessAssign or TokenKind.GreaterGreaterAssign or TokenKind.QuestionQuestionAssign;

    /// <summary>조각 하나를 실행하고 결과나 오류를 출력</summary>
    public void Submit(string code)
    {
        history.Add(code.TrimEnd('\n'));
        using var cancel = new CancellationTokenSource();
        running = cancel;
        try
        {
            object? result = session.Execute(code , cancel.Token);
            output.Flush();
            if (result is not null)
                output.WriteLine(Show(result , quoted: true));
        }
        catch (JyunoCompileException e)
        {
            output.Flush();
            foreach (var diagnostic in e.Errors)
            {
                string where = diagnostic.File is null ? $"{diagnostic.Line}:{diagnostic.Column}" : $"{Program.Display(diagnostic.File , "")}:{diagnostic.Line}:{diagnostic.Column}";
                error.WriteLine($"오류: {where}: {diagnostic.Message}");
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            output.Flush();
            error.WriteLine("실행을 멈췄습니다.");
        }
        catch (JyunoThrownException e)
        {
            output.Flush();
            error.WriteLine($"오류: 잡지 않은 throw: {Show(e.Value , quoted: true)}");
        }
        catch (JyunoException e)
        {
            output.Flush();
            error.WriteLine($"오류: {(e.Line > 0 ? $"{e.Line}번째 줄: " : "")}{e.Message}");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            output.Flush();
            error.WriteLine($"오류: {e.GetType().Name}: {e.Message}");
        }
        finally
        {
            running = null;
        }
    }

    void Command(string line)
    {
        int space = line.IndexOf(' ');
        string name = (space < 0 ? line : line[..space]).ToLowerInvariant();
        string argument = space < 0 ? "" : line[(space + 1)..].Trim();
        switch (name)
        {
            case ".help" or ".h" or ".?":
                output.WriteLine(argument.Length is 0 ? Help : Describe(argument));
                break;
            case ".reset":
                Reset();
                history.Clear();
                output.WriteLine("새로 시작했습니다.");
                break;
            case ".mode":
                if (argument.Length is 0)
                {
                    output.WriteLine($"실행 방식: {mode}");
                    break;
                }
                mode = argument.ToLowerInvariant() switch {
                    "jit" => ExecutionMode.Jit,
                    "interpret" or "interpreter" => ExecutionMode.Interpret,
                    _ => mode
                };
                Reset();
                history.Clear();
                output.WriteLine($"실행 방식을 {mode}(으)로 바꾸고 새로 시작했습니다.");
                break;
            case ".load":
                if (argument.Length is 0 || !File.Exists(argument.Trim('"')))
                {
                    error.WriteLine($"'{argument}' 파일이 존재하지 않습니다.");
                    break;
                }
                Submit(File.ReadAllText(argument.Trim('"')));
                break;
            case ".history":
                foreach (string code in history)
                    output.WriteLine(code);
                break;
            case ".cancel":
                break;
            default:
                error.WriteLine($"'{name}'은(는) 알 수 없는 명령어입니다. (.help)");
                break;
        }
    }

    // 함수, 네임스페이스, 키워드의 설명 (마크다운을 글자로)
    string Describe(string name)
    {
        if (Keywords.Info.TryGetValue(name , out var keyword))
            return Plain(keyword.ToMarkdown());
        var catalog = LibraryCatalog.Create(options.Libraries , hostFunctions: options.Hosts);
        foreach (string prefix in new[] { "" , "Jyuno." })
        {
            string full = prefix + name;
            int dot = full.LastIndexOf('.');
            var ns = dot < 0 ? catalog.Root : catalog.FindNamespace(full[..dot]);
            string member = full[(dot + 1)..];
            if (ns?.Members.TryGetValue(member , out var found) == true)
                return Plain(found.ToMarkdown());
            if (ns?.Namespaces.TryGetValue(member , out var inner) == true)
                return $"네임스페이스 {inner.FullName}: " + string.Join(", " , inner.Namespaces.Keys.Concat(inner.Members.Keys).OrderBy(n => n , StringComparer.Ordinal));
        }
        return $"'{name}'에 대한 설명이 없습니다.";
    }

    static string Plain(string markdown) => markdown.Replace("```jyuno\n" , "").Replace("\n```" , "").Replace("**" , "").Replace("*" , "").Replace("`" , "");

    /// <summary>결과를 보여주는 모양 (문자열은 따옴표, 리스트와 배열은 [..])</summary>
    public static string Show(object? value , bool quoted = false)
    {
        switch (value)
        {
            case string s when quoted:
                return "\"" + s.Replace("\\" , "\\\\").Replace("\"" , "\\\"").Replace("\n" , "\\n").Replace("\r" , "\\r").Replace("\t" , "\\t") + "\"";
            case char c when quoted:
                return c switch { '\'' => "'\\''" , '\\' => "'\\\\'" , '\n' => "'\\n'" , '\t' => "'\\t'" , _ => $"'{c}'" };
            case IList list:
            {
                var sb = new StringBuilder("[");
                for (int i = 0 ; i < list.Count ; i++)
                {
                    if (i > 0)
                        sb.Append(", ");
                    sb.Append(Show(list[i] , quoted: true));
                }
                return sb.Append(']').ToString();
            }
            case Jyuno.Execution.JyunoThread thread:
                return $"Thread ({Jyuno.Execution.Values.Show(thread.State)})";
            default:
                return Jyuno.Execution.Values.Show(value);
        }
    }
}
