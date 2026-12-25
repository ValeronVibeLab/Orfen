using Orfen;
using System.Windows.Documents;
using System.Windows.Media;

internal static class ChatSyntaxChecks
{
    internal static void Run()
    {
        Exception? error=null;
        var thread=new Thread(()=>{try{Check();}catch(Exception ex){error=ex;}});
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(error!=null)throw new Exception("Syntax checks failed: "+error.Message,error);
    }

    static void Check()
    {
        static void Assert(bool value,string message){if(!value)throw new Exception(message);}
        var samples=new (string Language,string Code)[]
        {
            ("py","def hello(x):\n    # comment\n    return \"hello\" + str(42)\n"),
            ("c#","public class Example { string Name = \"hello\"; }"),
            ("c","int main(void) { return 42; }"),
            ("c++","class Example { public: int value = 42; };"),
            ("js","const answer = \"hello\"; // comment\n"),
            ("ts","interface Item { value: number; }"),
            ("html","<div class=\"item\">Hello</div>"),
            ("css",".item { color: red; width: 42px; }"),
            ("json","{ \"answer\": 42, \"ok\": true }"),
            ("xaml","<Window Title=\"Hello\"><Grid /></Window>"),
            ("ps1","$value = \"hello\"\nWrite-Output $value # comment"),
            ("bash","echo \"hello\" # comment\nvalue=42"),
            ("sql","SELECT name FROM users WHERE id = 42;"),
            ("yml","name: \"hello\"\ncount: 42 # comment\n")
        };
        foreach(var (language,code) in samples)
        {
            var tokens=ChatCodeHighlighter.Highlight(code,language);
            Assert(tokens.Length>0,"No tokens for "+language);
            int end=0;
            foreach(var token in tokens)
            {
                Assert(token.Start>=end && token.Length>0 && token.Start+token.Length<=code.Length,"Invalid token "+language);
                end=token.Start+token.Length;
            }
        }
        Assert(ChatCodeHighlighter.Highlight("return 42","unknown").Length==0,"Unknown language");
        Assert(ChatCodeHighlighter.Highlight("return 42",null).Length==0,"Missing language");
        var longCode=string.Concat(Enumerable.Repeat("    return 42\r\n",11000));
        _=ChatCodeHighlighter.Highlight(longCode,"python");
        Assert(ChatCodeHighlighter.Highlight(new string('x',150001),"python").Length==0,"Large fallback");
        const string markdown="**Hello** and `code`\n\n```py\n  return 42\n```";
        var body=new ChatMessageBody();
        body.SetFormatted(markdown,new FontFamily("Segoe UI"),Brushes.White);
        Assert(body.CopyMarkdown==markdown,"Markdown changed");
        Assert(body.CopyPlainText.Contains("Hello") && body.CopyPlainText.Contains("return 42") && !body.CopyPlainText.Contains("**Hello**"),"Plain copy");
        var partial=ChatMarkdownParser.Parse("```python\n  def hello(");
        Assert(partial.Count>0,"Incomplete fence");
    }
}
