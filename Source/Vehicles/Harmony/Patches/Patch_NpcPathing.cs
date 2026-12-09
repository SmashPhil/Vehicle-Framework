using System.Linq;
using HarmonyLib;
using SmashTools;
using SmashTools.Patching;
using Verse;
using Verse.AI;

namespace Vehicles;

internal class Patch_NpcPathing : IPatchCategory
{
	PatchSequence IPatchCategory.PatchAt => PatchSequence.Async;

	void IPatchCategory.PatchMethods()
	{
		var closureType = AccessTools.Inner(typeof(JobDriver_Goto), "<>c__DisplayClass1_0");
		HarmonyPatcher.Patch(original: AccessTools.DeclaredMethod(closureType, "<MakeNewToils>b__0"),
			postfix: new HarmonyMethod(typeof(Patch_NpcPathing), nameof(GotoPreTickExit)));
		HarmonyPatcher.Patch(original: AccessTools.DeclaredMethod(closureType, "<MakeNewToils>b__6"),
			postfix: new HarmonyMethod(typeof(Patch_NpcPathing), nameof(GotoInitExit)));
	}

	private static void GotoPreTickExit(object __instance)
	{
		TryExitMapForVehicle(__instance, checkEdge: false);
	}

	private static void GotoInitExit(object __instance)
	{
		TryExitMapForVehicle(__instance, checkEdge: true);
	}

	private static void TryExitMapForVehicle(object closure, bool checkEdge)
	{
		// The delegate target is the closure, which captures the job driver.
		JobDriver_Goto driver =
			Traverse.Create(closure).Field("<>4__this").GetValue<JobDriver_Goto>();
		if (driver.pawn is VehiclePawn vehicle && driver.job is { exitMapOnArrival: true } && vehicle.Spawned)
		{
			Rot4 rot = CellRect.WholeMap(vehicle.Map).GetClosestEdge(vehicle.Position);
			// Only need to check 1 cell per edge, if 1 is touching then all on that edge will be.
			if (vehicle.PawnOccupiedCells(vehicle.Position, rot).Corners.Any(cell =>
				(checkEdge && cell.OnEdge(vehicle.Map)) || vehicle.Map.exitMapGrid.IsExitCell(cell)))
			{
				PathingHelper.ExitMapForVehicle(vehicle, driver.job);
			}
		}
	}
}
