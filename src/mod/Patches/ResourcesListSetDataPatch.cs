#nullable disable
using System.Diagnostics;
using Game.Info;
using Game.ObjectInfoDataScripts;
using Game.UI.Windows.Elements.PlanMissionElements;
using HarmonyLib;
using UIPlanMissionElements;

namespace SolarExpanseFasterCargoPlanner.Patches
{
    [HarmonyPatch(typeof(ResourcesList), nameof(ResourcesList.SetData),
        new[] { typeof(CargoAll), typeof(ObjectInfo), typeof(ObjectInfo), typeof(PMTabCargo) })]
    internal static class ResourcesListSetDataPatch
    {
        static RowReuse.Outcome _last;

        static bool Prefix(ResourcesList __instance, CargoAll _cargos, ObjectInfo _start, ObjectInfo _target,
            PMTabCargo _tabCargo, out Stopwatch __state)
        {
            __state = Plugin.LogTimings.Value ? Stopwatch.StartNew() : null;

            _last = Plugin.ReuseRows.Value
                ? RowReuse.TrySetData(__instance, _cargos, _start, _target, _tabCargo)
                : new RowReuse.Outcome { Reason = "disabled" };
            return !_last.Handled;
        }

        static void Postfix(ResourcesList __instance, Stopwatch __state)
        {
            if (__state == null) return;
            __state.Stop();
            int rows = __instance.listResorces.Count;
            string how = _last.Handled
                ? $"kept {_last.Kept}, built {_last.Built} of {_last.Rows} rows"
                : $"full rebuild ({_last.Reason}), list now holds {rows} entries";
            Plugin.Log.LogInfo($"Cargo list refresh: {__state.Elapsed.TotalMilliseconds:F1} ms, {how}");
        }
    }
}
