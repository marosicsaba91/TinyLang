using System.Linq;
using NUnit.Framework;
using static Tiny.Compiler.Tests.TestUtil;

namespace Tiny.Compiler.Tests
{
    public class TypeCheckerTests
    {
        /// <summary>The first statement that is not an in / out row's line.</summary>
        static Statement FirstCode(CompileResult r) => r.Script.statements.First(s => !(s is RowStatement));

        // ---- Declarations and scoping -------------------------------------------------------

        [Test]
        public void DeclareBeforeUse()
        {
            CompileResult r = Method("out int result = 0\nresult = bonus * 2\nint bonus = 3");
            AssertError(r, "'bonus' is used before it is declared", 2, 10);
        }

        [Test]
        public void UseBeforeDeclareGivesNoExtraUnusedWarning()
        {
            CompileResult r = Coroutine("Flash(lamp, 1)\nlink ILight lamp");
            Assert.That(r.Diagnostics.Count, Is.EqualTo(1), Dump(r));
        }

        [Test]
        public void AnInitializerMayUseTheVariableItself()
        {
            // Values are kept between runs: "int x = x + 1" reads what x holds (default(T) at first).
            AssertClean(Method("out int o = 0\nint x = x + 1\no = x"));
        }

        [Test]
        public void UnknownName()
        {
            AssertSingleError(Method("float f = nope\nlog alloc \"\" + \" \" + f"), "Unknown name 'nope'", 1, 11);
        }

        [Test]
        public void ShadowingAGlobalIsAnError()
        {
            CompileResult r = Coroutine("link ITimeSetting time");
            AssertError(r, "'time' is already a global");
        }

        [Test]
        public void ShadowingAnOuterVariableIsAnError()
        {
            CompileResult r = Method("out int n = 0\nint a = 1\nif (true)\n\tint a = 2\n\tn = a\nn += a");
            AssertError(r, "'a' is already declared in an outer block on line 2", 4, 6);
        }

        [Test]
        public void ShadowingAHeaderRowIsAnError()
        {
            AssertError(Method("in int a = 1\nfloat a = 2"), "'a' is already declared on line 1");
        }

        [Test]
        public void DuplicateInSameScope()
        {
            AssertError(Method("int a = 1\nint a = 2"), "'a' is already declared on line 1");
        }

        [Test]
        public void TypeNameAsVariableName()
        {
            AssertError(Method("int float = 1"), "'float' is a type name");
        }

        [Test]
        public void BlockVariablesAreNotVisibleAfterTheBlock()
        {
            CompileResult r = Method("out int n = 0\nif (true)\n\tint a = 2\n\tn = a\nn = a");
            AssertSingleError(r, "'a' is not visible here", 5, 5);
        }

        [Test]
        public void SiblingBlocksMayReuseNames()
        {
            AssertClean(Method("out int n = 0\nif (true)\n\tint a = 1\n\tn = a\nelse\n\tint a = 2\n\tn = a"));
        }

        [Test]
        public void NameMayBeReusedAfterItsBlockEnded()
        {
            AssertClean(Method("out int n = 0\nif (true)\n\tint a = 1\n\tn = a\nint a = 5\nn += a"));
        }

        [Test]
        public void IncrementAndDecrementWorkOnIntAndFloat()
        {
            AssertClean(Method("out int n = 0\nout float f = 0\nn++\nf--\nfor (int i = 0; i < 3; i++)\n\tn--"));
        }

        [TestCase("string s = \"a\"\ns++", "'++' works only on int and float variables, but 's' is a string")]
        [TestCase("bool b = true\nb--", "'--' works only on int and float variables, but 'b' is a bool")]
        [TestCase("Vector2 v = (1, 2)\nv++", "'++' works only on int and float variables, but 'v' is a Vector2")]
        [TestCase("time++", "'time' is a read-only global")]
        public void IncrementAndDecrementOnOtherTypesAreErrors(string code, string message)
        {
            AssertError(Method(code), message);
        }

        [Test]
        public void ForLoopVariableIsScopedToTheLoop()
        {
            CompileResult r = Method("out int n = 0\nfor (int i = 0; i < 3; i += 1)\n\tn += i\nn = i");
            AssertSingleError(r, "'i' is not visible here", 4, 5);
        }

        [Test]
        public void ForBodyCannotShadowLoopVariable()
        {
            CompileResult r = Method("out int n = 0\nfor (int i = 0; i < 3; i += 1)\n\tint i = 2\n\tn += i");
            AssertError(r, "'i' is already declared in an outer block");
        }

        [Test]
        public void TwoLoopsMayUseTheSameCounterName()
        {
            AssertClean(Method("out int n = 0\nfor (int i = 0; i < 3; i += 1)\n\tn += i\nfor (int i = 0; i < 3; i += 1)\n\tn += i"));
        }

        [Test]
        public void AssigningAGlobalIsAnError()
        {
            AssertSingleError(Method("time = 3"), "'time' is a read-only global");
        }

        [Test]
        public void UnknownType()
        {
            AssertSingleError(Method("Foo x = 1"), "Unknown type 'Foo'", 1, 1);
            AssertError(Method("var x = 1"), "'var' is not supported");
            AssertError(Method("double x = 1"), "TinyLang uses float");
        }

        [Test]
        public void ErrorTypedVariableDoesNotCascade()
        {
            CompileResult r = Method("out float o = 0\nFoo x = 1\no = x * 2 + Attack(x)");
            AssertSingleError(r, "Unknown type 'Foo'");
        }

        [Test]
        public void DeclarationWithoutInitializer()
        {
            AssertClean(Method("out float o = 0\nfloat f\no = f"));
        }

        [Test]
        public void UnusedVariableWarning()
        {
            CompileResult r = Method("int unused = 1");
            AssertOk(r);
            AssertWarning(r, "'unused' is never used");
        }

