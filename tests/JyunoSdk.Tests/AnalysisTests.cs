using JyunoSdk.Analysis;

namespace JyunoSdk.Tests;

public class TokenTests
{
    [Fact]
    public void TokenRangesCoverSourceText()
    {
        string code = "s = \"a\\\"b\" + 'c' // 주석\nn = 0x1F + 1_000L + 1.5e+3f\n/* 여러\n줄 */ x.y";
        var text = new SourceText(code);
        var tokens = SyntaxTokens.Scan(text);
        Assert.Equal(new[] { "s" , "=" , "\"a\\\"b\"" , "+" , "'c'" , "n" , "=" , "0x1F" , "+" , "1_000L" , "+" , "1.5e+3f" , "x" , "." , "y" } , tokens.All.Select(t => t.Text));
        Assert.Equal(2 , tokens.Comments.Count);
        Assert.False(tokens.Comments[0].Block);
        Assert.True(tokens.Comments[1].Block);
        Assert.Equal(new TextPosition(2 , 0) , tokens.Comments[1].Range.Start);
        Assert.Equal(new TextPosition(3 , 4) , tokens.Comments[1].Range.End);
        Assert.True(tokens.InCommentOrString(new TextPosition(0 , 6)));
        Assert.True(tokens.InCommentOrString(new TextPosition(0 , 20)));
        Assert.False(tokens.InCommentOrString(new TextPosition(1 , 2)));
    }

    [Fact]
    public void PositionsUseUtf16Columns()
    {
        var text = new SourceText("가나 = 1\r\n다 = 2");
        var tokens = SyntaxTokens.Scan(text);
        var second = tokens.All.First(t => t.Text == "다");
        Assert.Equal(new TextPosition(1 , 0) , second.Range.Start);
        Assert.Equal("다 = 2" , text.Line(1));
        Assert.Equal("가나 = 1" , text.Line(0));
    }
}

public class DiagnosticTests
{
    [Fact]
    public void ValidCodeHasNoDiagnostics()
    {
        var document = JyunoDocument.Analyze("""
            using Jyuno
            auto Add2 { x, y =>
                return x + y
            }
            Console.WriteLine (Add2 1 2)
            """);
        Assert.Empty(document.Diagnostics);
        Assert.True(document.Compiles);
    }

    [Fact]
    public void CompilerReportsNamesAndTypes()
    {
        var document = JyunoDocument.Analyze("using Jyuno\ny = Foo 3\ns = \"abc\"\nn = s.Lengthh\nint a = \"s\"\n");
        Assert.Collection(document.Diagnostics ,
            d => {
                Assert.Equal("JY2001" , d.Code);
                Assert.Contains("'Foo'" , d.Message);
                Assert.Equal(new TextRange(new(1 , 4) , new(1 , 7)) , d.Range);
            } ,
            d => {
                Assert.Contains("Lengthh" , d.Message);
                // 점부터 멤버 이름까지
                Assert.Equal(new TextRange(new(3 , 5) , new(3 , 13)) , d.Range);
            } ,
            d => Assert.Contains("'int'" , d.Message));
    }

    [Fact]
    public void SyntaxErrorsComeFirst()
    {
        var document = JyunoDocument.Analyze("if x {\n  y = 2\n");
        Assert.All(document.Diagnostics , d => Assert.Equal("JY1001" , d.Code));
        Assert.NotEmpty(document.Diagnostics);
    }

    [Fact]
    public void StandardApisOfPreview4AreKnown()
    {
        var document = JyunoDocument.Analyze("""
            using Jyuno
            StringBuilder sb
            sb.Append (String.Format "{0:F2}" 1.5)
            DateTime d = DateTime.New 2024 1 2
            ages = ["a": 1]
            ages["b"] = 2
            big = 10n * (bigint)ages.Count
            j = Json.Parse "[1, 2]"
            List<int> xs = Json.Deserialize "[3]"
            rng = Random.New 42
            xs.Shuffle rng
            Console.WriteLine (Hash.Sha256 (Base64.Encode sb.ToString))
            """ , new AnalyzerOptions { Libraries = JyunoLibraries.All });
        Assert.Empty(document.Diagnostics);
        var catalog = LibraryCatalog.Create(JyunoLibraries.None);
        Assert.Contains("StringBuilder" , catalog.ScriptTypeNames);
        Assert.Contains("DateTime" , catalog.ScriptTypeNames);
        var deserialize = catalog.FindNamespace("Jyuno.Json")!.Members["Deserialize"];
        Assert.All(deserialize.Overloads , o => Assert.Single(o.Parameters));    // 타입 모양(TypeShape)은 보이지 않음
        Assert.Equal("Random" , catalog.FindNamespace("Jyuno.Random")!.Members["New"].Overloads[0].ReturnType);
        Assert.Contains("bigint" , Keywords.Info.Keys);
        Assert.Contains("class" , Keywords.Info.Keys);
    }

