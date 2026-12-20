using System.Reflection;
using DevTools.Testing;
using HarmonyLib;
using JetBrains.Annotations;
using RimWorld;
using SmashTools;
using UnityEngine.Assertions;
using Verse;
using static Vehicles.Tests.VehicleGroup;

namespace Vehicles;

internal static class TestDefGenerator
{
  private const string MockTexPath = "Things/Building/Furniture/Bed/SleepSpot";

  private static readonly FieldInfo FleshField;

  static TestDefGenerator()
  {
    FleshField = AccessTools.Field(typeof(RaceProperties), "fleshType");
  }

  public static void ClearStatWorkerCaches(VehicleDef vehicleDef)
  {
    foreach (VehicleStatDef statDef in DefDatabase<VehicleStatDef>.AllDefsListForReading)
    {
      statDef.Worker.ClearCachedBaseValues(vehicleDef);
    }
  }

  public static TransientDef<VehicleDef> CreateTransientVehicleDef(string defName,
    [CanBeNull] MockSettings settings)
  {
    Assert.IsNotNull(FleshField);

    VehicleBuildDef buildDef = new()
    {
      defName = $"{defName}_Blueprint",
      label = $"{settings?.debugLabel ?? defName} Blueprint",
      modContentPack = VehicleMod.content,
      thingClass = typeof(VehicleBuilding),
      terrainAffordanceNeeded = TerrainAffordanceDefOf.Heavy,
      clearBuildingArea = true,
      category = ThingCategory.Building,
      rotatable = true,
      blockWind = true,
      useHitPoints = true,
      size = settings?.size ?? IntVec2.One,
      graphicData = new GraphicDataRGB
      {
        graphicClass = typeof(Graphic_Single),
        texPath = MockTexPath,
      },
      building = new BuildingProperties
      {
        canPlaceOverImpassablePlant = false,
        paintable = false
      }
    };
    VehicleDef vehicleDef = new()
    {
      defName = defName,
      label = settings?.debugLabel ?? $"{defName}_LABEL",
      modContentPack = VehicleMod.content,
      thingClass = typeof(VehiclePawn),
      category = ThingCategory.Pawn,
      tickerType = TickerType.Normal,
      selectable = true,
      useHitPoints = false,
      properties = settings?.properties ?? new VehicleProperties(),
      drawProperties = settings?.drawProperties ?? new VehicleDrawProperties(),
      size = buildDef.size,
      graphicData = new GraphicDataRGB
      {
        graphicClass = typeof(Graphic_Vehicle),
        texPath = MockTexPath,
      },

      race = new RaceProperties
      {
        body = DefDatabase<BodyDef>.GetNamed("emptyBody"),
        trainability = DefDatabase<TrainabilityDef>.GetNamed("None"),
        thinkTreeMain = DefDatabase<ThinkTreeDef>.GetNamed("Vehicle"),
        thinkTreeConstant = DefDatabase<ThinkTreeDef>.GetNamed("Vehicle_Constant"),
        intelligence = Intelligence.ToolUser,
        needsRest = false,
        hasGenders = false,
        foodType = FoodTypeFlags.None,
        alwaysAwake = true,
        doesntMove = true,

        baseBodySize = 1,

        lifeStageAges =
        [
          new LifeStageAge
          {
            def = DefDatabase<LifeStageDef>.GetNamed("MechanoidFullyFormed"),
            minAge = 0,
          }
        ]
      }
    };
    FleshField.SetValue(vehicleDef.race, DefDatabase<FleshTypeDef>.GetNamed("MetalVehicle"));
    vehicleDef.buildDef = buildDef;
    buildDef.thingToSpawn = vehicleDef;

    if (settings != null)
    {
      ApplySettingOverrides(vehicleDef, settings);
    }

    TransientDef<VehicleDef> defs = new(vehicleDef);
    defs.AddTransient(buildDef);
    foreach (Def def in VehicleMod.GenerateAllImpliedDefs(vehicleDef, hotReload: false))
    {
      Assert.IsNotNull(def);
      defs.AddTransient(def);
    }
    vehicleDef.PostLoad();
    vehicleDef.ResolveReferences();
    vehicleDef.PostDefDatabase();
    DefIndexManager.Add(vehicleDef);
    return defs;
  }

  private static void ApplySettingOverrides(VehicleDef def, MockSettings settings)
  {
    def.type = settings.type;
    def.components = settings.components;

    if (!settings.comps.NullOrEmpty())
    {
      foreach (CompProperties compProps in settings.comps)
      {
        compProps.ResolveReferences(def);
        def.comps.Add(compProps);
      }
    }
    if (!settings.statModifiers.NullOrEmpty())
    {
      def.vehicleStats = [.. settings.statModifiers];
    }
    else
    {
      // Default values to ensure vehicle is at least moveable if required
      def.vehicleStats =
      [
        new VehicleStatModifier
        {
          statDef = VehicleStatDefOf.MoveSpeed,
          value = (settings.permissions & VehiclePermissions.Mobile) != 0 ? 10 : 0
        },
        new VehicleStatModifier
        {
          statDef = VehicleStatDefOf.CargoCapacity,
          value = 1,
        }
      ];
    }
    ClearStatWorkerCaches(def);
    def.RecacheMovementPermissions();

    int totalSlots = settings.passengers + settings.prisoners + settings.slaves + settings.extraSlots;
    if (totalSlots > 0)
    {
      def.properties.roles =
      [
        new VehicleRole
        {
          key = "Passenger",
          slots = totalSlots
        }
      ];
    }

    if ((settings.permissions & VehiclePermissions.Autonomous) == 0)
    {
      def.properties.roles.Add(new VehicleRole
      {
        key = "Driver",
        slots = settings.drivers,
        slotsToOperate = settings.drivers,
        handlingTypes = HandlingType.Movement
      });
    }
  }
}