using Jyuno;
using Jyuno.Syntax;

namespace JyunoSdk.Analysis;

/// <summary>문서 안의 토큰 하나 (Jyuno 렉서의 토큰과 원문 범위)</summary>
public sealed class SyntaxToken
{
    internal SyntaxToken(Token token , int index , int start , int end , SourceText text)
    {
        Token = token;
        Index = index;
        Start = start;
        End = end;
        Range = text.Range(start , end);
        Text = text.Text[start..end];
    }
    /// <summary>Jyuno 렉서의 토큰</summary>
    public Token Token { get; }
    public TokenKind Kind => Token.Kind;
    /// <summary><see cref="SyntaxTokens.All"/> 안의 순서</summary>
    public int Index { get; }
    public int Start { get; }
    public int End { get; }
    public TextRange Range { get; }
    /// <summary>원문 그대로 (문자열은 따옴표와 이스케이프 포함)</summary>
    public string Text { get; }
    public bool IsKeyword(string word) => Token.IsKeyword(word);
    public bool IsTypeKeyword => Kind is TokenKind.Keyword && Keywords.IsTypeName(Token.Text);
    public override string ToString() => $"{Kind} '{Text}' {Range}";
}

/// <summary>주석 (<c>//</c> 또는 <c>/* */</c>)</summary>
public sealed record Comment(int Start , int End , TextRange Range , bool Block);

/// <summary>문서의 토큰과 주석</summary>
public sealed class SyntaxTokens
{
    readonly Dictionary<(int, int) , SyntaxToken> by_position = new();

    SyntaxTokens(List<SyntaxToken> tokens , List<Comment> comments)
    {
        All = tokens;
        Comments = comments;
        foreach (var token in tokens)
            by_position[(token.Token.Pos.Line, token.Token.Pos.Column)] = token;
    }

    /// <summary>원문에 있는 토큰 (렉서가 만든 줄 끝과 파일 끝 토큰은 뺌, <c>;</c>는 포함)</summary>
    public IReadOnlyList<SyntaxToken> All { get; }
    public IReadOnlyList<Comment> Comments { get; }

    /// <summary>Jyuno 위치에서 시작하는 토큰</summary>
    public SyntaxToken? At(SourcePos position) => by_position.GetValueOrDefault((position.Line, position.Column));

    /// <summary>위치에서 시작하는 토큰</summary>
    public SyntaxToken? At(TextPosition position) => by_position.GetValueOrDefault((position.Line + 1, position.Character + 1));

    public SyntaxToken? Next(SyntaxToken token) => token.Index + 1 < All.Count ? All[token.Index + 1] : null;
    public SyntaxToken? Previous(SyntaxToken token) => token.Index > 0 ? All[token.Index - 1] : null;

    /// <summary>위치를 덮는 토큰 (토큰의 끝에 있어도 그 토큰)</summary>
    public SyntaxToken? Touching(TextPosition position , bool preferIdentifier = true)
    {
        SyntaxToken? found = null;
        foreach (var token in All)
        {
            if (token.Range.Start > position)
                break;
            if (token.Range.Touches(position))
            {
                // 'a.b'에서 b 앞(점의 끝)이면 b, 이름 끝이면 그 이름
                if (found is null || preferIdentifier && token.Kind is TokenKind.Identifier or TokenKind.Keyword)
                    found = token;
            }
        }
        return found;
    }

    /// <summary>위치보다 앞에서 끝나는 마지막 토큰</summary>
    public SyntaxToken? Before(TextPosition position)
    {
        SyntaxToken? found = null;
        foreach (var token in All)
        {
            if (token.Range.End > position)
                break;
            found = token;
        }
        return found;
    }

    /// <summary>위치가 주석이나 문자열 안인지</summary>
    public bool InCommentOrString(TextPosition position)
    {
        foreach (var comment in Comments)
            if (comment.Range.Start < position && (position < comment.Range.End || !comment.Block && position.Line == comment.Range.End.Line))
                return true;
        foreach (var token in All)
        {
            if (token.Kind is not (TokenKind.String or TokenKind.Char) || token.Range.Start >= position)
                continue;
            char quote = token.Kind is TokenKind.String ? '"' : '\'';
            bool closed = token.Text.Length >= 2 && token.Text[^1] == quote;
            if (position < token.Range.End || !closed && position.Line == token.Range.End.Line)
                return true;
        }
        return false;
    }