    [Fact]
    public void LibrariesFollowOptions()
    {
        const string code = "using Jyuno\nConsole.WriteLine 1\nt = Thread { }\n";
        Assert.Contains(JyunoDocument.Analyze(code).Diagnostics , d => d.Message.Contains("'Thread'"));
        Assert.Empty(JyunoDocument.Analyze(code , new AnalyzerOptions { Libraries = JyunoLibraries.All }).Diagnostics);
        Assert.Equal(2 , JyunoDocument.Analyze(code , new AnalyzerOptions { Libraries = JyunoLibraries.None }).Diagnostics.Count);
    }

    [Fact]
    public void HostFunctionsAreKnown()
    {
        const string code = "Game.Spawn \"slime\" 3\n";
        Assert.NotEmpty(JyunoDocument.Analyze(code).Diagnostics);
        Assert.Empty(JyunoDocument.Analyze(code , new AnalyzerOptions { HostFunctions = new[] { "Game.Spawn" } }).Diagnostics);
    }

    [Fact]
    public void ImportedFileErrorsPointAtImport()
    {
        string dir = Directory.CreateTempSubdirectory("jyuno-sdk-").FullName;
        File.WriteAllText(Path.Combine(dir , "lib.uno") , "auto Twice { x => return x * 2 }\nbad = Nope 1\n");
        string main = Path.Combine(dir , "main.uno");
        var document = JyunoDocument.Analyze("using Jyuno\nimport \"lib.uno\"\nConsole.WriteLine (Twice 2)\n" , path: main);
        var diagnostic = Assert.Single(document.Diagnostics);
        Assert.Equal("JY2002" , diagnostic.Code);
        Assert.Contains("lib.uno" , diagnostic.Message);
        Assert.Equal(1 , diagnostic.Range.Start.Line);

        File.WriteAllText(Path.Combine(dir , "lib.uno") , "auto Twice { x => return x * 2 }\n");
        Assert.Empty(JyunoDocument.Analyze("using Jyuno\nimport \"lib.uno\"\nConsole.WriteLine (Twice 2)\n" , path: main).Diagnostics);
        // 열린 문서의 내용 (저장하지 않은 것)을 먼저 읽음
        var options = new AnalyzerOptions { ReadFile = path => path.EndsWith("lib.uno") ? "auto Twice { x => return x * 2 }\nbad = Nope 1\n" : null };
        Assert.Single(JyunoDocument.Analyze("import \"lib.uno\"\n" , options , main).Diagnostics);
    }

    [Fact]
    public void DeniedImportIsReported()
    {
        string dir = Directory.CreateTempSubdirectory("jyuno-sdk-").FullName;
        File.WriteAllText(Path.Combine(dir , "lib.uno") , "x = 1\n");
        var options = new AnalyzerOptions { AllowImport = _ => false };
        var diagnostic = Assert.Single(JyunoDocument.Analyze("import \"lib.uno\"\n" , options , Path.Combine(dir , "main.uno")).Diagnostics);
        Assert.Contains("import" , diagnostic.Message);
    }

    [Fact]
    public void FormatsDiagnosticForCommandLine()
    {
        var diagnostic = JyunoDocument.Analyze("x = Foo\n").Diagnostics[0];
        Assert.Equal("1:5: error JY2001: 'Foo'이(가) 정의되지 않았습니다." , diagnostic.ToString());
    }
}

public class BinderTests
{
    const string Code = """
        using Jyuno
        auto Add2 { x, y =>
            sum = x + y
            return sum
        }
        namespace Game {
            namespace Items {
                void Spawn { string name => Console.WriteLine name }
            }
            void Start {
                Items.Spawn "sword"
            }
            const int Max = 3
        }
        total = 0
        for i in Array.Range 10 {
            total += Add2 i 1
        }
        try {
            Game.Start
        } catch e {
            Console.WriteLine e.Message
        }
        squares = List.Select [1, 2] { n => n * n }
        s = "a"
        Console.WriteLine s.Trim
        """;