        [Test]
        public void UnusedWarningCanBeTurnedOff()
        {
            CompileResult r = TinyCompiler.Compile("int unused = 1", TestTinyLang_Combat(),
                new()
	                { warnUnusedVariables = false });
            AssertClean(r);
        }

        [Test]
        public void HeaderRowsAreNotWarnedAsUnused()
        {
            AssertClean(Method("in int a = 1\nout int b = 2"));
        }

        // ---- Types and conversions ----------------------------------------------------------

        [Test]
        public void IntConvertsToFloat()
        {
            CompileResult r = Method("out float o = 0\nfloat f = 5\no = f + 1");
            AssertClean(r);
            VariableDeclaration decl = (VariableDeclaration)FirstCode(r);
            Assert.That(decl.initializer.type, Is.EqualTo(TinyType.@int));
            Assert.That(decl.initializer.convertedType, Is.EqualTo(TinyType.@float));
        }

        [Test]
        public void FloatDoesNotConvertToInt()
        {
            AssertSingleError(Method("out int o = 0\no = 2.5"), "Cannot convert float to int", 2, 5);
        }

        [Test]
        public void TypeMismatches()
        {
            AssertSingleError(Method("out string o = \"\"\no = 3"), "Cannot convert int to string");
            AssertSingleError(Method("out bool o = false\no = 1"), "Cannot convert int to bool");
            AssertSingleError(Method("out int o = 0\no = true"), "Cannot convert bool to int");
        }

        [Test]
        public void IntArithmeticStaysInt()
        {
            CompileResult r = Method("out int o = 0\no = 7 / 2 + 7 % 2 * 3 - 1");
            AssertClean(r);
        }

        [Test]
        public void MixedArithmeticIsFloat()
        {
            CompileResult r = Method("out int o = 0\no = 7 / 2.0");
            AssertSingleError(r, "Cannot convert float to int");
        }

        [Test]
        public void Comparisons()
        {
            AssertClean(Method("out bool o = false\no = 1 < 2.5 & 3 >= 3 | 1 != 2 & 1.0 == 1"));
            AssertSingleError(Method("out bool o = false\no = \"a\" < \"b\""), "Operator '<' can't be applied to string and string");
            AssertClean(Method("out bool o = false\no = \"a\" == \"b\""));
            AssertSingleError(Method("out bool o = false\no = \"a\" == 1"), "Operator '==' can't be applied to string and int");
        }

        [Test]
        public void LogicNeedsBool()
        {
            AssertSingleError(Method("out bool o = false\no = 1 & true"), "'&' needs bool values on both sides, not int and bool");
            AssertSingleError(Method("out bool o = false\no = !3"), "'!' needs a bool");
            AssertClean(Method("out bool o = false\no = !(1 < 2) & true | false"));
        }

        [Test]
        public void StringConcatenation()
        {
            CompileResult r = Method("in int wave = 1\nout string o = \"\"\no = alloc \"Wave \" + wave + \" at \" + 1.5 + \" \" + true\no += alloc 3\no += alloc \"!\"");
            AssertClean(r);
            Assignment a = (Assignment)FirstCode(r);
            BinaryExpression b = (BinaryExpression)a.value;
            Assert.That(b.isStringConcat, Is.True);
            Assert.That(b.type, Is.EqualTo(TinyType.@string));
        }

        [Test]
        public void NumberPlusNumberThenStringIsArithmeticFirst()
        {
            // Same as C#: 1 + 2 + "x" is "3x".
            CompileResult r = Method("out string o = \"\"\no = alloc 1 + 2 + \"x\"");
            AssertClean(r);
            BinaryExpression b = (BinaryExpression)((Assignment)FirstCode(r)).value;
            BinaryExpression left = (BinaryExpression)b.left;
            Assert.That(left.isStringConcat, Is.False);
            Assert.That(left.type, Is.EqualTo(TinyType.@int));
        }

        [Test]
        public void StringMinusIsAnError()
        {
            AssertSingleError(Method("out string o = \"\"\no -= \"a\""), "Operator '-=' can't be applied to string and string");
        }

        [Test]
        public void PowerTypeFollowsTheOperandTypes()
        {
            AssertClean(Method("in int n = 2\nout int o = 0\no = n ^ 3 + 2 ^ n + 2 ^ -1"));
            AssertSingleError(Method("out int o = 0\no = 2 ^ 0.5"), "Cannot convert float to int");
            AssertSingleError(Method("out bool b = false\nb = b ^ 2 > 1"), "Operator '^' can't be applied to bool and int");
        }

        [Test]
        public void Casts()
        {
            AssertClean(Method("in float f = 2.5\nout int o = 0\no = (int)f + (int) -f + (int)(f * 2) + Round(f) + Floor(f) + Ceil(f)"));
            AssertClean(Method("in int n = 2\nout float o = 0\no = (float)n / 3"));
            AssertSingleError(Method("in float f = 2.5\nout int o = 0\no = (float)f"), "Cannot convert float to int");
            AssertSingleError(Method("out int o = 0\no = (int)\"3\""), "Can't cast a string to int");
        }

        [Test]
        public void Conditional()
        {
            AssertClean(Method("in bool h = false\nout int o = 0\no = 10 + (h ? 8 : 4)"));
            AssertClean(Method("in bool h = false\nout float o = 0\no = h ? 1 : 2.5"));
            AssertSingleError(Method("in bool h = false\nout int o = 0\no = h ? 1 : 2.5"), "Cannot convert float to int");
            AssertSingleError(Method("in bool h = false\nout int o = 0\no = h ? 1 : \"x\""), "different types: int and string");
            AssertSingleError(Method("out int o = 0\no = 1 ? 2 : 3"), "condition of '?:' must be a bool");
        }

