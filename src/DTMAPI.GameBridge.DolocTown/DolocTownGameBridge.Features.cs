using System;
using DTMAPI.Abstractions;

namespace DTMAPI.GameBridge.DolocTown
{
    public sealed partial class DolocTownGameBridge
    {
        private void RegisterGameBridgeFeatureApis(IManifest manifest)
        {
            DispatchGameBridgeFeatures("RegisterApis", feature => feature.RegisterApis(manifest));
        }

        private void DispatchGameBridgeFeatures(string operation, Action<IGameBridgeFeature> action)
        {
            int count = features.Count;
            for (int i = 0; i < count; i++)
                DispatchGameBridgeFeature(features[i], operation, action);
        }

        // 在平台自己的 Hook 回调里调用内置功能：出错记下来，游戏原来的逻辑和其他功能照常。
        private bool DispatchGameBridgeFeature(IGameBridgeFeature feature, string operation, Action<IGameBridgeFeature> action)
        {
            try
            {
                action(feature);
                return true;
            }
            catch (Exception ex)
            {
                runtime.Diagnostics.RecordErrorOnce("DTMAPI.GameBridge.Feature." + feature.Id, operation + " 失败。", ex.ToString());
                return false;
            }
        }
    }
}
