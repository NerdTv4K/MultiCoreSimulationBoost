using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using HarmonyLib;

namespace Watki.PatchAnalysis
{
    // A deliberately small accepted IL language. Inspect the whole body,
    // including unreachable paths. Unresolved code is never a proof of purity.
    internal sealed class AutoAccess
    {
        internal readonly HashSet<string> Reads = new HashSet<string>(), Writes = new HashSet<string>();
        internal readonly HashSet<string> Risks = new HashSet<string>();
        readonly Dictionary<Type, bool> initializers = new Dictionary<Type, bool>();
        bool config;
        bool Literal(Type t)
        {
            bool ok;
            if (!initializers.TryGetValue(t, out ok))
                initializers[t] = ok = AutoStorage.LiteralInitializer(t);
            return ok;
        }

        readonly HashSet<FieldInfo> shared = new HashSet<FieldInfo>();
        readonly HashSet<MethodInfo> seen = new HashSet<MethodInfo>(), stack = new HashSet<MethodInfo>();
        internal string Reason;
        internal bool NeedsLock
        {
            get
            {
                return shared.Count != 0 || config;
            }
        }

        internal int Calls
        {
            get
            {
                return seen.Count;
            }
        }

        MethodInfo root;
        int cost;
        const BindingFlags Declared = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        static bool Scalar(Type t)
        {
            return t != null && (t.IsPrimitive && t != typeof(UIntPtr) && t != typeof(IntPtr) || t.IsEnum);
        }

        internal static bool Unpatched(MethodBase f)
        {
            var p = Harmony.GetPatchInfo(f);
            return p == null || p.Owners.Count == 0;
        }

        static bool MathCall(MethodInfo m)
        {
            if (m.DeclaringType != typeof(Math) || !m.IsStatic || !Scalar(m.ReturnType) || (m.Name != "Min"
                && m.Name != "Max" && m.Name != "Abs"))
                return false;
            foreach (var a in m.GetParameters())
                if (!Scalar(a.ParameterType))
                    return false;
            return Unpatched(m);
        }

        void Reject(string why)
        {
            if (Reason == null)
                Reason = why;
            if (Risks.Count < 24)
                Risks.Add(why);
        }

        static bool Simple(OpCode op)
        {
            // Only arithmetic, control flow within the body and non-address
            // argument/local operations. No newobj, calli, indirect access or unsafe prefixes.
            switch (op.Name)
            {
                case "nop":
                case "dup":
                case "pop":
                case "ret":
                case "ldarg":
                case "ldarg.s":
                case "ldarg.0":
                case "ldarg.1":
                case "ldarg.2":
                case "ldarg.3":
                case "ldloc":
                case "ldloc.s":
                case "ldloc.0":
                case "ldloc.1":
                case "ldloc.2":
                case "ldloc.3":
                case "stloc":
                case "stloc.s":
                case "stloc.0":
                case "stloc.1":
                case "stloc.2":
                case "stloc.3":
                case "ldc.r4":
                case "ldc.r8":
                case "ldc.i8":
                case "add":
                case "sub":
                case "mul":
                case "div":
                case "div.un":
                case "rem":
                case "rem.un":
                case "and":
                case "or":
                case "xor":
                case "shl":
                case "shr":
                case "shr.un":
                case "neg":
                case "not":
                case "conv.i1":
                case "conv.u1":
                case "conv.i2":
                case "conv.u2":
                case "conv.i4":
                case "conv.u4":
                case "conv.i8":
                case "conv.u8":
                case "conv.r4":
                case "conv.r8":
                case "conv.r.un":
                case "cgt":
                case "cgt.un":
                case "clt":
                case "clt.un":
                case "ceq":
                    return true;
            }

            return AutoDelta.Integer(op) || op.FlowControl == FlowControl.Cond_Branch || op == OpCodes.Br || op == OpCodes.Br_S;
        }

        // A private counter can be serialized only if its type has no other
        // path to the field. Reject all escaping addresses and nested types.
        bool Confined()
        {
            Type t = root.DeclaringType;
            if (!t.IsAbstract || !t.IsSealed || t.IsNested || !Literal(t) || t.GetNestedTypes(Declared).Length != 0
                || t.GetMethods(Declared).Length > 64)
                return false;
            foreach (var m in t.GetMethods(Declared))
            {
                if (m == root)
                    continue;
                if (m.GetMethodBody() == null || m.ContainsGenericParameters
                    || m.GetMethodBody().GetILAsByteArray().Length > 8192)
                    return false;
                foreach (var i in PatchProcessor.GetOriginalInstructions(m))
                {
                    if (++cost > 8192 || (i.operand is FieldInfo && shared.Contains((FieldInfo)i.operand))
                        || (i.operand is MethodInfo && (MethodInfo)i.operand == root))
                        return false;
                }
            }

            return true;
        }

