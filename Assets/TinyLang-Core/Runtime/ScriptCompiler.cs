using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Tiny.Compiler;
using X = Tiny.Runtime.Execution;

namespace Tiny.Runtime
{
    enum StatementKind
    {
        Simple,
        If,
        While,
        For,
        Skip,
    }

    /// <summary>A statement compiled to closures over an <see cref="Execution"/>.</summary>
    sealed class StatementCode
    {
        public Statement statement;
        public StatementKind kind;
        /// <summary>Simple: runs the statement.</summary>
        public Action<X> run;
        /// <summary>A wait statement: its site, and the statement run again with the wait's progress.</summary>
        public WaitSite wait;
        /// <summary>A declaration's initializer, for a variable an edit brings in above the pointer.</summary>
        public Func<X, object> initial;

        // if
        public Func<X, bool>[] conditions;
        public BlockCode[] bodies;
        public BlockCode elseBody;

        // while / for
        public int frameId;
        public Func<X, bool> condition;
        public BlockCode body;
        public StatementCode init, step;
        public VariableSymbol[] locals;
        public int[] slots;
        // for … in
        public Func<X, object> collection;
        public Func<X, object> readItem;
        public Func<ForItems> newItems;
    }

    sealed class BlockCode
    {
        /// <summary>Null for the script's top level.</summary>
        public Block block;
        public List<Statement> statements;
        public StatementCode[] code;
        public VariableSymbol[] locals;
        public int[] slots;
        public int id;
    }

    sealed class ForkCode
    {
        public ForkExpression fork;
        public Statement statement;
        public BlockCode body;
        public int id;
        public string name;
        /// <summary>The task variable's slot (its copy in the fork block gets the new task), or -1.</summary>
        public int variableSlot = -1;
    }

    enum WaitKind
    {
        Missing,
        Until,
        Seconds,
        Change,
        Join,
        Routine,
        Host,
        Reused,
    }

    /// <summary>A wait statement's wait: how to make it and its compiled arguments. A run keeps one wait object per site.</summary>
    sealed class WaitSite
    {
        public int id;
        public Statement statement;
        public CallExpression call;
        public WaitKind kind;
        public Func<X, bool> condition;
        public Func<X, float> seconds;
        public Func<X, object>[] args;
        public Func<X, IEnumerator> routine;
        public Func<X, TinyWait> host;
        /// <summary>A reused wait: gives the wait made once for this site its arguments again.</summary>
        public Action<X, TinyWait> restart;
        public Action<X> rerun;
    }

    enum Storage
    {
        Shared,
        Vars,
        Captured,
        Progress,
        Subscribers,
    }

    /// <summary>
    /// Compiles a checked script into closures: every variable read or write goes to a fixed slot, int, float and bool
    /// are computed without boxing, and each host call is bound to its typed lambda.
    /// </summary>
    /// <summary>The C# type of a registered value type, so its variables are written and read without boxing.</summary>
    abstract class ValueOps
    {
        internal abstract Type type { get; }

        /// <summary>
        /// The helpers of a type whose values are structs: a registered value type (made by AddValueType), or a pair
        /// type (made here on first use, from its key and value types).
        /// </summary>
        internal static ValueOps Of(TinyType t)
        {
            if (t.valueOps is ValueOps ops) return ops;
            if (t.kind != TypeKind.Pair) return null;
            lock (t)
                t.valueOps ??= Activator.CreateInstance(typeof(PairOps<,>).MakeGenericType(
                    Collections.ClrType(t.KeyType), Collections.ClrType(t.ElementType)));
            return (ValueOps)t.valueOps;
        }

        /// <summary>key: value as a typed pair (a Func&lt;X, TinyPair&lt;K, V&gt;&gt;); null for a type that isn't a pair.</summary>
        internal virtual Delegate MakePair(ScriptCompiler c, Expression key, Expression value) => null;

        /// <summary>key: value as a pair in a box, for the untyped paths (a list item, a C# object argument).</summary>
        internal virtual Func<Execution, object> MakePairBoxed(ScriptCompiler c, Expression key, Expression value) => null;

        /// <summary>p.key or p.value, unboxed (a Func&lt;X, K&gt; or Func&lt;X, V&gt;); null for a type that isn't a pair.</summary>
        internal virtual Delegate Part(ScriptCompiler c, Expression pair, bool key) => null;

        internal abstract Action<Execution> Write(ScriptCompiler c, ScriptCompiler.Var var, Expression value);
        internal abstract Action<Execution> WriteCompound(ScriptCompiler c, ScriptCompiler.Var var, Assignment a);
        internal abstract Delegate ItemWriter(ScriptCompiler.Var var);
        internal abstract Action<Execution> WriteMember(ScriptCompiler c, ScriptCompiler.Var var, ScriptCompiler.Host setter, Expression obj, Expression value);
    }

    class ValueOps<T> : ValueOps where T : struct
    {
        internal override Type type => typeof(T);

        internal override Action<Execution> Write(ScriptCompiler c, ScriptCompiler.Var var, Expression value) =>
            var.WriteStruct(c.Typed<T>(value, null, false));

        internal override Action<Execution> WriteCompound(ScriptCompiler c, ScriptCompiler.Var var, Assignment a) =>
            c.CompoundStruct<T>(var, a);

        internal override Delegate ItemWriter(ScriptCompiler.Var var) => var.WriteStructItem<T>();

        internal override Action<Execution> WriteMember(ScriptCompiler c, ScriptCompiler.Var var, ScriptCompiler.Host setter, Expression obj, Expression value) =>
            c.MemberStruct<T>(var, setter, obj, value);
    }

    /// <summary>A pair&lt;K, V&gt;'s helpers: made, read and stored as TinyPair&lt;K, V&gt;, never boxed in typed code.</summary>
    sealed class PairOps<TK, TV> : ValueOps<TinyPair<TK, TV>>
    {
        internal override Delegate MakePair(ScriptCompiler c, Expression key, Expression value)
        {
            Func<Execution, TK> k = c.Typed<TK>(key, null, false);
            Func<Execution, TV> v = c.Typed<TV>(value, null, false);
            return (Func<Execution, TinyPair<TK, TV>>)(x => new TinyPair<TK, TV>(k(x), v(x)));
        }

        internal override Func<Execution, object> MakePairBoxed(ScriptCompiler c, Expression key, Expression value)
        {
            var made = (Func<Execution, TinyPair<TK, TV>>)MakePair(c, key, value);
            return x => made(x);
        }

        internal override Delegate Part(ScriptCompiler c, Expression pair, bool key)
        {
            Func<Execution, TinyPair<TK, TV>> p = c.Typed<TinyPair<TK, TV>>(pair, null, false);
            return key ? (Func<Execution, TK>)(x => p(x).key) : (Func<Execution, TV>)(x => p(x).value);
        }
    }

    sealed class ScriptCompiler
    {
        readonly CompiledScript _p;
        readonly Dictionary<VariableSymbol, Block> _rootOf = new();
        Block _root;
        ForkExpression _fork;

        public ScriptCompiler(CompiledScript program)
        {
            _p = program;
        }

        public void Compile()
        {
            Declare(_p.script.statements, null);
            foreach (HeaderRow row in _p.script.header)
            {
                if (row.symbol != null) _p.SlotOf(row.symbol);
                if (row.@default != null) _p.rowDefaults[row] = Obj(row.@default);
            }
            _p.root = Block(null, _p.script.statements);
        }

        // ---- Where variables live -----------------------------------------------------------

        void Declare(List<Statement> list, Block root)
        {
            foreach (Statement s in list) Declare(s, root);
        }

        void Declare(Statement s, Block root)
        {
            switch (s)
            {
                case VariableDeclaration d:
                    if (d.symbol != null) _rootOf[d.symbol] = root;
                    if (d.initializer is ForkExpression df) DeclareFork(df);
                    break;
                case Assignment a when a.value is ForkExpression af:
                    DeclareFork(af);
                    break;
                case ExpressionStatement e when e.expression is ForkExpression ef:
                    DeclareFork(ef);
                    break;
                case IfStatement i:
                    foreach (IfBranch b in i.branches) Declare(b.body.statements, root);
                    if (i.@else != null) Declare(i.@else.statements, root);
                    break;
                case WhileStatement w:
                    Declare(w.body.statements, root);
                    break;
                case ForStatement f:
                    if (f.initializer != null) Declare(f.initializer, root);
                    if (f.keySymbol != null) _rootOf[f.keySymbol] = root;
                    if (f.valueSymbol != null) _rootOf[f.valueSymbol] = root;
                    Declare(f.body.statements, root);
                    break;
            }
        }

        void DeclareFork(ForkExpression fork)
        {
            if (fork.body != null) Declare(fork.body.statements, fork.body);
        }

        Storage StorageOf(VariableSymbol v)
        {
            if (v.kind == VariableKind.Progress) return Storage.Progress;
            if (v.kind == VariableKind.Subscribers) return Storage.Subscribers;
            if (_root == null) return Storage.Shared;
            if (_rootOf.TryGetValue(v, out Block r) && r == _root) return Storage.Vars;
            return v.scopeDepth > 0 ? Storage.Captured : Storage.Shared;
        }

        Var VarOf(VariableSymbol v) => new(this, v, _p.SlotOf(v), StorageOf(v));

        // ---- Statements ---------------------------------------------------------------------

        BlockCode Block(Block block, List<Statement> statements)
        {
            BlockCode code = new() { block = block, statements = statements, id = _p.frameCount++ };
            if (block != null) _p.blocks[block] = code;
            List<VariableSymbol> locals = [];
            foreach (Statement s in statements)
                if (s is VariableDeclaration d && d.symbol != null) locals.Add(d.symbol);
            code.locals = [.. locals];
            code.slots = Slots(code.locals);
            code.code = new StatementCode[statements.Count];
            for (int i = 0; i < statements.Count; i++) code.code[i] = Statement(statements[i]);
            return code;
        }

        int[] Slots(VariableSymbol[] locals)
        {
            int[] slots = new int[locals.Length];
            for (int i = 0; i < locals.Length; i++) slots[i] = _p.SlotOf(locals[i]);
            return slots;
        }