        [Test]
        public void CompoundAssignment()
        {
            AssertClean(Method("out float f = 0\nf += 1\nf -= 0.5\nf *= 2\nf /= 3\nf ^= -2"));
            AssertClean(Method("out int i = 0\ni += 1\ni -= 2\ni *= 3\ni /= 4\ni ^= 2"));
            AssertSingleError(Method("out int i = 0\ni ^= 0.5"), "gives a float, which can't be stored in an int");
            AssertSingleError(Method("out int i = 0\ni += 1.5"), "gives a float, which can't be stored in an int");
            AssertSingleError(Method("out bool b = false\nb += 1"), "Operator '+=' can't be applied to bool and int");
        }

        [Test]
        public void IfAndWhileConditionsMustBeBool()
        {
            AssertSingleError(Method("out int o = 0\nif (o)\n\to = 1"), "The condition of 'if' must be a bool, not an int", 2, 5);
            AssertSingleError(Method("out int o = 0\nwhile (\"x\")\n\to = 1"), "The condition of 'while' must be a bool");
            AssertSingleError(Method("out int o = 0\nfor (int i = 0; i; i += 1)\n\to = i"), "The condition of 'for' must be a bool");
        }

        [Test]
        public void NameOfFunctionOrTypeUsedAsValue()
        {
            AssertError(Method("out float o = 0\no = Max"), "'Max' is a function: call it with ( )");
            AssertError(Method("out float o = 0\no = float"), "'float' is a type, not a value");
        }

        // ---- Vector literals ----------------------------------------------------------------

        [Test]
        public void VectorLiteralsAreTypedFromTheirTarget()
        {
            CompileResult r = Method("out float o = 0\nVector2 v = (5, 5.25)\nVector3 p = (1, 2, 3)\no = v.x + v.y\nif (p == (1, 2, 3))\n\to = 1");
            AssertClean(r);
            VectorExpression v = (VectorExpression)((VariableDeclaration)FirstCode(r)).initializer;
            Assert.That(v.type.name, Is.EqualTo("Vector2"));
            Assert.That(v.constructor.type.name, Is.EqualTo("Vector2"));
            Assert.That(v.elements[0].convertedType, Is.EqualTo(TinyType.@float));
        }

        [Test]
        public void ParenthesizedNumberIsNotAVector()
        {
            AssertClean(Method("out int o = 0\no = (5)"));
        }

        [Test]
        public void VectorLiteralArityMustMatch()
        {
            AssertSingleError(Method("Vector2 v = (1, 2, 3)\nlog alloc \"\" + \" \" + v.x"), "Can't make a Vector2 from this vector literal of 3 values");
            AssertSingleError(Method("int v = (1, 2)\nlog alloc \"\" + \" \" + v"), "A vector literal can't be an int");
        }

        [Test]
        public void VectorLiteralWithoutTargetIsAnError()
        {
            AssertSingleError(Method("out string o = \"\"\no = \"v\" + (1, 2)"), "type of this vector literal is unknown here");
        }

        [Test]
        public void VectorLiteralInConditionalTakesTheTarget()
        {
            CompileResult r = Method("in bool h = false\nout Vector2 o = (0, 0)\no = h ? (1, 2) : (3, 4)");
            AssertClean(r);
            ConditionalExpression c = (ConditionalExpression)((Assignment)FirstCode(r)).value;
            Assert.That(c.type.name, Is.EqualTo("Vector2"));
            Assert.That(((VectorExpression)c.whenTrue).constructor, Is.Not.Null);
        }

        [Test]
        public void VectorLiteralElementsMustBeNumbers()
        {
            AssertSingleError(Method("Vector2 v = (1, \"a\")\nlog alloc \"\" + \" \" + v.x"), "Can't make a Vector2");
        }

        [Test]
        public void CustomValueTypeWithConstructorAndOperators()
        {
            LanguageSchema lang = TestTinyLang_Combat();
            TinyType color = lang.AddValueType("Color");
            lang.AddConstructor(color, TinyType.@float, TinyType.@float, TinyType.@float);
            lang.AddConstructor(color, TinyType.@float, TinyType.@float, TinyType.@float, TinyType.@float);
            lang.AddOperator(BinaryOperator.Add, lang.FindType("Vector2"), lang.FindType("Vector2"), lang.FindType("Vector2"));
            lang.AddOperator(BinaryOperator.Multiply, lang.FindType("Vector2"), TinyType.@float, lang.FindType("Vector2"));
            lang.AddOperator(UnaryOperator.Negate, lang.FindType("Vector2"), lang.FindType("Vector2"));
            lang.AddFunction("Tint", TinyType.@void, color);

            CompileResult r = Method("Color c = (1, 0.5, 0, 1)\nTint(c)\nTint((1, 1, 1))", lang);
            AssertClean(r);

            r = Method("in Vector2 a = (1, 0)\nout Vector2 o = (0, 0)\no = -(a + (1, 2)) * 2\no += a", lang);
            AssertClean(r);
            BinaryExpression bin = (BinaryExpression)((Assignment)FirstCode(r)).value;
            Assert.That(bin.operatorFunction, Is.Not.Null);
            Assert.That(bin.type.name, Is.EqualTo("Vector2"));

            AssertSingleError(Method("in Vector2 a = (1, 0)\nout Vector2 o = (0, 0)\no = a - a", lang), "Operator '-' can't be applied to Vector2 and Vector2");
        }

        // ---- Calls --------------------------------------------------------------------------

        [Test]
        public void OverloadResolutionPrefersExactMatch()
        {
            CompileResult r = Method("out int o = 0\no = Max(1, 2)");
            AssertClean(r);
            CallExpression call = (CallExpression)((Assignment)FirstCode(r)).value;
            Assert.That(call.function.returnType, Is.EqualTo(TinyType.@int));

            r = Method("out float o = 0\no = Max(1, 2.5) + Clamp(o, 0, 1) + Round(o, 2) + Abs(-3)");
            AssertClean(r);
            call = (CallExpression)((BinaryExpression)((BinaryExpression)((BinaryExpression)((Assignment)FirstCode(r)).value).left).left).left;
            Assert.That(call.function.returnType, Is.EqualTo(TinyType.@float));
            Assert.That(call.arguments[0].convertedType, Is.EqualTo(TinyType.@float));
        }

