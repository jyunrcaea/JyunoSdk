using JyunoSdk.Analysis;

namespace JyunoSdk.Tests;

public class AnalysisTests
{
    static JyunoDocument Parse(params string[] lines) => JyunoDocument.Parse(lines);

    static string[] Codes(JyunoDocument document) => document.Diagnostics.Select(d => d.Code).ToArray();

    //언어 문서(Language/README.md)의 예제들: 문제가 하나도 없어야 함
    public static IEnumerable<object[]> ValidPrograms() => new[] {
        new object[] { Script.Lines(@"
func fact
	param n
	if (equal n 0)
		return 1
	end
	return (mul n (fact (sub n 1)))
endfunc
console.writeline (fact 5)") },
        new object[] { Script.Lines(@"
count = 3
loop:
console.writeline count
count = sub count 1
if count
	goto loop
end") },
        new object[] { Script.Lines(@"
total = 0
func add_score
	param score
	total = add total score
endfunc
add_score 10
add_score 20
console.writeline total") },
        new object[] { Script.Lines(@"
i = 'outside'
func f
	local i = 0
	repeat 3
		i = add i 1
	end
	console.writeline i
endfunc
f
console.writeline i") },
        new object[] { Script.Lines(@"
sum = 0
for x (array 1 2 3)
	sum = add sum x
end
console.writeline sum") },
        new object[] { Script.Lines(@"
l = array 10 20 30
l 0 (l 2)
console.writeline (l 0)
words = div 'hello jyuno world' ' '
console.writeline (words 1)
if (and (greater x 0) (less x 10))
	console.writeline 'x는 한 자리 자연수입니다.'
else
	x =
end
614 = jyunni
console.writeline jyunni math.pi") },
        new object[] { Script.Lines(@"
func prime
    param n
    if (less n 2)
        return false
    end
    local i = 2
    while (not (greater (mul i i) n))
        if (equal (mod n i) 0)
            return false
        end
        i = add i 1
    end
    return true
endfunc
m = int (console.readline)
c = 0
k = 1
repeat m
    if (prime k)
        c = add c 1
    end
    k = add k 1
end
console.writeline c") },
        new object[] { Script.Lines(@"
struct point
    param x
    param y
    func length2
        return (add (mul x x) (mul y y))
    endfunc
    func move
        param dx
        x = add x dx
    endfunc
endstruct
struct line
    param from
    param to
endstruct
p = point 3 4
p.x = 5
p.move 1
console.writeline p.x p.y (p.length2)
l = line p (point 0 0)
console.writeline l.from.x l.to.y
q = p
console.writeline (equal p q) (string q)") },
    };

    [Theory]
    [MemberData(nameof(ValidPrograms))]
    public void ValidProgramsHaveNoDiagnostics(string[] lines)
    {
        //x는 위 예제에서 일부러 정의하지 않음
        var document = JyunoDocument.Parse(lines , new AnalyzerOptions { HostNames = new[] { "x" } });
        Assert.Empty(document.Diagnostics);
    }

    [Fact]
    public void BlockStructure()
    {
        var document = Parse("if a" , "  b" , "else" , "  c" , "end" , "func f" , "  while 1" , "    break" , "  end" , "endfunc");
        Assert.Equal(3 , document.Blocks.Count);
        var branch = document.Blocks[0];
        Assert.Equal((0 , 2 , 4) , (branch.OpenLine , branch.ElseLine , branch.CloseLine));
        var func = document.Blocks[1];
        Assert.Equal(BlockKind.Func , func.Kind);
        Assert.Equal("f" , func.FunctionName);
        Assert.Equal(9 , func.CloseLine);
        Assert.Equal(new[] { 0 , 1 , 0 , 1 , 0 , 0 , 1 , 2 , 1 , 0 } , document.Lines.Select(l => l.Depth));
    }

    [Theory]
    [InlineData(new[] { "if 1" } , "모든 조건문(if, while 등) 키워드는 end 키워드로 종료 표시가 있어야 합니다.")]
    [InlineData(new[] { "end" } , "end와 짝이 되는 if, while, repeat, for 키워드가 없습니다.")]
    [InlineData(new[] { "func f" } , "func 키워드는 endfunc 키워드로 종료 표시가 있어야 합니다.")]
    [InlineData(new[] { "endfunc" } , "endfunc와 짝이 되는 func 키워드가 없습니다.")]
    [InlineData(new[] { "if 1" , "else" , "else" , "end" } , "else는 if와 end 사이에 한번만 쓸수 있습니다.")]
    [InlineData(new[] { "break" } , "break는 반복문(while, repeat, for) 안에서만 쓸수 있습니다.")]
    [InlineData(new[] { "param x" } , "param은 func와 endfunc(또는 struct와 endstruct) 사이에서만 쓸수 있습니다.")]
    [InlineData(new[] { "struct s" } , "struct 키워드는 endstruct 키워드로 종료 표시가 있어야 합니다.")]
    [InlineData(new[] { "endstruct" } , "endstruct와 짝이 되는 struct 키워드가 없습니다.")]
    [InlineData(new[] { "struct s" , "endfunc" , "endstruct" } , "endfunc와 짝이 되는 func 키워드가 없습니다.")]
    [InlineData(new[] { "func f" , "endstruct" , "endfunc" } , "endstruct와 짝이 되는 struct 키워드가 없습니다.")]
    [InlineData(new[] { "struct s" , "end" , "endstruct" } , "end와 짝이 되는 if, while, repeat, for 키워드가 없습니다.")]
    [InlineData(new[] { "repeat 1" , "struct s" , "break" , "endstruct" , "end" } , "break는 반복문(while, repeat, for) 안에서만 쓸수 있습니다.")]
    [InlineData(new[] { "repeat 1" , "func f" , "break" , "endfunc" , "end" } , "break는 반복문(while, repeat, for) 안에서만 쓸수 있습니다.")]
    public void BlockErrorsMatchJyuno(string[] lines , string message)
    {
        var document = Parse(lines);
        Assert.Contains(document.Diagnostics , d => d.Code == DiagnosticCodes.BlockError && d.Message == message);
        //Jyuno도 같은 오류를 냄
        var result = new Jyuno.Runtime().Create(lines).Run();
        if (result is Jyuno.Language.GrammarError error)
            Assert.Equal(message , error.Message);
    }

    [Fact]
    public void StructBlocksAndScopes()
    {
        var document = Parse("struct point" , "param x" , "func show" , "console.writeline x" , "endfunc" , "endstruct" , "p = point 1" , "p.show" , "console.writeline p.x" , "console.writeline q.x");
        var structure = document.Blocks[0];
        Assert.Equal(BlockKind.Struct , structure.Kind);
        Assert.Equal("point" , structure.FunctionName);
        Assert.Equal(5 , structure.CloseLine);
        Assert.Equal(new[] { "x" } , structure.Parameters);
        Assert.Equal(ScopeKind.Struct , structure.Scope!.Kind);
        Assert.Equal(new[] { 0 , 1 , 1 , 2 , 1 , 0 , 0 , 0 , 0 , 0 } , document.Lines.Select(l => l.Depth));
        //구조체 이름
        var point = document.Script.Symbols["point"];
        Assert.Equal(SymbolKind.Struct , point.Kind);
        Assert.Same(structure , point.FunctionBlock);
        //구조체 함수 안에서 필드를 이름 그대로 읽음
        var x_read = document.Lines[3].Names.Single(n => n.Name == "x");
        Assert.Same(structure.Scope.Symbols["x"] , x_read.Symbol);
        //구조체 값을 담은 변수의 멤버 이름은 정의되지 않은 이름이 아님
        Assert.Same(document.Script.Symbols["p"] , document.Lines[7].Names[0].MemberOf);
        Assert.Same(document.Script.Symbols["p"] , document.Lines[8].Names.Single(n => n.Name == "p.x").MemberOf);
        var undefined = Assert.Single(document.Diagnostics);
        Assert.Equal(DiagnosticCodes.UndefinedName , undefined.Code);
        Assert.Equal(9 , undefined.Line);
    }

    [Fact]
    public void StructNameNeedsOneName()
    {
        var document = Parse("struct" , "endstruct" , "struct a b" , "endstruct");
        Assert.Equal(2 , document.Diagnostics.Count(d => d.Code == DiagnosticCodes.KeywordSyntax && d.Message == "struct 다음에는 구조체 이름 하나만 와야 합니다."));
    }

    [Fact]
    public void GotoCannotLeaveStruct()
    {
        var document = Parse("struct s" , "goto out" , "endstruct" , "out:");
        Assert.Contains(document.Diagnostics , d => d.Code == DiagnosticCodes.GotoAcrossFunction);
    }

    [Fact]
    public void EndFuncClosesUnclosedInnerBlocks()
    {
        var document = Parse("func f" , "if 1" , "endfunc" , "x = 1");
        var inner = document.Blocks[1];
        Assert.False(inner.IsClosed);
        Assert.Equal(1 , inner.EndLine);
        Assert.True(document.Blocks[0].IsClosed);
        Assert.Single(document.Diagnostics , d => d.Code == DiagnosticCodes.BlockError);
    }

    [Fact]
    public void FunctionLocalsAndOuterVariables()
    {
        var document = Parse(
            "total = 0" ,
            "func f" ,
            "  param n" ,
            "  total = add total n" ,
            "  temp = 1" ,
            "  local total2 = temp" ,
            "endfunc" ,
            "f 1");
        var total = document.Script.Symbols["total"];
        Assert.Equal(2 , total.Definitions.Count); //함수 안의 대입도 바깥 변수를 바꿈
        var function = document.Blocks[0].Scope!;
        Assert.Equal(ScopeKind.Function , function.Kind);
        Assert.Contains("temp" , function.Symbols.Keys); //바깥에 없으므로 지역 변수
        Assert.Contains("total2" , function.Symbols.Keys);
        Assert.Equal(SymbolKind.Parameter , function.Symbols["n"].Kind);
        Assert.Equal(SymbolKind.Function , document.Script.Symbols["f"].Kind);
        Assert.Equal(new[] { "n" } , document.Script.Symbols["f"].FunctionBlock!.Parameters);
        Assert.Empty(document.Diagnostics);
    }

    [Fact]
    public void LocalShadowsOuterVariable()
    {
        var document = Parse("i = 1" , "func f" , "local i = 0" , "i = add i 1" , "endfunc");
        var inner = document.Blocks[0].Scope!.Symbols["i"];
        Assert.Equal(SymbolKind.Local , inner.Kind);
        Assert.Equal(2 , inner.Definitions.Count);
        Assert.Single(document.Script.Symbols["i"].Definitions);
    }

    [Fact]
    public void ForVariableIsLocalToLoop()
    {
        var document = Parse("for x (array 1 2)" , "y = x" , "end" , "console.writeline x");
        var loop = document.Blocks[0].Scope!;
        Assert.Equal(ScopeKind.Loop , loop.Kind);
        Assert.Equal(SymbolKind.LoopVariable , loop.Symbols["x"].Kind);
        Assert.Contains("y" , loop.Symbols.Keys);
        //for 밖의 x는 정의되지 않음
        Assert.Single(document.Diagnostics , d => d.Code == DiagnosticCodes.UndefinedName && d.Line == 3);
    }

    [Fact]
    public void CallerLocalsAreNotVisible()
    {
        var document = Parse("func g" , "console.writeline secret" , "endfunc" , "func f" , "secret = 1" , "g" , "endfunc");
        Assert.Contains(document.Diagnostics , d => d.Code == DiagnosticCodes.UndefinedName && d.Line == 1);
    }

    [Fact]
    public void UndefinedNameAndHostNames()
    {
        Assert.Equal(new[] { DiagnosticCodes.UndefinedName } , Codes(Parse("text.at 'abc' 0")));
        Assert.Empty(JyunoDocument.Parse(new[] { "text.at 'abc' 0" } , new AnalyzerOptions { HostNames = new[] { "text.at" } }).Diagnostics);
        Assert.Empty(JyunoDocument.Parse(new[] { "text.at 'abc' 0" } , new AnalyzerOptions { ReportUndefinedNames = false }).Diagnostics);
    }

    [Fact]
    public void FileCommandsNeedFileGroup()
    {
        Assert.Equal(new[] { DiagnosticCodes.CommandGroup } , Codes(Parse("x = file.read 'a.txt'")));
        Assert.Empty(JyunoDocument.Parse(new[] { "x = file.read 'a.txt'" } , new AnalyzerOptions { Commands = CommandGroups.All }).Diagnostics);
    }

    [Fact]
    public void FunctionUsedAsValue()
    {
        //Jyuno 1.10.0부터 인자 자리의 함수 이름은 함수 값 (이전에는 JY2002 경고)
        var document = Parse("func f" , "return 1" , "endfunc" , "x = add f 1" , "return add 1 2" , "y = add (f) 1" , "return 1 2" , "l = list f console.writeline");
        Assert.DoesNotContain(document.Diagnostics , d => d.Code == DiagnosticCodes.FunctionAsValue);
        //return add 1 2: 키워드 인자도 식이므로 add를 호출 (Jyuno 1.6.0부터)
        Assert.DoesNotContain(document.Diagnostics , d => d.Line == 4);
        //return 1 2: 첫 값만 사용됨
        Assert.Contains(document.Diagnostics , d => d.Code == DiagnosticCodes.KeywordArguments && d.Line == 6);
        Assert.DoesNotContain(document.Diagnostics , d => d.Line == 7);
    }

    [Fact]
    public void AtName_ReadsValue()
    {
        //@이름 (Jyuno 1.10.0): 식 맨 앞, 인자 자리, 키워드 다음, 괄호 안, 연산자의 피연산자 어디서든 값
        var document = Parse("func f" , "return 1" , "endfunc" , "g = @f" , "h = list @f @g" , "if @f == @g" , "end" , "return @f" , "x = (@f != @g) && !@h" , "y = add (@g) 1");
        Assert.Empty(document.Diagnostics);
        //'@' 다음에 이름이 없다면 지금까지처럼 무시되는 기호
        Assert.Contains(Parse("x = @ 1").Diagnostics , d => d.Code == DiagnosticCodes.Ignored);
        Assert.Contains(Parse("x = list @ 1").Diagnostics , d => d.Code == DiagnosticCodes.Ignored);
        //@이름 뒤에 남은 인자는 지금까지처럼 남은 토큰
        Assert.Contains(Parse("func f" , "endfunc" , "x = @f 3").Diagnostics , d => d.Code == DiagnosticCodes.TrailingTokens);
    }

    [Fact]
    public void Parentheses()
    {
        Assert.Contains(DiagnosticCodes.Parenthesis , Codes(Parse("x = add (mul 1 2")));
        Assert.Contains(DiagnosticCodes.Parenthesis , Codes(Parse("(add 1 2")));
        //식이 끝난 뒤에 남은 값: Jyuno 1.6.2부터 실행하면 오류
        Assert.Contains(DiagnosticCodes.TrailingTokens , Codes(Parse("add 1 2) 3")));
        Assert.Contains(DiagnosticCodes.TrailingTokens , Codes(Parse("(add 1 2) 3")));
        Assert.Contains(DiagnosticCodes.TrailingTokens , Codes(Parse("local x = 5 -3")));
        Assert.DoesNotContain(DiagnosticCodes.TrailingTokens , Codes(Parse("x = 5 - 3")));
        Assert.Empty(Parse("x = (add (mul 1 2) (sub 3 4))").Diagnostics);
    }

    [Fact]
    public void OperatorsAndKeywordsInWrongPlaces()
    {
        //함수 호출은 연산자보다 먼저 묶임: (add 1) + 2 (Jyuno 1.6.0부터)
        Assert.Empty(Parse("x = add 1 + 2").Diagnostics);
        Assert.Contains(DiagnosticCodes.TrailingTokens , Codes(Parse("+ 1 2")));
        Assert.Contains(DiagnosticCodes.MisplacedKeyword , Codes(Parse("x = (if 1)")));
        Assert.Contains(DiagnosticCodes.Ignored , Codes(Parse("while 1" , "end 3")));
    }

    //Jyuno 1.6.0의 연산자
    [Theory]
    [InlineData("x = 1 +" , "연산자 '+' 다음에 값이 없습니다.")]
    [InlineData("x = * 2" , "연산자 '*' 앞에 값이 없습니다.")]
    [InlineData("x = (1 -)" , "연산자 '-' 다음에 값이 없습니다.")]
    [InlineData("x = 1 ? 2" , "조건 연산자 '?' 다음에는 ':'가 와야 합니다. (조건 ? 참일때 : 거짓일때)")]
    [InlineData("x = 1 ? 2 :" , "조건 연산자 ':' 다음에 값이 없습니다.")]
    [InlineData("x = 1|x +=" , "연산자 '+=' 다음에 값이 없습니다.")]
    [InlineData("if 1 && (2 <)|end" , "연산자 '<' 다음에 값이 없습니다.")]
    public void OperatorSyntaxErrors(string code , string message)
    {
        var errors = Parse(code.Split('|')).Diagnostics.Where(d => d.Code == DiagnosticCodes.OperatorSyntax).ToList();
        var error = Assert.Single(errors);
        Assert.Equal(DiagnosticSeverity.Error , error.Severity);
        Assert.Equal(message , error.Message);
    }

    [Fact]
    public void OperatorExpressions()
    {
        //연산자 식 안의 이름도 찾음
        var document = Parse("a = 1" , "b = 2" , "c = a + b * -a" , "c -= (b ? a : b) ?? 0" , "if a < b && !(c == 3)" , "  console.writeline (a << 2 | c)" , "end");
        Assert.Empty(document.Diagnostics);
        Assert.Equal(4 , document.Lines[2].Names.Count);
        //정의되지 않은 이름
        Assert.Contains(Parse("x = y + 1").Diagnostics , d => d.Code == DiagnosticCodes.UndefinedName && d.Message.Contains("'y'"));
        Assert.Contains(Parse("z += 1").Diagnostics , d => d.Code == DiagnosticCodes.UndefinedName && d.Message.Contains("'z'"));
        //주석
        Assert.Empty(Parse("x = 1 // 주석 + * )").Diagnostics);
    }

    [Fact]
    public void OperatorFunctions()
    {
        //구조체 안에서만 연산자를 다시 정의할수 있음
        Assert.Empty(Parse("struct point" , "  param x" , "  func +" , "    param other" , "    return point (x + other.x)" , "  endfunc" , "endstruct").Diagnostics);
        Assert.Contains(Parse("func +" , "endfunc").Diagnostics , d => d.Code == DiagnosticCodes.KeywordSyntax && d.Message == "연산자 '+'은/는 구조체(struct) 안에서만 다시 정의할수 있습니다.");
        Assert.Contains(Parse("struct p" , "  func &&" , "  endfunc" , "endstruct").Diagnostics , d => d.Code == DiagnosticCodes.KeywordSyntax && d.Message == "연산자 '&&'은/는 다시 정의할수 없습니다.");
        Assert.Contains(Parse("struct p" , "  func f" , "    func ==" , "    endfunc" , "  endfunc" , "endstruct").Diagnostics , d => d.Code == DiagnosticCodes.KeywordSyntax);
    }

    [Fact]
    public void KeywordSyntax()
    {
        Assert.Contains(DiagnosticCodes.KeywordSyntax , Codes(Parse("func" , "endfunc")));
        Assert.Contains(DiagnosticCodes.KeywordSyntax , Codes(Parse("func f g" , "endfunc")));
        Assert.Contains(DiagnosticCodes.KeywordSyntax , Codes(Parse("for (array 1)" , "end")));
        Assert.Contains(DiagnosticCodes.KeywordSyntax , Codes(Parse("for x" , "end")));
        Assert.Contains(DiagnosticCodes.KeywordSyntax , Codes(Parse("local x 1")));
        Assert.Contains(DiagnosticCodes.KeywordSyntax , Codes(Parse("local x =")));
        Assert.Contains(DiagnosticCodes.KeywordArguments , Codes(Parse("goto")));
        Assert.Contains(DiagnosticCodes.KeywordArguments , Codes(Parse("if" , "end")));
    }

    [Fact]
    public void TokenErrorsSuppressOtherSyntaxErrors()
    {
        var document = Parse("x = (add 'abc");
        Assert.Equal(new[] { DiagnosticCodes.TokenError } , Codes(document));
    }

    [Fact]
    public void GotoAcrossFunction()
    {
        var document = Parse("top:" , "func f" , "goto top" , "endfunc");
        Assert.Contains(DiagnosticCodes.GotoAcrossFunction , Codes(document));
        Assert.DoesNotContain(DiagnosticCodes.GotoAcrossFunction , Codes(Parse("func f" , "inner:" , "goto inner" , "endfunc")));
    }

    [Fact]
    public void CallSites()
    {
        var document = Parse("x = add 1 (mul 2 3) y");
        var outer = document.CallAt(0 , 8)!;
        Assert.Equal("add" , outer.Head.Name);
        Assert.Equal(3 , outer.Arguments.Count);
        var inner = document.CallAt(0 , 15)!;
        Assert.Equal("mul" , inner.Head.Name);
        Assert.Equal(2 , inner.Arguments.Count);
    }

    [Fact]
    public void OccurrencesOfSymbol()
    {
        var document = Parse("a = 1" , "b = add a a" , "a =");
        var a = document.NameAt(1 , 9)!;
        Assert.Equal("a" , a.Name);
        Assert.Equal(4 , document.OccurrencesOf(a).Count());
    }

    [Fact]
    public void Formatter()
    {
        string text = "func f\nparam n\n  if n\nreturn 1\n   else\nreturn 2  \nend\nendfunc\n";
        string expected = "func f\n\tparam n\n\tif n\n\t\treturn 1\n\telse\n\t\treturn 2\n\tend\nendfunc\n";
        Assert.Equal(expected , Analysis.Formatter.FormatText(text));
        Assert.Equal("if 1\n  x = 1\nend" , Analysis.Formatter.FormatText("if 1\nx = 1\nend" , 2 , true));
    }
}

public class AnalysisFuzzTests
{
    static readonly string[] fragments = {
        "if" , "else" , "end" , "while" , "repeat" , "for" , "break" , "goto" , "func" , "param" , "endfunc" , "return" , "local" , "struct" , "endstruct" , "me.x" ,
        "x" , "y" , "f" , "add" , "console.writeline" , "math.pi" , "file.read" , "=" , ":" , "(" , ")" , "+" , "1" , "-2" , "3.5" ,
        "'s'" , "\"t" , "lbl:" , "array" , "\t" , " " , "99999999999999999999" ,
        "ttl" , "endttl" , "try" , "catch" , "tried" , "throw"
    };

    //어떤 입력이라도 분석과 언어 서버 기능이 예외를 내지 않아야 함
    [Fact]
    public void RandomDocumentsDoNotThrow()
    {
        Random random = new(5020);
        for (int doc = 0 ; doc < 400 ; doc++)
        {
            string[] lines = new string[random.Next(1 , 12)];
            for (int l = 0 ; l < lines.Length ; l++)
                lines[l] = string.Join(random.Next(3) is 0 ? "" : " " , Enumerable.Range(0 , random.Next(0 , 7)).Select(_ => fragments[random.Next(fragments.Length)]));
            var document = JyunoDocument.Parse(lines , new AnalyzerOptions { Commands = CommandGroups.Default });
            _ = JyunoSdk.LanguageServer.JyunoLanguageServer.ClassifyTokens(document).ToList();
            _ = Formatter.Format(document);
            for (int l = 0 ; l < lines.Length ; l++)
            {
                for (int c = 0 ; c <= lines[l].Length ; c++)
                {
                    if (document.NameAt(l , c) is NameOccurrence name)
                    {
                        _ = document.OccurrencesOf(name).ToList();
                        _ = JyunoSdk.LanguageServer.JyunoLanguageServer.Describe(document , name);
                    }
                    _ = document.CallAt(l , c);
                    _ = document.VisibleSymbols(l).ToList();
                }
            }
            //진단 위치는 줄 안에 있어야 함
            foreach (var diagnostic in document.Diagnostics)
            {
                Assert.InRange(diagnostic.Line , 0 , lines.Length - 1);
                Assert.InRange(diagnostic.Start , 0 , lines[diagnostic.Line].Length);
                Assert.InRange(diagnostic.End , diagnostic.Start , lines[diagnostic.Line].Length);
            }
        }
    }

    //아주 깊게 중첩된 식은 분석기를 스택 오버플로로 끝내지 않고 Jyuno와 같은 문법 오류 (0.5.1)
    [Fact]
    public void DeepExpressionIsSyntaxError()
    {
        string deep = "x = " + string.Concat(Enumerable.Repeat("(" , 100000)) + "1" + string.Concat(Enumerable.Repeat(")" , 100000));
        var error = Assert.Single(JyunoDocument.Parse(deep).Diagnostics , d => d.Code == DiagnosticCodes.OperatorSyntax);
        Assert.Contains("깊게 중첩" , error.Message);
        string chain = "x = " + string.Join(" ?? " , Enumerable.Repeat("1" , 50000));
        Assert.Contains(JyunoDocument.Parse(chain).Diagnostics , d => d.Code == DiagnosticCodes.OperatorSyntax);
        Assert.Empty(JyunoDocument.Parse("x = " + string.Concat(Enumerable.Repeat("(" , 100)) + "1" + string.Concat(Enumerable.Repeat(")" , 100))).Diagnostics);
    }

    //탭은 공백 (Jyuno 1.6.2)
    [Fact]
    public void TabIsWhitespace() => Assert.Empty(JyunoDocument.Parse(new[] { "x\t=\t1\t+\t2" , "console.writeline\tx" }).Diagnostics);

    //블록 구조 오류는 Jyuno가 실행할 때 내는 문법 오류와 같아야 함 (실행이 그 줄에 도달하는 경우)
    [Fact]
    public void BlockErrorsAgreeWithJyuno()
    {
        string[] keywords = { "if 0" , "else" , "end" , "repeat 0" , "func f" , "endfunc" , "struct s" , "endstruct" , "break" , "param p" , "x = 1" };
        Random random = new(614);
        for (int doc = 0 ; doc < 2000 ; doc++)
        {
            string[] lines = Enumerable.Range(0 , random.Next(1 , 7)).Select(_ => keywords[random.Next(keywords.Length)]).ToArray();
            var document = JyunoDocument.Parse(lines);
            object? result;
            try
            {
                result = new Jyuno.Runtime().Create(lines).Run();
            }
            catch (Jyuno.JyunoException)
            {
                continue;
            }
            if (result is Jyuno.Language.GrammarError error)
                Assert.Contains(document.Diagnostics , d => d.Code == DiagnosticCodes.BlockError && d.Line == error.Line && d.Message == error.Message);
        }
    }
}