        StatementCode Statement(Statement s)
        {
            StatementCode c = new() { statement = s };
            _p.statements[s] = c;
            switch (s)
            {
                case IfStatement i:
                    c.kind = StatementKind.If;
                    c.conditions = new Func<X, bool>[i.branches.Count];
                    c.bodies = new BlockCode[i.branches.Count];
                    for (int k = 0; k < i.branches.Count; k++)
                    {
                        c.conditions[k] = Bool(i.branches[k].condition);
                        c.bodies[k] = Block(i.branches[k].body, i.branches[k].body.statements);
                    }
                    if (i.@else != null) c.elseBody = Block(i.@else, i.@else.statements);
                    break;

                case WhileStatement w:
                    c.kind = StatementKind.While;
                    c.frameId = _p.frameCount++;
                    c.locals = [];
                    c.slots = [];
                    c.condition = Bool(w.condition);
                    c.body = Block(w.body, w.body.statements);
                    break;

                case ForStatement f:
                    For(f, c);
                    break;

                case ErrorStatement _:
                    c.kind = StatementKind.Skip;
                    break;

                default:
                    c.kind = StatementKind.Simple;
                    c.run = Simple(s, c);
                    break;
            }
            return c;
        }

        void For(ForStatement f, StatementCode c)
        {
            c.kind = StatementKind.For;
            c.frameId = _p.frameCount++;
            List<VariableSymbol> locals = [];
            if (f.initializer is VariableDeclaration d && d.symbol != null) locals.Add(d.symbol);
            if (f.keySymbol != null) locals.Add(f.keySymbol);
            if (f.valueSymbol != null) locals.Add(f.valueSymbol);
            c.locals = [.. locals];
            c.slots = Slots(c.locals);
            if (f.collection != null)
            {
                VariableSymbol item = ((VariableDeclaration)f.initializer).symbol;
                _p.statements[f.initializer] = new StatementCode { statement = f.initializer, kind = StatementKind.Skip };
                c.collection = Obj(f.collection);
                c.readItem = VarOf(item).Obj();
                c.newItems = ForItemsOf(f, item);
            }
            else
            {
                if (f.initializer != null) c.init = Statement(f.initializer);
                if (f.condition != null) c.condition = Bool(f.condition);
                if (f.step != null) c.step = Statement(f.step);
            }
            c.body = Block(f.body, f.body.statements);
        }

        /// <summary>A loop's typed copy of its collection's items.</summary>
        Func<ForItems> ForItemsOf(ForStatement f, VariableSymbol item)
        {
            TinyType type = f.collection.type;
            Type[] clr = Collections.ClrType(type).GetGenericArguments();
            if (type.kind == TypeKind.Map)
            {
                bool pairs = item.type.kind == TypeKind.Pair;
                VariableSymbol keyVar = pairs ? f.keySymbol : item;
                object key = keyVar == null ? null : WriterOf(keyVar, clr[0]);
                object value = pairs && f.valueSymbol != null ? WriterOf(f.valueSymbol, clr[1]) : null;
                // "for (K k, V v in map)": the pair has no name of its own ("(k, v)"), so it is never written.
                object pair = pairs && item.IsRead && !item.name.StartsWith("(") ? WriterOf(item, Collections.ClrType(item.type)) : null;
                Type map = typeof(ForMapItems<,>).MakeGenericType(clr);
                return () => (ForItems)Activator.CreateInstance(map, key, value, pair);
            }
            object write = WriterOf(item, clr[0]);
            Type items = typeof(ForItems<>).MakeGenericType(clr);
            return () => (ForItems)Activator.CreateInstance(items, write);
        }

        object WriterOf(VariableSymbol v, Type t) =>
            typeof(Var).GetMethod(nameof(Var.WriteTyped)).MakeGenericMethod(t).Invoke(VarOf(v), null);

        Action<X> Simple(Statement s, StatementCode c)
        {
            if (s is VariableDeclaration vd && vd.initializer != null && !(vd.initializer is ForkExpression)) c.initial = Obj(vd.initializer);
            if (s.waitCall != null)
            {
                // The wait starts, and the statement runs at once with its progress (0, or 1 when there is
                // nothing to wait for); then again on every frame of the wait, and when it ends.
                WaitSite site = Site(s, s.waitCall);
                Action<X> again = Rerun(s);
                site.rerun = again;
                c.wait = site;
                return x =>
                {
                    x.BeginWait(site);
                    again(x);
                };
            }
            TextSpan span = s.span;
            switch (s)
            {
                case VariableDeclaration d:
                    return Declaration(d);
                case Assignment a:
                    return Assign(a);
                case TupleAssignment t:
                    return Tuple(t);
                case ExpressionStatement e:
                    return e.expression is ForkExpression fork ? Fork(fork, s, null) : Effect(e.expression);
                case RowStatement r:
                    return Row(r.row);
                case InvokeStatement _:
                    return x => x.RaiseInvoked();
                case LogStatement l:
                    return Log(l.value);
                case ReturnStatement { value: not null } r:
                {
                    Action<X> write = VarOf(r.output).Write(r.value);
                    return x =>
                    {
                        write(x);
                        x.ReturnAll();
                    };
                }
                case ReturnStatement _:
                    return x => x.ReturnAll();
                case BreakStatement _:
                    return x =>
                    {
                        x.LeaveToLoop(x.Current, span);
                        x.Leave(x.Current); // the loop itself
                    };
                case ContinueStatement _:
                    return x => x.LeaveToLoop(x.Current, span); // the loop's phase is Body: settling runs its step (for), then its condition
                case StopStatement st when st.isFork:
                    return x => x.Current.Task.Stop();
                case StopStatement st:
                {
                    Func<X, object>[] tasks = Objs(st.tasks);
                    return x =>
                    {
                        foreach (Func<X, object> t in tasks)
                        {
                            object stopped = t(x);
                            if (stopped is List<TaskHandle> list)
                                foreach (TaskHandle h in list.ToArray()) h?.Stop();
                            else (stopped as TaskHandle)?.Stop();
                        }
                    };
                }
                default:
                    return _ => throw new TinyRuntimeException(span, "This statement can't run here");
            }
        }

        /// <summary>
        /// A wait statement run again: its wait call gives the progress of the flow's wait, or 1 once the wait is
        /// over. The checker keeps side effects out of it, so running it again is safe.
        /// </summary>
        Action<X> Rerun(Statement s)
        {
            switch (s)
            {
                case VariableDeclaration d:
                    return VarOf(d.symbol).Write(d.initializer);
                case Assignment a:
                    return Assign(a);
                case ExpressionStatement e when e.expression != s.waitCall:
                    return Effect(e.expression);
                case ExpressionStatement e when _fork != null && _fork.wait == e.expression:
                    // "fork wait …": the task's progress is the wait's.
                    return VarOf(_p.script.progress).Write(e.expression);
                default:
                    return _ => { };
            }
        }

        Action<X> Declaration(VariableDeclaration d)
        {
            VariableSymbol v = d.symbol;
            Var r = VarOf(v);
            if (d.compound != null)
            {
                // "int o += g": works on the value the slot holds (kept, set by hand, or default(T)).
                Func<X, bool> has = r.Has();
                Action<X, object> write = r.WriteBoxed();
                Action<X> compound = Assign(d.compound);
                return x =>
                {
                    if (!has(x)) write(x, RuntimeValues.Default(v.type));
                    compound(x);
                };
            }
            switch (d.initializer)
            {
                case null when d.isRef:
                {
                    Action<X, object> write = r.WriteBoxed();
                    string name = v.name;
                    TextSpan span = d.span;
                    return x =>
                    {
                        x.refs.TryGetValue(name, out object value);
                        if (!RuntimeValues.Fits(value, v.type, out value))
                            throw new TinyRuntimeException(span, $"The link object of '{name}' is not {v.type.name}");
                        write(x, value);
                    };
                }
                case null:
                    // "int x" declares without touching the value: the slot already holds default(T) from its
                    // block's entry, or whatever was set in it since (by hand, or before a pointer moved back).
                    return r.Touch();
                case ForkExpression fork:
                    return Fork(fork, d, v);
                default:
                    return r.Write(d.initializer);
            }
        }

        Action<X> Row(HeaderRow row)
        {
            Action<X, object> write = VarOf(row.symbol).WriteBoxed();
            if (!row.isOutput)
            {
                int index = row.index;
                return x => write(x, index < x.InputCount ? x.InputAt(index) : x.RowDefault(row));
            }
            if (row.computed != null) return VarOf(row.symbol).Write(row.computed);
            return x => write(x, x.RowDefault(row));
        }

        Action<X> Fork(ForkExpression fork, Statement s, VariableSymbol v)
        {
            ForkCode code = new() { fork = fork, statement = s, id = _p.forkCount++, name = v?.name ?? "fork" };
            if (v != null) code.variableSlot = _p.SlotOf(v);
            _p.forks[fork] = code;
            Block root = _root;
            ForkExpression outer = _fork;
            _root = fork.body;
            _fork = fork;
            if (fork.body != null) code.body = Block(fork.body, fork.body.statements);
            _root = root;
            _fork = outer;
            if (v == null) return x => x.StartFork(code);
            Action<X, object> write = VarOf(v).WriteBoxed();
            return x => write(x, x.StartFork(code));
        }

        Action<X> Tuple(TupleAssignment t)
        {
            Func<X, object> value = Obj(t.value);
            Action<X>[] targets = new Action<X>[t.targets.Count];
            for (int i = 0; i < targets.Length; i++) targets[i] = Assign(t.targets[i]);
            int count = t.count;
            TextSpan span = t.value.span;
            return x =>
            {
                if (!(value(x) is object[] values) || values.Length != count)
                    throw new TinyRuntimeException(span, $"This didn't give {count} values");
                object[] saved = x.tupleValues;
                x.tupleValues = values;
                try
                {
                    foreach (Action<X> target in targets) target(x);
                }
                finally
                {
                    x.tupleValues = saved;
                }
            };
        }

        /// <summary>An expression run for its effect: its value is dropped (unboxed).</summary>
        Action<X> Effect(Expression e)
        {
            switch (e.type.kind)
            {
                case TypeKind.Int:
                {
                    Func<X, int> f = CoreInt(e);
                    return x => f(x);
                }
                case TypeKind.Float:
                {
                    Func<X, float> f = CoreFloat(e);
                    return x => f(x);
                }
                case TypeKind.Bool:
                {
                    Func<X, bool> f = CoreBool(e);
                    return x => f(x);
                }
                default:
                {
                    Func<X, object> f = CoreObj(e);
                    return x => f(x);
                }
            }
        }

        // ---- Assignments ----------------------------------------------------------------------

        Action<X> Assign(Assignment a)
        {
            if (a.value is ForkExpression fork) return Fork(fork, a, a.symbol);
            if (a.index != null) return AssignIndex(a);
            if (a.property != null) return AssignProperty(a);
            return AssignVariable(a);
        }

