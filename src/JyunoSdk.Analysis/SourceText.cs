using Jyuno.Syntax;

namespace JyunoSdk.Analysis;

/// <summary>문서 안의 위치 (줄과 칸은 0부터, 칸은 UTF-16 단위). LSP의 Position과 같습니다.</summary>
public readonly record struct TextPosition(int Line , int Character) : IComparable<TextPosition>
{
    public int CompareTo(TextPosition other) => Line != other.Line ? Line.CompareTo(other.Line) : Character.CompareTo(other.Character);
    public static bool operator <(TextPosition a , TextPosition b) => a.CompareTo(b) < 0;
    public static bool operator >(TextPosition a , TextPosition b) => a.CompareTo(b) > 0;
    public static bool operator <=(TextPosition a , TextPosition b) => a.CompareTo(b) <= 0;
    public static bool operator >=(TextPosition a , TextPosition b) => a.CompareTo(b) >= 0;
    public override string ToString() => $"{Line + 1}:{Character + 1}";
}

/// <summary>문서 안의 범위 (끝은 포함하지 않음)</summary>
public readonly record struct TextRange(TextPosition Start , TextPosition End)
{
    /// <summary>위치가 범위 안이거나 범위의 바로 끝에 있음 (커서가 이름 끝에 있어도 그 이름)</summary>
    public bool Touches(TextPosition position) => Start <= position && position <= End;
    public bool Contains(TextPosition position) => Start <= position && position < End;
    public bool IsMultiLine => End.Line > Start.Line;
    public override string ToString() => $"{Start}-{End}";
}

/// <summary>문서의 텍스트와 줄 위치. 줄바꿈은 Jyuno처럼 <c>\n</c>(과 <c>\r\n</c>)입니다.</summary>
public sealed class SourceText
{
    readonly int[] line_starts;

    public SourceText(string text)
    {
        Text = text ?? "";
        List<int> starts = new() { 0 };
        for (int i = 0 ; i < Text.Length ; i++)
            if (Text[i] == '\n')
                starts.Add(i + 1);
        line_starts = starts.ToArray();
    }

    public string Text { get; }
    public int LineCount => line_starts.Length;
    public int Length => Text.Length;

    /// <summary>줄의 시작 위치</summary>
    public int LineStart(int line) => line_starts[Math.Clamp(line , 0 , line_starts.Length - 1)];

    /// <summary>줄의 끝 위치 (줄바꿈 문자 앞)</summary>
    public int LineEnd(int line)
    {
        line = Math.Clamp(line , 0 , line_starts.Length - 1);
        int start = line_starts[line];
        int end = line + 1 < line_starts.Length ? line_starts[line + 1] - 1 : Text.Length;
        if (end > start && Text[end - 1] == '\r')
            end--;
        return end;
    }

    /// <summary>줄의 내용 (줄바꿈 문자 제외)</summary>
    public string Line(int line) => Text[LineStart(line)..LineEnd(line)];

    public int Offset(TextPosition position)
    {
        if (position.Line < 0)
            return 0;
        if (position.Line >= line_starts.Length)
            return Text.Length;
        return Math.Min(LineStart(position.Line) + Math.Max(0 , position.Character) , LineEnd(position.Line));
    }

    /// <summary>Jyuno의 위치(줄과 칸이 1부터)를 문서 안의 위치로</summary>
    public int Offset(SourcePos position)
    {
        if (position.Line <= 0)
            return 0;
        if (position.Line > line_starts.Length)
            return Text.Length;
        int start = line_starts[position.Line - 1];
        int next = position.Line < line_starts.Length ? line_starts[position.Line] : Text.Length;
        return Math.Clamp(start + Math.Max(0 , position.Column - 1) , start , next);
    }

    public TextPosition Position(int offset)
    {
        offset = Math.Clamp(offset , 0 , Text.Length);
        int line = Array.BinarySearch(line_starts , offset);
        if (line < 0)
            line = ~line - 1;
        return new TextPosition(line , offset - line_starts[line]);
    }

    public static TextPosition Position(SourcePos position) => new(Math.Max(0 , position.Line - 1) , Math.Max(0 , position.Column - 1));

    public TextRange Range(int start , int end) => new(Position(start) , Position(end));

    public string Slice(TextRange range) => Text[Offset(range.Start)..Offset(range.End)];
}
