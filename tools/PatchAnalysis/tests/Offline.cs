using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Watki.PatchAnalysis;
using HarmonyLib;

class SyntheticAI : BuildingAI
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal int SimulationStepActive(int number)
    {
        return number + 3;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal int Unrelated(int number)
    {
        return number + 4;
    }
}

static class CounterOnly
{
    static int total;
    internal static void Count(int number)
    {
        total += number;
    }
}

static class Escapes
{
    static int total;
    internal static void Count(int number)
    {
        total += number;
    }

    internal static int Read()
    {
        return total;
    }
}

static class Isolated
{
    static int value;
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static int Next(int n)
    {
        return value += n;
    }
}

static class Locked
{
    static int value;
    [MethodImpl(MethodImplOptions.Synchronized)]
    internal static int Next(int n)
    {
        return value += n;
    }
}

static class DangerousInit
{
    static DangerousInit()
    {
        throw new Exception("must never initialize");
    }

    internal static void Postfix(int x)
    {
    }
}

static class LocalArray
{
    static readonly int[] counters = new int[4];
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Increment(int index)
    {
        int value = counters[index] + 1;
        counters[index] = value;
        return value;
    }
}

static class VolatileSettings
{
    public static volatile bool Enabled = true;
    public static readonly int[] Values =
    {
        1,
        2,
        3,
        4,
        5
    };
}

static class UnsafeArray
{
    static readonly int[] counters = new int[4];
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Store(int index)
    {
        counters[index] = index;
        return index;
    }

    public static int[] Escape()
    {
        return counters;
    }
}

static class Meta
{
    public static int Get(int n, BuildingAI ai)
    {
        return VolatileSettings.Enabled && !ReferenceEquals(ai.m_info, null) ? VolatileSettings.Values[n] : 0;
    }

    public static void Bad(int n)
    {
        VolatileSettings.Values[n] = 2;
    }
}

class Offline
{
    static void ExerciseAdapter()
    {
        var h = new Harmony("watki.test.adapter");
        var target = typeof(SyntheticAI).GetMethod("SimulationStepActive", BindingFlags.Instance | BindingFlags.NonPublic);
        var other = typeof(SyntheticAI).GetMethod("Unrelated", BindingFlags.Instance | BindingFlags.NonPublic);
        var post = Fn(typeof(CounterOnly), "Count");
        var scopes = new List<Effect>();
        bool skip = false;
        Action scan = delegate
        {
            scopes.Clear();
            AutoPlanner.Scan(p => skip, (entry, plan) => scopes.Add(plan.Mode));
        };
        try
        {
            h.Patch(target, postfix: new HarmonyMethod(post));
            scan();
            Expect(scopes.Count == 1 && scopes[0] == Effect.GuardPostfix, "postfix-guard-proposed");
            h.Patch(other, postfix: new HarmonyMethod(post));
            scan();
            Expect(scopes.Count == 1 && scopes[0] == Effect.HostDefault, "entire-group-veto");
        }
        finally
        {
            h.UnpatchAll(h.Id);
        }

        try
        {
            h.Patch(target, postfix: new HarmonyMethod(post) { priority = Priority.First + 200 });
            scan();
            Expect(scopes.Count == 1 && scopes[0] == Effect.HostDefault, "unsafe-order");
            skip = true;
            scan();
            Expect(scopes.Count == 0, "host-rules-retained");
        }
        finally
        {
            h.UnpatchAll(h.Id);
        }
    }

    static int assertions;
    static void Expect(bool ok, string name)
    {
        if (!ok)
            throw new Exception("FAIL " + name);
        Console.WriteLine("PASS " + name);
        assertions++;
    }

    static int Nested(int a)
    {
        return Math.Max(0, a * 2);
    }

    static int Pure(int a)
    {
        return Nested(a) + 3;
    }

    static int Recursive(int n)
    {
        return n == 0 ? 0 : Recursive(n - 1);
    }

    static int ThroughDelegate(Func<int, int> f)
    {
        return f(8);
    }

    static void Store(ref int n)
    {
        n++;
    }

    static void Array(int[] a)
    {
        a[0]++;
    }

    static void WithMonitor()
    {
        lock (typeof(Offline))
        {
            calls++;
        }
    }

    static int Opaque(int x)
    {
        return Environment.TickCount + x;
    }

    static int ViaOpaque(int x)
    {
        return Opaque(x);
    }

    static IEnumerable<CodeInstruction> Bomb()
    {
        calls++;
        yield return new CodeInstruction(OpCodes.Ret);
    }

    static MethodInfo Fn(Type t, string name)
    {
        return t.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    }