        [Test]
        public void MathBasics()
        {
            AssertClean(Method("out int o = 0\no = Sign(-3) + Abs(o)"));
            AssertClean(Method("out float o = 0\no = Lerp(0, 1, Clamp01(o)) + Remap(o, 0, 1, 2, 3) + Pow(Sin(PI), 2) + Sqrt(Tan(Cos(o)))"));
            AssertSingleError(Method("in bool c = true\nout float o = 0\no = Select(c, 1, 2.5)"), "Unknown function 'Select'");
        }

        [Test]
        public void UnknownFunction()
        {
            AssertSingleError(Method("Foo(1)"), "Unknown function 'Foo'", 1, 1);
        }

        [Test]
        public void WrongArgumentCount()
        {
            AssertSingleError(Method("out float o = 0\no = Attack()"), "'Attack' takes 1 argument, but 0 were given");
        }

        [Test]
        public void NoMatchingOverloadListsTheCandidates()
        {
            Diagnostic d = AssertSingleError(Method("out float o = 0\no = Max(\"a\", 1)"), "No version of 'Max' takes (string, int)");
            Assert.That(d.Message, Does.Contain("Max(int, int) → int"));
            Assert.That(d.Message, Does.Contain("Max(float, float) → float"));
        }

        [Test]
        public void AmbiguousOverload()
        {
            LanguageSchema lang = TestTinyLang_Combat();
            lang.AddFunction("F", TinyType.@void, TinyType.@float, TinyType.@int);
            lang.AddFunction("F", TinyType.@void, TinyType.@int, TinyType.@float);
            AssertSingleError(Method("F(1, 1)", lang), "ambiguous");
        }

        [Test]
        public void VoidCallHasNoValue()
        {
            AssertSingleError(Method("in IStats s\nout float o = 0\no = Push(s, (1, 2))"), "'Push' doesn't return a value");
            AssertSingleError(Method("in IStats s\nout float o = 0\no = 1 + Push(s, (1, 2))"), "'Push' doesn't return a value");
        }

        [Test]
        public void CallingAVariableOrAConstructor()
        {
            AssertSingleError(Method("in float a = 1\na(2)"), "'a' is a variable, not a function");
            AssertOk(Method("out Vector2 o = (0, 0)\no = Vector2(1, 2)"));
            AssertSingleError(Method("out Vector2 o = (0, 0)\no = Vector2(1, 2, 3)"), "'Vector2' takes 2 arguments");
        }

        [Test]
        public void ErrorsInArgumentsDoNotCascade()
        {
            AssertSingleError(Method("out float o = 0\no = Max(nope, 1) + 2"), "Unknown name 'nope'");
        }

        [Test]
        public void ReferenceTypesArePassedToFunctions()
        {
            AssertClean(Method("in IStats target\nout float o = 0\no = Attack(target) - Armor(target)\nPush(target, (1, 0))"));
            AssertSingleError(Method("in IStats target\nout float o = 0\no = target + 1"), "Operator '+' can't be applied to IStats and int");
        }

        // ---- link ------------------------------------------------------------------------

        [Test]
        public void RefNeedsAReferenceType()
        {
            AssertSingleError(Coroutine("link int x\nlog alloc \"\" + x"), "A link row needs a reference type, or a list, set or map of one (a map's keys string, int or an enum), but 'int' is not one");
            AssertSingleError(Coroutine("link list<int> x\nlog alloc \"\" + x"), "but 'list<int>' is not one");
            AssertSingleError(Coroutine("link map<ILight, IDoor> x\nlog alloc \"\" + x"), "but 'map<ILight, IDoor>' is not one");
        }

        [Test]
        public void RefsAreListed()
        {
            CompileResult r = Coroutine("in ILight a\nlink ILight lamp\nlink IDoor door\nFlash(lamp, 1)\nwait until IsOpen(door)\nFlash(a, 2)");
            AssertClean(r);
            Assert.That(r.Refs.Select(u => u.name), Is.EqualTo(new[] { "lamp", "door" }));
            Assert.That(r.Inputs.Single().isRef, Is.False);
        }

        // ---- Header rows --------------------------------------------------------------------

        [Test]
        public void HeaderDefaultsMustBeLiterals()
        {
            AssertClean(Method("in int a = -3\nin float b = 2\nin string s = \"x\"\nin bool c = true\nin Vector2 v = (1, -0.5)\nout float o = 0.5"));
            AssertSingleError(Method("in float a = time"), "default must be a literal");
            AssertSingleError(Method("in float a = 1 + 2"), "default must be a literal");
            AssertSingleError(Method("in int a = 1.5"), "Cannot convert float to int");
        }

        [Test]
        public void InputsAndOutputsAreListedByPosition()
        {
            CompileResult r = Method("in Vector2 hitDir = (1, 0)\nin IStats target\nout float damage = 0\nout bool crit = false");
            AssertClean(r);
            Assert.That(r.Inputs.Select(v => v.name), Is.EqualTo(new[] { "hitDir", "target" }));
            Assert.That(r.Outputs.Select(v => v.type), Is.EqualTo(new[] { TinyType.@float, TinyType.@bool }));
            Assert.That(r.Outputs[0].kind, Is.EqualTo(VariableKind.Output));
        }