        static BinaryOperator Arithmetic(AssignmentOperator op)
        {
            switch (op)
            {
                case AssignmentOperator.Add:
                case AssignmentOperator.Increment: return BinaryOperator.Add;
                case AssignmentOperator.Subtract:
                case AssignmentOperator.Decrement: return BinaryOperator.Subtract;
                case AssignmentOperator.Multiply: return BinaryOperator.Multiply;
                case AssignmentOperator.Power: return BinaryOperator.Power;
                default: return BinaryOperator.Divide;
            }
        }

        Action<X> AssignVariable(Assignment a)
        {
            VariableSymbol v = a.symbol;
            Var r = VarOf(v);
            if (a.@operator == AssignmentOperator.Assign) return r.Write(a.value);

            TinyType type = v.type;
            TextSpan span = a.operatorSpan;
            if (a.isStringConcat)
            {
                Func<X, object> current = r.Obj();
                Action<X, StringBuilder> right = Append(a.value);
                Action<X, object> write = r.WriteBoxed();
                return x =>
                {
                    StringBuilder sb = TextBuilder.Rent();
                    sb.Append((string)current(x));
                    right(x, sb);
                    write(x, TextBuilder.Release(sb));
                };
            }
            if (a.operatorFunction != null && type.kind == TypeKind.Value && ValueOps.Of(type) is ValueOps ops && a.operatorFunction.returnType == type &&
                ops.WriteCompound(this, r, a) is Action<X> typed)
                return typed;
            if (a.operatorFunction != null)
            {
                Func<X, object> current = r.Obj();
                Func<X, object> call = HostObj(Call(a.operatorFunction, span), new Args(this, [null, a.value], [current, null]));
                TinyType from = a.operatorFunction.returnType;
                Action<X, object> write = r.WriteBoxed();
                return x => write(x, Converted(call(x), from, type));
            }
            BinaryOperator op = Arithmetic(a.@operator);
            if (type.kind == TypeKind.Int && Target(a.value).kind == TypeKind.Int)
            {
                Func<X, int> right = Int(a.value), current = r.Int();
                return r.WriteInt(x =>
                {
                    int rv = right(x);
                    return X.IntArithmetic(op, current(x), rv, span);
                });
            }
            {
                Func<X, float> right = Float(a.value), current = r.Float();
                Func<X, float> result = x =>
                {
                    float rv = right(x);
                    return X.FloatArithmetic(op, current(x), rv);
                };
                if (type.kind == TypeKind.Float) return r.WriteFloat(result);
                Action<X, object> write = r.WriteBoxed();
                return x => write(x, Converted(result(x), TinyType.@float, type));
            }
        }

        /// <summary>The result of a compound assignment on a value read from a property or a collection (boxed: these are rare).</summary>
        /// <summary>"v += w" on a struct variable through a typed operator: the variable read and written without boxing (null when the operator isn't typed so).</summary>
        internal Action<X> CompoundStruct<T>(Var r, Assignment a) where T : struct
        {
            Func<X, object> fallback = r.Obj();
            Host h = Call(a.operatorFunction, a.operatorSpan);
            Args args = new(this, [null, a.value], [fallback, null], typed: [r.ReadStruct<T>(), null]);
            return h.function?.Bind(args) is Func<X, T> f ? r.WriteStruct(Guard(f, h)) : null;
        }

        /// <summary>The new value of "o.p op= v" as one typed expression (o.p op v), or v for "="; null when it can't be typed.</summary>
        static Expression MemberValue(Assignment a, PropertySymbol p)
        {
            if (a.@operator == AssignmentOperator.Assign) return a.value;
            if (a.operatorFunction == null && p.type.kind is not (TypeKind.Int or TypeKind.Float)) return null;
            var current = new MemberExpression { @object = a.@object, name = a.target, property = p, type = p.type, convertedType = p.type, span = a.span };
            var changed = new BinaryExpression
            {
                @operator = Arithmetic(a.@operator), operatorSpan = a.operatorSpan, left = current, right = a.value,
                operatorFunction = a.operatorFunction, type = p.type, convertedType = p.type, span = a.span,
            };
            if (a.@operator is AssignmentOperator.Increment or AssignmentOperator.Decrement)
                changed.right = new LiteralExpression { kind = LiteralKind.Int, value = 1, type = TinyType.@int, convertedType = p.type, span = a.operatorSpan };
            return changed;
        }

        internal Action<X> MemberStruct<T>(Var r, Host setter, Expression obj, Expression value) where T : struct =>
            setter.function?.Bind(new Args(this, [obj, value])) is Func<X, T> f ? r.WriteStruct(Guard(f, setter)) : null;

        Func<X, object, object> Combine(Assignment a, TinyType type)
        {
            TextSpan span = a.operatorSpan;
            if (a.isStringConcat)
            {
                Action<X, StringBuilder> right = Append(a.value);
                return (x, current) =>
                {
                    StringBuilder sb = TextBuilder.Rent();
                    sb.Append((string)current);
                    right(x, sb);
                    return TextBuilder.Release(sb);
                };
            }
            if (a.operatorFunction != null)
            {
                FunctionSymbol fn = a.operatorFunction;
                Func<X, object> right = Obj(a.value);
                Host host = Call(fn, span);
                return (x, current) => Converted(host.CallValues(current, right(x)), fn.returnType, type);
            }
            BinaryOperator op = Arithmetic(a.@operator);
            bool asInt = type.kind == TypeKind.Int && Target(a.value).kind == TypeKind.Int;
            Func<X, object> value = Obj(a.value);
            return (x, current) =>
            {
                object rv = value(x);
                object result = asInt
                    ? (object)X.IntArithmetic(op, (int)current, (int)rv, span)
                    : X.FloatArithmetic(op, RuntimeValues.ToFloat(current), RuntimeValues.ToFloat(rv));
                return Converted(result, asInt ? TinyType.@int : TinyType.@float, type);
            };
        }

        /// <summary>v.p = value (a value type's changed copy goes back into its variable), or a compound assignment on it.</summary>
        Action<X> AssignProperty(Assignment a)
        {
            PropertySymbol p = a.property;
            Var r = a.symbol != null ? VarOf(a.symbol) : null;
            Func<X, object> obj = a.setsValue ? r.Obj() : Obj(a.@object);
            Action<X, object> writeBack = r != null && !a.setsValue ? r.WriteBoxed() : null;
            Host setter = Call(p.setter, a.target.span);
            // "v.x = 5" / "v.x += 1" on a struct variable: its setter gives the changed copy, written back into the slot's own box.
            if (writeBack != null && a.@object is NameExpression && !a.isStringConcat && r.Type.kind == TypeKind.Value &&
                r.Type.valueOps is ValueOps vops && MemberValue(a, p) is Expression newValue &&
                vops.WriteMember(this, r, setter, a.@object, newValue) is Action<X> inPlace)
                return inPlace;
            if (a.@operator == AssignmentOperator.Assign)
            {
                Func<X, object> set = HostObj(setter, new Args(this, [null, a.value], [obj, null]));
                if (writeBack == null) return x => set(x);
                return x => writeBack(x, set(x));
            }
            if (writeBack == null && !a.setsValue && a.@object is NameExpression && !a.isStringConcat)
            {
                // "t.position += v": t.position + v as a typed expression, given to the typed setter (nothing boxed).
                if (MemberValue(a, p) is Expression changed)
                {
                    Func<X, object> typed = HostObj(setter, new Args(this, [a.@object, changed]));
                    return x => typed(x);
                }
            }
            Host getter = Getter(p, a.target.span);
            Func<X, object, object> combine = Combine(a, p.type);
            return x =>
            {
                object o = obj(x);
                object changed = setter.CallValues(o, combine(x, getter.CallValues(o, null)));
                writeBack?.Invoke(x, changed);
            };
        }

        /// <summary>list[i] = value (i must exist) or map[key] = value (the key must be there).</summary>
        Action<X> AssignIndex(Assignment a)
        {
            TinyType type = a.@object.type;
            Func<X, object> collection = Obj(a.@object);
            TextSpan span = a.index.span;
            if (type.kind == TypeKind.List)
            {
                Func<X, int> index = Int(a.index);
                if (a.@operator == AssignmentOperator.Assign)
                {
                    switch (type.ElementType.kind)
                    {
                        case TypeKind.Int:
                        {
                            Func<X, int> value = Int(a.value);
                            return x => TypedList<int>.Set(collection(x), index(x), value(x), span);
                        }
                        case TypeKind.Float:
                        {
                            Func<X, float> value = Float(a.value);
                            return x => TypedList<float>.Set(collection(x), index(x), value(x), span);
                        }
                        case TypeKind.Bool:
                        {
                            Func<X, bool> value = Bool(a.value);
                            return x => TypedList<bool>.Set(collection(x), index(x), value(x), span);
                        }
                    }
                }
                Func<X, object> boxedIndex = x => index(x);
                return IndexAssign(a, collection, boxedIndex, type, span);
            }
            return IndexAssign(a, collection, Obj(a.index), type, span);
        }

        Action<X> IndexAssign(Assignment a, Func<X, object> collection, Func<X, object> index, TinyType type, TextSpan span)
        {
            if (a.@operator == AssignmentOperator.Assign)
            {
                Func<X, object> value = Obj(a.value);
                return x =>
                {
                    object c = collection(x), i = index(x);
                    Collections.Set(c, i, value(x), type, span);
                };
            }
            Func<X, object, object> combine = Combine(a, type.ElementType);
            return x =>
            {
                object c = collection(x), i = index(x);
                Collections.Set(c, i, combine(x, Collections.Get(c, i, type, span)), type, span);
            };
        }

        // ---- Conversions ----------------------------------------------------------------------

        static TinyType Target(Expression e) => e.convertedType ?? e.type;

        /// <summary>A value converted from one type to another, boxed (a compound assignment's result).</summary>
        static object Converted(object value, TinyType from, TinyType to)
        {
            if (from == to || to == null) return value;
            if (from == TinyType.@int && to == TinyType.@float) return (float)(int)value;
            FunctionSymbol cast = from.FindCast(to, true);
            if (cast?.hostData is HostFunction h) return h.Call(value, null, null, null, null);
            if (to == TinyType.@float && (cast = from.FindCast(TinyType.@int, true))?.hostData is HostFunction toInt)
                return (float)(int)toInt.Call(value, null, null, null, null);
            return value;
        }

        /// <summary>The value converted to the type it is used as (e.ConvertedType), as the interpreter stores it.</summary>
        public Func<X, object> Obj(Expression e)
        {
            TinyType from = e.type, to = Target(e);
            switch (to.kind)
            {
                case TypeKind.Int:
                {
                    Func<X, int> f = Int(e);
                    return x => f(x);
                }
                case TypeKind.Float:
                {
                    Func<X, float> f = Float(e);
                    return x => f(x);
                }
                case TypeKind.Bool:
                {
                    Func<X, bool> f = Bool(e);
                    return x => Boxes.Of(f(x));
                }
            }
            if (from == to) return CoreObj(e);
            FunctionSymbol cast = from.FindCast(to, true);
            if (cast != null) return HostObj(Call(cast, e.span), new Args(this, [e], raw: true));
            return CoreObj(e); // vector literals are built as their target type already
        }

