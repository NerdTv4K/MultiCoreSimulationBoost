using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Watki.PatchAnalysis
{
    internal enum Effect
    {
        HostDefault,
        NoExtraLock,
        GuardHelper,
        GuardPostfix
    }

    internal static class AutoPlanner
    {
        internal sealed class Entry
        {
            internal MethodBase Target;
            internal MethodInfo Fn;
            internal Patch Hook;
            internal string Key, Kind;
            internal bool Candidate, Post;
        }

        internal sealed class Plan
        {
            internal Effect Mode = Effect.HostDefault;
            internal string[] Names = new string[0];
            internal string Why = "outside-scope";
            internal AutoAccess Access;
        }

        const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static bool Unique(MethodInfo m)
        {
            int n = 0;
            foreach (var f in m.DeclaringType.GetMethods(Declared))
                if (f.Name == m.Name)
                    n++;
            return n == 1;
        }

        static void Collect(Dictionary<string, List<Entry>> map, Func<Patch, bool> handled, MethodBase target, IEnumerable<Patch> patches, string kind)
        {
            foreach (var p in patches)
            {
                MethodInfo f = p.PatchMethod;
                if (f == null || f.DeclaringType == null || string.IsNullOrEmpty(p.owner) || handled(p))
                    continue;
                string type = f.DeclaringType.FullName;
                string key = p.owner + "|" + type + "." + f.Name;
                List<Entry> list;
                if (!map.TryGetValue(key, out list))
                    map.Add(key, list = new List<Entry>());
                list.Add(new Entry
                {
                    Target = target, Hook = p, Fn = f, Key = key, Kind = kind,
                    Post = kind == "post", Candidate = (kind == "post" || kind == "rewrite") && InScope(target)
                });
            }
        }

        static bool CanWrap(Entry e)
        {
            // The scheduler enters at Priority.First+100, and exits in a finalizer.
            // Do not rely on priority if a custom order could take precedence.
            var info = Harmony.GetPatchInfo(e.Target);
            if (info == null || info.Postfixes.Count != 1 || info.Finalizers.Count != 0)
                return false;
            var p = e.Hook;
            return p.priority < Priority.First + 100 && (p.before == null || p.before.Length == 0) && (p.after == null
                || p.after.Length == 0);
        }

        internal static Plan Infer(Entry e)
        {
            var result = new Plan();
            if (!e.Candidate || e.Target.DeclaringType == null || e.Target.IsStatic
                || e.Target.ContainsGenericParameters || e.Fn.DeclaringType == null || !e.Fn.IsStatic
                || e.Fn.ContainsGenericParameters || !Unique(e.Fn))
                return result;
            MethodInfo helper = null;
            if (!e.Post)
            {
                var pair = PatchEvidence.Get(e.Target, e.Fn);
                result.Why = AutoDelta.Check(e.Target, e.Fn, pair, out helper);
                if (!result.Why.StartsWith("ok-", StringComparison.Ordinal))
                    return result;
                if (helper != null && !Unique(helper))
                {
                    result.Why = "ambiguous-helper";
                    return result;
                }

                for (var prev = pair.Previous; prev != null; prev = prev.Previous)
                {
                    MethodInfo priorHelper;
                    if (AutoDelta.Check(e.Target, e.Fn, prev, out priorHelper) != result.Why || helper != priorHelper)
                    {
                        result.Why = "conflicting-observations";
                        return result;
                    }
                }
            }
            else
            {
                if (e.Fn.ReturnType != typeof(void))
                {
                    result.Why = "postfix-return";
                    return result;
                }

                result.Why = "ok-postfix";
            }

            if (e.Post || helper != null)
            {
                var access = result.Access = new AutoAccess();
                if (!access.Inspect(e.Post ? e.Fn : helper, e.Post))
                {
                    result.Why = access.Reason;
                    return result;
                }

                if (access.NeedsLock)
                {
                    if (e.Post && !CanWrap(e))
                    {
                        result.Why = "postfix-order";
                        return result;
                    }

                    if (helper != null)
                        result.Names = new[]
                        {
                            helper.Name
                        };
                    result.Mode = e.Post ? Effect.GuardPostfix : Effect.GuardHelper;
                }
                else
                    result.Mode = Effect.NoExtraLock;
            }
            else
                result.Mode = Effect.NoExtraLock;
            return result;
        }

        internal static bool Agree(Entry a, Entry b, Plan x, Plan y)
        {
            return a.Fn == b.Fn && a.Kind == b.Kind && a.Target != b.Target && b.Candidate && x.Mode == y.Mode
                && string.Join(",", x.Names) == string.Join(",", y.Names);
        }

        static bool InScope(MethodBase target)
        {
            var t = target.DeclaringType;
            return t != null && PatchEvidence.Wanted(target) && (typeof(VehicleAI).IsAssignableFrom(t)
                || typeof(CitizenAI).IsAssignableFrom(t) || typeof(BuildingAI).IsAssignableFrom(t));
        }

        // Only suggest a scope if every use of the scheduler's callback key agrees.
        // A prefix or out-of-scope registration can veto the entire group.
        internal static void Scan(Func<Patch, bool> handled, Action<Entry, Plan> report)
        {
            var map = new Dictionary<string, List<Entry>>();
            foreach (var m in new List<MethodBase>(Harmony.GetAllPatchedMethods()))
            {
                var p = Harmony.GetPatchInfo(m);
                if (p == null)
                    continue;
                Collect(map, handled, m, p.Prefixes, "pre");
                Collect(map, handled, m, p.Transpilers, "rewrite");
                Collect(map, handled, m, p.Postfixes, "post");
                Collect(map, handled, m, p.Finalizers, "final");
            }

            foreach (var sites in map.Values)
            {
                if (!sites.Exists(delegate (Entry s)
                {
                    return s.Candidate;
                }))
                    continue;
                var plans = new List<Plan>();
                var targets = new HashSet<MethodBase>();
                bool valid = true;
                foreach (var site in sites)
                {
                    Plan p;
                    try
                    {
                        p = Infer(site);
                    }
                    catch (Exception ex)
                    {
                        p = new Plan
                        {
                            Why = "inspection-" + ex.GetType().Name
                        };
                    }

                    plans.Add(p);
                    if (p.Mode == Effect.HostDefault || !targets.Add(site.Target) || (site != sites[0]
                        && !Agree(sites[0], site, plans[0], p)))
                        valid = false;
                }

                for (int i = 0; i < sites.Count; i++)
                {
                    if (!sites[i].Candidate)
                        continue;
                    var p = plans[i];
                    if (!valid && p.Mode != Effect.HostDefault)
                    {
                        p.Mode = Effect.HostDefault;
                        p.Why = "group-veto";
                        p.Names = new string[0];
                    }

                    report(sites[i], p);
                }
            }
        }
    }
}
