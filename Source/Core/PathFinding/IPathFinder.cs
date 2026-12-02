using JetBrains.Annotations;

namespace CoreLib.PathFinding;

[PublicAPI]
public interface IPathFinder<in C, out P>
{
  Path FindPath(Path.Node start, Path.Node end, C context);

  IPathPromise<P> RequestPath(Path.Node start, Path.Node end, C context);
}