        [Test]
        public void HeaderMustMatchTheCSharpSignature()
        {
            LanguageSchema lang = TestTinyLang_Combat();
            CompileOptions options = new()
            {
                expectedInputs = new[] { lang.FindType("Vector2"), TinyType.@bool },
                expectedOutputs = new[] { TinyType.@float },
            };
            AssertClean(TinyCompiler.Compile("in Vector2 dir = (1, 0)\nin bool crit = false\nout float dmg = 0", lang, options));

            CompileResult r = TinyCompiler.Compile("in Vector2 dir = (1, 0)\nin int crit = 0\nout float dmg = 0", lang, options);
            AssertSingleError(r, "Wrong signature variable: the 2nd input's type should be bool instead of int", 2, 4);

            r = TinyCompiler.Compile("in Vector2 dir = (1, 0)\nout float dmg = 0", lang, options);
            AssertSingleError(r, "Missing signature variable: in bool");

            r = TinyCompiler.Compile("in Vector2 dir = (1, 0)\nin bool crit = false", lang, options);
            AssertSingleError(r, "Missing signature variable: out float");

            // Rows may stand anywhere among the code lines; each side is matched in its own order.
            AssertClean(TinyCompiler.Compile("out float dmg = 0\nin Vector2 dir = (1, 0)\ndmg = 2\nin bool crit = false", lang, options));
            r = TinyCompiler.Compile("in bool crit = false\nout float dmg = 0\nin Vector2 dir = (1, 0)", lang, options);
            Assert.That(r.Errors.Select(e => e.Message), Is.EqualTo(new[]
            {
                "Wrong signature variable: the 1st input's type should be Vector2 instead of bool",
                "Wrong signature variable: the 2nd input's type should be bool instead of Vector2",
            }));

            options.expectedInputNames = new[] { "hitDir", null };
            options.expectedOutputNames = new[] { "damage" };
            r = TinyCompiler.Compile("in int x = 0", lang, options);
            Assert.That(r.Errors.Select(e => e.Message), Is.EqualTo(new[]
            {
                "Missing signature variable: in bool",
                "Missing signature variable: out float damage",
                "Wrong signature variable: the 1st input's type should be Vector2 (hitDir) instead of int",
            }));
            r = TinyCompiler.Compile("in Vector2 dir = (1, 0)\nin bool crit = false\nin int more = 0\nout float dmg = 0", lang, options);
            AssertSingleError(r, "Extra signature variable: the C# signature has 2 inputs", 3, 1);
        }

        [Test]
        public void ARowIsDeclaredAtItsLine()
        {
            AssertClean(Method("in int a = 1\nint b = a * 2\nout int o = 0\no = b"));
            AssertSingleError(Method("out int o = 0\no = a * 2\nin int a = 1"), "'a' is used before it is declared", 2, 5);
            AssertSingleError(Method("o = 1\nout int o = 0"), "'o' is used before it is declared");
            AssertSingleError(Method("out int o = o + 1"), "'o' is used before it is declared");
        }

        [Test]
        public void TheRowAttributeIsOnlyOnTheDeclarationLine()
        {
            AssertSingleError(Method("out int o = 0\nout o = 5"), "'out' only goes on the line that declares the row");
            AssertSingleError(Method("in int a = 0\nin a"), "'in' only goes on the line that declares the row");
        }

        [Test]
        public void AComputedOutRowIsCheckedWhereItStands()
        {
            CompileResult r = Method("in float a = 0\nfloat m = 2\nout float o = Max(0, a * m)");
            AssertClean(r);
            HeaderRow row = r.Script.header[1];
            Assert.That(row.@default, Is.Null);
            Assert.That(row.computed, Is.Not.Null);
            Assert.That(r.Script.statements.Last(), Is.SameAs(row.statement));
            AssertSingleError(Method("out float o = m * 2\nfloat m = 2"), "used before it is declared");
            AssertSingleError(Method("out int o = alloc \"x\" + 1"), "Cannot convert string to int");
            AssertSingleError(Method("in float a = 1 + 2"), "default must be a literal");
        }

        // ---- Method vs coroutine ------------------------------------------------------------

        [TestCase("wait seconds 2", "'wait' is only allowed in a TinyCoroutine")]
        [TestCase("wait Frame()", "'wait' is only allowed in a TinyCoroutine")]
        [TestCase("wait until true", "'wait' is only allowed in a TinyCoroutine")]
        [TestCase("in ISpawnPoint p\nin IEnemy e\nwait Spawn(p, e, 1, 0)", "'wait' is only allowed in a TinyCoroutine")]
        [TestCase("in ISpawnPoint p\nin IEnemy e\nSpawn(p, e, 1, 0)", "'Spawn' waits, so it is only allowed in a TinyCoroutine")]
        [TestCase("task t = fork\n\twait Frame()\nstop t", "'fork' is only allowed in a TinyCoroutine")]
        public void CoroutineOnlyFeaturesInAMethod(string source, string error)
        {
            AssertSingleError(Method(source, LevelLang()), error);
        }

        [Test]
        public void ForkErrorIsReportedOnTheKeyword()
        {
            Diagnostic d = AssertSingleError(Method("in ISpawnPoint p\nin IEnemy e\nfork\n\twait Spawn(p, e, 1, 0)", LevelLang()), "'fork' is only allowed");
            Assert.That(d.Line, Is.EqualTo(3));
            Assert.That(d.Column, Is.EqualTo(1));
            Assert.That(d.Span.Length, Is.EqualTo(4));
        }

        [Test]
        public void WaitsAreAllowedInACoroutine()
        {
            AssertClean(Coroutine("in IDoor door\nwait seconds 2\nwait Frame()\nwait until IsOpen(door)\nwait OpenSlowly(door)"));
        }