    static void Inspect(Type t, string name, bool callback, bool expected, bool critical)
    {
        var a = new AutoAccess();
        bool ok = a.Inspect(Fn(t, name), callback);
        Expect(ok == expected && (!ok || critical == a.NeedsLock), t.Name + "." + name + " " + a.Reason);
    }

    static int Scale(int product, BuildingAI ai)
    {
        return VolatileSettings.Values[0] * product;
    }

    static void ExerciseExamples(AutoPlanner.Entry entry)
    {
        var draw = typeof(ColossalFramework.Math.Randomizer).GetMethod("Int32", new[] { typeof(uint) });
        var code = new List<CodeInstruction>
        {
            new CodeInstruction(OpCodes.Ldc_I4_2),
            new CodeInstruction(OpCodes.Call, draw),
            new CodeInstruction(OpCodes.Ldc_I4_0),
            new CodeInstruction(OpCodes.Ceq),
            new CodeInstruction(OpCodes.Stloc_0)
        };
        var change = PatchEvidence.Copy(code);
        change[0] = new CodeInstruction(OpCodes.Ldc_I4, 16);
        change[3] = new CodeInstruction(OpCodes.Cgt);
        PatchEvidence.Observe(entry.Target, entry.Fn, code, change);
        Expect(AutoPlanner.Infer(entry).Mode == Effect.NoExtraLock, "bounded-random-comparison");
        var extra = PatchEvidence.Copy(change);
        extra.Add(new CodeInstruction(OpCodes.Call, draw));
        PatchEvidence.Observe(entry.Target, entry.Fn, code, extra);
        Expect(AutoPlanner.Infer(entry).Mode == Effect.HostDefault, "extra-draw");
        PatchEvidence.Clear();

        code = new List<CodeInstruction>
        {
            new CodeInstruction(OpCodes.Mul),
            new CodeInstruction(OpCodes.Stloc_0)
        };
        change = PatchEvidence.Copy(code);
        change.Insert(1, new CodeInstruction(OpCodes.Ldarg_0));
        change.Insert(2, new CodeInstruction(OpCodes.Call, Fn(typeof(Offline), "Scale")));
        PatchEvidence.Observe(entry.Target, entry.Fn, code, change);
        var plan = AutoPlanner.Infer(entry);
        Expect(plan.Mode == Effect.GuardHelper && plan.Names[0] == "Scale", "guard-config-helper");
        PatchEvidence.Observe(entry.Target, entry.Fn, null, null);
        Expect(AutoPlanner.Infer(entry).Mode == Effect.HostDefault, "missing-rebuild");
        PatchEvidence.Clear();
        for (int i = 0; i < 17; i++)
            PatchEvidence.Observe(entry.Target, entry.Fn, code, change);
        Expect(AutoPlanner.Infer(entry).Mode == Effect.HostDefault, "observation-budget");
        PatchEvidence.Clear();
    }

