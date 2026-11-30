namespace JyunoSdk.Tests;

static class Script
{
    //테스트 코드 안의 여러 줄 문자열 → 줄 배열 (첫 빈 줄 제거)
    public static string[] Lines(string text) => JyunoSdk.Analysis.Lexer.SplitLines(text.TrimStart('\r' , '\n'));
    //기본 명령어 묶음(콘솔, 수학, 시간)이 있는 런타임 (Jyuno 1.9.0부터 new Runtime()에는 필수 명령어만 있음)
    public static Jyuno.Runtime NewRuntime(JyunoSdk.Analysis.CommandGroups groups = JyunoSdk.Analysis.CommandGroups.Default) => JyunoSdk.Analysis.CommandGroupsExtensions.CreateRuntime(groups);
}
