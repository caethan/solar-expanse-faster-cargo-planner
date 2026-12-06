#nullable disable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Game.Info;
using Game.ObjectInfoDataScripts;
using Game.UI.Windows.Elements.PlanMissionElements;
using Game.UI.Windows.Windows;
using HarmonyLib;
using UIPlanMissionElements;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace SolarExpanseFasterCargoPlanner
{
    /// <summary>
    /// An incremental replacement for <c>ResourcesList.SetData</c>.
    ///
    /// The game refreshes the cargo list after every edit by destroying every row and instantiating
    /// a new one per cargo item, and building each row walks the whole cargo list several times
    /// (crew totals, free space, dropdown selections). One click therefore costs O(n) prefab
    /// instantiations plus O(n²) list work, and filling a ship with n modules costs O(n³).
    ///
    /// The rule here: a row is kept when its cargo item is still in the list and the row is a
    /// <b>locked module row</b> — every module row except the last is locked (dropdown, crew slider
    /// and delete button disabled), so its content cannot have changed since it was built. Every
    /// other row is rebuilt exactly as the game builds it: resource rows (editable, and re-clamped
    /// to what is on the planet), the last module row (the one the player interacts with), and rows
    /// for new cargo. Everything outside the row loop mirrors the original method line by line.
    /// </summary>
    internal static class RowReuse
    {
        // ResourcesList private state
        static readonly AccessTools.FieldRef<ResourcesList, CargoAll> Cargos = AccessTools.FieldRefAccess<ResourcesList, CargoAll>("cargos");
        static readonly AccessTools.FieldRef<ResourcesList, PMTabCargo> TabCargo = AccessTools.FieldRefAccess<ResourcesList, PMTabCargo>("tabCargo");
        static readonly AccessTools.FieldRef<ResourcesList, ISpacecraftInfo> Spacecraft = AccessTools.FieldRefAccess<ResourcesList, ISpacecraftInfo>("spacecraft");
        static readonly AccessTools.FieldRef<ResourcesList, double?> LoadLimit2 = AccessTools.FieldRefAccess<ResourcesList, double?>("loadLimit2");
        static readonly AccessTools.FieldRef<ResourcesList, ObjectInfo> Start = AccessTools.FieldRefAccess<ResourcesList, ObjectInfo>("start");
        static readonly AccessTools.FieldRef<ResourcesList, ObjectInfo> Target = AccessTools.FieldRefAccess<ResourcesList, ObjectInfo>("target");
        static readonly AccessTools.FieldRef<ResourcesList, Toggle> ToggleEntireAsteroid = AccessTools.FieldRefAccess<ResourcesList, Toggle>("toggleEntireAsteroid");
        static readonly AccessTools.FieldRef<ResourcesList, Button> AddCargoButton = AccessTools.FieldRefAccess<ResourcesList, Button>("addCargo");
        static readonly AccessTools.FieldRef<ResourcesList, Button> AddSpecialToOrbitButton = AccessTools.FieldRefAccess<ResourcesList, Button>("addSpecialToOrbit");

        // ResourcesList private row builders
        static readonly Action<ResourcesList, Cargo> OnClickAddCargo =
            AccessTools.MethodDelegate<Action<ResourcesList, Cargo>>(AccessTools.Method(typeof(ResourcesList), "OnClickAddCargo"));
        static readonly Action<ResourcesList, Cargo> OnClickAddCargoToOrbit =
            AccessTools.MethodDelegate<Action<ResourcesList, Cargo>>(AccessTools.Method(typeof(ResourcesList), "OnClickAddCargoToOrbit"));
        static readonly Action<ResourcesList, Cargo, bool> OnClickAddSpecial =
            AccessTools.MethodDelegate<Action<ResourcesList, Cargo, bool>>(AccessTools.Method(typeof(ResourcesList), "OnClickAddSpecial"));
        static readonly Action<ResourcesList, Cargo> OnClickAddSpecialToOrbit =
            AccessTools.MethodDelegate<Action<ResourcesList, Cargo>>(AccessTools.Method(typeof(ResourcesList), "OnClickAddSpecialToOrbit"));
        static readonly System.Reflection.MethodInfo ResorceOnonDestroing = AccessTools.Method(typeof(ResourcesList), "ResorceOnonDestroing");

        // ResorceRow / Facility private state
        static readonly AccessTools.FieldRef<ResorceRow, Cargo> RowCargo = AccessTools.FieldRefAccess<ResorceRow, Cargo>("cargo");
        static readonly AccessTools.FieldRef<ResorceRow, DropDownEnum> RowModuleDropDown = AccessTools.FieldRefAccess<ResorceRow, DropDownEnum>("moduleDropDown");
        static readonly AccessTools.FieldRef<ResorceRow, Image> RowWarningSpaceStation = AccessTools.FieldRefAccess<ResorceRow, Image>("warningSpaceStation");
        static readonly AccessTools.FieldRef<Facility, List<DropDownEnum>> DropDownSelects = AccessTools.FieldRefAccess<Facility, List<DropDownEnum>>("dropDownSelects");

        enum Section { GravityAssist, Cargo, CargoToOrbit, CyclicalStart }

        struct Entry
        {
            public Cargo Cargo;
            public Section Section;
        }

        internal struct Outcome
        {
            public bool Handled;
            public string Reason;
            public int Rows;
            public int Kept;
            public int Built;
        }

        /// <summary>Returns Handled=false, having changed nothing, when the original method should run.</summary>
        internal static Outcome TrySetData(ResourcesList self, CargoAll _cargos, ObjectInfo _start, ObjectInfo _target, PMTabCargo _tabCargo)
        {
            if (Patches.CargoEditScopePatch.Depth <= 0) return Skip("not a cargo edit");
            if (_cargos == null || _tabCargo == null) return Skip("no cargo or tab");
            if (!ReferenceEquals(Cargos(self), _cargos)) return Skip("different cargo set");
            if (!ReferenceEquals(TabCargo(self), _tabCargo)) return Skip("different tab");
            var spacecraft = Spacecraft(self);
            if (spacecraft == null) return Skip("no spacecraft");

            var rows = self.listResorces;
            if (rows.Count == 0) return Skip("no rows to keep");

            if (!TryBuildDesired(_cargos, _tabCargo, spacecraft, out var desired)) return Skip("null cargo item");

            // Existing rows by cargo. The original adds every row it builds twice (and subscribes
            // twice), so duplicates are expected; count them to preserve that shape.
            var rowByCargo = new Dictionary<Cargo, ResorceRow>(RefEq<Cargo>.Instance);
            var multiplicity = new Dictionary<ResorceRow, int>(RefEq<ResorceRow>.Instance);
            foreach (var row in rows)
            {
                if (row == null) return Skip("destroyed row in list");
                var cargo = RowCargo(row);
                if (cargo == null) return Skip("row without cargo");
                if (rowByCargo.TryGetValue(cargo, out var existing))
                {
                    if (!ReferenceEquals(existing, row)) return Skip("two rows for one cargo item");
                }
                else
                {
                    rowByCargo[cargo] = row;
                }
                multiplicity.TryGetValue(row, out var n);
                multiplicity[row] = n + 1;
            }

            int lastModule = -1;
            for (int i = 0; i < desired.Count; i++)
            {
                if (desired[i].Cargo.resourceTypeType != EResourceTypeType.resorces) lastModule = i;
            }

            // Pick the rows to keep.
            var keep = new HashSet<Cargo>(RefEq<Cargo>.Instance);
            var selections = new Dictionary<Facility, HashSet<DropDownEnum>>(RefEq<Facility>.Instance);
            for (int i = 0; i < desired.Count; i++)
            {
                var cargo = desired[i].Cargo;
                if (i == lastModule || cargo.resourceTypeType == EResourceTypeType.resorces) continue;
                if (!rowByCargo.TryGetValue(cargo, out var row) || keep.Contains(cargo)) continue;
                if (!cargo.fromAtoBtoC)
                {
                    var module = cargo.SourceModule;
                    if (module == null) continue;
                    // A kept row keeps its claim on one unit of its module. If the claim is gone,
                    // selections were reset under us and only a full rebuild restores them.
                    if (!HoldsSelection(module, RowModuleDropDown(row), selections)) return Skip("dropdown selections were reset");
                }
                keep.Add(cargo);
            }
            if (keep.Count == 0) return Skip("nothing to keep");

            var keptRows = new HashSet<ResorceRow>(RefEq<ResorceRow>.Instance);
            foreach (var cargo in keep) keptRows.Add(rowByCargo[cargo]);

            var outcome = new Outcome { Handled = true, Rows = desired.Count, Kept = keep.Count };
            var pendingKept = new HashSet<ResorceRow>(keptRows, RefEq<ResorceRow>.Instance);
            try
            {
                Apply(self, _cargos, _start, _target, _tabCargo, spacecraft, desired, keep, rowByCargo, keptRows, pendingKept, multiplicity, ref outcome);
                return outcome;
            }
            catch (Exception e)
            {
                // Recover by letting the original rebuild everything: it destroys every row in
                // listResorces, so put back any kept row not yet re-listed.
                Plugin.Log.LogError("Incremental cargo list refresh failed, falling back to a full rebuild: " + e);
                foreach (var row in pendingKept)
                {
                    for (int i = 0; i < multiplicity[row]; i++) rows.Add(row);
                }
                return Skip("error, rebuilt");
            }
        }

        static void Apply(ResourcesList self, CargoAll _cargos, ObjectInfo _start, ObjectInfo _target, PMTabCargo _tabCargo,
            ISpacecraftInfo spacecraft, List<Entry> desired, HashSet<Cargo> keep, Dictionary<Cargo, ResorceRow> rowByCargo,
            HashSet<ResorceRow> keptRows, HashSet<ResorceRow> pendingKept, Dictionary<ResorceRow, int> multiplicity, ref Outcome outcome)
        {
            var rows = self.listResorces;
            var onDestroying = (Action<ResorceRow>)Delegate.CreateDelegate(typeof(Action<ResorceRow>), self, ResorceOnonDestroing);

            // --- mirrors ResourcesList.SetData up to the row loop ---
            TabCargo(self) = _tabCargo;
            Action onFreeSpaceChange = self.CargosOnFreeSpaceChange;
            if (Cargos(self) != null) Cargos(self).freeSpaceChange -= onFreeSpaceChange;
            Cargos(self) = _cargos;
            var toggle = ToggleEntireAsteroid(self);
            if (toggle != null && _cargos != null) toggle.SetIsOnWithoutNotify(_cargos.entireAsteroid);
            if (_cargos != null) _cargos.freeSpaceChange += onFreeSpaceChange;

            var destroyed = new HashSet<Transform>(RefEq<Transform>.Instance);
            foreach (var row in rows)
            {
                if (keptRows.Contains(row)) continue;
                row.onDestroing -= onDestroying;
                row.BeforeOnDestroy();
                destroyed.Add(row.transform);
                Object.Destroy(row.gameObject);
            }
            rows.Clear();

            LoadLimit2(self) = null;
            if (_tabCargo != null && _tabCargo.PlanMissionWindow.PMMissionParameter.DV11.HasValue)
            {
                self.RecalculateLoadLimit2a();
            }

            // --- the row loop: kept rows are re-listed, the rest built as the original builds them ---
            var ordered = new List<ResorceRow>(desired.Count);
            var orderedSet = new HashSet<ResorceRow>(RefEq<ResorceRow>.Instance);
            var reusable = new HashSet<Cargo>(keep, RefEq<Cargo>.Instance);
            foreach (var entry in desired)
            {
                var cargo = entry.Cargo;
                ResorceRow row;
                if (reusable.Remove(cargo))
                {
                    row = rowByCargo[cargo];
                    for (int i = 0; i < multiplicity[row]; i++) rows.Add(row);
                    pendingKept.Remove(row);
                }
                else
                {
                    row = BuildRow(self, spacecraft, entry);
                    outcome.Built++;
                }
                if (orderedSet.Add(row)) ordered.Add(row);
            }

            EnsureSiblingOrder(ordered, destroyed);
            RefreshSpaceStationWarnings(keptRows, _tabCargo);

            // --- mirrors ResourcesList.SetData after the row loop ---
            self.CheckAddModuleDisable();
            Start(self) = _start;
            Target(self) = _target;
            if (self.ShowAddResourceToOrbit())
            {
                AddCargoButton(self).gameObject.SetActive(false);
                self.addCargoToOrbit.gameObject.SetActive(true);
                self.addSpecial.gameObject.SetActive(false);
                AddSpecialToOrbitButton(self).gameObject.SetActive(true);
            }
            else
            {
                AddCargoButton(self).gameObject.SetActive(true);
                self.addCargoToOrbit.gameObject.SetActive(false);
                self.addSpecial.gameObject.SetActive(true);
                AddSpecialToOrbitButton(self).gameObject.SetActive(false);
            }
            self.UpdateTextCyclicalMission();
        }

        /// <summary>One iteration of the original row loop, verbatim, including its second SetData and double listing.</summary>
        static ResorceRow BuildRow(ResourcesList self, ISpacecraftInfo spacecraft, Entry entry)
        {
            var cargo = entry.Cargo;
            bool isResource = cargo.resourceTypeType == EResourceTypeType.resorces;
            switch (entry.Section)
            {
                case Section.GravityAssist:
                    if (isResource) OnClickAddCargoToOrbit(self, cargo); else OnClickAddSpecial(self, cargo, false);
                    break;
                case Section.Cargo:
                    if (isResource) OnClickAddCargo(self, cargo); else OnClickAddSpecial(self, cargo, false);
                    break;
                case Section.CargoToOrbit:
                    if (isResource) OnClickAddCargoToOrbit(self, cargo);
                    else
                    {
                        Debug.Log("add module to cargo??");
                        OnClickAddSpecialToOrbit(self, cargo);
                    }
                    break;
                case Section.CyclicalStart:
                    OnClickAddSpecial(self, cargo, true);
                    break;
            }

            var rows = self.listResorces;
            var row = rows[rows.Count - 1];
            row.onDestroing += (Action<ResorceRow>)Delegate.CreateDelegate(typeof(Action<ResorceRow>), self, ResorceOnonDestroing);
            row.SetData(cargo, spacecraft.GetTypeSpaceCraft().GetMAXLifeSupport(spacecraft.GetCompany()), self,
                buttonRemoveHide: entry.Section == Section.CyclicalStart);
            rows.Add(row);
            return row;
        }

        /// <summary>The cargo items the original gives a row, in the original's order.</summary>
        static bool TryBuildDesired(CargoAll cargos, PMTabCargo tabCargo, ISpacecraftInfo spacecraft, out List<Entry> desired)
        {
            desired = new List<Entry>(cargos.listCargoGravityAssists.Count + cargos.listCargo.Count + cargos.listCargoToOrbit.Count);
            if (!AddSection(desired, cargos.listCargoGravityAssists, Section.GravityAssist)) return false;
            if (!AddSection(desired, cargos.listCargo, Section.Cargo)) return false;
            if (!AddSection(desired, cargos.listCargoToOrbit, Section.CargoToOrbit)) return false;

            if (tabCargo.Stage == PlanMissionWindow.EStageWindow.CargoB
                && tabCargo.PlanMissionWindow is PlanCyclicalMissionWindow cyclical
                && cyclical.CycleMissionsDataData != null
                && cyclical.CycleMissionsDataData.CargoAllStart != null
                && cyclical.CycleMissionsDataData.CargoAllStart.listCargo != null)
            {
                foreach (var cargo in cyclical.CycleMissionsDataData.CargoAllStart.listCargo)
                {
                    if (cargo != null && spacecraft != null && cargo.resourceTypeType != EResourceTypeType.resorces)
                    {
                        desired.Add(new Entry { Cargo = cargo, Section = Section.CyclicalStart });
                    }
                }
            }
            return true;
        }

        static bool AddSection(List<Entry> desired, List<Cargo> list, Section section)
        {
            foreach (var cargo in list)
            {
                if (cargo == null) return false;
                desired.Add(new Entry { Cargo = cargo, Section = section });
            }
            return true;
        }

        static bool HoldsSelection(Facility module, DropDownEnum dropDown, Dictionary<Facility, HashSet<DropDownEnum>> cache)
        {
            if (dropDown == null) return false;
            if (!cache.TryGetValue(module, out var set))
            {
                var list = DropDownSelects(module);
                set = list == null
                    ? new HashSet<DropDownEnum>(RefEq<DropDownEnum>.Instance)
                    : new HashSet<DropDownEnum>(list, RefEq<DropDownEnum>.Instance);
                cache[module] = set;
            }
            return set.Contains(dropDown);
        }

        /// <summary>
        /// The original instantiates every row afresh, so rows end up as the parent's last children in
        /// list order. Kept rows sit where they were; move them only if the order would differ.
        /// Rows destroyed this call are still children until the end of the frame and are ignored.
        /// </summary>
        static void EnsureSiblingOrder(List<ResorceRow> ordered, HashSet<Transform> destroyed)
        {
            if (ordered.Count == 0) return;
            var parent = ordered[0].transform.parent;
            if (parent == null) return;

            bool inOrder = true;
            int next = ordered.Count - 1;
            for (int c = parent.childCount - 1; c >= 0 && next >= 0; c--)
            {
                var child = parent.GetChild(c);
                if (destroyed.Contains(child)) continue;
                if (!ReferenceEquals(child, ordered[next].transform)) { inOrder = false; break; }
                next--;
            }
            if (inOrder && next < 0) return;

            foreach (var row in ordered) row.transform.SetAsLastSibling();
        }

        /// <summary>
        /// A row's space-station warning depends on how many station modules the whole cargo holds,
        /// so the original's rebuild refreshes it on every row. Do the same for kept rows, computing
        /// the shared answer once per cargo set instead of once per row.
        /// </summary>
        static void RefreshSpaceStationWarnings(HashSet<ResorceRow> keptRows, PMTabCargo tabCargo)
        {
            Dictionary<CargoAll, bool> cannotTake = null;
            foreach (var row in keptRows)
            {
                var warning = RowWarningSpaceStation(row);
                if (warning == null) continue;
                try
                {
                    var cargo = RowCargo(row);
                    if (cargo != null && cargo.moduleData != null && cargo.moduleData.SpaceStationBuilding)
                    {
                        cannotTake ??= new Dictionary<CargoAll, bool>(RefEq<CargoAll>.Instance);
                        if (!cannotTake.TryGetValue(cargo.CargoAll, out var value))
                        {
                            value = !tabCargo.PlanMissionWindow.PMMissionParameter.Target.CheckCanTakeCargoSpaceStation(cargo.CargoAll);
                            cannotTake[cargo.CargoAll] = value;
                        }
                        warning.gameObject.SetActive(value);
                    }
                    else
                    {
                        warning.gameObject.SetActive(false);
                    }
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    Debug.LogError("try catch 781");
                }
            }
        }

        static Outcome Skip(string reason) => new Outcome { Handled = false, Reason = reason };

        sealed class RefEq<T> : IEqualityComparer<T> where T : class
        {
            public static readonly RefEq<T> Instance = new RefEq<T>();
            public bool Equals(T x, T y) => ReferenceEquals(x, y);
            public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