        [Test]
        public void WaitsAreValuesOnlyInTheirOwnStatement()
        {
            AssertError(Coroutine("log alloc \"\" + wait Frame()"), "Misplaced 'wait'");
            AssertError(Coroutine("in IDoor door\nlog alloc \"x\" + wait OpenSlowly(door)"), "Misplaced 'wait'");
            AssertError(Coroutine("if ((wait seconds 1) > 0)\n\tlog \"x\""), "Misplaced 'wait': a wait can only be a statement of its own, or the value of '=' or of a declaration");
            AssertError(Coroutine("prog += (wait seconds 1) / 7"), "a wait can't be in '+=', '-=' ...");
            AssertError(Coroutine("float p = (wait seconds 1) + wait seconds 2"), "Only one wait per statement");
            AssertError(Coroutine("for (float f = wait seconds 1; f < 1; f += 1)\n\tlog \"x\""), "a wait can't be in a for header");
            AssertClean(Coroutine("in bool b = true\nif (b)\n\twait seconds 1"));
            AssertClean(Coroutine("for (int i = 0; i < 7; i++)\n\tprog = ((wait seconds 1) + i) / 7\nfloat p = wait seconds 2\nlog alloc \"\" + p"));
        }

        [Test]
        public void ProgressIsBuiltIn()
        {
            AssertError(Coroutine("float prog = 0"), "'prog' is built in");
            AssertError(Method("prog = 1"), "'prog' is only for a TinyCoroutine");
            CompileResult r = Coroutine("task t = fork\n\tprog = wait seconds 1\ntask u = fork\n\twait seconds 1\nwait all t, u");
            AssertClean(r);
            Assert.That(r.Script.usesProgress, Is.False);
            var forks = r.Script.statements.OfType<Tiny.Compiler.VariableDeclaration>().Select(d => (Tiny.Compiler.ForkExpression)d.initializer).ToList();
            Assert.That(forks[0].usesProgress, Is.True);
            Assert.That(forks[1].usesProgress, Is.False);
        }

        [Test]
        public void WaitIsAKeyword()
        {
            AssertClean(Coroutine("int all = 1\nint any = 2\nbool until = true\nwait until until\nlog alloc \"\" + (all + any)"));
            AssertClean(Coroutine("task a = fork\n\twait Frame()\nlist<task> l = alloc [a]\nprog = (wait all l) / 2\nwait any a, a"));
            AssertError(Coroutine("int wait = 1"), "'wait' is a keyword");
            AssertSingleError(Coroutine("seconds(1)"), "'seconds' waits: write wait seconds …");
            AssertSingleError(Coroutine("wait Seconds(1)"), "Unknown function 'Seconds': wait a time with wait seconds 2");
            AssertSingleError(Coroutine("wait seconds 1, 2"), "wait seconds takes one number");
            AssertClean(Coroutine("float seconds = 2\nwait seconds seconds * 2\nwait seconds (1)"));
            AssertSingleError(Coroutine("bool b = true\nuntil(b)"), "'until' waits: write wait until …");
            AssertSingleError(Coroutine("in ILight l\nwait Flash(l, 1)"), "'Flash' doesn't wait");
            AssertError(Coroutine("int x = 1\nwait x"), "'wait' takes a task, seconds, until, all, any or a call that waits, not an int");
            AssertError(Coroutine("wait until"), "a condition");
        }

        [Test]
        public void OnlyASingleWaitFollowsForkOnItsLine()
        {
            CompileResult r = Coroutine("task t = fork wait seconds 5\nstop t");
            AssertClean(r);
            Assert.That(((ForkExpression)((VariableDeclaration)r.Script.statements[0]).initializer).usesProgress, Is.True);
            AssertClean(Coroutine("link IDoor door\ntask t = fork wait until IsOpen(door)\nwait all t"));
            AssertSingleError(Coroutine("link IDoor door\ntask t = fork wait until IsOpen(door)\n\tlog \"open\"\nwait all t"), "'fork wait …' is a single line");
            AssertClean(Coroutine("in ISpawnPoint p\nin IEnemy e\nfork wait Spawn(p, e, 3, 1)"));
            AssertSingleError(Coroutine("in ILight l\nfork Flash(l, 1)"), "Only a loop or a single wait can follow 'fork' on its line");
            AssertSingleError(Coroutine("in ILight l\nfork wait Flash(l, 1)"), "'Flash' doesn't wait");
            AssertSingleError(Coroutine("task t = fork (wait seconds 5) + 1\nstop t"), "Only a loop or a single wait can follow 'fork' on its line");
            AssertSingleError(Coroutine("task t = fork wait seconds 5 wait Frame()\nstop t"), "Nothing more can follow the wait of 'fork' on its line");
            AssertClean(Coroutine("task t = fork\n\twait seconds 3\nwait all t"));
        }

        [Test]
        public void WaitForms()
        {
            AssertClean(Coroutine("task a = fork wait seconds 1\ntask b = fork wait seconds 2\nwait a\nwait all a, b\nwait any a, b"));
            AssertClean(Coroutine("bool a = false\nbool b = false\nwait until all a, b\nwait until any a, !b\nwait until a & (b | a)"));
            AssertClean(Coroutine("int a = 0\nint b = 0\nwait until change a\nwait until change all a, b\nfork wait until change any a, b"));
            AssertSingleError(Coroutine("task a = fork wait seconds 1\ntask b = fork wait seconds 2\nwait a, b"), "Several tasks: write wait all … or wait any …");
            AssertSingleError(Coroutine("bool a = false\nbool b = false\nwait until a, b"), "Several conditions: write wait until all … or wait until any …");
            AssertSingleError(Coroutine("int a = 0\nint b = 0\nwait until change a, b"), "Several objects: write wait until change all … or wait until change any …");
            AssertSingleError(Coroutine("list<task> ts = alloc []\nwait ts"), "'wait' takes a task, seconds, until, all, any or a call that waits, not a list<task>");
            AssertSingleError(Coroutine("int a = 0\nwait until all a, a"), "'&'");
        }

        [Test]
        public void WaitFormWordsAreNamesElsewhere()
        {
            AssertClean(Coroutine("bool change = false\nbool all = true\nbool any = false\nwait until change\nwait until all & !any"));
            AssertClean(Coroutine("task all = fork wait seconds 1\nwait all"));
        }

