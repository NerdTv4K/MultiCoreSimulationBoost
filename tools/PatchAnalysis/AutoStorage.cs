using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Watki.PatchAnalysis
{
    // Policy for the game, never keyed on a Workshop owner. Prefab metadata
    // is read on the simulation worker only during the host's stable AI phase.
    internal static class AutoStorage
    {
        internal static bool Receiver(Type t)
        {
            return t == typeof(BuildingAI) || t == typeof(VehicleAI) || t == typeof(CitizenAI)
                || (t.Assembly == typeof(BuildingAI).Assembly && (typeof(BuildingAI).IsAssignableFrom(t)
                || typeof(VehicleAI).IsAssignableFrom(t) || typeof(CitizenAI).IsAssignableFrom(t)));
        }

        internal static bool Metadata(FieldInfo f)
        {
            if (f.IsStatic)
                return false;
            var t = f.DeclaringType;
            if ((t == typeof(BuildingAI) || t == typeof(VehicleAI) || t == typeof(CitizenAI)) && f.Name == "m_info")
                return f.FieldType == typeof(BuildingInfo) || f.FieldType == typeof(VehicleInfo)
                    || f.FieldType == typeof(CitizenInfo);
            if ((t == typeof(BuildingInfo) || t == typeof(VehicleInfo) || t == typeof(CitizenInfo)
                || t == typeof(PrefabInfo)) && f.Name == "m_class" && f.FieldType == typeof(ItemClass))
                return true;
            return t == typeof(ItemClass) && f.FieldType.IsEnum && (f.Name == "m_service" || f.Name == "m_subService"
                || f.Name == "m_level");
        }

        // No execution of constructors. Reject even a single call to foreign code.
        internal static bool LiteralInitializer(Type t)
        {
            var init = t.TypeInitializer;
            if (init == null)
                return true;
            if (!t.IsSealed || !t.IsAbstract || t.IsGenericType || !AutoAccess.Unpatched(init))
                return false;
            var body = init.GetMethodBody();
            if (body == null || body.ExceptionHandlingClauses.Count != 0 || body.GetILAsByteArray().Length > 2048
                || (init.GetMethodImplementationFlags() & MethodImplAttributes.Synchronized) != 0)
                return false;
            foreach (var v in body.LocalVariables)
                if (v.IsPinned || (v.LocalType != typeof(int[]) && v.LocalType != typeof(string[])
                    && v.LocalType != typeof(Type[])))
                    return false;
            foreach (var i in PatchProcessor.GetOriginalInstructions(init))
            {
                var op = i.opcode;
                if (op.Name.StartsWith("stloc", StringComparison.Ordinal)
                    || (op.Name.StartsWith("ldloc", StringComparison.Ordinal) && op != OpCodes.Ldloca
                    && op != OpCodes.Ldloca_S))
                    continue;
                if (AutoDelta.Integer(op) || op == OpCodes.Ldstr || op == OpCodes.Dup || op == OpCodes.Stelem_Ref
                    || op == OpCodes.Stelem_I4 || op == OpCodes.Ret || op == OpCodes.Nop || op == OpCodes.Volatile)
                    continue;
                if (op == OpCodes.Newarr && (i.operand == typeof(int) || i.operand == typeof(Type)
                    || i.operand == typeof(string)))
                    continue;
                var f = i.operand as FieldInfo;
                if (op == OpCodes.Stsfld && f != null && f.DeclaringType == t && f.IsStatic)
                    continue;
                if (op == OpCodes.Ldtoken && (i.operand is Type || (f != null
                    && (f.Attributes & FieldAttributes.HasFieldRVA) != 0)))
                    continue;
                var m = i.operand as MethodInfo;
                if (op == OpCodes.Call && m != null && AutoAccess.Unpatched(m) && ((m.DeclaringType == typeof(Type)
                    && m.Name == "GetTypeFromHandle")
                    || (m.DeclaringType == typeof(System.Runtime.CompilerServices.RuntimeHelpers)
                    && m.Name == "InitializeArray")))
                    continue;
                return false;
            }

            return true;
        }

        static bool Value(OpCode o)
        {
            return AutoDelta.Integer(o) || o == OpCodes.Ldarg || o == OpCodes.Ldarg_S || o == OpCodes.Ldarg_0
                || o == OpCodes.Ldarg_1 || o == OpCodes.Ldarg_2 || o == OpCodes.Ldarg_3 || o == OpCodes.Ldloc
                || o == OpCodes.Ldloc_S || o == OpCodes.Ldloc_0 || o == OpCodes.Ldloc_1 || o == OpCodes.Ldloc_2
                || o == OpCodes.Ldloc_3;
        }

        // The stack reference must be consumed here. No address-taking, calls,
        // branches into the operation, storing the reference or passing it on.
        internal static int ArrayUse(IList<CodeInstruction> code, int at, out bool write)
        {
            write = false;
            int stop = Math.Min(at + 10, code.Count);
            if (at + 2 >= stop || !Value(code[at + 1].opcode) || code[at + 1].labels.Count != 0)
                return 0;
            int depth = 0;
            for (int k = at + 2; k < stop; k++)
            {
                var op = code[k].opcode;
                if (code[k].labels.Count != 0 || code[k].blocks.Count != 0)
                    return 0;
                if (op == OpCodes.Ldelem_I4 && depth == 0)
                    return k - at;
                if (op == OpCodes.Stelem_I4 && depth == 1)
                {
                    write = true;
                    return k - at;
                }

                if (Value(op))
                    depth++;
                else if (depth >= 2 && (op == OpCodes.Add || op == OpCodes.Sub || op == OpCodes.Mul || op == OpCodes.Rem
                    || op == OpCodes.And || op == OpCodes.Or))
                    depth--;
                else
                    return 0;
            }

            return 0;
        }

        internal static bool PrivateArray(FieldInfo field)
        {
            if (!field.IsPrivate || !field.IsInitOnly || !field.IsStatic || field.FieldType != typeof(int[]))
                return false;
            var init = field.DeclaringType.TypeInitializer;
            if (init == null)
                return false;
            var code = PatchProcessor.GetOriginalInstructions(init);
            // One private allocation. No alias via dup or initial publishing.
            return code.Count == 4 && AutoDelta.Integer(code[0].opcode) && code[1].opcode == OpCodes.Newarr
                && code[1].operand == typeof(int) && code[2].opcode == OpCodes.Stsfld
                && (code[2].operand as FieldInfo) == field && code[3].opcode == OpCodes.Ret;
        }
    }
}