        Func<X, object>[] Objs(List<Expression> list)
        {
            Func<X, object>[] result = new Func<X, object>[list.Count];
            for (int i = 0; i < result.Length; i++) result[i] = Obj(list[i]);
            return result;
        }

        public Func<X, float> Float(Expression e)
        {
            TinyType from = e.type;
            if (from.kind == TypeKind.Float) return CoreFloat(e);
            if (from.kind == TypeKind.Int)
            {
                Func<X, int> i = CoreInt(e);
                return x => i(x);
            }
            FunctionSymbol cast = from.FindCast(TinyType.@float, true);
            if (cast != null) return HostFloat(Call(cast, e.span), new Args(this, [e], raw: true));
            cast = from.FindCast(TinyType.@int, true);
            if (cast != null)
            {
                Func<X, int> i = HostInt(Call(cast, e.span), new Args(this, [e], raw: true));
                return x => i(x);
            }
            Func<X, object> o = CoreObj(e);
            return x => RuntimeValues.ToFloat(o(x));
        }

        public Func<X, int> Int(Expression e)
        {
            TinyType from = e.type;
            if (from.kind == TypeKind.Int) return CoreInt(e);
            FunctionSymbol cast = from.FindCast(TinyType.@int, true);
            if (cast != null) return HostInt(Call(cast, e.span), new Args(this, [e], raw: true));
            Func<X, object> o = CoreObj(e);
            return x => (int)o(x);
        }

        public Func<X, bool> Bool(Expression e)
        {
            TinyType from = e.type;
            if (from.kind == TypeKind.Bool) return CoreBool(e);
            if (from.kind == TypeKind.Task)
            {
                Func<X, object> t = CoreObj(e);
                return x => !(t(x) is TaskHandle h) || !h.IsRunning;
            }
            FunctionSymbol cast = from.FindCast(TinyType.@bool, true);
            if (cast != null) return HostBool(Call(cast, e.span), new Args(this, [e], raw: true));
            Func<X, object> o = CoreObj(e);
            return x => (bool)o(x);
        }

        /// <summary>A closure of the type a C# lambda takes: int, float and bool unboxed, others converted for C#.</summary>
        internal Func<X, T> Typed<T>(Expression e, TinyLang lang, bool raw)
        {
            if (typeof(T) == typeof(float)) return (Func<X, T>)(object)Float(e);
            if (typeof(T) == typeof(int)) return (Func<X, T>)(object)Int(e);
            if (typeof(T) == typeof(bool)) return (Func<X, T>)(object)Bool(e);
            if (!raw && e.convertedType == e.type && HostTyped<T>(e) is Func<X, T> host) return host;
            if (!raw && e.convertedType == e.type && e is NameExpression { variable: { } v } && v.type.kind is TypeKind.Value or TypeKind.Pair &&
                ValueOps.Of(v.type) is ValueOps ops && ops.type == typeof(T))
                return VarOf(v).ReadStruct<T>();
            if (!raw && e is PairExpression pe && ValueOps.Of(e.convertedType) is ValueOps pops && pops.type == typeof(T))
                return (Func<X, T>)pops.MakePair(this, pe.key, pe.value);
            if (!raw && e.convertedType == e.type && PairPart(e) is Func<X, T> part) return part;
            return Unbox<T>(raw ? CoreObj(e) : Obj(e), lang);
        }

        /// <summary>p.key or p.value of a pair, typed (a Func&lt;X, K&gt; or Func&lt;X, V&gt;), or null.</summary>
        Delegate PairPart(Expression e) =>
            e is MemberExpression { property.getter.isIntrinsic: true } m && m.@object.type.kind == TypeKind.Pair
                ? ValueOps.Of(m.@object.type).Part(this, m.@object, m.property.name == "key")
                : null;

        /// <summary>A host call, property, operator or constructor that gives a T itself: its value never boxed (a struct such as Vector3).</summary>
        Func<X, T> HostTyped<T>(Expression e)
        {
            Host h;
            Args args;
            switch (e)
            {
                case CallExpression c when c.constructor != null:
                    h = Constructor(c.constructor, c.name.span);
                    args = new Args(this, c.arguments);
                    break;
                case VectorExpression v when v.constructor != null:
                    h = Constructor(v.constructor, v.span);
                    args = new Args(this, v.elements);
                    break;
                case CallExpression c when c.function is { kind: FunctionKind.Normal, isIntrinsic: false }:
                    h = Call(c.function, c.name.span);
                    args = new Args(this, c.arguments);
                    break;
                case MemberExpression m when m.property is { getter.isIntrinsic: false }:
                    h = Getter(m.property, m.name.span);
                    args = new Args(this, [m.@object]);
                    break;
                case BinaryExpression b when b.operatorFunction != null:
                    h = Call(b.operatorFunction, b.operatorSpan);
                    args = new Args(this, [b.left, b.right]);
                    break;
                default:
                    return null;
            }
            return h.function?.Bind(args) is Func<X, T> f ? Guard(f, h) : null;
        }

        internal static Func<X, T> Unbox<T>(Func<X, object> o, TinyLang lang)
        {
            if (typeof(T) == typeof(float)) return (Func<X, T>)(object)(Func<X, float>)(x => RuntimeValues.ToFloat(o(x)));
            if (lang != null) return x => (T)lang.ToHost(o(x), typeof(T));
            if (typeof(T) == typeof(object)) return (Func<X, T>)(object)o;
            return x => (T)o(x);
        }

        // ---- Expressions by their own type --------------------------------------------------

        Func<X, object> CoreObj(Expression e)
        {
            switch (e.type.kind)
            {
                case TypeKind.Int:
                {
                    Func<X, int> f = CoreInt(e);
                    return x => f(x);
                }
                case TypeKind.Float:
                {
                    Func<X, float> f = CoreFloat(e);
                    return x => f(x);
                }
                case TypeKind.Bool:
                {
                    Func<X, bool> f = CoreBool(e);
                    return x => Boxes.Of(f(x));
                }
                default:
                    return NodeObj(e);
            }
        }

        Func<X, float> CoreFloat(Expression e)
        {
            switch (e)
            {
                case LiteralExpression lit:
                {
                    float v = RuntimeValues.ToFloat(lit.value);
                    return _ => v;
                }
                case NameExpression n when n.variable != null:
                    return VarOf(n.variable).Float();
                case NameExpression n when n.global != null:
                    return HostFloat(Global(n.global, n.span), Args.None);
                case CallExpression c:
                    if (c.function != null && c.function.kind != FunctionKind.Normal) return WaitProgress(c);
                    if (c.function != null && c.function.hostData == null && c.function.isIntrinsic && !c.isMethod && c.function.name == "Progress")
                    {
                        Func<X, object> task = Obj(c.arguments[0]);
                        return x => task(x) is TaskHandle t ? t.Progress : 1f;
                    }
                    if (c.function?.hostData is HostFunction) return HostFloat(Call(c.function, c.name.span), new Args(this, c.arguments));
                    break;
                case MemberExpression m when PairPart(m) is Func<X, float> part:
                    return part;
                case MemberExpression m when !m.property.getter.isIntrinsic:
                    return HostFloat(Getter(m.property, m.name.span), new Args(this, [m.@object]));
                case UnaryExpression u:
                    if (u.operatorFunction != null) return HostFloat(Call(u.operatorFunction, u.operatorSpan), new Args(this, [u.operand]));
                    if (u.@operator == UnaryOperator.Negate)
                    {
                        Func<X, float> f = Float(u.operand);
                        return x => -f(x);
                    }
                    if (u.@operator == UnaryOperator.Cast) return Float(u.operand);
                    break;
                case BinaryExpression b when b.operatorFunction != null:
                    return HostFloat(Call(b.operatorFunction, b.operatorSpan), new Args(this, [b.left, b.right]));
                case BinaryExpression b:
                {
                    Func<X, float> l = Float(b.left), r = Float(b.right);
                    switch (b.@operator)
                    {
                        case BinaryOperator.Add: return x => l(x) + r(x);
                        case BinaryOperator.Subtract: return x => l(x) - r(x);
                        case BinaryOperator.Multiply: return x => l(x) * r(x);
                        case BinaryOperator.Divide: return x => l(x) / r(x);
                        case BinaryOperator.Modulo: return x => l(x) % r(x);
                        case BinaryOperator.Power: return x => (float)Math.Pow(l(x), r(x));
                    }
                    break;
                }
                case ConditionalExpression c:
                {
                    Func<X, bool> cond = Bool(c.condition);
                    Func<X, float> a = Float(c.whenTrue), b = Float(c.whenFalse);
                    return x => cond(x) ? a(x) : b(x);
                }
                case IndexExpression ix when ix.@object.type.kind == TypeKind.List:
                {
                    Func<X, object> list = Obj(ix.@object);
                    Func<X, int> index = Int(ix.index);
                    TextSpan span = ix.index.span;
                    return x => TypedList<float>.Get(list(x), index(x), span);
                }
            }
            Func<X, object> o = NodeObj(e);
            return x => RuntimeValues.ToFloat(o(x));
        }

