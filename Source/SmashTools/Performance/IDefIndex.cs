using Verse;

namespace SmashTools;

/// <summary>
/// Assigns sequential indices
/// </summary>
/// <typeparam name="T">Def type used for grouping indices</typeparam>
public interface IDefIndex<out T> where T : Def
{
  /// <summary>
  /// Def being auto-indexed by <see cref="DefIndexManager"/>
  /// </summary>
  T Def { get; }

  /// <summary>
  /// Gets or sets the def index for static caches.
  /// </summary>
  int DefIndex { get; set; }
};