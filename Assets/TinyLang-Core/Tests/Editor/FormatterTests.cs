using NUnit.Framework;

namespace Tiny.Compiler.Tests
{
    public class FormatterTests
    {
        [TestCase("int x=a+b*  2", "int x = a + b * 2")]
        [TestCase("x+=  1", "x += 1")]
        [TestCase("x ++", "x++")]
        [TestCase("y = - x", "y = -x")]
        [TestCase("y = 2^-1", "y = 2 ^ -1")]
        [TestCase("b = ! done&ok", "b = !done & ok")]
        [TestCase("v = Min( a ,b )", "v = Min(a, b)")]
        [TestCase("t . LookAt ( p )", "t.LookAt(p)")]
        [TestCase("b = e==.Off", "b = e == .Off")]
        [TestCase("r = c?.On:.Off", "r = c ? .On : .Off")]
        [TestCase("F( .On,.Off )", "F(.On, .Off)")]
        [TestCase("f=.5", "f = .5")]
        [TestCase("if(a<b)break", "if (a < b) break")]
        [TestCase("else  if (a)", "else if (a)")]
        [TestCase("for(int i=1;i<=n;i++)", "for (int i = 1; i <= n; i++)")]
        [TestCase("f = (int)x", "f = (int) x")]
        [TestCase("r = c?a:b", "r = c ? a : b")]
        [TestCase("pair<string,int> p = \"a\" :1", "pair<string, int> p = \"a\": 1")]
        [TestCase("map<string, list<int> > m = alloc [\"a\":[1,2]]", "map<string, list<int>> m = alloc [\"a\": [1, 2]]")]
        [TestCase("r = c ? (\"a\": 1) : (\"b\": 2)", "r = c ? (\"a\": 1) : (\"b\": 2)")]
        [TestCase("x = list [ i ]", "x = list[i]")]
        [TestCase("in  int   x", "in int x")]
        [TestCase("wait  seconds   2", "wait seconds 2")]
        [TestCase("stop a,b", "stop a, b")]
        [TestCase("Vector2 v=(1,2)", "Vector2 v = (1, 2)")]
        public void Spacing(string code, string formatted) =>
            Assert.That(Formatter.Format(code), Is.EqualTo(formatted));

        [Test]
        public void KeepsIndentationStringsAndComments()
        {
            string code = "if (a)\n\tx=1   // set  it\n\ts = \"a  +  b\"\n\t/* a  b */ y=2";
            Assert.That(Formatter.Format(code), Is.EqualTo("if (a)\n\tx = 1 // set  it\n\ts = \"a  +  b\"\n\t/* a  b */ y = 2"));
        }

        [Test]
        public void TrailingSpacesGoAndBlankLinesCollapse()
        {
            string code = "x = 1  \n\t\n\n\ny = 2\n\n";
            Assert.That(Formatter.Format(code), Is.EqualTo("x = 1\n\ny = 2\n"));
        }

        [Test]
        public void KeepsContinuationLines()
        {
            string code = "s = \"a\" +\n\t\"b\"";
            Assert.That(Formatter.Format(code), Is.EqualTo(code));
        }

        [Test]
        public void FormattedCodeStaysTheSame()
        {
            string code = "in float speed\nout Vector2 dir = (1, 0)\nfor (pair<string k, int v> p in m)\n\tlog k + \": \" + v";
            Assert.That(Formatter.Format(code), Is.EqualTo(code));
        }
    }
}
