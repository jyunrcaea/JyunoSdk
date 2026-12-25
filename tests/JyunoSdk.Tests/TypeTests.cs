using JyunoSdk.Analysis;

namespace JyunoSdk.Tests;

/// <summary>class, struct, interface 본문 안의 이름과 값의 멤버</summary>
public class TypeTests
{
    const string Code = """
        using Jyuno
        interface ISound { string Sound
            void Say { int times } }
        /// 동물
        class Animal { string name =>
            this ISound
            private id = 7
            Name = name
            string Sound { return "..." }
            void Say { int times => repeat times { Console.WriteLine Name + Sound } }
            bool Same { Animal other => other.id == this.id }
        }
        class Dog { string name, int age =>
            base = Animal name
            Age = age
            string Sound { return "멍" + base.Sound }
            int Older { Dog other =>
                name = other.Age
                return Age - name
            }
            int Next, get { Age + 1 }, set { v => Age = v - 1 }
        }
        dog = Dog "바둑이" 3
        dog.Say 2
        dog.Next = 5
        Console.WriteLine dog.Name + (dog.Older (Dog "a" 1))
        List<Animal> pets = [dog]
        for p in pets { Console.WriteLine p.Sound }
        names = pets.Select { x => x.Name }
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

    static string Apply(JyunoDocument document , RenameResult result , string name)
    {
        Assert.Null(result.Error);
        string text = document.Text.Text;
        foreach (var range in result.Ranges.OrderByDescending(r => r.Start))
            text = text[..document.Text.Offset(range.Start)] + name + text[document.Text.Offset(range.End)..];
        return text;
    }

    static int[] Lines(IEnumerable<TextRange> ranges) => ranges.Select(r => r.Start.Line).Order().ToArray();

    [Fact]
    public void FindsMembersInsideBodies()
    {
        var document = JyunoDocument.Analyze(Code);
        Assert.Empty(document.Diagnostics);
        Assert.DoesNotContain(document.Occurrences , o => o.Unresolved || o.SymbolCandidates.Count > 0);

        var animal = At(document , 13 , "Animal").Symbol!;
        Assert.Equal(ScriptSymbolKind.Class , animal.Kind);
        Assert.Equal(4 , animal.NameRange!.Value.Start.Line);
        Assert.Equal("동물" , animal.Documentation);
        Assert.Equal(new[] { "id" , "Name" , "Sound" , "Say" , "Same" } , animal.Members.Select(m => m.Name));
        Assert.Equal("ISound" , Assert.Single(animal.Interfaces).Name);

        // 처음 대입한 이름이 필드, 생성자의 매개변수는 필드가 아님
        var name = At(document , 7 , "Name").Symbol!;
        Assert.Equal((ScriptSymbolKind.Field , animal) , (name.Kind , name.ContainingType));
        Assert.True(At(document , 7 , "Name").IsDeclaration);
        Assert.Equal(typeof(string) , name.GuessedType);
        var parameter = At(document , 7 , "name").Symbol!;
        Assert.Equal((ScriptSymbolKind.Parameter , animal) , (parameter.Kind , parameter.Owner));
        Assert.True(At(document , 6 , "id").Symbol!.IsPrivate);

        // 메서드 안: 이름만, this, 같은 타입의 다른 값
        Assert.Same(name , At(document , 9 , "Name").Symbol);
        Assert.Same(At(document , 6 , "id").Symbol , At(document , 10 , "id" , 0).Symbol);
        Assert.Same(At(document , 6 , "id").Symbol , At(document , 10 , "id" , 1).Symbol);
        // 자식의 메서드에서 처음 대입한 이름: 생성자의 매개변수가 아니라 지역 변수
        Assert.Equal(ScriptSymbolKind.Local , At(document , 17 , "name").Symbol!.Kind);
        Assert.Same(At(document , 17 , "name").Symbol , At(document , 18 , "name").Symbol);
        // 프로퍼티: set의 값은 프로퍼티의 타입
        Assert.Equal(typeof(int) , At(document , 20 , "v").Symbol!.GuessedType);
        Assert.Equal("Dog.Age" , At(document , 20 , "Age" , 1).Symbol!.FullName);
    }

    [Fact]
    public void FindsMembersOfValuesAndParents()
    {
        var document = JyunoDocument.Analyze(Code);
        string of(int line , string word , int nth = 0) => At(document , line , word , nth).Symbol!.FullName;
        Assert.Equal("Animal.Sound" , of(15 , "Sound" , 1));     // base.Sound
        Assert.Equal("Dog.Sound" , of(15 , "Sound"));
        Assert.Equal("Animal.Say" , of(23 , "Say"));             // 상속한 메서드
        Assert.Equal("Dog.Next" , of(24 , "Next"));
        Assert.True(At(document , 24 , "Next").IsWrite);
        Assert.Equal("Animal.Name" , of(25 , "Name"));
        Assert.Equal("Animal.Sound" , of(27 , "Sound"));         // for의 변수: 리스트의 원소
        Assert.Equal("Animal.Name" , of(28 , "Name"));           // 람다의 매개변수: 라이브러리 함수에 넘긴 리스트의 원소
        Assert.Equal("Dog" , At(document , 22 , "dog").Symbol!.GuessedScriptType!.Name);
    }

    [Fact]
    public void RenamesOverridesTogether()
    {
        var document = JyunoDocument.Analyze(Code);
        // 인터페이스, 부모, 자식의 메서드 어디에서 바꿔도 같음
        foreach (var from in new[] { At(document , 1 , "Sound" , 1) , At(document , 8 , "Sound") , At(document , 15 , "Sound") , At(document , 27 , "Sound") })
        {
            var result = document.Rename(from , "Voice");
            Assert.Equal(new[] { 1 , 8 , 9 , 15 , 15 , 27 } , Lines(result.Ranges));
            string renamed = Apply(document , result , "Voice");
            Assert.True(JyunoDocument.Analyze(renamed).Compiles);
        }
        Assert.Equal(new[] { 7 , 9 , 25 , 28 } , Lines(document.Rename(At(document , 25 , "Name") , "Title").Ranges));
        Assert.Equal(new[] { 4 , 10 , 13 , 26 } , Lines(document.Rename(At(document , 26 , "Animal") , "Pet").Ranges));
        Assert.Equal(new[] { 12 , 14 } , Lines(document.Rename(At(document , 14 , "age") , "years").Ranges));
    }

    [Fact]
    public void EveryRenameStillCompiles()
    {
        var document = JyunoDocument.Analyze(Code + "\n" + Generics);
        Assert.Empty(document.Diagnostics);
        int count = 0;
        foreach (var declaration in document.Occurrences.Where(o => o.IsDeclaration))
        {
            string text = Apply(document , document.Rename(declaration , "Renamed") , "Renamed");
            Assert.True(JyunoDocument.Analyze(text).Compiles , declaration.ToString());
            count++;
        }
        Assert.True(count > 50 , count.ToString());
    }

    [Fact]
    public void RefusesRenamesThatChangeMeaning()
    {
        var document = JyunoDocument.Analyze(Code);
        // 이미 있는 멤버
        Assert.Contains("오류가 생깁니다" , document.Rename(At(document , 9 , "Name") , "Say").Error);
        // 메서드의 지역 변수를 필드의 이름으로: 컴파일은 되지만 필드에 대입하게 됨
        Assert.Contains("다른 것을 가리킵니다" , document.Rename(At(document , 17 , "name") , "Age").Error);
        // 필드를 생성자의 매개변수 이름으로
        Assert.False(document.Rename(At(document , 14 , "Age") , "age").Ok);
    }

    [Fact]
    public void CompilerHelpsWhenTypesAreUnknown()
    {
        const string code = """
            struct A { X = 1 }
            struct B { X = 2 }
            auto Read { v => return v.X }
            y = Read A
            b = B
            z = b.X
            """;
        var document = JyunoDocument.Analyze(code);
        var unknown = At(document , 2 , "X");
        Assert.Equal(new[] { "A.X" , "B.X" } , unknown.SymbolCandidates.Select(s => s.FullName));
        Assert.Null(document.RenameTarget(unknown , out string? why));
        Assert.Contains("타입을 알 수 없어서" , why);
        // v가 A라는 것은 컴파일러만 앎
        Assert.Equal(new[] { 0 , 2 } , Lines(document.Rename(At(document , 0 , "X") , "Left").Ranges));
        Assert.Equal(new[] { 1 , 5 } , Lines(document.Rename(At(document , 1 , "X") , "Left").Ranges));
        // 두 타입에 모두 쓰는 이름은 하나만 바꿀 수 없음
        document = JyunoDocument.Analyze(code + "\nw = Read B\n");
        Assert.Contains("'B'에는 'Left'" , document.Rename(At(document , 0 , "X") , "Left").Error);
        // 그 이름의 멤버가 하나뿐이면 그것
        document = JyunoDocument.Analyze("struct A { X = 1 }\nauto Read { v => return v.X }\n");
        Assert.Equal("A.X" , At(document , 1 , "X").Symbol!.FullName);
    }

    const string Generics = """
        interface ISource<T> { T Take }
        struct Box<T> { T v =>
            this ISource<T>
            T Value = v
            T Take { return Value }
            Box<U> Map<U> { Func<T, U> f => Box<U> (f Value) }
            bool this[], get { int i => i == 0 }
        }
        class Named<T> { string title, T item =>
            base = Holder<T> item
            Title = title
        }
        class Holder<T> { T item => Item = item }
        struct Vec { double x, double y =>
            X = x
            Y = y
            Vec operator+ { Vec a, Vec b => Vec (a.X + b.X) (a.Y + b.Y) }
        }
        box = Box (Dog "c" 2)
        Console.WriteLine box.Value.Age + box.Take.Age
        text = box.Map { d => d.Name }
        Console.WriteLine text.Value.Length
        named = Named "n" (Vec 1.0 2.0)
        Console.WriteLine named.Item.X
        sum = (Vec 1.0 2.0) + named.Item
        Console.WriteLine sum.Y
        vecs = Vec[3]
        vecs[0] = sum
        Console.WriteLine vecs[0].X
        table = ["a": Vec 3.0 4.0]
        Console.WriteLine table["a"].Y + (sum + table["a"]).X
        maybe = (pets[0] -> Dog)
        if maybe != null { Console.WriteLine maybe.Age }
        T Same<T> { T x => x }
        Console.WriteLine (Same sum).X
        """;

    [Fact]
    public void FollowsGenericsOperatorsAndCollections()
    {
        var document = JyunoDocument.Analyze(Code + "\n" + Generics);
        Assert.Empty(document.Diagnostics);
        int start = Code.Split('\n').Length;
        string of(int line , string word , int nth = 0) => At(document , start + line , word , nth).Symbol?.FullName ?? "?";
        Assert.Equal("Box.Value" , of(19 , "Value"));
        Assert.Equal("Dog.Age" , of(19 , "Age"));                // T = Dog
        Assert.Equal("Dog.Age" , of(19 , "Age" , 1));
        Assert.Equal("Animal.Name" , of(20 , "Name"));           // Func<T, U>의 T
        Assert.Equal("Holder.Item" , of(23 , "Item"));           // base = Holder<T>
        Assert.Equal("Vec.X" , of(23 , "X"));
        Assert.Equal("Vec.Y" , of(25 , "Y"));                    // operator+의 반환 타입
        Assert.Equal("Vec.X" , of(28 , "X"));                    // 배열의 원소
        Assert.Equal("Vec.Y" , of(30 , "Y"));                    // Dictionary의 값
        Assert.Equal("Vec.X" , of(30 , "X"));
        Assert.Equal("Dog.Age" , of(32 , "Age"));                // x -> T
        Assert.Equal("Vec.X" , of(34 , "X"));                    // 제네릭 함수
        // 타입 매개변수
        var t = At(document , start + 1 , "T").Symbol!;
        Assert.Equal(ScriptSymbolKind.TypeParameter , t.Kind);
        Assert.Equal(new[] { 1 , 1 , 2 , 3 , 4 , 5 }.Select(l => l + start) , Lines(document.Rename(document.ReferenceTo(t) , "E").Ranges));
        Assert.NotSame(t , At(document , start + 8 , "T").Symbol);
    }

    [Fact]
    public void KnowsImportedTypes()
    {
        const string lib = """
            namespace Geo {
                interface IShape { double Area }
                class Shape { Label = "shape"
                    this IShape
                    double Area { return 0.0 }
                    auto Twin { return this }
                }
            }
            """;
        string dir = Directory.CreateTempSubdirectory("jyuno-sdk-").FullName;
        var options = new AnalyzerOptions { ReadFile = path => path.EndsWith("lib.uno") ? lib : null };
        var document = JyunoDocument.Analyze("""
            import "lib.uno"
            class Circle { double r =>
                base = Geo.Shape
                R = r
                double Area { return R * R }
            }
            c = Circle 2.0
            x = c.Label + c.Twin.Label
            Geo.IShape s = c
            y = s.Area
            """ , options , Path.Combine(dir , "main.uno"));
        Assert.Empty(document.Diagnostics);
        var label = At(document , 7 , "Label" , 1).Symbol!;
        Assert.Equal("Geo.Shape.Label" , label.FullName);
        Assert.EndsWith("lib.uno" , label.File);
        Assert.Equal(2 , label.NameRange!.Value.Start.Line);
        Assert.Equal("Geo.IShape" , At(document , 8 , "IShape").Symbol!.FullName);
        Assert.Equal("Geo.IShape.Area" , At(document , 9 , "Area").Symbol!.FullName);
        // 다른 파일의 메서드를 다시 정의한 것은 여기서만 바꿀 수 없음
        Assert.Contains("lib.uno" , document.Rename(At(document , 4 , "Area") , "Size").Error);
        Assert.Contains("이 문서에서 선언한 이름만" , document.Rename(At(document , 7 , "Label") , "Size").Error);
        Assert.Equal(new[] { 3 , 4 , 4 } , Lines(document.Rename(At(document , 3 , "R") , "Radius").Ranges));
    }

    [Fact]
    public void VisibleNamesFollowTypes()
    {
        var document = JyunoDocument.Analyze(Code);
        // 메서드 안: 부모의 멤버까지 보이고, 생성자의 매개변수는 보이지 않음
        var method = document.VisibleNames(new TextPosition(18 , 8)).Where(n => n.Symbol is not null).ToDictionary(n => n.Name , n => n.Symbol!);
        Assert.Equal("Animal.Name" , method["Name"].FullName);
        Assert.Equal("Dog.Sound" , method["Sound"].FullName);
        Assert.Contains("other" , method.Keys);
        Assert.DoesNotContain("age" , method.Keys);
        var constructor = document.VisibleNames(new TextPosition(14 , 10)).Select(n => n.Name).ToList();
        Assert.Contains("age" , constructor);
        Assert.Contains("Older" , constructor);
        var top = document.VisibleNames(new TextPosition(28 , 0)).Select(n => n.Name).ToList();
        Assert.Contains("Dog" , top);
        Assert.DoesNotContain("Older" , top);
        // private은 그 타입 안에서만
        var animal = document.ScriptTypes.First(t => t.Name == "Animal");
        Assert.Contains("id" , document.MembersOf(animal , new TextPosition(10 , 40)).Select(m => m.Name));
        Assert.DoesNotContain("id" , document.MembersOf(animal , new TextPosition(18 , 8)).Select(m => m.Name));
    }

    [Theory]
    [InlineData("dog" , "Dog")]
    [InlineData("pets[0]" , "Animal")]
    [InlineData("(Dog \"x\" 1)" , "Dog")]
    [InlineData("x = pets[0]" , "Animal")]
    [InlineData("Console.WriteLine dog" , "Dog")]
    public void GuessesValuesBeforeDot(string before , string expected)
    {
        var document = JyunoDocument.Analyze(Code + "\n" + before + ".\n");
        int line = Code.Split('\n').Length;
        Assert.Equal(expected , document.GuessTypeBefore(new TextPosition(line , before.Length)).Script?.Name);
    }

    [Fact]
    public void BrokenBodiesStillBind()
    {
        // 상속이 돌아옴, 없는 부모, 같은 이름, 끝나지 않은 줄
        Assert.NotEmpty(JyunoDocument.Analyze("class A { base = B }\nclass B { base = A ; X = 1 }\na = A\ny = a.X\n").Occurrences);
        Assert.NotEmpty(JyunoDocument.Analyze("class A { base = Nope 1 ; X = 1 }\ny = A.X\ninterface I { this I }\n").Occurrences);
        Assert.NotEmpty(JyunoDocument.Analyze("class A { X = 1 ; int X = 2 }\nclass A { Y = 1 }\nauto F { return F }\nx = F.Y\n").Occurrences);
        var document = JyunoDocument.Analyze("class A { int n =>\n    Next = n\n    int Get {\n        return this.\n    }\n}\n");
        Assert.Equal(new[] { "Next" , "Get" } , document.ScriptTypes.Single().Members.Select(m => m.Name));
        Assert.Equal("A" , document.GuessTypeBefore(new TextPosition(3 , 19)).Script?.Name);
    }

    [Fact]
    public void DescribesTypesAndMembers()
    {
        var document = JyunoDocument.Analyze(Code + "\n" + Generics);
        string of(string type , string? member = null)
        {
            var symbol = document.ScriptTypes.First(t => t.Name == type);
            return (member is null ? symbol : symbol.FindMember(member)!).Declaration;
        }
        Assert.Equal("class Animal { string name =>\n    this ISound\n    Name\n    string Sound\n    void Say { int times }\n    bool Same { Animal other }\n}" , of("Animal"));
        Assert.StartsWith("struct Box<T> { T v =>\n    this ISource\n    T Value\n    T Take\n    Box<U> Map<U> { Func<T, U> f }\n    bool this[], get" , of("Box"));
        Assert.Equal("int Dog.Next, get, set" , of("Dog" , "Next"));
        Assert.Equal("void Animal.Say, int times" , of("Dog" , "Say"));
        Assert.Equal("private Animal.id" , of("Animal" , "id"));
        Assert.Contains("같은 메서드: 'Dog.Sound', 'ISound.Sound'" , document.ScriptTypes.First(t => t.Name == "Animal").FindMember("Sound")!.ToMarkdown());
    }
}
