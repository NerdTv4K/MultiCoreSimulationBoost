using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using HarmonyLib;

namespace Watki.PatchAnalysis
{
    // Validate exactly one change. Keep instruction order, branch targets,
    // exception boundaries and all other operands fixed. No patch replays.
    internal static class AutoDelta
    {
        internal static bool Integer(OpCode op)
        {
            return op == OpCodes.Ldc_I4 || op == OpCodes.Ldc_I4_S || op == OpCodes.Ldc_I4_M1 || op == OpCodes.Ldc_I4_0
                || op == OpCodes.Ldc_I4_1 || op == OpCodes.Ldc_I4_2 || op == OpCodes.Ldc_I4_3 || op == OpCodes.Ldc_I4_4
                || op == OpCodes.Ldc_I4_5 || op == OpCodes.Ldc_I4_6 || op == OpCodes.Ldc_I4_7 || op == OpCodes.Ldc_I4_8;
        }

        static bool Plain(CodeInstruction a)
        {
            return a.labels.Count == 0 && a.blocks.Count == 0;
        }

        static bool Same(CodeInstruction a, CodeInstruction b)
        {
            if (a.opcode != b.opcode || a.labels.Count != b.labels.Count || a.blocks.Count != 0 || b.blocks.Count != 0)
                return false;
            for (int k = 0; k < a.labels.Count; k++)
                if (!a.labels[k].Equals(b.labels[k]))
                    return false;
            object x = a.operand, y = b.operand;
            if (x == null && y == null)
                return true;
            if (x == null || y == null || x.GetType() != y.GetType())
                return false;
            if (x is LocalBuilder && x.GetType().Assembly == typeof(object).Assembly)
                return ReferenceEquals(x, y);
            if (x is Label[])
            {
                Label[] l = (Label[])x, r = (Label[])y;
                if (l.Length != r.Length)
                    return false;
                for (int i = 0; i < l.Length; i++)
                    if (!l[i].Equals(r[i]))
                        return false;
                return true;
            }

            Type t = x.GetType();
            return (t.IsPrimitive || t == typeof(string) || t == typeof(Label) || (x is MemberInfo
                && t.Assembly == typeof(object).Assembly)) && x.Equals(y);
        }

        static bool Test(OpCode op)
        {
            return op == OpCodes.Ceq || op == OpCodes.Cgt || op == OpCodes.Cgt_Un || op == OpCodes.Clt || op == OpCodes.Clt_Un;
        }

        static bool NextBranch(OpCode op)
        {
            return op == OpCodes.Brtrue || op == OpCodes.Brfalse || op == OpCodes.Brtrue_S || op == OpCodes.Brfalse_S;
        }

        static bool Positive(CodeInstruction a)
        {
            if (a.opcode == OpCodes.Ldc_I4)
                return a.operand is int && (int)a.operand > 0;
            if (a.opcode == OpCodes.Ldc_I4_S)
                return a.operand is sbyte && (sbyte)a.operand > 0;
            return AutoDelta.Integer(a.opcode) && a.opcode != OpCodes.Ldc_I4_M1 && a.opcode != OpCodes.Ldc_I4_0;
        }

        static bool Numeric(CodeInstruction i)
        {
            if (i.opcode == OpCodes.Ldc_I4)
                return i.operand is int;
            if (i.opcode == OpCodes.Ldc_I4_S)
                return i.operand is sbyte || i.operand is byte;
            return AutoDelta.Integer(i.opcode) && i.operand == null;
        }

        static bool Rng(MethodInfo m)
        {
            // Existing game primitive. Its receiver and number of draws are unchanged.
            if (m == null || m.DeclaringType != typeof(ColossalFramework.Math.Randomizer) || m.Name != "Int32"
                || m.IsStatic || m.ReturnType != typeof(int) || !AutoAccess.Unpatched(m))
                return false;
            var a = m.GetParameters();
            return a.Length == 1 && a[0].ParameterType == typeof(uint);
        }

