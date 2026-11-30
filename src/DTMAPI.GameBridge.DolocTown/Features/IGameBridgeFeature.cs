using DTMAPI.Abstractions;

namespace DTMAPI.GameBridge.DolocTown
{
    internal interface IGameBridgeFeature
    {
        string Id { get; }

        void RegisterApis(IManifest manifest);

        void SaveLoaded(bool isNewGame);

        void ReturnedToTitle();
    }
}