    static Occurrence At(JyunoDocument document , int line , string word , int nth = 0)
    {
        string text = document.Text.Line(line);
        int index = -1;
        for (int i = 0 ; i <= nth ; i++)
            index = text.IndexOf(word , index + 1 , StringComparison.Ordinal);
        Assert.True(index >= 0 , $"'{word}' not in line {line}: {text}");
        return document.OccurrenceAt(new TextPosition(line , index + 1)) ?? throw new Xunit.Sdk.XunitException($"no name at '{word}'");
    }

    [Fact]
    public void ReadsTripleSlashDocumentation()
    {
        var document = JyunoDocument.Analyze("""
            /// 게임 네임스페이스
            namespace Game {
                /// 시작합니다
                ///
                /// 자세한 설명
                void Start { Console.WriteLine "start" }
            }
            x = 1 /// 줄 끝의 주석은 다음 선언의 문서가 아님
            y = 2
            //// 슬래시 4개는 문서가 아님
            z = 3
            /// 매개변수에는 붙지 않음
            auto F { a => return a }
            """);
        string? Doc(string name) => document.Symbols.First(s => s.Name == name).Documentation;
        Assert.Equal("게임 네임스페이스" , Doc("Game"));
        Assert.Equal("시작합니다\n\n자세한 설명" , Doc("Start"));
        Assert.Null(Doc("x"));
        Assert.Null(Doc("y"));
        Assert.Null(Doc("z"));
        Assert.Equal("매개변수에는 붙지 않음" , Doc("F"));
        Assert.Null(Doc("a"));
        Assert.Contains("시작합니다" , document.Symbols.First(s => s.Name == "Start").ToMarkdown());
    }

    [Fact]
    public void ResolvesDeclarationsAndUses()
    {
        var document = JyunoDocument.Analyze(Code);
        Assert.Empty(document.Diagnostics);

        var add = At(document , 16 , "Add2");
        Assert.Equal(ScriptSymbolKind.Function , add.Symbol!.Kind);
        Assert.Equal(new TextPosition(1 , 5) , add.Symbol.NameRange!.Value.Start);

        var sum = At(document , 3 , "sum");
        Assert.Equal(ScriptSymbolKind.Local , sum.Symbol!.Kind);
        Assert.Equal("Add2" , sum.Symbol.Owner!.Name);
        Assert.Equal(2 , document.References(sum.Symbol).Count);

        var y = At(document , 2 , "y");
        Assert.Equal(ScriptSymbolKind.Parameter , y.Symbol!.Kind);
        Assert.Equal(1 , y.Symbol.ParameterIndex);

        var total = At(document , 16 , "total");
        Assert.Equal(ScriptSymbolKind.Global , total.Symbol!.Kind);
        Assert.True(total.IsWrite);
        Assert.Equal(2 , document.References(total.Symbol).Count);

        var i = At(document , 16 , "i");
        Assert.Equal(ScriptSymbolKind.ForVariable , i.Symbol!.Kind);

        var e = At(document , 21 , "e.M");
        Assert.Equal(ScriptSymbolKind.CatchVariable , e.Symbol!.Kind);

        var n = At(document , 23 , "n *");
        Assert.Equal(ScriptSymbolKind.Parameter , n.Symbol!.Kind);
        Assert.True(n.Symbol.InLambda);
    }

    [Fact]
    public void ResolvesNamespacesAndLibrary()
    {
        var document = JyunoDocument.Analyze(Code);
        var items = At(document , 10 , "Items");
        Assert.Equal("Game.Items" , items.Namespace!.FullName);
        var spawn = At(document , 10 , "Spawn");
        Assert.Equal("Game.Items.Spawn" , spawn.Symbol!.FullName);
        var start = At(document , 19 , "Start");
        Assert.Equal("Game.Start" , start.Symbol!.FullName);

        var write = At(document , 7 , "WriteLine");
        Assert.Equal("Jyuno.Console.WriteLine" , write.Library!.FullName);
        var console = At(document , 7 , "Console");
        Assert.Equal("Jyuno.Console" , console.Namespace!.FullName);
        var range = At(document , 15 , "Range");
        Assert.Equal("Jyuno.Array.Range" , range.Library!.FullName);
        var usingJyuno = At(document , 0 , "Jyuno");
        Assert.Equal("Jyuno" , usingJyuno.Namespace!.FullName);
    }