        [Test]
        public void ForkTakesAnyLoop()
        {
            AssertClean(Coroutine("int n = 0\ntask t = fork while (n < 3)\n\tn++\n\twait Frame()\nwait t"));
            AssertClean(Coroutine("task t = fork for (int i = 0; i < 3; i++)\n\twait Frame()\nwait t"));
            AssertClean(Coroutine("list<int> xs = alloc [1, 2]\nfork for (int x in xs)\n\twait seconds x"));
        }

        [Test]
        public void LoopIsWhileTrue()
        {
            CompileResult r = Coroutine("out int n = 0\nloop\n\tn++\n\twait Frame()");
            AssertClean(r);
            var w = (WhileStatement)r.Script.statements[1];
            Assert.That(((LiteralExpression)w.condition).value, Is.EqualTo(true));
            AssertClean(Coroutine("task fx = fork loop\n\twait Frame()\nstop fx"));
            AssertError(Coroutine("int loop = 1"), "'loop' is a keyword");
            AssertError(Coroutine("loop\nwait Frame()"), "an indented block");
        }

        [Test]
        public void StopForkOnlyInsideAFork()
        {
            AssertClean(Coroutine("int n = 0\ntask t = fork loop\n\tn++\n\tif (n > 3)\n\t\tstop fork\n\twait Frame()\nwait all t"));
            AssertClean(Coroutine("task t = fork\n\twait seconds 1\n\tstop fork\nwait all t"));
            AssertSingleError(Coroutine("loop\n\tstop fork"), "'stop fork' stops the fork block it is in, so it can only be inside a fork block");
        }

        [Test]
        public void BreakAndContinueOnlyInsideALoop()
        {
            AssertClean(Method("out int n = 0\nwhile (n < 5)\n\tn++\n\tif (n == 2)\n\t\tcontinue\n\tif (n == 3) break"));
            AssertSingleError(Method("break"), "'break' can only be inside a loop");
            AssertSingleError(Method("in bool b = false\nif (b) continue"), "'continue' can only be inside a loop");
            AssertError(Method("int break = 1"), "'break' is a keyword");
            AssertError(Method("int continue = 1"), "'continue' is a keyword");
        }

        [Test]
        public void BreakCantLeaveAForkBlock()
        {
            AssertClean(Coroutine("task t = fork\n\tloop\n\t\twait Frame()\n\t\tbreak\nwait all t"));
            AssertError(Coroutine("loop\n\ttask t = fork\n\t\tbreak\n\twait all t"), "'break' can't leave a fork block");
        }

        [Test]
        public void BreakOrContinueCantSkipTheJoinOfAForkInTheLoop()
        {
            AssertError(Coroutine("int n = 0\nloop\n\tn++\n\ttask t = fork wait seconds 1\n\tif (n > 3) break\n\twait all t"), "'break' would leave the loop's round while the fork of 't' may still run");
            AssertError(Coroutine("int n = 0\nloop\n\tn++\n\ttask t = fork wait seconds 1\n\tif (n > 3)\n\t\tif (n > 4)\n\t\t\tcontinue\n\twait all t"), "'continue' would leave");
            AssertClean(Coroutine("int n = 0\nloop\n\tn++\n\ttask t = fork wait seconds 1\n\tif (n > 3)\n\t\tstop t\n\t\tbreak\n\twait all t"));
            AssertClean(Coroutine("int n = 0\nloop\n\tn++\n\ttask t = fork wait seconds 1\n\twait all t\n\tif (n > 3) break"));
        }

        [Test]
        public void StopTakesTasks()
        {
            AssertClean(Coroutine("task a = fork\n\twait Frame()\ntask b = fork\n\twait Frame()\nstop a, b\nstop a"));
            AssertError(Coroutine("task t = fork\n\twait Frame()\nstop\nwait all t"), "'stop' needs the tasks to stop");
            AssertSingleError(Coroutine("stop 1"), "");
            AssertClean(Coroutine("task a = fork\n\twait Frame()\nlist<task> all = alloc [a]\nstop all, a\nwait any all"));
            AssertSingleError(Coroutine("list<int> n = alloc [1]\nstop n"), "");
            AssertError(Coroutine("Stop(1)"), "Unknown function 'Stop'");
            AssertError(Coroutine("int stop = 1"), "'stop' is a keyword");
        }

        [Test]
        public void ForkGivesATask()
        {
            AssertSingleError(Coroutine("float t = fork\n\twait seconds 1\nlog alloc \"\" + t"), "'fork' gives a task, so 't' must be declared as 'task'");
            AssertSingleError(Coroutine("out int n = 0\nn = fork\n\twait seconds 1"), "'fork' gives a task, but 'n' is an int");
            AssertSingleError(Coroutine("task t\nt += fork\n\twait seconds 1\nstop t"), "A fork can only be assigned with '='");
        }

        [Test]
        public void TaskConvertsToBoolAndString()
        {
            CompileResult r = Coroutine("task a = fork\n\twait seconds 1\ntask b = fork\n\twait seconds 2\nwait until a & b\nwait until a\nlog alloc \"a: \" + a\nif (!b)\n\tstop a, b\nfloat p = Progress(a)\nif (IsRunning(b) | p < 1)\n\twait any a, b");
            AssertClean(r);
        }

        [Test]
        public void ForkBlockReadsOuterVariablesAndKeepsItsOwnLocal()
        {
            CompileResult r = Coroutine("in ILight alarm\nfloat d = 1\ntask fx = fork\n\tfloat local = d * 2\n\tFlash(alarm, local)\n\twait seconds d\nwait all fx\nlog \"\" + local");
            AssertSingleError(r, "'local' is not visible here", 8, 10);
        }

        [Test]
        public void ForkBlockCannotShadowOuterVariables()
        {
            AssertError(Coroutine("float d = 1\nfork\n\tfloat d = 2\n\twait seconds d\nwait seconds d"), "'d' is already declared in an outer block");
        }

