using System.Text;
using System.Text.Json.Nodes;
using JyunoSdk.LanguageServer;

namespace JyunoSdk.Tests;

public class LanguageServerTests
{
    const string Uri = "file:///test.uno";

    // 메시지를 차례대로 보내고, 서버가 보낸 메시지들을 돌려줌
    static List<JsonObject> Exchange(params JsonObject[] messages)
    {
        MemoryStream input = new();
        foreach (var message in messages.Append(Notification("exit")))
        {
            message["jsonrpc"] = "2.0";
            byte[] body = Encoding.UTF8.GetBytes(message.ToJsonString());
            input.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
            input.Write(body);
        }
        input.Position = 0;
        MemoryStream output = new();
        new JyunoLanguageServer(input , output).Run();
        output.Position = 0;
        var reader = new JsonRpcConnection(output , Stream.Null);
        List<JsonObject> result = new();
        while (reader.Read() is JsonObject message)
            result.Add(message);
        return result;
    }

    static int next_id = 100;
    static JsonObject Request(string method , JsonNode? parameters = null) => new() { ["id"] = next_id++ , ["method"] = method , ["params"] = parameters };
    static JsonObject Notification(string method , JsonNode? parameters = null) => new() { ["method"] = method , ["params"] = parameters };

    static JsonObject Initialize(JsonObject? options = null) => Request("initialize" , new JsonObject {
        ["processId"] = null ,
        ["capabilities"] = new JsonObject {
            ["textDocument"] = new JsonObject {
                ["completion"] = new JsonObject { ["completionItem"] = new JsonObject { ["snippetSupport"] = true } } ,
                ["documentSymbol"] = new JsonObject { ["hierarchicalDocumentSymbolSupport"] = true } ,
            }
        } ,
        ["initializationOptions"] = options ,
    });

    static JsonObject Open(string text , string uri = Uri) => Notification("textDocument/didOpen" , new JsonObject {
        ["textDocument"] = new JsonObject { ["uri"] = uri , ["languageId"] = "jyuno" , ["version"] = 1 , ["text"] = text }
    });

    static JsonObject At(string method , int line , int character , JsonObject? extra = null)
    {
        JsonObject p = new() {
            ["textDocument"] = new JsonObject { ["uri"] = Uri } ,
            ["position"] = new JsonObject { ["line"] = line , ["character"] = character } ,
        };
        foreach (var (key, value) in extra ?? new JsonObject())
            p[key] = value?.DeepClone();
        return Request(method , p);
    }

    static JsonNode? ResultOf(List<JsonObject> messages , JsonObject request)
    {
        int id = request["id"]!.GetValue<int>();
        var response = messages.Single(m => m["id"]?.GetValue<int>() == id);
        Assert.Null(response["error"]);
        return response["result"];
    }

    const string Code = """
        using Jyuno
        auto Add2 { x, y =>
            return x + y
        }
        namespace Game {
            void Start { Console.WriteLine "start" }
        }
        total = Add2 1 2
        Console.WriteLine total
        s = "abc"
        Game.Start
        """;

