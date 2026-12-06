#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using Game.UI.Windows.Elements.PlanMissionElements;
using HarmonyLib;
using UIPlanMissionElements;

namespace SolarExpanseFasterCargoPlanner.Patches
{
    /// <summary>
    /// Marks the window in which the cargo list is being refreshed because the player edited it
    /// (added or removed cargo), as opposed to the planner (re)initialising the tab.
    ///
    /// Only an edit may reuse rows. Initialisation paths (opening the tab, a new spacecraft, a
    /// preset, a cyclical-mission edit) first clear every module's dropdown selections with
    /// <c>Facility.UnSelectFromAllDropDowns</c>, so the rows that held those selections must be
    /// rebuilt to re-register them; those keep the game's full rebuild.
    /// </summary>
    [HarmonyPatch]
    internal static class CargoEditScopePatch
    {
        internal static int Depth;

        static readonly string[] TabCargoEdits =
        {
            "AddCargo", "AddCargoOrbit", "RemoveCargo", "OnWasAddFacility",
        };

        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(ResourcesList), "OnClickMultiAdd");
            yield return AccessTools.Method(typeof(ResourcesList), "OnClickMultiRemove");

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (var method in typeof(PMTabCargo).GetMethods(flags))
            {
                if (Array.IndexOf(TabCargoEdits, method.Name) >= 0) yield return method;
            }
        }

        static void Prefix() => Depth++;

        static Exception Finalizer(Exception __exception)
        {
            Depth--;
            return __exception;
        }
    }
}