        void Visit(MethodInfo m, int depth, bool callback)
        {
            if (stack.Contains(m))
            {
                Reject("recursion");
                return;
            }

            if (seen.Contains(m))
                return;
            if (depth > 6 || seen.Count >= 32 || cost > 8192)
            {
                Reject("budget");
                return;
            }

            if (m == null || m.DeclaringType == null || !m.IsStatic || m.IsGenericMethod
                || m.DeclaringType.IsGenericType || m.Module != root.Module || m.IsAbstract || m.IsVirtual
                || m.IsDefined(typeof(System.Runtime.InteropServices.DllImportAttribute), false)
                || (m.GetMethodImplementationFlags() & (MethodImplAttributes.Synchronized | MethodImplAttributes.InternalCall | MethodImplAttributes.Runtime | MethodImplAttributes.Unmanaged)) != 0 || (m.CallingConvention & CallingConventions.VarArgs) != 0 || !Unpatched(m))
            {
                Reject("unresolved-or-patched");
                return;
            }

            var body = m.GetMethodBody();
            if (body == null || body.GetILAsByteArray().Length > 8192)
            {
                Reject("missing-or-large-body");
                return;
            }

            seen.Add(m);
            stack.Add(m);
            if (!Literal(m.DeclaringType))
                Reject("type-initializer");
            if (body.ExceptionHandlingClauses.Count > 0)
                Reject("exception-region");
            if (m.ReturnType != typeof(void) && !Scalar(m.ReturnType))
                Reject("non-scalar-return");
            foreach (var a in m.GetParameters())
            {
                if (!callback && m == root && AutoStorage.Receiver(a.ParameterType))
                    continue;
                if (!Scalar(a.ParameterType) || (callback && a.Name.StartsWith("__", StringComparison.Ordinal)))
                    Reject(a.ParameterType.IsByRef ? "ref-argument" : "non-scalar-argument");
            }

            foreach (var v in body.LocalVariables)
                if (v.IsPinned || !Scalar(v.LocalType))
                    Reject("non-scalar-local");
            var code = PatchProcessor.GetOriginalInstructions(m);
            for (int index = 0; index < code.Count; index++)
            {
                var i = code[index];
                if (++cost > 8192)
                {
                    Reject("budget");
                    break;
                }

                var op = i.opcode;
                if (Simple(op) || op == OpCodes.Ldnull)
                    continue;
                if (op == OpCodes.Volatile && index + 1 < code.Count && code[index + 1].opcode == OpCodes.Ldsfld)
                    continue;
                var f = i.operand as FieldInfo;
                if (f != null)
                {
                    string id = (f.DeclaringType.IsGenericType ? f.DeclaringType.Name : f.DeclaringType.FullName) + "." + f.Name;
                    if (op == OpCodes.Ldsfld || op == OpCodes.Ldfld)
                        Reads.Add(id);
                    else if (op == OpCodes.Stsfld || op == OpCodes.Stfld)
                        Writes.Add(id);
                    else
                    {
                        Reject("address-or-token");
                        continue;
                    }

                    if (op == OpCodes.Ldfld && AutoStorage.Metadata(f))
                        continue;
                    if (op == OpCodes.Ldsfld && f.IsStatic && f.Module == root.Module
                        && !f.IsDefined(typeof(ThreadStaticAttribute), false))
                    {
                        if (index > 0 && code[index - 1].opcode == OpCodes.Volatile && i.labels.Count == 0
                            && (f.FieldType == typeof(bool) || f.FieldType == typeof(int)) && Literal(f.DeclaringType))
                            continue;
                        if (f.IsInitOnly && f.FieldType == typeof(int[]) && Literal(f.DeclaringType))
                        {
                            bool write;
                            int length = AutoStorage.ArrayUse(code, index, out write);
                            if (length == 0)
                            {
                                Reject("array-escape");
                                continue;
                            }

                            if (write)
                            {
                                Writes.Add(id + "[]");
                                if (m != root || f.DeclaringType != root.DeclaringType || !AutoStorage.PrivateArray(f))
                                    Reject("array-write");
                                else
                                    shared.Add(f);
                            }
                            else
                            {
                                Reads.Add(id + "[]");
                                config = true;
                            }

                            index += length;
                            continue;
                        }
                    }

                    if (!f.IsStatic || !f.IsPrivate || f.DeclaringType != root.DeclaringType || m != root
                        || !Scalar(f.FieldType) || f.IsDefined(typeof(ThreadStaticAttribute), false)
                        || (f.Attributes & FieldAttributes.HasFieldRVA) != 0)
                        Reject("unconfined-field");
                    else
                        shared.Add(f);
                    continue;
                }

                var fn = i.operand as MethodInfo;
                if (fn != null && op == OpCodes.Call && fn.DeclaringType == typeof(object)
                    && fn.Name == "ReferenceEquals" && Unpatched(fn))
                    continue;
                if (fn != null && op == OpCodes.Call && MathCall(fn))
                    continue;
                if (fn != null && op == OpCodes.Call && fn.Module == root.Module && fn.IsStatic && !fn.IsVirtual)
                    Visit(fn, depth + 1, false);
                else if (fn != null)
                    Reject(op.Name + "-" + fn.DeclaringType.Name + "." + fn.Name);
                else
                    Reject("unsupported-" + op.Name);
            }

            stack.Remove(m);
        }

        internal bool Inspect(MethodInfo m, bool callback)
        {
            try
            {
                root = m;
                Visit(m, 0, callback);
                if (Reason == null && shared.Count != 0 && !Confined())
                    Reject("other-access");
                if (Reason == null && shared.Count != 0 && !callback
                    && (m.GetMethodImplementationFlags() & MethodImplAttributes.NoInlining) == 0)
                    Reject("helper-may-inline");
            }
            catch (Exception ex)
            {
                Reject("inspection-" + ex.GetType().Name);
            }

            return Reason == null;
        }
    }
}