    /// <summary>Jyuno 렉서로 나누고 원문 범위를 계산 (렉서 오류는 diagnostics에 더함)</summary>
    public static SyntaxTokens Scan(SourceText text , List<Diagnostic>? diagnostics = null)
    {
        var raw = Lexer.Tokenize(text.Text , null , diagnostics ?? new());
        List<SyntaxToken> tokens = new();
        foreach (var token in raw)
        {
            if (token.Kind is TokenKind.End || token.Kind is TokenKind.NewLine && token.Text != ";")
                continue;
            int start = text.Offset(token.Pos);
            int end = Math.Min(text.Length , start + Length(text.Text , start , token));
            tokens.Add(new SyntaxToken(token , tokens.Count , start , end , text));
        }
        return new SyntaxTokens(tokens , FindComments(text , tokens));
    }

    /// <summary>토큰의 원문 길이 (문자열은 이스케이프를 푼 값이라서 원문을 다시 읽음)</summary>
    static int Length(string s , int start , Token token)
    {
        switch (token.Kind)
        {
            case TokenKind.String:
            case TokenKind.Char:
            {
                char quote = token.Kind is TokenKind.String ? '"' : '\'';
                int i = start + 1;
                while (i < s.Length && s[i] != '\n')
                {
                    if (s[i] == '\\')
                    {
                        i = Math.Min(i + 2 , s.Length);
                        continue;
                    }
                    if (s[i] == quote)
                        return i + 1 - start;
                    i++;
                }
                // 닫히지 않은 문자열은 줄 끝(\r 앞)까지
                if (i > start + 1 && s[i - 1] == '\r')
                    i--;
                return i - start;
            }
            case TokenKind.Integer:
            case TokenKind.Real:
            {
                int i = start;
                if (i + 1 < s.Length && s[i] == '0' && s[i + 1] is 'x' or 'X' or 'b' or 'B')
                    i += 2;
                while (i < s.Length)
                {
                    char c = s[i];
                    if (char.IsLetterOrDigit(c) || c == '_')
                    {
                        // 지수의 부호 (1e+5)
                        if (c is 'e' or 'E' && i + 1 < s.Length && s[i + 1] is '+' or '-' && i + 2 < s.Length && char.IsDigit(s[i + 2]) && !(s[start] == '0' && start + 1 < s.Length && s[start + 1] is 'x' or 'X'))
                        {
                            i += 2;
                            continue;
                        }
                        i++;
                    }
                    else if (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1]))
                        i++;
                    else
                        break;
                }
                return i - start;
            }
            case TokenKind.NewLine:
                return 1;
            default:
                return token.Text.Length;
        }
    }

    // 토큰 사이의 빈칸에서 주석을 찾음 (렉서는 주석 안에 토큰을 만들지 않음)
    static List<Comment> FindComments(SourceText text , List<SyntaxToken> tokens)
    {
        List<Comment> comments = new();
        string s = text.Text;
        int gap = 0;
        for (int t = 0 ; t <= tokens.Count ; t++)
        {
            int limit = t < tokens.Count ? tokens[t].Start : s.Length;
            int position = gap;
            while (position < limit - 1)
            {
                if (s[position] == '/' && s[position + 1] == '/')
                {
                    int end = s.IndexOf('\n' , position);
                    if (end < 0)
                        end = s.Length;
                    if (end > position && s[end - 1] == '\r')
                        end--;
                    comments.Add(new Comment(position , end , text.Range(position , end) , false));
                    position = end;
                }
                else if (s[position] == '/' && s[position + 1] == '*')
                {
                    int end = s.IndexOf("*/" , position + 2 , StringComparison.Ordinal);
                    end = end < 0 ? s.Length : end + 2;
                    comments.Add(new Comment(position , end , text.Range(position , end) , true));
                    position = end;
                }
                else
                    position++;
            }
            if (t < tokens.Count)
                gap = Math.Max(gap , tokens[t].End);
        }
        return comments;
    }
}
