using System.Text;

namespace JyunoSdk.Analysis;

/// <summary>이름 바꾸기의 결과: 바꿀 곳들 또는 바꿀 수 없는 까닭</summary>
public sealed record RenameResult(IReadOnlyList<TextRange> Ranges , string? Error)
{
    public bool Ok => Error is null;
}

/// <summary>
/// 이름 바꾸기. 바꿀 곳은 이름 찾기로 모으고, 컴파일되던 문서면 바꾼 뒤에도 컴파일되고 같은 것을 가리키는지 확인합니다.
/// 값의 타입을 몰라서 남겨 둔 멤버(<see cref="Occurrence.SymbolCandidates"/>)는 컴파일러가 없는 멤버라고 하면 함께 바꿉니다.
/// </summary>
static class Renamer
{
    public static RenameResult Rename(JyunoDocument document , Occurrence occurrence , string name)
    {
        if (document.RenameTarget(occurrence , out string? error) is not ScriptSymbol symbol)
            return new RenameResult(Array.Empty<TextRange>() , error);
        SortedDictionary<TextPosition , TextRange> edits = new();
        foreach (var o in document.ReferencesTo(occurrence))
            edits.TryAdd(o.Range.Start , o.Range);
        if (document.Compiles && document.Options.CompilerDiagnostics && name != symbol.Name)
        {
            JyunoDocument renamed;
            while (true)
            {
                renamed = JyunoDocument.Analyze(Apply(document.Text , edits.Values , name) , document.Options , document.Path);
                if (renamed.Compiles)
                    break;
                bool found = false;
                foreach (var o in document.Occurrences)
                {
                    if (!o.IsValueMember || o.Name != symbol.Name || edits.ContainsKey(o.Range.Start))
                        continue;
                    var now = Moved(o.Range , edits.Values , name.Length);
                    if (renamed.Diagnostics.Any(d => d.Range.Start.Line == now.Start.Line && d.Range.End == now.End))
                        found |= edits.TryAdd(o.Range.Start , o.Range);
                }
                if (!found)
                    return new RenameResult(Array.Empty<TextRange>() , $"'{name}'(으)로 바꾸면 {renamed.Diagnostics[0].Range.Start.Line + 1}번째 줄에 오류가 생깁니다: {renamed.Diagnostics[0].Message}");
            }
            if (Conflict(document , renamed , edits , name) is int line)
                return new RenameResult(Array.Empty<TextRange>() , $"'{name}'(으)로 바꾸면 {line + 1}번째 줄의 이름이 다른 것을 가리킵니다.");
        }
        return new RenameResult(edits.Values.ToList() , null);
    }

    // 바꾼 뒤에 이름이 다른 것을 가리키게 된 줄 (지역 변수를 전역 변수의 이름으로 바꾼 것 등)
    static int? Conflict(JyunoDocument document , JyunoDocument renamed , SortedDictionary<TextPosition , TextRange> edits , string name)
    {
        var moved = edits.Values.Select(e => Moved(e , edits.Values , name.Length)).Select(r => r.Start).ToHashSet();
        if (document.Occurrences.FirstOrDefault(o => o.IsDeclaration && edits.ContainsKey(o.Range.Start)) is not Occurrence original)
            return null;
        // 선언이던 곳이 이제 다른 것에 대입하면 (필드의 이름이 된 지역 변수)
        var place = Moved(original.Range , edits.Values , name.Length).Start;
        if (renamed.Occurrences.FirstOrDefault(o => o.IsDeclaration && o.Range.Start == place) is not Occurrence declaration)
            return place.Line;
        var expected = renamed.ReferencesTo(declaration).ToHashSet();
        // 점 뒤의 멤버는 값의 타입을 짐작한 것이라 컴파일러의 판단을 따름
        bool dotted(Occurrence o) => renamed.Tokens.At(o.Range.Start) is SyntaxToken token && renamed.Tokens.Previous(token)?.Kind is Jyuno.Syntax.TokenKind.Dot or Jyuno.Syntax.TokenKind.QuestionDot;
        foreach (var o in renamed.Occurrences)
            if (o.Name == name && moved.Contains(o.Range.Start) != expected.Contains(o) && !dotted(o))
                return o.Range.Start.Line;
        return null;
    }

    static string Apply(SourceText text , IEnumerable<TextRange> edits , string name)
    {
        StringBuilder builder = new();
        int position = 0;
        foreach (var edit in edits)
        {
            builder.Append(text.Text , position , text.Offset(edit.Start) - position).Append(name);
            position = text.Offset(edit.End);
        }
        return builder.Append(text.Text , position , text.Length - position).ToString();
    }

    // 바꾼 뒤의 위치 (이름은 줄을 넘지 않으므로 같은 줄의 앞에 있는 것만 봄)
    static TextRange Moved(TextRange range , IEnumerable<TextRange> edits , int length)
    {
        int start = range.Start.Character, end = range.End.Character;
        foreach (var edit in edits)
        {
            if (edit.Start.Line != range.Start.Line || edit.Start > range.Start)
                continue;
            int delta = length - (edit.End.Character - edit.Start.Character);
            end += delta;
            if (edit.Start < range.Start)
                start += delta;
        }
        return new TextRange(new(range.Start.Line , start) , new(range.End.Line , end));
    }
}
