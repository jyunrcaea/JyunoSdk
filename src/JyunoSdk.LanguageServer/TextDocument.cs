using JyunoSdk.Analysis;

namespace JyunoSdk.LanguageServer;

/// <summary>편집기에서 열린 문서 하나 (텍스트와 분석 결과)</summary>
public sealed class TextDocument
{
    public TextDocument(string uri , string text , int version)
    {
        Uri = uri;
        Text = text;
        Version = version;
    }
    public string Uri { get; }
    public string Text { get; private set; }
    public int Version { get; private set; }
    JyunoDocument? analysis;
    AnalyzerOptions? analyzed_with;
    int analyzed_generation = -1;

    /// <summary>분석 결과 (텍스트나 설정이 바뀌었으면 다시 분석). generation은 import한 파일이 바뀌었을 때 올림</summary>
    public JyunoDocument Analyze(AnalyzerOptions options , int generation = 0)
    {
        if (analysis is null || !ReferenceEquals(analyzed_with , options) || analyzed_generation != generation)
        {
            analysis = JyunoDocument.Analyze(Text , options , PathOf(Uri));
            analyzed_with = options;
            analyzed_generation = generation;
        }
        return analysis;
    }

    /// <summary>file:// 주소라면 그 파일의 로컬 경로</summary>
    public static string? PathOf(string uri)
        => System.Uri.TryCreate(uri , UriKind.Absolute , out var parsed) && parsed.IsFile ? parsed.LocalPath : null;

    public void Replace(string text , int version)
    {
        Text = text;
        Version = version;
        analysis = null;
    }

    /// <summary>범위를 바꿈 (LSP 위치: 줄, UTF-16 열)</summary>
    public void Apply(int start_line , int start_character , int end_line , int end_character , string text , int version)
    {
        int start = OffsetAt(Text , start_line , start_character);
        int end = OffsetAt(Text , end_line , end_character);
        if (end < start)
            (start, end) = (end, start);
        Replace(string.Concat(Text.AsSpan(0 , start) , text , Text.AsSpan(end)) , version);
    }

    /// <summary>LSP 위치를 텍스트 안의 위치로 바꿈 (줄바꿈: \n, \r\n. Jyuno와 같음)</summary>
    public static int OffsetAt(string text , int line , int character) => new SourceText(text).Offset(new TextPosition(line , character));
}
