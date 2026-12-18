using System.Collections.Generic;
using NUnit.Framework;
using Tiny.Runtime;
using static Tiny.Compiler.Tests.RunUtil;

namespace Tiny.Compiler.Tests
{
    public enum Element { Fire = 1, Water = 2, Earth = 5, All = 9 }

    public enum Size : byte { Small, Big }

    public class EnumTestLang : TinyLang
    {
        protected override void Define(TinyLangBuilder b)
        {
            b.AddEnum<Element>();
            b.AddType<Size>();
            b.AddFunction("Weakness", (Element e) => e == Element.Fire ? Element.Water : Element.Fire);
        }
    }

    public class EnumTests
    {
        static TinyLang Lang => TinyLang.Get<EnumTestLang>();

        static object Out(string source, params object[] inputs) => RunOk(source, Lang.Schema, inputs).outputs[0];

        static CompileResult Compile(string source) => TestUtil.Method(source, Lang.Schema);

        [Test]
        public void ValuesCompareAndShowTheirName()
        {
            Assert.That(Out("out string o\nElement e = Element.Water\no = alloc \"\" + e + \" \" + (e == Element.Water) + \" \" + (e != Element.Water)"),
                Is.EqualTo("Water true false"));
        }

        [Test]
        public void ValueAndIntConversion()
        {
            Assert.That(Out("out int o\no = Element.Earth.Value * 10 + Element(2).Value"), Is.EqualTo(52));
            Assert.That(Out("out int o\no = Size(1).Value"), Is.EqualTo(1));
        }

        [Test]
        public void AnUndefinedIntIsARuntimeError()
        {
            MethodResult r = Run("out Element o\no = Element(3)", Lang.Schema);
            Assert.That(r.status, Is.EqualTo(ExecutionStatus.Failed));
            Assert.That(r.error.ToString(), Does.Contain("Element has no value 3"));
        }

        [Test]
        public void TheDefaultIsTheFirstValue()
        {
            Assert.That(Out("out Element o\nElement e\no = e"), Is.EqualTo(Element.Fire));
        }

        [Test]
        public void AllListsTheValuesAndAValueMayBeCalledAll()
        {
            Assert.That(Out("out string o\nfor (Element e in Element.All())\n\to += alloc e + \" \"\no += alloc Element.All"), Is.EqualTo("Fire Water Earth All All"));
        }

        [Test]
        public void InputsOutputsFunctionsAndCollections()
        {
            Assert.That(Out("in Element e\nout Element o\nmap<Element, int> m = alloc [Element.Fire: 1]\nlist<Element> l = alloc [e]\no = m.ContainsKey(l[0]) ? Weakness(e) : e", Element.Fire),
                Is.EqualTo(Element.Water));
        }

        [Test]
        public void EnumValuesAreInputDefaults()
        {
            Assert.That(Out("in Element e = Element.Earth\nin list<Element> l = alloc [Element.Fire, Element.All]\nout string o\no = alloc e + \" \" + l"), Is.EqualTo("Earth [Fire, All]"));
            TestUtil.AssertError(Compile("in int e = Element.Fire.Value"), "default must be a literal");
        }

        [Test]
        public void HostRunPassesEnums()
        {
            Dictionary<string, object> vars = new() { ["e"] = Element.Earth };
            Lang.Run("in Element e\nout Element o\no = Weakness(e)", vars);
            Assert.That(vars["o"], Is.EqualTo(Element.Fire));
        }

        [Test]
        public void NoOrderingOrArithmetic()
        {
            TestUtil.AssertError(Compile("out bool o\no = Element.Fire < Element.Water"), "<");
            TestUtil.AssertError(Compile("out int o\no = Element.Fire + 1"), "+");
            TestUtil.AssertError(Compile("out Element o\no = 1"), "Element");
        }

        [Test]
        public void ValuesAreWrittenWithTheirType()
        {
            TestUtil.AssertError(Compile("out Element o\no = Fire"), "Unknown name 'Fire'");
            TestUtil.AssertError(Compile("out Element o\no = Element"), "Element.Fire");
            TestUtil.AssertError(Compile("out Element o\no = Element.Air"), "Element has no value 'Air'");
            TestUtil.AssertError(Compile("out Element o\no = o.Water"), "write Element.Water");
            TestUtil.AssertError(Compile("out int o\no = Element.Value"), "Element has no value 'Value'");
            TestUtil.AssertError(Compile("out int o\nElement e\no = e.All().Count"), "write Element.All()");
            TestUtil.AssertError(Compile("out int o\nElement.Fire = Element.Water"), "read-only");
        }
    }
}
