using HarmonyLib;
using JetBrains.Annotations;
using Verse;

namespace SmashTools;

[PublicAPI]
public static class Ext_Messages
{
  /// <summary>
  /// See <see cref="Verse.Message.DefaultMessageLifespan"/>
  /// </summary>
  private const float DefaultMessageLifespan = 13;

  private static readonly AccessTools.FieldRef<Message, float> messageStartingTime;

  static Ext_Messages()
  {
    messageStartingTime = AccessTools.FieldRefAccess<float>(typeof(Message), "startingTime");
  }

  public static void Message(string text, MessageTypeDef messageTypeDef, float time = DefaultMessageLifespan,
    bool historical = true)
  {
    Message message = new(text.CapitalizeFirst(), messageTypeDef);
    messageStartingTime.Invoke(message) = RealTime.LastRealTime - DefaultMessageLifespan - time;
    Messages.Message(message, historical: historical);
  }
}