        // ---- Bound tree ---------------------------------------------------------------------

        [Test]
        public void NamesAreBoundToSymbols()
        {
            CompileResult r = Method("in float a = 1\nout float o = 0\no = a + time");
            AssertClean(r);
            BinaryExpression b = (BinaryExpression)((Assignment)FirstCode(r)).value;
            Assert.That(((NameExpression)b.left).variable, Is.SameAs(r.Inputs[0]));
            Assert.That(((NameExpression)b.right).global.name, Is.EqualTo("time"));
            Assert.That(((Assignment)FirstCode(r)).symbol, Is.SameAs(r.Outputs[0]));
        }

        [Test]
        public void DiagnosticsAreSortedByPosition()
        {
            CompileResult r = Method("int a = 1.5\nint b = \"x\"\nint c = true");
            Assert.That(r.Errors.Select(e => e.Line), Is.EqualTo(new[] { 1, 2, 3 }));
        }

        // ---- One instance per fork, link is read-only ------------------------------------------

        [TestCase("for (int i = 0; i < 3; i++)\n\tfork\n\t\twait Frame()", "A fork inside a loop needs a task variable")]
        [TestCase("for (int i = 0; i < 3; i++)\n\ttask t = fork\n\t\twait Frame()", "must end before the next iteration: wait for 't'")]
        [TestCase("while (true)\n\ttask t = fork\n\t\twait Frame()\n\twait any t", "must end before the next iteration")]
        [TestCase("task t = fork\n\twait Frame()\nwhile (true)\n\tt = fork\n\t\twait Frame()\n\twait Frame()", "must end before the next iteration")]
        [TestCase("in bool b = true\nfor (int i = 0; i < 3; i++)\n\ttask t = fork\n\t\twait Frame()\n\tif (b)\n\t\tstop t", "must end before the next iteration")]
        [TestCase("task outer = fork\n\tfor (int i = 0; i < 3; i++)\n\t\tfork\n\t\t\twait Frame()\nwait all outer", "A fork inside a loop needs a task variable")]
        public void AForkInALoopMustEndInTheSameIteration(string source, string error)
        {
            AssertSingleError(Coroutine(source), error);
        }

        [TestCase("for (int i = 0; i < 3; i++)\n\ttask t = fork\n\t\twait Frame()\n\twait all t")]
        [TestCase("for (int i = 0; i < 3; i++)\n\ttask t = fork\n\t\twait Frame()\n\tstop t")]
        [TestCase("for (int i = 0; i < 3; i++)\n\ttask a = fork\n\t\twait Frame()\n\ttask b = fork\n\t\twait Frame()\n\twait until a & b")]
        [TestCase("in bool b = true\nfor (int i = 0; i < 3; i++)\n\tif (b)\n\t\ttask t = fork\n\t\t\twait Frame()\n\t\twait all t")]
        [TestCase("in bool b = true\ntask t = fork\n\twait Frame()\nfor (int i = 0; i < 3; i++)\n\tif (b)\n\t\tt = fork\n\t\t\twait Frame()\n\twait all t")]
        [TestCase("fork\n\twait Frame()\ntask fx = fork\n\twhile (true)\n\t\twait Frame()\nstop fx")]
        public void AJoinedForkInALoopIsFine(string source)
        {
            AssertClean(Coroutine(source));
        }

        [Test]
        public void RefVariablesCantBeAssigned()
        {
            AssertSingleError(Coroutine("link ILight a\nlink ILight b\na = b"), "'a' is a link row: its object is set in the Inspector, and the code can't change it");
            AssertClean(Coroutine("in ILight a\nlink ILight b\na = b\nFlash(a, 1)"));
            AssertClean(Coroutine("link ILight a\nILight b = a\nb = a\nFlash(b, 1)"));
        }

        [Test]
        public void RefCollectionsAreReadOnly()
        {
            AssertClean(Coroutine("link list<ILight> lamps\nlink set<IDoor> doors\nlink map<string, ILight> named\nfor (ILight l in lamps)\n\tFlash(l, 1)\nFlash(lamps[0], 1)\nFlash(named[\"a\"], lamps.Count)\nlist<ILight> copy = lamps\nwait until doors.Count > copy.Count"));
            AssertSingleError(Coroutine("link list<ILight> lamps\nlink ILight a\nlamps.Add(a)"), "'lamps' is a link row: its items are set in the Inspector, and the code can't change them");
            AssertSingleError(Coroutine("link list<ILight> lamps\nlink ILight a\nlamps[0] = a"), "'lamps' is a link row");
            AssertSingleError(Coroutine("link map<int, ILight> m\nm.Remove(1)"), "'m' is a link row");
            AssertSingleError(Coroutine("link list<ILight> a\nlink list<ILight> b\na = b"), "'a' is a link row");
        }

        [Test]
        public void ADeclarationCanUseACompoundAssignment()
        {
            AssertClean(Method("in int g = 1\nout int r = 0\nint o += g\nr = o"));
            AssertClean(Method("out string r = \"\"\nstring s += alloc \"a\"\nfloat f *= 2\nr = alloc s + f"));
            AssertSingleError(Method("out int r = 0\nint o += \"a\"\nr = o"), "");
            AssertSingleError(Coroutine("task t += fork\n\twait Frame()\nwait all t"), "A fork can only be assigned with '='");
        }

        [Test]
        public void AnOutRowWithoutAValueKeepsItsDefault()
        {
            AssertClean(Method("out int n"));
            AssertClean(Method("in bool b = false\nout int n\nif (b)\n\tn = 1"));
            AssertClean(Method("out int n\nn += 1"));
            AssertClean(Method("out int n\nn++"));
            AssertClean(Method("out int n\nn = 2"));
            AssertClean(Method("in bool b = false\nout int n\nif (b)\n\tn = 1\nelse\n\tn = 2"));
            AssertClean(Method("out int n = 0\nn += 1"));
        }
    }
}
