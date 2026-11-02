using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;

namespace MoreStandsForShops.Utilities;

/// <summary>
/// Tells apart the one rebuild of <c>StatsManager.itemDictionary</c> the game asks for from
/// the ones mods ask for.
///
/// Across the whole game assembly, <c>StatsManager.LoadItemsFromFolder()</c> has exactly one
/// caller: <c>StatsManager.RunStartStats()</c>. Every other call comes from a mod, and since
/// v0.5.0 that method opens with <c>itemDictionary.Clear()</c> and refills the dictionary from
/// <c>Resources</c> alone - so an extra call throws away every item that is not a vanilla
/// asset. Before v0.5.0 the method only added to the dictionary, which is why a mod that calls
/// it on every level load was harmless then and breaks modded content now.
///
/// The check is a stack walk, which is slow, but the method it guards runs once or twice per
/// level load.
/// </summary>
internal static class ItemDictionaryGuard
{
    private const string VanillaCallerType = "StatsManager";
    private const string VanillaCallerMethod = "RunStartStats";

    /// <summary>Frames that only carry the call and never explain where it came from.</summary>
    private static readonly string[] PlumbingAssemblies =
    {
        "0Harmony",
        "mscorlib",
        "System",
        "System.Core",
        "netstandard"
    };

    /// <summary>
    /// Engine assemblies that dispatch a call on somebody else's behalf. A UnityEvent wired up
    /// in a scene arrives as <c>UnityEngine.CoreModule (InvokableCall.Invoke)</c>, which says
    /// who delivered the call and nothing at all about who asked for it - and a UnityEvent
    /// stores its target by name, so such a call leaves no trace in compiled code either.
    /// Treating that as a culprit would both blame the engine and refuse a rebuild on no
    /// evidence, so these frames are stepped over like any other plumbing.
    /// </summary>
    private static readonly string[] DispatcherAssemblyPrefixes =
    {
        "UnityEngine",
        "Unity."
    };

    private static readonly HashSet<string> ReportedRequesters = new(StringComparer.Ordinal);

    /// <summary>
    /// True when the rebuild is the one <c>RunStartStats</c> performs, which is the only one
    /// the game itself makes.
    /// </summary>
    internal static bool IsVanillaRunStartRebuild()
    {
        StackTrace trace = new(1, false);

        for (int i = 0; i < trace.FrameCount; i++)
        {
            MethodBase method = trace.GetFrame(i)?.GetMethod();
            if (method?.DeclaringType == null)
                continue;

            if (method.DeclaringType.Name == VanillaCallerType && method.Name == VanillaCallerMethod)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Names the mod behind a rebuild the game did not ask for, so the log says who to go to.
    /// Returns null when nothing recognisable is on the stack.
    /// </summary>
    internal static string DescribeRequester()
    {
        StackTrace trace = new(1, false);

        for (int i = 0; i < trace.FrameCount; i++)
        {
            MethodBase method = trace.GetFrame(i)?.GetMethod();
            Type declaringType = method?.DeclaringType;
            if (declaringType == null)
                continue;

            Assembly assembly = declaringType.Assembly;
            if (assembly == typeof(ItemDictionaryGuard).Assembly)
                continue;

            string assemblyName = assembly.GetName().Name;
            if (assemblyName == "Assembly-CSharp" || IsPlumbing(assemblyName))
                continue;

            return $"{assemblyName} ({declaringType.Name}.{method.Name})";
        }

        return null;
    }

    /// <summary>True the first time a given requester is seen, so the log says it once.</summary>
    internal static bool ShouldReport(string requester)
    {
        return ReportedRequesters.Add(requester ?? "<unknown>");
    }

    private static bool IsPlumbing(string assemblyName)
    {
        foreach (string plumbing in PlumbingAssemblies)
        {
            if (string.Equals(assemblyName, plumbing, StringComparison.Ordinal))
                return true;
        }

        foreach (string prefix in DispatcherAssemblyPrefixes)
        {
            if (assemblyName.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
