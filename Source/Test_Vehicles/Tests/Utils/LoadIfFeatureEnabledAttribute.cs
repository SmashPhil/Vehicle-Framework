using System;
using DevTools;
using JetBrains.Annotations;
using Vehicles.Config;

namespace Vehicles.Tests;

[PublicAPI]
[AttributeUsage(AttributeTargets.Method)]
internal class LoadIfFeatureEnabledAttribute : MetaDataAttribute<bool>
{
  public LoadIfFeatureEnabledAttribute(string featureFlag) :
    base("Disabled", FeatureFlags.IsFeatureEnabled(featureFlag))
  {
  }
}
