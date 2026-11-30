using System;

namespace DTMAPI.GameBridge.DolocTown
{
    internal static class DolocTownLanguageProvider
    {
        private static Func<object?>? readLanguage;

        internal static string? GetCurrentLanguage()
        {
            try
            {
                readLanguage ??= GameBridgeNativeAccessors.CreateStaticObjectGetter(
                    GameBridgeNativeAccessors.FindMember(Type.GetType("DolocAPI, Assembly-CSharp"), "CurrentL10nId", isStatic: true));
                return readLanguage?.Invoke() as string;
            }
            catch
            {
                return null;
            }
        }

    }
}