        internal static string Check(MethodBase target, MethodInfo patch, PatchEvidence.Pair pair, out MethodInfo helper)
        {
            helper = null;
            if (pair == null)
                return "no-observation";
            var x = pair.Before;
            var y = pair.After;
            if (x == null || y == null)
                return "incomplete-stream";
            int i = 0;
            while (i < x.Count && i < y.Count && Same(x[i], y[i]))
                i++;
            if (i == x.Count || i == y.Count || !Plain(x[i]) || !Plain(y[i]))
                return "unproven-delta";
            int a = i, b = i;
            string result = null;
            if (x.Count == y.Count && Numeric(x[i]) && Numeric(y[i]))
            {
                if (i + 2 < x.Count && Test(x[i + 1].opcode) && NextBranch(x[i + 2].opcode) && Plain(x[i + 1]))
                {
                    a++;
                    b++;
                    result = "comparison";
                }
                else if (i + 4 < x.Count && Positive(x[i]) && Positive(y[i]) && x[i + 1].opcode == OpCodes.Call
                    && Rng(x[i + 1].operand as MethodInfo) && x[i + 2].opcode == OpCodes.Ldc_I4_0
                    && Test(x[i + 3].opcode) && Test(y[i + 3].opcode) && (NextBranch(x[i + 4].opcode)
                    || x[i + 4].opcode.Name.StartsWith("stloc", StringComparison.Ordinal)) && Same(x[i + 1], y[i + 1])
                    && Same(x[i + 2], y[i + 2]) && Plain(x[i + 1]) && Plain(x[i + 2]) && Plain(x[i + 3])
                    && Plain(y[i + 3]) && x[i + 3].operand == null && y[i + 3].operand == null)
                {
                    a += 4;
                    b += 4;
                    result = "rng-comparison";
                }
            }
            else if (b + 1 < y.Count && Plain(y[b + 1]) && y[b + 1].opcode == OpCodes.Call)
            {
                MethodInfo h = y[b + 1].operand as MethodInfo;
                if (h == null || !h.IsStatic || h.DeclaringType != patch.DeclaringType || h.ContainsGenericParameters
                    || (h.ReturnType != typeof(int) && h.ReturnType != typeof(uint)))
                    return "helper-contract";
                var ps = h.GetParameters();
                if (ps.Length == 1 && Numeric(x[i]))
                {
                    int arg = -1;
                    if (y[i].opcode == OpCodes.Ldarg_0)
                        arg = 0;
                    if (y[i].opcode == OpCodes.Ldarg_1)
                        arg = 1;
                    if (y[i].opcode == OpCodes.Ldarg_2)
                        arg = 2;
                    if (y[i].opcode == OpCodes.Ldarg_3)
                        arg = 3;
                    if (!target.IsStatic)
                        arg--;
                    var parameters = target.GetParameters();
                    if (arg < 0 || arg >= parameters.Length || parameters[arg].ParameterType != ps[0].ParameterType)
                        return "bad-argument";
                    a++;
                    b += 2;
                    result = "scalar-helper";
                }
                else if (y[i].opcode == OpCodes.Ldarg_0 && !target.IsStatic && h.ReturnType == typeof(int)
                    && ps.Length >= 2 && ps[0].ParameterType == typeof(int)
                    && ps[ps.Length - 1].ParameterType.IsAssignableFrom(target.DeclaringType))
                {
                    if (ps.Length == 3 && ps[1].ParameterType == typeof(int) && x[i].opcode == OpCodes.Sub)
                    {
                        a++;
                        result = "sub-helper";
                    }
                    else if (ps.Length == 2 && i > 0 && x[i - 1].opcode == OpCodes.Mul)
                        result = "product-helper";
                    b += 2;
                }

                if (result != null)
                    helper = h;
            }

            if (result == null)
                return "unsupported-edit";
            while (a < x.Count && b < y.Count)
                if (!Same(x[a++], y[b++]))
                    return "other-edits";
            if (a != x.Count || b != y.Count)
                return "length";
            return "ok-" + result;
        }
    }
}