        Func<X, int> CoreInt(Expression e)
        {
            switch (e)
            {
                case LiteralExpression lit:
                {
                    int v = (int)lit.value;
                    return _ => v;
                }
                case NameExpression n when n.variable != null:
                    return VarOf(n.variable).Int();
                case NameExpression n when n.global != null:
                    return HostInt(Global(n.global, n.span), Args.None);
                case CallExpression c when c.function?.hostData is HostFunction:
                    return HostInt(Call(c.function, c.name.span), new Args(this, c.arguments));
                case CallExpression c when c.function != null && c.isMethod && c.function.isIntrinsic && c.function.name == "IndexOf":
                    return ListIndexOf(c);
                case MemberExpression m when PairPart(m) is Func<X, int> part:
                    return part;
                case MemberExpression m when m.property.getter.isIntrinsic && m.@object.type.kind != TypeKind.Pair:
                {
                    Func<X, object> c = Obj(m.@object);
                    return x => Collections.Count(c(x));
                }
                case MemberExpression m when !m.property.getter.isIntrinsic:
                    return HostInt(Getter(m.property, m.name.span), new Args(this, [m.@object]));
                case UnaryExpression u:
                    if (u.operatorFunction != null) return HostInt(Call(u.operatorFunction, u.operatorSpan), new Args(this, [u.operand]));
                    if (u.@operator == UnaryOperator.Negate)
                    {
                        Func<X, int> f = Int(u.operand);
                        return x => unchecked(-f(x));
                    }
                    if (u.@operator == UnaryOperator.Cast)
                    {
                        if (u.operand.type.kind == TypeKind.Int) return Int(u.operand);
                        Func<X, float> f = Float(u.operand);
                        return x => unchecked((int)f(x));
                    }
                    break;
                case BinaryExpression b when b.operatorFunction != null:
                    return HostInt(Call(b.operatorFunction, b.operatorSpan), new Args(this, [b.left, b.right]));
                case BinaryExpression b:
                {
                    Func<X, int> l = Int(b.left), r = Int(b.right);
                    BinaryOperator op = b.@operator;
                    TextSpan span = b.operatorSpan;
                    switch (op)
                    {
                        case BinaryOperator.Add: return x => unchecked(l(x) + r(x));
                        case BinaryOperator.Subtract: return x => unchecked(l(x) - r(x));
                        case BinaryOperator.Multiply: return x => unchecked(l(x) * r(x));
                        default: return x => X.IntArithmetic(op, l(x), r(x), span);
                    }
                }
                case ConditionalExpression c:
                {
                    Func<X, bool> cond = Bool(c.condition);
                    Func<X, int> a = Int(c.whenTrue), b = Int(c.whenFalse);
                    return x => cond(x) ? a(x) : b(x);
                }
                case IndexExpression ix when ix.@object.type.kind == TypeKind.List:
                {
                    Func<X, object> list = Obj(ix.@object);
                    Func<X, int> index = Int(ix.index);
                    TextSpan span = ix.index.span;
                    return x => TypedList<int>.Get(list(x), index(x), span);
                }
            }
            Func<X, object> o = NodeObj(e);
            return x => (int)o(x);
        }

        Func<X, bool> CoreBool(Expression e)
        {
            switch (e)
            {
                case LiteralExpression lit:
                {
                    bool v = (bool)lit.value;
                    return _ => v;
                }
                case NameExpression n when n.variable != null:
                    return VarOf(n.variable).Bool();
                case NameExpression n when n.global != null:
                    return HostBool(Global(n.global, n.span), Args.None);
                case MemberExpression m when PairPart(m) is Func<X, bool> part:
                    return part;
                case CallExpression c when c.function?.hostData is HostFunction:
                    return HostBool(Call(c.function, c.name.span), new Args(this, c.arguments));
                case CallExpression c when c.function != null && c.function.isIntrinsic && !c.isMethod && c.function.name == "IsRunning":
                {
                    Func<X, object> task = Obj(c.arguments[0]);
                    return x => task(x) is TaskHandle t && t.IsRunning;
                }
                case CallExpression c when c.function != null && c.isMethod && c.function.isIntrinsic && c.function.name is "Contains" or "ContainsKey":
                    return Contains(c);
                case MemberExpression m when !m.property.getter.isIntrinsic:
                    return HostBool(Getter(m.property, m.name.span), new Args(this, [m.@object]));
                case UnaryExpression u:
                    if (u.operatorFunction != null) return HostBool(Call(u.operatorFunction, u.operatorSpan), new Args(this, [u.operand]));
                    if (u.@operator == UnaryOperator.Not)
                    {
                        Func<X, bool> f = Bool(u.operand);
                        return x => !f(x);
                    }
                    break;
                case BinaryExpression b when b.operatorFunction != null:
                    return HostBool(Call(b.operatorFunction, b.operatorSpan), new Args(this, [b.left, b.right]));
                case BinaryExpression b:
                    return Compare(b);
                case ConditionalExpression c:
                {
                    Func<X, bool> cond = Bool(c.condition);
                    Func<X, bool> a = Bool(c.whenTrue), b = Bool(c.whenFalse);
                    return x => cond(x) ? a(x) : b(x);
                }
                case IndexExpression ix when ix.@object.type.kind == TypeKind.List:
                {
                    Func<X, object> list = Obj(ix.@object);
                    Func<X, int> index = Int(ix.index);
                    TextSpan span = ix.index.span;
                    return x => TypedList<bool>.Get(list(x), index(x), span);
                }
            }
            Func<X, object> o = NodeObj(e);
            return x => (bool)o(x);
        }

        Func<X, bool> Compare(BinaryExpression b)
        {
            BinaryOperator op = b.@operator;
            // & and | short-circuit, like C#'s && and ||.
            if (op == BinaryOperator.And)
            {
                Func<X, bool> l = Bool(b.left), r = Bool(b.right);
                return x => l(x) && r(x);
            }
            if (op == BinaryOperator.Or)
            {
                Func<X, bool> l = Bool(b.left), r = Bool(b.right);
                return x => l(x) || r(x);
            }
            TypeKind lk = Target(b.left).kind, rk = Target(b.right).kind;
            bool numeric = lk is TypeKind.Int or TypeKind.Float && rk is TypeKind.Int or TypeKind.Float;
            if (op is BinaryOperator.Equal or BinaryOperator.NotEqual)
            {
                bool equal = op == BinaryOperator.Equal;
                if (lk == TypeKind.Int && rk == TypeKind.Int)
                {
                    Func<X, int> l = Int(b.left), r = Int(b.right);
                    return equal ? x => l(x) == r(x) : x => l(x) != r(x);
                }
                if (numeric)
                {
                    Func<X, float> l = Float(b.left), r = Float(b.right);
                    return equal ? x => l(x) == r(x) : x => l(x) != r(x); // NaN != NaN, like C#
                }
                if (lk == TypeKind.Bool && rk == TypeKind.Bool)
                {
                    Func<X, bool> l = Bool(b.left), r = Bool(b.right);
                    return equal ? x => l(x) == r(x) : x => l(x) != r(x);
                }
                Func<X, object> lo = Obj(b.left), ro = Obj(b.right);
                return equal ? x => X.ValuesEqual(lo(x), ro(x)) : x => !X.ValuesEqual(lo(x), ro(x));
            }
            if (lk == TypeKind.Int && rk == TypeKind.Int)
            {
                Func<X, int> l = Int(b.left), r = Int(b.right);
                switch (op)
                {
                    case BinaryOperator.Less: return x => l(x) < r(x);
                    case BinaryOperator.LessEqual: return x => l(x) <= r(x);
                    case BinaryOperator.Greater: return x => l(x) > r(x);
                    default: return x => l(x) >= r(x);
                }
            }
            {
                Func<X, float> l = Float(b.left), r = Float(b.right);
                switch (op)
                {
                    case BinaryOperator.Less: return x => l(x) < r(x);
                    case BinaryOperator.LessEqual: return x => l(x) <= r(x);
                    case BinaryOperator.Greater: return x => l(x) > r(x);
                    default: return x => l(x) >= r(x);
                }
            }
        }

        /// <summary>Any expression as an object (int, float and bool expressions only reach here through the fallbacks above).</summary>
        Func<X, object> NodeObj(Expression e)
        {
            switch (e)
            {
                case LiteralExpression lit:
                {
                    object v = lit.value;
                    return _ => v;
                }

                case NameExpression n:
                    if (n.variable != null) return VarOf(n.variable).Obj();
                    if (n.global != null) return HostObj(Global(n.global, n.span), Args.None);
                    if (n.typeName != null) return _ => null;
                    return _ => throw new TinyRuntimeException(n.span, $"'{n.name.text}' is not bound");

                case CallExpression call:
                    return CallObj(call);

                case TupleItemExpression item:
                {
                    int index = item.index;
                    return x => x.tupleValues[index];
                }

                case MemberExpression m:
                {
                    PropertySymbol p = m.property;
                    if (p.getter.isIntrinsic)
                    {
                        Func<X, object> o = Obj(m.@object);
                        if (m.@object.type.kind == TypeKind.Pair)
                            return p.name == "key" ? x => ((ITinyPair)o(x)).Key : x => ((ITinyPair)o(x)).Value;
                        return x => Collections.Count(o(x));
                    }
                    return HostObj(Getter(p, m.name.span), new Args(this, [m.@object]));
                }

                case UnaryExpression u when u.operatorFunction != null:
                    return HostObj(Call(u.operatorFunction, u.operatorSpan), new Args(this, [u.operand]));

                case BinaryExpression b when b.operatorFunction != null:
                    return HostObj(Call(b.operatorFunction, b.operatorSpan), new Args(this, [b.left, b.right]));

                case BinaryExpression b when b.isStringConcat:
                    return Concat(b);

                case ConditionalExpression c:
                {
                    Func<X, bool> cond = Bool(c.condition);
                    Func<X, object> a = Obj(c.whenTrue), b = Obj(c.whenFalse);
                    return x => cond(x) ? a(x) : b(x);
                }

                case VectorExpression vec: return vec.constructor == null 
	                    ? _ => throw new TinyRuntimeException(vec.span, "This vector literal has no type") 
	                    : HostObj(Constructor(vec.constructor, vec.span), new Args(this, vec.elements));

                case CollectionExpression col:
                    return Build(col);

                case PairExpression p:
                    return ValueOps.Of(p.type).MakePairBoxed(this, p.key, p.value);

                case IndexExpression ix:
                {
                    Func<X, object> c = Obj(ix.@object), i = Obj(ix.index);
                    TinyType type = ix.@object.type;
                    TextSpan span = ix.index.span;
                    return x => Collections.Get(c(x), i(x), type, span);
                }

                case ForkExpression fork:
                    return _ => throw new TinyRuntimeException(fork.span, "'fork' needs the coroutine runner, which this interpreter doesn't have yet");

                case UnaryExpression u when u.@operator == UnaryOperator.Cast && e.type.kind is not (TypeKind.Int or TypeKind.Float or TypeKind.Bool):
                    return Obj(u.operand); // a cast to the type it already has

                case UnaryExpression _:
                case BinaryExpression _:
                    if (e.type.kind is TypeKind.Int or TypeKind.Float or TypeKind.Bool) return CoreObj(e);
                    return _ => throw new TinyRuntimeException(e.span, "This expression can't run");

                default:
                    return _ => throw new TinyRuntimeException(e.span, "This expression can't run");
            }
        }

        Func<X, object> CallObj(CallExpression call)
        {
            FunctionSymbol fn = call.function;
            if (fn == null && call.constructor == null) return _ => throw new TinyRuntimeException(call.span, $"'{call.name.text}' is not bound");
            if (call.constructor != null) return HostObj(Constructor(call.constructor, call.name.span), new Args(this, call.arguments));
            if (fn.kind != FunctionKind.Normal)
            {
                Func<X, float> p = WaitProgress(call);
                return x => p(x);
            }
            if (fn.hostData == null && fn.isIntrinsic)
            {
                if (call.isMethod) return CollectionCall(call);
                if (fn.name == "IsRunning" || fn.name == "Progress") return CoreObj(call);
            }
            return HostObj(Call(fn, call.name.span), new Args(this, call.arguments));
        }