    [Fact]
    public void ValueMembersUseGuessedType()
    {
        var document = JyunoDocument.Analyze(Code);
        var trim = At(document , 25 , "Trim");
        Assert.True(trim.IsValueMember);
        var candidate = Assert.Single(trim.Candidates);
        Assert.Equal("Jyuno.String.Trim" , candidate.FullName);
        var message = At(document , 21 , "Message");
        Assert.True(message.IsValueMember);
        Assert.Equal(typeof(string) , document.ResolveSymbol("s" , new TextPosition(25 , 0))!.GuessedType);
    }

    [Fact]
    public void LocalsAreFunctionWideAndGlobalsAreShared()
    {
        var document = JyunoDocument.Analyze("""
            count = 0
            void Up {
                count += 1
                fresh = 2
                int count2 = fresh
            }
            void Other {
                fresh = 3
            }
            """);
        var globals = document.Symbols.Where(s => s.Kind is ScriptSymbolKind.Global).Select(s => s.Name);
        Assert.Equal(new[] { "count" } , globals);
        var locals = document.Symbols.Where(s => s.Kind is ScriptSymbolKind.Local).Select(s => $"{s.Owner!.Name}.{s.Name}").OrderBy(x => x);
        Assert.Equal(new[] { "Other.fresh" , "Up.count2" , "Up.fresh" } , locals);
        var count = document.Symbols.Single(s => s.Name == "count");
        Assert.Equal(2 , document.References(count).Count);
    }

    [Fact]
    public void ImportedNamesPointToTheirFile()
    {
        string dir = Directory.CreateTempSubdirectory("jyuno-sdk-").FullName;
        string lib = Path.Combine(dir , "lib.uno");
        File.WriteAllText(lib , "// 라이브러리\nauto Twice { x => return x * 2 }\nshared = 1\n");
        var document = JyunoDocument.Analyze("import \"lib.uno\"\nx = Twice shared\n" , path: Path.Combine(dir , "main.uno"));
        Assert.Empty(document.Diagnostics);
        var twice = document.OccurrenceAt(new TextPosition(1 , 5))!;
        Assert.Equal(lib , twice.Symbol!.File);
        Assert.Equal(new TextPosition(1 , 5) , twice.Symbol.NameRange!.Value.Start);
        var shared = document.OccurrenceAt(new TextPosition(1 , 11))!;
        Assert.Equal(ScriptSymbolKind.Global , shared.Symbol!.Kind);
        Assert.True(shared.Symbol.IsImported);
    }

    [Fact]
    public void VisibleNamesDependOnPosition()
    {
        var document = JyunoDocument.Analyze(Code);
        var inside = document.VisibleNames(new TextPosition(3 , 4)).Select(n => n.Name).ToList();
        Assert.Contains("x" , inside);
        Assert.Contains("sum" , inside);
        Assert.Contains("Add2" , inside);
        Assert.Contains("Game" , inside);
        Assert.Contains("Console" , inside);
        Assert.Contains("total" , inside);
        var outside = document.VisibleNames(new TextPosition(24 , 0)).Select(n => n.Name).ToList();
        Assert.DoesNotContain("x" , outside);
        Assert.DoesNotContain("sum" , outside);
        var in_namespace = document.VisibleNames(new TextPosition(10 , 8)).Select(n => n.Name).ToList();
        Assert.Contains("Items" , in_namespace);
        Assert.Contains("Max" , in_namespace);
    }

    [Fact]
    public void IncompleteCodeStillBinds()
    {
        var document = JyunoDocument.Analyze("using Jyuno\nx = 1\nConsole.\n");
        Assert.NotEmpty(document.Diagnostics);
        Assert.NotNull(document.ResolveNamespace(new[] { "Console" } , new TextPosition(2 , 8)));
    }
}

public class CatalogTests
{
    [Fact]
    public void FindsEveryJyunoLibraryClass()
    {
        // Jyuno의 라이브러리 클래스 이름이 바뀌면 여기서 알 수 있음
        Assert.Equal(30 , LibraryCatalog.LibraryTypes(JyunoLibraries.All).Count);
        Assert.Equal(20 , LibraryCatalog.LibraryTypes(JyunoLibraries.None).Count);
    }

