using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using JetBrains.Annotations;
using SmashTools;
using SmashTools.Collections;
using UnityEngine.Assertions;
using Verse;

namespace Vehicles;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public abstract class GridOwnerList<T> where T : IPathConfig
{
  protected readonly List<VehicleDef> vehicleDefs;

  protected DefList<VehicleDef, VehicleDef> piggyToOwner;
  protected DefList<T, VehicleDef> configs;
  protected object gridOwnerLock = new();

  public event OwnershipTransferred OnOwnershipTransfer;

  public bool AnyOwners { get; private set; }

  public VehicleDef[] AllOwners { get; private set; }

  public IEnumerable<VehicleDef> AllPiggies
  {
    get
    {
      foreach (VehicleDef vehicleDef in vehicleDefs)
      {
        if (!IsOwner(vehicleDef))
          yield return vehicleDef;
      }
    }
  }

  /// <summary>
  /// Ownership of region grid is being transferred from one VehicleDef to another.
  /// </summary>
  public delegate void OwnershipTransferred(VehicleDef from, VehicleDef to);

  protected GridOwnerList(List<VehicleDef> vehicleDefs)
  {
    // Can be passed in the DefDatabase list, so we need a fresh copy to avoid accidentally sharing
    // the same list between local and world map grid owners.
    this.vehicleDefs = [.. vehicleDefs];
    Init();
  }

  private void Init()
  {
    GenerateConfigs();
    piggyToOwner = new DefList<VehicleDef, VehicleDef>(OnDefAdded, OnDefRemoved);
    AllOwners = SeparateIntoGroups();
    AnyOwners = AllOwners.Length > 0;
  }

  protected abstract void GenerateConfigs();

  protected abstract bool CanTransferOwnershipTo(VehicleDef vehicleDef);

  private void OnDefRemoved(IDefIndex<VehicleDef> indexer)
  {
    VehicleDef vehicleDef = indexer.Def;
    bool isOwner = IsOwner(vehicleDef);
    if (isOwner)
    {
      TryForfeitOwnership(vehicleDef);
    }
    vehicleDefs.Remove(vehicleDef);
    if (isOwner)
    {
      AllOwners = vehicleDefs.Where(IsOwner).ToArray();
      AnyOwners = AllOwners.Length > 0;
    }
  }

  private VehicleDef OnDefAdded(VehicleDef vehicleDef)
  {
    vehicleDefs.Add(vehicleDef);

    if (TryGetOwner(vehicleDef, AllOwners, out VehicleDef ownerDef))
      return ownerDef;

    AllOwners = [.. AllOwners, vehicleDef];
    AnyOwners = true;
    return vehicleDef;
  }

  protected VehicleDef[] SeparateIntoGroups(bool compress = true)
  {
    List<VehicleDef> owners = [];
    foreach (VehicleDef vehicleDef in vehicleDefs)
    {
      if (TryGetOwner(vehicleDef, owners, out VehicleDef ownerDef) && compress)
      {
        piggyToOwner[vehicleDef] = ownerDef;
      }
      else
      {
        piggyToOwner[vehicleDef] = vehicleDef;
        owners.Add(vehicleDef);
      }
    }
    return owners.ToArray();
  }

  protected bool TryGetOwner(VehicleDef vehicleDef, IEnumerable<VehicleDef> owners, out VehicleDef ownerDef)
  {
    T config = configs[vehicleDef];
    foreach (VehicleDef checkingOwner in owners)
    {
      ownerDef = checkingOwner;
      if (config.UsesRegions == configs[ownerDef].UsesRegions &&
        config.MatchesReachability(configs[ownerDef]))
      {
        return true;
      }
    }
    ownerDef = null;
    return false;
  }

  public bool TryForfeitOwnership(VehicleDef ownerDef)
  {
    Assert.IsTrue(IsOwner(ownerDef));
    foreach (VehicleDef piggyDef in GetPiggies(ownerDef))
    {
      if (CanTransferOwnershipTo(piggyDef))
      {
        TransferOwnership(piggyDef);
        return true;
      }
    }
    return false;
  }

  /// <summary>
  /// Forfeit ownership for a VehicleDef which is about to be removed. Bypass any enablement checks
  /// and get this transfered over to any vehicle def available.
  /// </summary>
  /// <param name="ownerDef">Owner forfeiting grid to any available piggybacker.</param>
  /// <returns>
  /// <see langword="true"/> if successfully transfered to another vehicle def; otherwise <see langword="false"/>.
  /// </returns>
  public bool ForfeitOwnershipForTeardown(VehicleDef ownerDef)
  {
    Assert.IsTrue(IsOwner(ownerDef));
    if (TryForfeitOwnership(ownerDef))
      return true;

    VehicleDef firstPiggy = GetPiggies(ownerDef).FirstOrFallback();
    if (firstPiggy != null)
    {
      TransferOwnership(firstPiggy);
      return true;
    }
    return false;
  }

  public void TransferOwnership(VehicleDef vehicleDef)
  {
    VehicleDef ownerDef;
    lock (gridOwnerLock)
    {
      ownerDef = GetOwner(vehicleDef);

      // Already has ownership
      if (vehicleDef == ownerDef)
        return;

      // Point all piggies of the previous owner over to this new owner
      foreach (VehicleDef piggyDef in GetPiggies(ownerDef))
      {
        Interlocked.Exchange(ref piggyToOwner[piggyDef.DefIndex], vehicleDef.DefIndex);
      }
      Interlocked.Exchange(ref piggyToOwner[ownerDef.DefIndex], vehicleDef.DefIndex);

      int index = Array.IndexOf(AllOwners, ownerDef);
      Interlocked.Exchange(ref AllOwners[index], vehicleDef);
    }
    OnOwnershipTransfer?.Invoke(ownerDef, vehicleDef);
  }

  public bool IsOwner(VehicleDef vehicleDef)
  {
    return piggyToOwner[vehicleDef] == vehicleDef;
  }

  // TODO 1.8 - Remove
  [Obsolete("Use VehicleDef overload instead.")]
  public bool IsOwner(int id)
  {
    lock (gridOwnerLock)
    {
      return piggyToOwner[id] == id;
    }
  }

  public VehicleDef GetOwner(VehicleDef vehicleDef)
  {
    if (IsOwner(vehicleDef.DefIndex))
      return vehicleDef;

    lock (gridOwnerLock)
    {
      int id = piggyToOwner[vehicleDef.DefIndex];
      return GetOwner(id);
    }
  }

  private VehicleDef GetOwner(int ownerId)
  {
    lock (gridOwnerLock)
    {
      foreach (VehicleDef vehicleDef in AllOwners)
      {
        if (vehicleDef.DefIndex == ownerId)
          return vehicleDef;
      }
    }
    Log.Error($"Unable to find owner by id {ownerId}");
    return null;
  }

  public IEnumerable<VehicleDef> GetPiggies(VehicleDef vehicleDef)
  {
    Assert.IsTrue(IsOwner(vehicleDef));
    foreach (VehicleDef piggyDef in AllPiggies)
    {
      VehicleDef ownerDef = GetOwner(piggyDef);
      if (ownerDef == vehicleDef)
        yield return piggyDef;
    }
  }
}