        /// <summary>A wait gives its progress: the flow's wait while it goes on, 1 once it is over.</summary>
        static Func<X, float> WaitProgress(CallExpression call) => x =>
        {
            TinyWait w = x.Current.Wait;
            return w != null && w.Call == call ? w.Progress : 1f;
        };

        /// <summary>A new collection of the literal's (target) type, with its items in order; a repeated map key keeps the last value.</summary>
        Func<X, object> Build(CollectionExpression c)
        {
            TinyType type = c.type;
            Action<X, object> fill = Fill(type, c.elements, c.keys, 0, FillMode.Reset, c.span);
            return x =>
            {
                object made = Collections.Create(type);
                fill(x, made);
                return made;
            };
        }

        Action<X> Reuse(VariableSymbol v, Expression value)
        {
            switch (value)
            {
                case CollectionExpression col: return Reuse(v, col);
                case CallExpression call when call.constructor != null: return Reuse(v, call, call.constructor, call.arguments);
                case VectorExpression vec when vec.constructor != null: return Reuse(v, vec, vec.constructor, vec.elements);
                default: return null;
            }
        }

        /// <summary>"v = reuse [1, 2]": the collection v holds, cleared and refilled; a new one while v holds none.</summary>
        Action<X> Reuse(VariableSymbol v, CollectionExpression c)
        {
            TinyType type = c.type;
            Action<X, object> fill = Fill(type, c.elements, c.keys, 0, FillMode.Reset, c.span);
            Var target = VarOf(v);
            Func<X, object> held = target.Obj();
            Action<X, object> write = target.WriteBoxed();
            Action<X> shown = target.Shown();
            return x =>
            {
                object made = held(x);
                if (made == null)
                {
                    made = Collections.Create(type);
                    fill(x, made);
                    write(x, made);
                }
                else
                {
                    fill(x, made);
                    shown(x);
                }
            };
        }

        /// <summary>"o = reuse (1, 2)": the object o holds, reset with the registered reset; a new one while o holds none.</summary>
        Action<X> Reuse(VariableSymbol v, Expression made, ConstructorSymbol ctor, List<Expression> args)
        {
            Func<X, object> create = Obj(made);
            var self = new NameExpression { name = new(v.name, made.span), variable = v, type = v.type, convertedType = v.type, span = made.span };
            List<Expression> all = [self, .. args];
            Host h = new()
            {
                function = ctor.reset as HostFunction,
                span = made.span,
                missing = $"{ctor.type.name} has no reset",
                failed = $"Resetting {ctor.type.name} failed: ",
            };
            Func<X, object> reset = HostObj(h, new Args(this, all));
            Var target = VarOf(v);
            Func<X, object> held = target.Obj();
            Action<X, object> write = target.WriteBoxed();
            Action<X> shown = target.Shown();
            return x =>
            {
                if (held(x) == null) write(x, create(x));
                else
                {
                    reset(x);
                    shown(x);
                }
            };
        }

        enum FillMode { Add, Merge, Reset }

        /// <summary>
        /// Adds items[from..] to a collection one by one (a map's: keys[i]: items[i], or pairs), unboxed for its C# item type.
        /// Reset clears it first; a map's Add adds all the keys or none, Merge overwrites.
        /// </summary>
        Action<X, object> Fill(TinyType type, List<Expression> items, List<Expression> keys, int from, FillMode mode, TextSpan span)
        {
            Type[] clr = Collections.ClrType(type).GetGenericArguments();
            string name = type.kind == TypeKind.Map ? nameof(FillMap) : nameof(FillItems);
            return (Action<X, object>)typeof(ScriptCompiler).GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .MakeGenericMethod(clr).Invoke(this, [type, items, keys, from, mode, span]);
        }

        Action<X, object> FillItems<T>(TinyType type, List<Expression> items, List<Expression> keys, int from, FillMode mode, TextSpan span)
        {
            Func<X, T>[] get = new Func<X, T>[items.Count - from];
            for (int i = 0; i < get.Length; i++)
            {
                if (keys == null) get[i] = Typed<T>(items[from + i]);
                else
                {
                    get[i] = (Func<X, T>)ValueOps.Of(type.ElementType).MakePair(this, keys[from + i], items[from + i]);
                }
            }
            bool reset = mode == FillMode.Reset;
            return (x, c) =>
            {
                ICollection<T> col = (ICollection<T>)c;
                if (reset) col.Clear();
                foreach (Func<X, T> g in get) col.Add(g(x));
            };
        }

        Action<X, object> FillMap<TK, TV>(TinyType type, List<Expression> items, List<Expression> keys, int from, FillMode mode, TextSpan span)
        {
            int n = items.Count - from;
            Func<X, TK>[] key = new Func<X, TK>[n];
            Func<X, TV>[] value = new Func<X, TV>[n];
            for (int i = 0; i < n; i++)
            {
                if (keys != null)
                {
                    key[i] = Typed<TK>(keys[from + i]);
                    value[i] = Typed<TV>(items[from + i]);
                }
                else if (items[from + i] is PairExpression p)
                {
                    key[i] = Typed<TK>(p.key);
                    value[i] = Typed<TV>(p.value);
                }
                else
                {
                    Func<X, TinyPair<TK, TV>> pair = Typed<TinyPair<TK, TV>>(items[from + i]);
                    key[i] = x => pair(x).key;
                    value[i] = x => pair(x).value;
                }
            }
            TK[] newKeys = new TK[n];
            TV[] newValues = new TV[n];
            TinyType keyType = type.KeyType;
            EqualityComparer<TK> same = EqualityComparer<TK>.Default;
            return (x, c) =>
            {
                Dictionary<TK, TV> map = (Dictionary<TK, TV>)c;
                if (mode != FillMode.Add)
                {
                    if (mode == FillMode.Reset) map.Clear();
                    for (int i = 0; i < n; i++) map[key[i](x)] = value[i](x);
                    return;
                }
                // All or nothing: no key may be there yet, nor twice.
                for (int i = 0; i < n; i++)
                {
                    TK k = newKeys[i] = key[i](x);
                    newValues[i] = value[i](x);
                    bool twice = false;
                    for (int j = 0; j < i && !twice; j++) twice = same.Equals(newKeys[j], k);
                    if (twice || map.ContainsKey(k))
                    {
                        Array.Clear(newKeys, 0, n);
                        Array.Clear(newValues, 0, n);
                        throw new TinyRuntimeException(span, $"The map already has the key {Collections.Item(k, keyType)}: nothing was added. Change it with [ ] or Merge");
                    }
                }
                for (int i = 0; i < n; i++) map[newKeys[i]] = newValues[i];
                Array.Clear(newKeys, 0, n);
                Array.Clear(newValues, 0, n);
            };
        }

        /// <summary>e as T: int, float and bool unboxed, anything else cast.</summary>
        Func<X, T> Typed<T>(Expression e)
        {
            if (typeof(T) == typeof(int)) return (Func<X, T>)(object)Int(e);
            if (typeof(T) == typeof(float)) return (Func<X, T>)(object)Float(e);
            if (typeof(T) == typeof(bool)) return (Func<X, T>)(object)Bool(e);
            Func<X, object> o = Obj(e);
            return x => (T)o(x);
        }

        /// <summary>a.AddAll(b) / m.MergeAll(other): every item of another collection of the same type.</summary>
        Action<X, object, object> AddAll(TinyType type, bool merge, TextSpan span)
        {
            Type[] clr = Collections.ClrType(type).GetGenericArguments();
            string name = type.kind == TypeKind.Map ? nameof(AddAllMap) : type.kind == TypeKind.Set ? nameof(AddAllSet) : nameof(AddAllList);
            return (Action<X, object, object>)typeof(ScriptCompiler).GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .MakeGenericMethod(clr).Invoke(null, [type, merge, span]);
        }

        static Action<X, object, object> AddAllList<T>(TinyType type, bool merge, TextSpan span) =>
            (x, c, other) => ((List<T>)c).AddRange((List<T>)other);

        static Action<X, object, object> AddAllSet<T>(TinyType type, bool merge, TextSpan span) => (x, c, other) =>
        {
            HashSet<T> set = (HashSet<T>)c;
            if (set == other) return;
            foreach (T item in (HashSet<T>)other) set.Add(item);
        };

        static Action<X, object, object> AddAllMap<TK, TV>(TinyType type, bool merge, TextSpan span) => (x, c, o) =>
        {
            Dictionary<TK, TV> map = (Dictionary<TK, TV>)c, other = (Dictionary<TK, TV>)o;
            if (!merge)
                foreach (TK k in other.Keys)
                    if (map.ContainsKey(k))
                        throw new TinyRuntimeException(span, $"The map already has the key {Collections.Item(k, type.KeyType)}: nothing was added. Change it with [ ] or Merge");
            if (map == other) return;
            foreach (KeyValuePair<TK, TV> item in other) map[item.Key] = item.Value;
        };

        // ---- Collection methods -------------------------------------------------------------

        Func<X, object> CollectionCall(CallExpression call)
        {
            FunctionSymbol fn = call.function;
            if (fn.name is "Contains" or "ContainsKey")
            {
                Func<X, bool> f = Contains(call);
                return x => Boxes.Of(f(x));
            }
            if (fn.name == "IndexOf")
            {
                Func<X, int> f = ListIndexOf(call);
                return x => f(x);
            }
            TinyType type = call.arguments[0].type;
            Func<X, object> c = Obj(call.arguments[0]);
            TextSpan span = call.name.span;
            switch (fn.name)
            {
                case "Add":
                case "Merge":
                case "Reset":
                {
                    FillMode mode = fn.name == "Add" ? FillMode.Add : fn.name == "Merge" ? FillMode.Merge : FillMode.Reset;
                    Action<X, object> fill = Fill(type, call.arguments, null, 1, mode, span);
                    return x =>
                    {
                        fill(x, c(x));
                        return null;
                    };
                }
                case "AddAll":
                case "MergeAll":
                {
                    Action<X, object, object> all = AddAll(type, fn.name == "MergeAll", span);
                    Func<X, object> other = Obj(call.arguments[1]);
                    return x =>
                    {
                        all(x, c(x), other(x));
                        return null;
                    };
                }
            }
            Func<X, object> a = call.arguments.Count > 1 ? Obj(call.arguments[1]) : null;
            Func<X, object> b = call.arguments.Count > 2 ? Obj(call.arguments[2]) : null;
            return x => Collections.Call(fn, c(x), a?.Invoke(x), b?.Invoke(x), span);
        }