    [Fact]
    public void ShowsJyunoTypeNames()
    {
        var catalog = LibraryCatalog.Create(JyunoLibraries.All);
        var jyuno = catalog.FindNamespace("Jyuno")!;
        Assert.True(jyuno.Members["Add"].Constexpr);
        Assert.Contains("Wait" , jyuno.Members.Keys);
        var select = catalog.FindNamespace("Jyuno.List")!.Members["Select"];
        Assert.Equal("List<R> Select, List<T> list, Func<T, R> selector" , select.Overloads[0].Label("Select"));
        var empty = catalog.FindNamespace("Jyuno.String")!.Members["IsNullOrEmpty"];
        Assert.Equal("bool IsNullOrEmpty, string? s" , empty.Overloads[0].Label("IsNullOrEmpty"));
        var write = catalog.FindNamespace("Jyuno.Console")!.Members["WriteLine"];
        Assert.Contains(write.Overloads , o => o.Parameters.Count == 0);
        var pi = catalog.FindNamespace("Jyuno.Math")!.Members["PI"];
        Assert.Equal(LibraryMemberKind.Constant , pi.Kind);
        Assert.Contains("T: 숫자 타입" , catalog.FindNamespace("Jyuno.Math")!.Members["Abs"].ToMarkdown());
        Assert.NotNull(catalog.FindNamespace("Jyuno.Threading")!.Members["Join"].Summary);
    }

    [Fact]
    public void ExtensionFunctionsFollowValueType()
    {
        var catalog = LibraryCatalog.Create(JyunoLibraries.All);
        Assert.All(catalog.ExtensionFunctions(typeof(string)) , f => Assert.Equal("Jyuno.String" , f.Namespace.FullName));
        Assert.Contains(catalog.ExtensionFunctions(typeof(List<>)) , f => f.FullName == "Jyuno.List.Add");
        Assert.Contains(catalog.ExtensionFunctions(typeof(Array)) , f => f.FullName == "Jyuno.Array.Sort");
        Assert.Contains(catalog.ExtensionFunctions(null) , f => f.FullName == "Jyuno.Threading.Run");
    }

    public static class HostApi
    {
        public static int Score { get; set; }
        public static void Spawn(string name , int count) { }
    }

    [Fact]
    public void ReadsHostTypes()
    {
        var options = new AnalyzerOptions { HostTypes = new[] { typeof(HostApi) } };
        var document = JyunoDocument.Analyze("HostApi.Spawn \"a\" 1\nHostApi.Score += 1\n" , options);
        Assert.Empty(document.Diagnostics);
        var spawn = document.OccurrenceAt(new TextPosition(0 , 9))!;
        Assert.True(spawn.Library!.Host);
        Assert.Equal("void HostApi.Spawn, string name, int count" , spawn.Library.Overloads[0].Label(spawn.Library.FullName));
    }
}

public class FormatterTests
{
    [Fact]
    public void IndentsBlocksAndContinuations()
    {
        string code = "using Jyuno\nauto F, x {\nif x > 1 {\nreturn x\n}   \nelse {\n  return (Add\n1 2)\n}\n}\n  y = 1 +\n2\nxs = [\n1,\n2\n]\n";
        string expected = "using Jyuno\nauto F, x {\n    if x > 1 {\n        return x\n    }\n    else {\n        return (Add\n            1 2)\n    }\n}\ny = 1 +\n    2\nxs = [\n    1,\n    2\n]\n";
        Assert.Equal(expected , Formatter.Format(code));
    }

    [Fact]
    public void KeepsCommentsStringsAndNewlines()
    {
        string code = "if x {\r\n/* 여러\r\n   줄 */\r\n// 한 줄\r\ns = \"  {  \"\r\n}\r\n";
        string expected = "if x {\r\n    /* 여러\r\n   줄 */\r\n    // 한 줄\r\n    s = \"  {  \"\r\n}\r\n";
        Assert.Equal(expected , Formatter.Format(code));
        Assert.Equal(expected , Formatter.Format(expected));
    }

    [Fact]
    public void UsesTabsOrSpaces()
    {
        Assert.Equal("void F {\n\tx = 1\n}" , Formatter.Format("void F {\nx = 1\n}" , new FormatOptions(UseTabs: true)));
        Assert.Equal("void F {\n  x = 1\n}" , Formatter.Format("void F {\nx = 1\n}" , new FormatOptions(2)));
    }

    [Fact]
    public void LambdaBodiesIndentOnce()
    {
        string code = "List.ForEach xs { p =>\ntotal += p\n}\n";
        Assert.Equal("List.ForEach xs { p =>\n    total += p\n}\n" , Formatter.Format(code));
    }
}