    static void Exercise()
    {
        Type t = typeof(Offline);
        Inspect(t, "Pure", false, true, false);
        Inspect(typeof(CounterOnly), "Count", true, true, true);
        Inspect(typeof(Isolated), "Next", false, true, true);
        Inspect(typeof(Escapes), "Count", true, false, false);
        Inspect(typeof(Locked), "Next", false, false, false);
        Inspect(typeof(DangerousInit), "Postfix", true, false, false);
        Inspect(t, "Recursive", false, false, false);
        Inspect(t, "ThroughDelegate", false, false, false);
        Inspect(t, "Store", false, false, false);
        Inspect(t, "WithMonitor", false, false, false);
        Inspect(t, "Array", false, false, false);
        Inspect(t, "ViaOpaque", false, false, false);
        Inspect(typeof(LocalArray), "Increment", false, true, true);
        Inspect(typeof(UnsafeArray), "Store", false, false, false);
        Inspect(typeof(Meta), "Get", false, true, true);
        Inspect(typeof(Meta), "Bad", false, false, false);
        var m = Fn(t, "SimulationStep");
        var f = Fn(t, "Change");
        var x = new List<CodeInstruction>
        {
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Ldc_I4_2),
            new CodeInstruction(OpCodes.Cgt),
            new CodeInstruction(OpCodes.Brtrue_S, default(Label)),
            new CodeInstruction(OpCodes.Ret)
        };
        var y = PatchEvidence.Copy(x);
        y[1].opcode = OpCodes.Ldc_I4_3;
        var pair = new PatchEvidence.Pair
        {
            Before = x,
            After = y,
            Seen = 1
        };
        MethodInfo helper;
        Expect(AutoDelta.Check(m, f, pair, out helper) == "ok-comparison", "numeric-threshold");
        y[3].opcode = OpCodes.Brfalse_S;
        Expect(!AutoDelta.Check(m, f, pair, out helper).StartsWith("ok-"), "changed-branch");
        y[3].opcode = OpCodes.Brtrue_S;
        y[3].labels.Add(default(Label));
        Expect(!AutoDelta.Check(m, f, pair, out helper).StartsWith("ok-"), "added-label");
        y[3].labels.Clear();
        y[2].blocks.Add(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock));
        Expect(!AutoDelta.Check(m, f, pair, out helper).StartsWith("ok-"), "exception-boundary");
        y[2].blocks.Clear();
        y.Add(new CodeInstruction(OpCodes.Stsfld, typeof(Offline).GetField("calls", BindingFlags.Static | BindingFlags.NonPublic)));
        Expect(!AutoDelta.Check(m, f, pair, out helper).StartsWith("ok-"), "extra-write");
        calls = 0;
        Expect(PatchEvidence.Copy(Bomb()) == null && calls == 0, "lazy-not-enumerated");
        var one = new AutoPlanner.Entry
        {
            Fn = f,
            Target = m,
            Kind = "rewrite",
            Candidate = true
        };
        var two = new AutoPlanner.Entry
        {
            Fn = f,
            Target = Fn(t, "Nested"),
            Kind = "rewrite",
            Candidate = true
        };
        var pass = new AutoPlanner.Plan
        {
            Mode = Effect.NoExtraLock
        };
        Expect(AutoPlanner.Agree(one, two, pass, pass), "matching-shared-callback");
        two.Kind = "pre";
        Expect(!AutoPlanner.Agree(one, two, pass, pass), "prefix-alias");
        two.Kind = "rewrite";
        two.Candidate = false;
        Expect(!AutoPlanner.Agree(one, two, pass, pass), "out-of-scope-alias");
        PatchEvidence.Observe(m, f, x, y);
        PatchEvidence.Invalidate();
        Expect(PatchEvidence.Get(m, f) == null, "invalidation");
        PatchEvidence.Clear();
        var delta = PatchEvidence.Copy(x);
        delta[1].opcode = OpCodes.Ldc_I4_5;
        PatchEvidence.Observe(m, f, x, delta);
        PatchEvidence.Observe(m, f, x, delta);
        var target = typeof(SyntheticAI).GetMethod("SimulationStepActive", BindingFlags.Instance | BindingFlags.NonPublic);
        one.Target = target;
        ExerciseExamples(one);
        PatchEvidence.Observe(target, f, x, delta);
        PatchEvidence.Observe(target, f, x, delta);
        Expect(AutoPlanner.Infer(one).Mode == Effect.NoExtraLock, "consistent-rebuilds");
        PatchEvidence.Observe(target, f, x, y);
        PatchEvidence.Observe(target, f, x, delta);
        Expect(AutoPlanner.Infer(one).Mode == Effect.HostDefault, "rejected-middle-rebuild");
        PatchEvidence.Clear();
        ExerciseAdapter();
        Console.WriteLine("Assertions=" + assertions);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int SimulationStep(int x)
    {
        return x + 3;
    }

    static int calls;
    static IEnumerable<CodeInstruction> Change(IEnumerable<CodeInstruction> input)
    {
        calls++;
        var copy = new List<CodeInstruction>(input);
        foreach (var c in copy)
            if (c.opcode == OpCodes.Ldc_I4_3)
                c.opcode = OpCodes.Ldc_I4_4;
        return copy;
    }

    static void Main()
    {
        Console.WriteLine(typeof(Harmony).Module.ModuleVersionId);
        Exercise();
        var h = new Harmony("watki.test.sandbox");
        var m = AccessTools.Method(typeof(Offline), "SimulationStep");
        var fn = AccessTools.Method(typeof(Offline), "Change");
        for (int round = 0; round < 2; round++)
        {
            if (!LoadObserver.Install())
            {
                Console.WriteLine("SKIP capture on unrecognized CitiesHarmony");
                return;
            }

            calls = 0;
            h.Patch(m, transpiler: new HarmonyMethod(fn));
            LoadObserver.Close();
            var p = PatchEvidence.Get(m, fn);
            if (SimulationStep(1) != 5 || p == null || p.Before == null || p.After == null || calls != 1
                || p.Before[1].opcode != OpCodes.Ldc_I4_3 || p.After[1].opcode != OpCodes.Ldc_I4_4)
                throw new Exception("Bad observation");
            h.UnpatchAll("watki.test.sandbox");
            PatchEvidence.Clear();
            if (SimulationStep(1) != 4)
                throw new Exception("Failed to remove");
        }

        Console.WriteLine("PASS observed, applied exactly once, removed, repeated");
    }
}