        Func<X, bool> Contains(CallExpression call)
        {
            TinyType type = call.arguments[0].type;
            Func<X, object> c = Obj(call.arguments[0]);
            if (type.kind == TypeKind.List && type.ElementType.kind == TypeKind.Int)
            {
                Func<X, int> item = Int(call.arguments[1]);
                return x => ((List<int>)c(x)).Contains(item(x));
            }
            Func<X, object> a = Obj(call.arguments[1]);
            return x => Collections.Contains(c(x), a(x));
        }

        Func<X, int> ListIndexOf(CallExpression call)
        {
            TinyType type = call.arguments[0].type;
            Func<X, object> c = Obj(call.arguments[0]);
            if (type.ElementType.kind == TypeKind.Int)
            {
                Func<X, int> item = Int(call.arguments[1]);
                return x => ((List<int>)c(x)).IndexOf(item(x));
            }
            Func<X, object> a = Obj(call.arguments[1]);
            return x => ((IList)c(x)).IndexOf(a(x));
        }

        // ---- Strings ------------------------------------------------------------------------

        /// <summary>a + b + c with a string in it: one pooled builder for the whole chain.</summary>
        Func<X, object> Concat(BinaryExpression b)
        {
            List<Expression> parts = [];
            Flatten(b, parts);
            Action<X, StringBuilder>[] appends = new Action<X, StringBuilder>[parts.Count];
            for (int i = 0; i < appends.Length; i++) appends[i] = Append(parts[i]);
            return x =>
            {
                StringBuilder sb = TextBuilder.Rent();
                foreach (Action<X, StringBuilder> append in appends) append(x, sb);
                return TextBuilder.Release(sb);
            };
        }

        static void Flatten(Expression e, List<Expression> parts)
        {
            if (e is BinaryExpression b && b.isStringConcat && b.operatorFunction == null)
            {
                Flatten(b.left, parts);
                Flatten(b.right, parts);
            }
            else parts.Add(e);
        }

        /// <summary>Writes a value as string '+' does (ValueText.Of).</summary>
        /// <summary>log value: a string as it is, anything else as text built in a pooled builder.</summary>
        Action<X> Log(Expression value)
        {
            LanguageSchema schema = _p.language;
            if (value.type == TinyType.@string)
            {
                Func<X, object> s = Obj(value);
                return x => schema.log?.Invoke((string)s(x) ?? "");
            }
            Action<X, StringBuilder> append = Append(value);
            return x =>
            {
                StringBuilder sb = TextBuilder.Rent();
                append(x, sb);
                schema.log?.Invoke(TextBuilder.Release(sb));
            };
        }

        Action<X, StringBuilder> Append(Expression e)
        {
            TinyType type = Target(e);
            switch (type.kind)
            {
                case TypeKind.Int:
                {
                    Func<X, int> f = Int(e);
                    return (x, sb) => TextBuilder.AppendInt(sb, f(x));
                }
                case TypeKind.Float:
                {
                    Func<X, float> f = Float(e);
                    return (x, sb) => TextBuilder.AppendFloat(sb, f(x));
                }
                case TypeKind.Bool:
                {
                    Func<X, bool> f = Bool(e);
                    return (x, sb) => sb.Append(f(x) ? "true" : "false");
                }
                case TypeKind.String:
                {
                    if (e is BinaryExpression b && b.isStringConcat && b.operatorFunction == null)
                    {
                        List<Expression> parts = [];
                        Flatten(b, parts);
                        Action<X, StringBuilder>[] appends = new Action<X, StringBuilder>[parts.Count];
                        for (int i = 0; i < appends.Length; i++) appends[i] = Append(parts[i]);
                        return (x, sb) =>
                        {
                            foreach (Action<X, StringBuilder> append in appends) append(x, sb);
                        };
                    }
                    Func<X, object> s = Obj(e);
                    return (x, sb) => sb.Append((string)s(x));
                }
                default:
                {
                    Func<X, object> o = Obj(e);
                    return (x, sb) => sb.Append(ValueText.Of(o(x), type));
                }
            }
        }

        // ---- Host calls -----------------------------------------------------------------------

        /// <summary>A host function at a call site, with the texts of its runtime errors.</summary>
        internal sealed class Host
        {
            public HostFunction function;
            public TextSpan span;
            public string missing, failed, gave;
            public bool withExceptionType;
            /// <summary>The result is checked against it (null: not checked).</summary>
            public TinyType type;

            public TinyRuntimeException Failed(Exception e) =>
                new(span, failed + (withExceptionType ? e.GetType().Name + ": " : "") + e.Message);

            public object Check(object result)
            {
                if (type == null) return result;
                if (type == TinyType.@void) return null;
                if (!RuntimeValues.Fits(result, type, out object converted))
                    throw new TinyRuntimeException(span, $"{gave} {X.Describe(result)} instead of {type.name}");
                return converted;
            }

            /// <summary>A call with values (compound assignments on a property): boxes.</summary>
            public object CallValues(object a, object b)
            {
                if (function == null) throw new TinyRuntimeException(span, missing);
                object result;
                try
                {
                    result = function.Call(a, b, null, null, null);
                }
                catch (Exception e) when (e is not TinyRuntimeException)
                {
                    throw Failed(e);
                }
                return Check(result);
            }
        }

        static Host Call(FunctionSymbol fn, TextSpan span) => new()
        {
            function = fn.hostData as HostFunction,
            span = span,
            missing = $"'{fn.name}' has no implementation in this language",
            failed = $"'{fn.name}' failed: ",
            withExceptionType = true,
            gave = $"'{fn.name}' returned",
            type = fn.returnType,
        };

        static Host Getter(PropertySymbol p, TextSpan span)
        {
            Host h = Call(p.getter, span);
            h.gave = $"'{p.name}' gave";
            return h;
        }

        static Host Global(GlobalSymbol g, TextSpan span) => new()
        {
            function = g.hostData as HostFunction,
            span = span,
            missing = $"The global '{g.name}' has no value: the language didn't implement it",
            failed = $"Reading '{g.name}' failed: ",
            gave = $"The global '{g.name}' gave",
            type = g.type,
        };

        static Host Constructor(ConstructorSymbol ctor, TextSpan span) => new()
        {
            function = ctor.hostData as HostFunction,
            span = span,
            missing = $"The constructor {ctor} has no implementation",
            failed = $"Making {ctor.type.name} failed: ",
        };

        static Func<X, T> Missing<T>(Host h) => _ => throw new TinyRuntimeException(h.span, h.missing);

        static Func<X, T> Guard<T>(Func<X, T> f, Host h) => x =>
        {
            try
            {
                return f(x);
            }
            catch (Exception e) when (e is not TinyRuntimeException)
            {
                throw h.Failed(e);
            }
        };

        Func<X, object> HostObj(Host h, Args args)
        {
            if (h.function == null) return Missing<object>(h);
            Func<X, object> f = Guard(h.function.BindBoxed(args), h);
            if (h.type == null) return f;
            return x => h.Check(f(x));
        }

        Func<X, float> HostFloat(Host h, Args args)
        {
            if (h.function == null) return Missing<float>(h);
            Delegate d = h.function.Bind(args);
            if (d is Func<X, float> f) return Guard(f, h);
            if (d is Func<X, int> i)
            {
                Func<X, int> g = Guard(i, h);
                return x => g(x);
            }
            Func<X, object> o = HostObj(h, args);
            return x => RuntimeValues.ToFloat(o(x));
        }

        Func<X, int> HostInt(Host h, Args args)
        {
            if (h.function == null) return Missing<int>(h);
            if (h.function.Bind(args) is Func<X, int> f) return Guard(f, h);
            Func<X, object> o = HostObj(h, args);
            return x => (int)o(x);
        }

        Func<X, bool> HostBool(Host h, Args args)
        {
            if (h.function == null) return Missing<bool>(h);
            if (h.function.Bind(args) is Func<X, bool> f) return Guard(f, h);
            Func<X, object> o = HostObj(h, args);
            return x => (bool)o(x);
        }

        /// <summary>A call's arguments: expressions (converted to the parameter types), or closures given by the caller.</summary>
        sealed class Args : IHostArgs
        {
            public static readonly Args None = new(null, []);
            readonly ScriptCompiler _c;
            readonly IReadOnlyList<Expression> _expressions;
            readonly Func<X, object>[] _given;
            readonly Delegate[] _typed;
            readonly bool _raw;

            /// <param name="raw">The first expression as its own type, unconverted (a cast's operand).</param>
            public Args(ScriptCompiler c, IReadOnlyList<Expression> expressions, Func<X, object>[] given = null, bool raw = false, Delegate[] typed = null)
            {
                _c = c;
                _expressions = expressions;
                _given = given;
                _typed = typed;
                _raw = raw;
            }

            public int Count => _expressions.Count;

            public Func<X, T> Get<T>(int index, TinyLang lang)
            {
                if (_typed != null && _typed[index] is Func<X, T> typed) return typed;
                if (_given != null && _given[index] != null) return Unbox<T>(_given[index], lang);
                return _c.Typed<T>(_expressions[index], lang, _raw && index == 0);
            }
        }

        // ---- Waits --------------------------------------------------------------------------

        WaitSite Site(Statement s, CallExpression call)
        {
            WaitSite site = new() { id = _p.waitCount++, statement = s, call = call };
            FunctionSymbol fn = call.function;
            if (fn.isIntrinsic && fn.name == "until")
            {
                site.kind = WaitKind.Until;
                site.condition = Bool(call.arguments[0]);
            }
            else if (fn.hostData is HostFunction h)
            {
                Host host = Call(fn, call.name.span);
                Delegate bound = h.Bind(new Args(this, call.arguments));
                if (fn.kind == FunctionKind.Coroutine)
                {
                    site.kind = WaitKind.Routine;
                    site.routine = Guard((Func<X, IEnumerator>)bound, host);
                }
                else
                {
                    site.kind = h is IReusedWait ? WaitKind.Reused : WaitKind.Host;
                    if (h is IReusedWait reused) site.restart = reused.BindRestart(new Args(this, call.arguments));
                    site.host = Guard((Func<X, TinyWait>)bound, host);
                }
            }
            else if (fn.isIntrinsic && fn.name == "seconds")
            {
                site.kind = WaitKind.Seconds;
                site.seconds = Float(call.arguments[0]);
            }
            else if (fn.isIntrinsic && fn.name is Parser.changeAll or Parser.changeAny)
            {
                site.kind = WaitKind.Change;
                site.args = Objs(call.arguments);
            }
            else if (fn.isIntrinsic && fn.name is "all" or "any")
            {
                site.kind = WaitKind.Join;
                site.args = Objs(call.arguments);
            }
            return site;
        }

