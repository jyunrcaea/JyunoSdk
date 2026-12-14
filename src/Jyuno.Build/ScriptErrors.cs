using System.Collections;
using System.Reflection;
using Jyuno.Syntax;

namespace Jyuno.Build;

/// <summary>스크립트를 만들 때 난 오류 하나 (위치를 모르면 Line과 Column이 0)</summary>
sealed class ScriptError
{
    public ScriptError(string? file , int line , int column , string message , bool compile)
    {
        File = file;
        Line = line;
        Column = column;
        Message = message;
        Compile = compile;
    }
    public string? File { get; }
    public int Line { get; }
    public int Column { get; }
    public string Message { get; }
    /// <summary>문법, 이름, 타입 오류 (false면 만들 수 없는 코드)</summary>
    public bool Compile { get; }
}

/// <summary>
/// C#이나 JavaScript를 만들 때 난 <see cref="JyunoException"/>을 파일과 줄이 있는 오류로 바꿈.
/// jyuno build(JyunoSdk.Cli)와 MSBuild 태스크(Jyuno.Build)가 이 파일을 함께 씀.
/// </summary>
static class ScriptErrors
{
    public static IReadOnlyList<ScriptError> From(JyunoException e , string script)
    {
        if (e is JyunoCompileException compile)
            return compile.Errors.Select(d => new ScriptError(d.File ?? script , d.Line , d.Column , d.Message , true)).ToList();
        if (e.Line > 0)
            return new[] { new ScriptError(e.File ?? script , e.Line , 0 , e.Message , false) };
        // Jyuno는 만들 수 없는 import의 위치를 알려주지 않으므로 문법 트리에서 찾음
        var found = FindImport(e.Message , script);
        return new[] { new ScriptError(found?.File ?? e.File ?? script , found?.Pos.Line ?? 0 , found?.Pos.Column ?? 0 , e.Message , false) };
    }

    static (string File, SourcePos Pos)? FindImport(string message , string script)
    {
        bool dynamic = message.Contains("경로를 실행 중에 정하는 import");
        bool nested = message.Contains("함수나 블록 안의 import");
        if (!dynamic && !nested)
            return null;
        var imports = new List<(string File, ImportStmt Statement, bool Nested)>();
        var constants = new HashSet<string>(StringComparer.Ordinal);
        Read(Path.GetFullPath(script) , imports , constants , new HashSet<string>(StringComparer.Ordinal));
        var candidates = dynamic
            // 호출은 라이브러리의 순수 함수라서 상수일 수도 있으므로 나중에
            ? imports.Where(i => !IsConstant(i.Statement.Path , constants)).OrderBy(i => HasCall(i.Statement.Path))
            : imports.Where(i => i.Nested);
        foreach (var (file, statement, _) in candidates)
            return (file, statement.Pos);
        return null;
    }

    /// <summary>파일의 import와 상수 이름 (경로가 문자열인 import는 따라감)</summary>
    static void Read(string file , List<(string, ImportStmt, bool)> imports , HashSet<string> constants , HashSet<string> visited)
    {
        if (!visited.Add(file))
            return;
        CompilationUnit unit;
        try
        {
            unit = Parser.Parse(File.ReadAllText(file) , file , new List<Diagnostic>());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JyunoException)
        {
            return;
        }
        void walk(Node node , bool nested)
        {
            switch (node)
            {
                case ImportStmt import:
                    imports.Add((file, import, nested));
                    if (import.Path is LiteralExpr { Kind: LiteralKind.String } path && Resolve(file , path.Text) is string next)
                        Read(next , imports , constants , visited);
                    break;
                case VarDeclStmt { Const: true } constant:
                    constants.Add(constant.Name);
                    break;
                case FuncDecl { Constexpr: true } function:
                    constants.Add(function.Name);
                    break;
            }
            foreach (var child in Children(node))
                walk(child , nested || node is BlockStmt);
        }
        foreach (var statement in unit.Statements)
            walk(statement , false);
    }

    static string? Resolve(string importer , string written)
    {
        try
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(importer) ?? "" , written));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    static bool IsConstant(Node node , HashSet<string> constants) => node switch {
        NameExpr name => constants.Contains(name.Name),
        MemberExpr member => constants.Contains(member.Name) || IsConstant(member.Target , constants),
        LambdaExpr => false,
        _ => Children(node).All(child => IsConstant(child , constants))
    };

    static bool HasCall(Node node) => node is CallExpr || Children(node).Any(HasCall);

    /// <summary>문법 트리의 자식 (노드 종류가 늘어도 되도록 프로퍼티를 읽음)</summary>
    static IEnumerable<Node> Children(Node node)
    {
        foreach (var property in node.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0)
                continue;
            if (typeof(Node).IsAssignableFrom(property.PropertyType))
            {
                if (property.GetValue(node) is Node child)
                    yield return child;
            }
            else if (property.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(property.PropertyType) && property.GetValue(node) is IEnumerable items)
            {
                foreach (object? item in items)
                    if (item is Node child)
                        yield return child;
            }
        }
    }
}