    [Fact]
    public void InitializesAndPublishesDiagnostics()
    {
        var init = Initialize();
        var messages = Exchange(init , Open("using Jyuno\nConsole.WriteLine x\n") , Request("shutdown"));
        var capabilities = ResultOf(messages , init)!["capabilities"]!;
        Assert.True(capabilities["hoverProvider"]!.GetValue<bool>());
        var published = messages.Single(m => m["method"]?.GetValue<string>() == "textDocument/publishDiagnostics");
        var diagnostic = published["params"]!["diagnostics"]!.AsArray().Single()!;
        Assert.Equal("JY2001" , diagnostic["code"]!.GetValue<string>());
        Assert.Equal(1 , diagnostic["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(18 , diagnostic["range"]!["start"]!["character"]!.GetValue<int>());
    }

    [Fact]
    public void IncrementalChangesUpdateDiagnostics()
    {
        var change = Notification("textDocument/didChange" , new JsonObject {
            ["textDocument"] = new JsonObject { ["uri"] = Uri , ["version"] = 2 } ,
            ["contentChanges"] = new JsonArray(new JsonObject {
                ["range"] = new JsonObject {
                    ["start"] = new JsonObject { ["line"] = 1 , ["character"] = 18 } ,
                    ["end"] = new JsonObject { ["line"] = 1 , ["character"] = 19 } ,
                } ,
                ["text"] = "1" ,
            }) ,
        });
        var messages = Exchange(Initialize() , Open("using Jyuno\nConsole.WriteLine x\n") , change);
        var published = messages.Where(m => m["method"]?.GetValue<string>() == "textDocument/publishDiagnostics").ToList();
        Assert.Equal(2 , published.Count);
        Assert.Empty(published[1]["params"]!["diagnostics"]!.AsArray());
    }

    [Fact]
    public void HoverShowsDeclarationsAndLibraryDocs()
    {
        var add = At("textDocument/hover" , 7 , 9);
        var write = At("textDocument/hover" , 8 , 10);
        var keyword = At("textDocument/hover" , 4 , 2);
        var messages = Exchange(Initialize() , Open(Code) , add , write , keyword);
        Assert.Contains("auto Add2, x, y" , ResultOf(messages , add)!["contents"]!["value"]!.GetValue<string>());
        string library = ResultOf(messages , write)!["contents"]!["value"]!.GetValue<string>();
        Assert.Contains("void Jyuno.Console.WriteLine, object? value" , library);
        Assert.Contains("값을 출력하고" , library);
        Assert.Contains("**namespace**" , ResultOf(messages , keyword)!["contents"]!["value"]!.GetValue<string>());
    }

    [Fact]
    public void HoverShowsTripleSlashDocumentation()
    {
        const string code = """
            using Jyuno
            /// 두 수를 **더합니다**.
            /// 둘째 줄
            auto Add2 { x, y =>
                return x + y
            }
            // 일반 주석은 문서가 아님
            total = Add2 1 2
            """;
        var add = At("textDocument/hover" , 7 , 9);
        var total = At("textDocument/hover" , 7 , 2);
        var messages = Exchange(Initialize() , Open(code) , add , total);
        string text = ResultOf(messages , add)!["contents"]!["value"]!.GetValue<string>();
        Assert.Contains("auto Add2, x, y" , text);
        Assert.Contains("두 수를 **더합니다**.\n둘째 줄" , text);
        Assert.DoesNotContain("일반 주석" , ResultOf(messages , total)!["contents"]!["value"]!.GetValue<string>());
    }

    static List<string> Labels(JsonNode? result) => result!["items"]!.AsArray().Select(i => i!["label"]!.GetValue<string>()).ToList();

    [Fact]
    public void CompletesNamesMembersAndKeywords()
    {
        string code = Code + "\nConsole.\ns.\nGame.\nx = :\n";
        var console = At("textDocument/completion" , 11 , 8);
        var value = At("textDocument/completion" , 12 , 2);
        var game = At("textDocument/completion" , 13 , 5);
        var function_value = At("textDocument/completion" , 14 , 5);
        var inside = At("textDocument/completion" , 2 , 4);
        var messages = Exchange(Initialize() , Open(code) , console , value , game , function_value , inside);
        Assert.Equal(new[] { "ReadLine" , "Write" , "WriteLine" } , Labels(ResultOf(messages , console)).Order());
        var members = Labels(ResultOf(messages , value));
        Assert.Contains("Length" , members);
        Assert.Contains("Trim" , members);
        Assert.DoesNotContain("Add" , members);
        Assert.Equal(new[] { "Start" } , Labels(ResultOf(messages , game)));
        var functions = Labels(ResultOf(messages , function_value));
        Assert.Contains("Add2" , functions);
        Assert.DoesNotContain("total" , functions);
        var names = Labels(ResultOf(messages , inside));
        Assert.Contains("x" , names);
        Assert.Contains("total" , names);
        Assert.Contains("Console" , names);
        Assert.Contains("while" , names);
        Assert.Contains("while { }" , names);
    }

    [Fact]
    public void SignatureHelpCountsArguments()
    {
        string code = Code + "\nMath.Max 1 \nAdd2 1 (x + 2) \ns.Replace \"a\" \n";
        var max = At("textDocument/signatureHelp" , 11 , 11);
        var add = At("textDocument/signatureHelp" , 12 , 15);
        var replace = At("textDocument/signatureHelp" , 13 , 14);
        var messages = Exchange(Initialize() , Open(code) , max , add , replace);
        Assert.Equal(1 , ResultOf(messages , max)!["activeParameter"]!.GetValue<int>());
        Assert.Equal("T Jyuno.Math.Max, T a, T b" , ResultOf(messages , max)!["signatures"]![0]!["label"]!.GetValue<string>());
        Assert.Equal(2 , ResultOf(messages , add)!["activeParameter"]!.GetValue<int>());
        // s.Replace: 첫 매개변수는 s
        Assert.Equal(2 , ResultOf(messages , replace)!["activeParameter"]!.GetValue<int>());
    }

    [Fact]
    public void NavigatesAndRenames()
    {
        var definition = At("textDocument/definition" , 10 , 6);
        var references = At("textDocument/references" , 7 , 2 , new JsonObject { ["context"] = new JsonObject { ["includeDeclaration"] = true } });
        var highlight = At("textDocument/documentHighlight" , 2 , 11);
        var rename = At("textDocument/rename" , 1 , 6 , new JsonObject { ["newName"] = "Sum" });
        var bad_rename = At("textDocument/rename" , 1 , 6 , new JsonObject { ["newName"] = "while" });
        var library_rename = At("textDocument/prepareRename" , 8 , 10);
        var messages = Exchange(Initialize() , Open(Code) , definition , references , highlight , rename , bad_rename , library_rename);
        var location = ResultOf(messages , definition)!;
        Assert.Equal(5 , location["range"]!["start"]!["line"]!.GetValue<int>());
        Assert.Equal(9 , location["range"]!["start"]!["character"]!.GetValue<int>());
        Assert.Equal(2 , ResultOf(messages , references)!.AsArray().Count);
        Assert.Equal(2 , ResultOf(messages , highlight)!.AsArray().Count);
        var edits = ResultOf(messages , rename)!["changes"]![Uri]!.AsArray();
        Assert.Equal(2 , edits.Count);
        Assert.All(edits , e => Assert.Equal("Sum" , e!["newText"]!.GetValue<string>()));
        int id = bad_rename["id"]!.GetValue<int>();
        Assert.NotNull(messages.Single(m => m["id"]?.GetValue<int>() == id)["error"]);
        Assert.Null(ResultOf(messages , library_rename));
    }

    [Fact]
    public void SymbolsFoldingFormattingAndTokens()
    {
        var symbols = Request("textDocument/documentSymbol" , new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } });
        var folding = Request("textDocument/foldingRange" , new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } });
        var formatting = Request("textDocument/formatting" , new JsonObject {
            ["textDocument"] = new JsonObject { ["uri"] = Uri } ,
            ["options"] = new JsonObject { ["tabSize"] = 2 , ["insertSpaces"] = true } ,
        });
        var tokens = Request("textDocument/semanticTokens/full" , new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } });
        var messages = Exchange(Initialize() , Open(Code) , symbols , folding , formatting , tokens);
        var roots = ResultOf(messages , symbols)!.AsArray().Select(s => s!["name"]!.GetValue<string>()).ToList();
        Assert.Equal(new[] { "Game" , "Add2" , "total" , "s" } , roots);
        var game = ResultOf(messages , symbols)!.AsArray().First()!;
        Assert.Equal("Start" , game["children"]![0]!["name"]!.GetValue<string>());
        Assert.Contains(ResultOf(messages , folding)!.AsArray() , r => r!["startLine"]!.GetValue<int>() == 1 && r["endLine"]!.GetValue<int>() == 2);
        string formatted = ResultOf(messages , formatting)![0]!["newText"]!.GetValue<string>().ReplaceLineEndings("\n");
        Assert.Contains("\n  return x + y\n" , formatted);
        var data = ResultOf(messages , tokens)!["data"]!.AsArray();
        Assert.Equal(0 , data.Count % 5);
        Assert.True(data.Count > 50);
    }

    [Fact]
    public void SupportsEnumsAndSwitch()
    {
        const string code = """
            using Jyuno
            enum Num {
                One = 1
                2 = Two
            }
            auto Name { constexpr Num n => switch n [
                Num.One => "one"
                "more"
            ] }
            x = Num.
            switch Name\u0020
            """;
        var completion = At("textDocument/completion" , 9 , 8);
        var hover = At("textDocument/hover" , 5 , 23);
        var member = At("textDocument/hover" , 6 , 9);
        var rename = At("textDocument/rename" , 6 , 5 , new JsonObject { ["newName"] = "Number" });
        var keyword_rename = At("textDocument/rename" , 6 , 5 , new JsonObject { ["newName"] = "switch" });
        var signature = At("textDocument/signatureHelp" , 10 , 12);
        var document = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } };
        var symbols = Request("textDocument/documentSymbol" , document.DeepClone());
        var folding = Request("textDocument/foldingRange" , document.DeepClone());
        var tokens = Request("textDocument/semanticTokens/full" , document.DeepClone());
        var messages = Exchange(Initialize() , Open(code) , completion , hover , member , rename , keyword_rename , signature , symbols , folding , tokens);

        Assert.Equal(new[] { "One" , "Two" } , Labels(ResultOf(messages , completion)));
        Assert.Contains("enum Num { One = 1, Two = 2 }" , ResultOf(messages , hover)!["contents"]!["value"]!.GetValue<string>());
        Assert.Contains("Num.One = 1" , ResultOf(messages , member)!["contents"]!["value"]!.GetValue<string>());
        // 선언, 매개변수의 타입, 케이스 ('x = Num.'은 문법 오류라서 빠짐)
        Assert.Equal(new[] { 1 , 5 , 6 } , ResultOf(messages , rename)!["changes"]![Uri]!.AsArray().Select(e => e!["range"]!["start"]!["line"]!.GetValue<int>()).Order());
        Assert.NotNull(messages.Single(m => m["id"]?.GetValue<int>() == keyword_rename["id"]!.GetValue<int>())["error"]);
        Assert.Equal("auto Name, constexpr Num n" , ResultOf(messages , signature)!["signatures"]![0]!["label"]!.GetValue<string>());

        var num = ResultOf(messages , symbols)!.AsArray().First(s => s!["name"]!.GetValue<string>() == "Num")!;
        Assert.Equal(10 , num["kind"]!.GetValue<int>());
        Assert.Equal(4 , num["range"]!["end"]!["line"]!.GetValue<int>());
        Assert.Equal(new[] { "One" , "Two" } , num["children"]!.AsArray().Select(c => c!["name"]!.GetValue<string>()));
        // switch의 케이스 목록도 접음
        Assert.Contains(ResultOf(messages , folding)!.AsArray() , r => r!["startLine"]!.GetValue<int>() == 5 && r["endLine"]!.GetValue<int>() == 7);

        var data = ResultOf(messages , tokens)!["data"]!.AsArray().Select(d => d!.GetValue<int>()).Chunk(5).ToList();
        int type(string name) => Array.IndexOf(JyunoLanguageServer.SemanticTokenTypes , name);
        Assert.Equal(3 , data.Count(d => d[3] == type("enum")));
        Assert.Equal(3 , data.Count(d => d[3] == type("enumMember")));
    }

    [Fact]
    public void SupportsClassesAndStructs()
    {
        const string code = """
            using Jyuno
            class Animal { string name =>
                private id = 1
                string Name = name
                void Say { int times, string text => Console.WriteLine Name + text + times + id }
            }
            /// 개
            class Dog { string name, int age =>
                base = Animal name
                int Age, get { age2 }, set { v => age2 = v }
                age2 = age
                void Bark {
                    Say 1 //
                    this.
                }
                void Sit { base. }
                Dog operator+ { Dog a, Dog b => Dog a.Name b.Age }
            }
            d = Dog "a" 1
            d.Say 1 //
            e = Dog "b" //
            if true { d.Name. }
            if true { d. }
            if true { (Dog "c" 1). }
            if true { unknown. }
            """;
        var self = At("textDocument/completion" , 13 , 13);
        var parent = At("textDocument/completion" , 15 , 20);
        var text = At("textDocument/completion" , 21 , 17);
        var value = At("textDocument/completion" , 22 , 12);
        var created = At("textDocument/completion" , 23 , 22);
        var unknown = At("textDocument/completion" , 24 , 18);
        var inside = At("textDocument/signatureHelp" , 12 , 14);
        var method = At("textDocument/signatureHelp" , 19 , 8);
        var constructor = At("textDocument/signatureHelp" , 20 , 12);
        var definition = At("textDocument/definition" , 16 , 43);
        var hover = At("textDocument/hover" , 18 , 5);
        var rename = At("textDocument/rename" , 4 , 62 , new JsonObject { ["newName"] = "Title" });
        var operator_rename = At("textDocument/prepareRename" , 16 , 10);
        var document = new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = Uri } };
        var symbols = Request("textDocument/documentSymbol" , document.DeepClone());
        var tokens = Request("textDocument/semanticTokens/full" , document.DeepClone());
        var messages = Exchange(Initialize() , Open(code) , self , parent , text , value , created , unknown , inside , method , constructor , definition , hover , rename , operator_rename , symbols , tokens);

        Assert.Equal(new[] { "Age" , "Bark" , "Name" , "Say" , "Sit" , "age2" } , Labels(ResultOf(messages , self)).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "Name" , "Say" } , Labels(ResultOf(messages , parent)).Order(StringComparer.Ordinal));
        Assert.Contains("Trim" , Labels(ResultOf(messages , text)));
        Assert.DoesNotContain("Say" , Labels(ResultOf(messages , text)));
        Assert.Equal(Labels(ResultOf(messages , self)) , Labels(ResultOf(messages , value)));
        Assert.Equal(Labels(ResultOf(messages , self)) , Labels(ResultOf(messages , created)));
        Assert.Contains("Bark" , Labels(ResultOf(messages , unknown)));
        Assert.DoesNotContain("id" , Labels(ResultOf(messages , unknown)));

        foreach (var request in new[] { inside , method })
        {
            var help = ResultOf(messages , request)!;
            Assert.Equal("void Animal.Say, int times, string text" , help["signatures"]![0]!["label"]!.GetValue<string>());
            Assert.Equal(1 , help["activeParameter"]!.GetValue<int>());
        }
        Assert.Equal("Dog, string name, int age" , ResultOf(messages , constructor)!["signatures"]![0]!["label"]!.GetValue<string>());
        Assert.Equal(3 , ResultOf(messages , definition)!["range"]!["start"]!["line"]!.GetValue<int>());
        string described = ResultOf(messages , hover)!["contents"]!["value"]!.GetValue<string>();
        Assert.Contains("class Dog { string name, int age =>\n    base = Animal\n    int Age, get, set\n" , described);
        Assert.Contains("개" , described);
        Assert.Equal(new[] { 3 , 4 , 16 } , ResultOf(messages , rename)!["changes"]![Uri]!.AsArray().Select(e => e!["range"]!["start"]!["line"]!.GetValue<int>()).Order());
        Assert.Null(ResultOf(messages , operator_rename));

        var dog = ResultOf(messages , symbols)!.AsArray().First(s => s!["name"]!.GetValue<string>() == "Dog")!;
        Assert.Equal(5 , dog["kind"]!.GetValue<int>());
        Assert.Equal((7 , 17) , (dog["range"]!["start"]!["line"]!.GetValue<int>() , dog["range"]!["end"]!["line"]!.GetValue<int>()));
        Assert.Equal(new[] { ("Age" , 7) , ("age2" , 8) , ("Bark" , 6) , ("Sit" , 6) , ("operator+" , 25) } , dog["children"]!.AsArray().Select(c => (c!["name"]!.GetValue<string>() , c["kind"]!.GetValue<int>())));

        var data = ResultOf(messages , tokens)!["data"]!.AsArray().Select(d => d!.GetValue<int>()).Chunk(5).ToList();
        int type(string name) => Array.IndexOf(JyunoLanguageServer.SemanticTokenTypes , name);
        Assert.Equal(9 , data.Count(d => d[3] == type("class")));
        Assert.Contains(data , d => d[3] == type("method"));
        Assert.Contains(data , d => d[3] == type("property"));
        Assert.Equal(2 , data.Count(d => d[3] == type("keyword") && d[2] == 3));    // get, set
    }

    [Fact]
    public void QuickFixAddsUsing()
    {
        var action = Request("textDocument/codeAction" , new JsonObject {
            ["textDocument"] = new JsonObject { ["uri"] = Uri } ,
            ["range"] = new JsonObject {
                ["start"] = new JsonObject { ["line"] = 0 , ["character"] = 0 } ,
                ["end"] = new JsonObject { ["line"] = 0 , ["character"] = 7 } ,
            } ,
            ["context"] = new JsonObject { ["diagnostics"] = new JsonArray() } ,
        });
        var messages = Exchange(Initialize() , Open("Console.WriteLine 1\n") , action);
        var fix = ResultOf(messages , action)!.AsArray().First()!;
        Assert.Equal("using Jyuno 추가" , fix["title"]!.GetValue<string>());
        Assert.Equal("using Jyuno\n" , fix["edit"]!["changes"]![Uri]![0]!["newText"]!.GetValue<string>());
    }

    [Fact]
    public void SettingsChangeLibraries()
    {
        var messages = Exchange(
            Initialize(new JsonObject { ["libraries"] = "all" , ["hostFunctions"] = new JsonArray("Game.Spawn") }) ,
            Open("using Jyuno\nt = Thread { Game.Spawn 1 }\n"));
        var published = messages.Last(m => m["method"]?.GetValue<string>() == "textDocument/publishDiagnostics");
        Assert.Empty(published["params"]!["diagnostics"]!.AsArray());
    }

    [Fact]
    public void ImportUsesOpenDocument()
    {
        string folder = Directory.CreateTempSubdirectory("jyuno-lsp-").FullName;
        string lib = new System.Uri(Path.Combine(folder , "lib.uno")).AbsoluteUri;
        string main = new System.Uri(Path.Combine(folder , "main.uno")).AbsoluteUri;
        var definition = Request("textDocument/definition" , new JsonObject {
            ["textDocument"] = new JsonObject { ["uri"] = main } ,
            ["position"] = new JsonObject { ["line"] = 1 , ["character"] = 6 } ,
        });
        var messages = Exchange(Initialize() , Open("auto Twice { x => return x * 2 }\n" , lib) , Open("import \"lib.uno\"\nx = Twice 2\n" , main) , definition);
        var last = messages.Last(m => m["method"]?.GetValue<string>() == "textDocument/publishDiagnostics" && m["params"]!["uri"]!.GetValue<string>() == main);
        Assert.Empty(last["params"]!["diagnostics"]!.AsArray());
        Assert.Equal(lib , ResultOf(messages , definition)!["uri"]!.GetValue<string>());
    }
}