        // ---- Variables ----------------------------------------------------------------------

        /// <summary>A variable at a site: its slot, and where the running flow keeps it.</summary>
        internal sealed class Var(ScriptCompiler c, VariableSymbol v, int slot, Storage storage)
        {
            Func<X, Slots> Store()
            {
                switch (storage)
                {
                    case Storage.Shared: return x => x.shared;
                    case Storage.Vars: return x => x.Current.vars;
                    default: return x => x.Current.captured;
                }
            }

            public Func<X, int> Int()
            {
                int s = slot;
                if (storage == Storage.Subscribers) return x => x.Subscribers;
                if (storage == Storage.Shared) return x => x.shared.cells[s].i;
                Func<X, Slots> st = Store();
                return x => st(x).cells[s].i;
            }

            public Func<X, float> Float()
            {
                int s = slot;
                if (storage == Storage.Progress) return x => x.Current.Progress;
                if (v.type.kind == TypeKind.Int)
                {
                    Func<X, int> i = Int();
                    return x => i(x);
                }
                if (storage == Storage.Shared) return x => x.shared.cells[s].f;
                Func<X, Slots> st = Store();
                return x => st(x).cells[s].f;
            }

            public Func<X, bool> Bool()
            {
                Func<X, int> i = Int();
                return x => i(x) != 0;
            }

            public Func<X, object> Obj()
            {
                switch (storage == Storage.Progress ? TypeKind.Float : v.type.kind)
                {
                    case TypeKind.Int:
                    {
                        Func<X, int> i = Int();
                        return x => i(x);
                    }
                    case TypeKind.Float:
                    {
                        Func<X, float> f = Float();
                        return x => f(x);
                    }
                    case TypeKind.Bool:
                    {
                        Func<X, int> i = Int();
                        return x => Boxes.Of(i(x) != 0);
                    }
                }
                int s = slot;
                if (v.type.kind == TypeKind.Task)
                {
                    Func<X, Slots> ts = Store();
                    return x => ts(x).Task(s);
                }
                if (v.type.kind is TypeKind.Value or TypeKind.Pair)
                {
                    // The box may be kept by whoever reads it (another variable, a list, C#): the slot no longer owns it.
                    Func<X, Slots> vs = Store();
                    return x =>
                    {
                        ref Cell c = ref vs(x).cells[s];
                        c.owned = false;
                        return c.o;
                    };
                }
                if (storage == Storage.Shared) return x => x.shared.cells[s].o;
                Func<X, Slots> st = Store();
                return x => st(x).cells[s].o;
            }

            public TinyType Type => v.type;

            public Func<X, bool> Has()
            {
                int s = slot;
                if (storage is Storage.Progress or Storage.Subscribers) return _ => true;
                Func<X, Slots> st = Store();
                return x => st(x).has[s];
            }

            public Action<X> Write(Expression value)
            {
                if (value.alloc == AllocKind.Reuse && c.Reuse(v, value) is Action<X> reuse) return reuse;
                switch (storage == Storage.Progress ? TypeKind.Float : v.type.kind)
                {
                    case TypeKind.Int: return WriteInt(c.Int(value));
                    case TypeKind.Bool:
                    {
                        Func<X, bool> b = c.Bool(value);
                        return WriteInt(x => b(x) ? 1 : 0);
                    }
                    case TypeKind.Float: return WriteFloat(c.Float(value));
                    case TypeKind.Value or TypeKind.Pair when ValueOps.Of(v.type) is ValueOps ops && value.convertedType == v.type:
                        return ops.Write(c, this, value);
                    default:
                    {
                        Func<X, object> o = c.Obj(value);
                        int s = slot;
                        if (v.type.kind == TypeKind.Task)
                        {
                            Func<X, Slots> ts = Store();
                            return x => x.SetBoxed(ts(x), s, o(x), v);
                        }
                        if (storage == Storage.Shared) return x => x.SetObj(x.shared, s, o(x), v);
                        Func<X, Slots> st = Store();
                        return x => x.SetObj(st(x), s, o(x), v);
                    }
                }
            }

            /// <summary>A struct written with its C# type into the box its slot owns (Execution.SetStruct): no boxing.</summary>
            public Action<X> WriteStruct<T>(Func<X, T> f) where T : struct
            {
                int s = slot;
                if (storage == Storage.Shared) return x => x.SetStruct(x.shared, s, f(x), v);
                Func<X, Slots> st = Store();
                return x => x.SetStruct(st(x), s, f(x), v);
            }

            /// <summary>A struct read with its C# type: unboxed, and the box stays the slot's own.</summary>
            public Action<X, T> WriteStructItem<T>() where T : struct
            {
                int s = slot;
                Func<X, Slots> st = Store();
                return (x, item) => x.SetStruct(st(x), s, item, v);
            }

            public Func<X, T> ReadStruct<T>()
            {
                int s = slot;
                if (storage == Storage.Shared) return x => (T)x.shared.cells[s].o;
                Func<X, Slots> st = Store();
                return x => (T)st(x).cells[s].o;
            }

            public Action<X> WriteInt(Func<X, int> f)
            {
                int s = slot;
                if (storage == Storage.Shared) return x => x.SetInt(x.shared, s, f(x), v);
                Func<X, Slots> st = Store();
                return x => x.SetInt(st(x), s, f(x), v);
            }

            public Action<X> WriteFloat(Func<X, float> f)
            {
                int s = slot;
                if (storage == Storage.Progress) return x => x.SetProgress(f(x), v);
                if (storage == Storage.Shared) return x => x.SetFloat(x.shared, s, f(x), v);
                Func<X, Slots> st = Store();
                return x => x.SetFloat(st(x), s, f(x), v);
            }

            public Action<X, object> WriteBoxed()
            {
                int s = slot;
                if (storage == Storage.Progress) return (x, o) => x.SetProgress(RuntimeValues.ToFloat(o), v);
                Func<X, Slots> st = Store();
                return (x, o) => x.SetBoxed(st(x), s, o, v);
            }

            /// <summary>Writes a T unboxed when the variable is of that type (a loop item).</summary>
            public Action<X, T> WriteTyped<T>()
            {
                int s = slot;
                Func<X, Slots> st = Store();
                object a = null;
                if (typeof(T) == typeof(int) && v.type.kind == TypeKind.Int) a = (Action<X, int>)((x, i) => x.SetInt(st(x), s, i, v));
                else if (typeof(T) == typeof(float) && v.type.kind == TypeKind.Float) a = (Action<X, float>)((x, f) => x.SetFloat(st(x), s, f, v));
                else if (typeof(T) == typeof(bool) && v.type.kind == TypeKind.Bool) a = (Action<X, bool>)((x, b) => x.SetInt(st(x), s, b ? 1 : 0, v));
                else if (ValueOps.Of(v.type) is ValueOps ops && ops.type == typeof(T)) a = ops.ItemWriter(this);
                if (a != null) return (Action<X, T>)a;
                Action<X, object> o = WriteBoxed();
                return (x, item) => o(x, item);
            }

            /// <summary>The variable changed in place (a reused collection or object): shows it, tells the watchers.</summary>
            public Action<X> Shown()
            {
                int s = slot;
                Func<X, Slots> st = Store();
                return x => x.Touched(st(x), s, v);
            }

            /// <summary>"int x": declared again with the value it holds (default(T) when it holds none).</summary>
            public Action<X> Touch()
            {
                int s = slot;
                Func<X, Slots> st = Store();
                return x =>
                {
                    Slots store = st(x);
                    if (!store.has[s]) store.SetDefault(s, v.type);
                    x.Touched(store, s, v);
                };
            }
        }
    }

    /// <summary>A List&lt;T&gt; of int, float or bool read and written without boxing.</summary>
    static class TypedList<T>
    {
        public static T Get(object c, int i, TextSpan span)
        {
            List<T> list = (List<T>)c;
            Collections.CheckIndex(list.Count, i, span);
            return list[i];
        }

        public static void Set(object c, int i, T value, TextSpan span)
        {
            List<T> list = (List<T>)c;
            Collections.CheckIndex(list.Count, i, span);
            list[i] = value;
        }
    }
}

namespace Tiny.Runtime
{
    /// <summary>A 'for … in' loop's copy of the items, of their own C# type (unboxed), and how one goes into the loop variables.</summary>
    abstract class ForItems
    {
        public abstract int Count { get; }
        /// <summary>Copies the items: changing the collection doesn't change the loop.</summary>
        public abstract void Take(object collection);
        public abstract void Clear();
        public abstract void Write(X x, int i);
        /// <summary>The position after the item the loop variable holds (a frame rebuilt by an edit), or 0.</summary>
        public abstract int After(object at);
    }

    sealed class ForItems<T>(Action<X, T> write) : ForItems
    {
        readonly List<T> _items = new();

        public override int Count => _items.Count;

        public override void Take(object c)
        {
            _items.Clear();
            if (c is List<T> list) _items.AddRange(list);
            else foreach (T item in (HashSet<T>)c) _items.Add(item);
        }

        public override void Clear() => _items.Clear();
        public override void Write(X x, int i) => write(x, _items[i]);

        public override int After(object at)
        {
            for (int i = 0; i < _items.Count; i++)
                if (Execution.ValuesEqual(_items[i], at)) return i + 1;
            return 0;
        }
    }

    /// <summary>for (K k in map) or for (pair&lt;K k, V v&gt; p in map).</summary>
    sealed class ForMapItems<TK, TV>(Action<X, TK> key, Action<X, TV> value, Action<X, TinyPair<TK, TV>> pair) : ForItems
    {
        readonly List<KeyValuePair<TK, TV>> _items = new();

        public override int Count => _items.Count;

        public override void Take(object c)
        {
            _items.Clear();
            foreach (KeyValuePair<TK, TV> item in (Dictionary<TK, TV>)c) _items.Add(item);
        }

        public override void Clear() => _items.Clear();

        public override void Write(X x, int i)
        {
            KeyValuePair<TK, TV> item = _items[i];
            key?.Invoke(x, item.Key);
            value?.Invoke(x, item.Value);
            pair?.Invoke(x, new TinyPair<TK, TV>(item.Key, item.Value));
        }

        public override int After(object at)
        {
            object k = at is ITinyPair p ? p.Key : at;
            for (int i = 0; i < _items.Count; i++)
                if (Execution.ValuesEqual(_items[i].Key, k)) return i + 1;
            return 0;
        }
    }
}
