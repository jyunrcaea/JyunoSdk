using Jyuno.Syntax;

namespace JyunoSdk.Analysis;

/// <summary>들여쓰기 설정</summary>
/// <param name="IndentSize">한 단계의 공백 수</param>
/// <param name="UseTabs">공백 대신 탭</param>
public sealed record FormatOptions(int IndentSize = 4 , bool UseTabs = false)
{
    public static FormatOptions Default { get; } = new();
    public string Indent(int level) => level <= 0 ? "" : UseTabs ? new string('\t' , level) : new string(' ' , level * Math.Max(1 , IndentSize));
}

/// <summary>
/// 중괄호와 괄호 구조에 맞춰 들여쓰기를 정리하고 줄 끝 공백을 지웁니다. 줄 안의 내용은 바꾸지 않습니다.
/// 괄호 안이나 연산자로 끝난 줄의 다음 줄(이어진 줄)은 한 단계 더 들여씁니다.
/// </summary>
public static class Formatter
{
    public static string Format(string text , FormatOptions? options = null)
    {
        options ??= FormatOptions.Default;
        var source = new SourceText(text);
        var tokens = SyntaxTokens.Scan(source);
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";

        // 줄마다 그 줄에서 시작하는 토큰
        var by_line = new List<SyntaxToken>[source.LineCount];
        foreach (var token in tokens.All)
            (by_line[token.Range.Start.Line] ??= new()).Add(token);
        // 여러 줄 주석의 안쪽 줄 (그대로 둠)
        var inside_comment = new bool[source.LineCount];
        foreach (var comment in tokens.Comments.Where(c => c.Block && c.Range.IsMultiLine))
            for (int line = comment.Range.Start.Line + 1 ; line <= comment.Range.End.Line && line < source.LineCount ; line++)
                inside_comment[line] = true;

        Stack<(TokenKind Kind, int Level)> open = new();
        bool continued = false;
        var lines = new List<string>(source.LineCount);
        for (int line = 0 ; line < source.LineCount ; line++)
        {
            string content = source.Line(line);
            var line_tokens = by_line[line];
            if (inside_comment[line])
            {
                lines.Add(content.TrimEnd());
                if (line_tokens is not null)
                    Track(line_tokens , open , 0 , ref continued);
                continue;
            }
            string trimmed = content.Trim();
            if (trimmed.Length is 0)
            {
                lines.Add("");
                continue;
            }
            int level = open.Count > 0 ? open.Peek().Level + 1 : 0;
            var first = line_tokens?[0];
            bool starts_with_token = first is not null && content.TrimStart().StartsWith(first.Text , StringComparison.Ordinal);
            if (starts_with_token && first!.Kind is TokenKind.RBrace or TokenKind.RParen or TokenKind.RBracket && open.Count > 0)
                level = open.Peek().Level;
            else if (continued && starts_with_token)
                level++;
            lines.Add(options.Indent(level) + trimmed);
            if (line_tokens is not null)
                Track(line_tokens , open , level , ref continued);
        }
        return string.Join(newline , lines);
    }

    static void Track(List<SyntaxToken> line_tokens , Stack<(TokenKind Kind, int Level)> open , int level , ref bool continued)
    {
        int lowest = open.Count;
        foreach (var token in line_tokens)
        {
            switch (token.Kind)
            {
                case TokenKind.LBrace or TokenKind.LParen or TokenKind.LBracket:
                    // switch의 케이스를 여는 대괄호 안에서는 중괄호처럼 줄바꿈이 케이스를 나눔
                    open.Push((token.Token.SwitchCases ? TokenKind.LBrace : token.Kind, level));
                    break;
                case TokenKind.RBrace or TokenKind.RParen or TokenKind.RBracket:
                    if (open.Count > 0)
                        open.Pop();
                    lowest = Math.Min(lowest , open.Count);
                    break;
            }
        }
        // 이 줄에서 연 괄호가 아직 열려 있으면 (예: "{ p =>") 들여쓰기는 괄호가 맡음
        if (open.Count > lowest)
        {
            continued = false;
            return;
        }
        // 괄호 밖에서 연산자나 쉼표로 끝난 줄은 다음 줄에 이어짐 (렉서와 같은 규칙)
        var last = line_tokens[^1];
        bool in_parens = open.Count > 0 && open.Peek().Kind is not TokenKind.LBrace;
        continued = !in_parens && Continues(last.Kind);
    }

    static bool Continues(TokenKind kind) => kind switch {
        TokenKind.Comma or TokenKind.Dot or TokenKind.QuestionDot or TokenKind.ColonColon or TokenKind.Arrow
        or TokenKind.Plus or TokenKind.Minus or TokenKind.Star or TokenKind.Slash or TokenKind.Percent
        or TokenKind.Amp or TokenKind.Pipe or TokenKind.Caret or TokenKind.Tilde or TokenKind.Bang
        or TokenKind.Less or TokenKind.Greater or TokenKind.LessEqual or TokenKind.GreaterEqual
        or TokenKind.EqualEqual or TokenKind.BangEqual or TokenKind.AmpAmp or TokenKind.PipePipe
        or TokenKind.QuestionQuestion or TokenKind.LessLess or TokenKind.GreaterGreater or TokenKind.Question or TokenKind.Colon
        or TokenKind.Assign or TokenKind.PlusAssign or TokenKind.MinusAssign or TokenKind.StarAssign
        or TokenKind.SlashAssign or TokenKind.PercentAssign or TokenKind.AmpAssign or TokenKind.PipeAssign
        or TokenKind.CaretAssign or TokenKind.LessLessAssign or TokenKind.GreaterGreaterAssign
        or TokenKind.QuestionQuestionAssign => true,
        _ => false
    };
}
