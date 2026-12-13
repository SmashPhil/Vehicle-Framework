using System;
using DevTools;
using JetBrains.Annotations;
using Vehicles.Config;

namespace Vehicles.Tests;

[PublicAPI]
[AttributeUsage(AttributeTargets.Method)]
internal sealed class LoadIfFeatureDisabledAttribute : MetaDataAttribute<bool>
{
  public LoadIfFeatureDisabledAttribute(string featureFlag) :
    base("Disabled", FeatureFlags.IsFeatureEnabled(featureFlag))
  {
  }
}
