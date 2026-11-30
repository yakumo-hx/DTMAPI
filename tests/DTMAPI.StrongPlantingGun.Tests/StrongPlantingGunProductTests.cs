using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using DTMAPI.StrongPlantingGun;

namespace DTMAPI.UnitTests
{
    internal static class StrongPlantingGunProductTests
    {
        internal static void RunAll()
        {
            RangeInputsAreBoundedIntegers();
            RangeConfigRoundTripsThroughContractSerializer();
        }

        private static void RangeInputsAreBoundedIntegers()
        {
            Assert(new StrongPlantingGunConfig().Range == 7, "Range default must match current native 7.");
            for (int n = 7; n <= 15; n++) Assert(StrongPlantingGunConfig.Normalize(n) == n, "Valid integer range changed.");
            foreach (double n in new[] { double.NaN, double.NegativeInfinity, double.PositiveInfinity, 7.5, -1d, 0d, 6d })
                Assert(StrongPlantingGunConfig.Normalize(n) == 7, "Invalid/fractional/below-native value did not use 7.");
            foreach (double n in new[] { 16d, (double)int.MaxValue, 1e100 })
                Assert(StrongPlantingGunConfig.Normalize(n) == 15, "Above-maximum integer did not clamp to 15.");
        }

        private static void RangeConfigRoundTripsThroughContractSerializer()
        {
            var serializer = new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(StrongPlantingGunConfig));
            using (var stream = new MemoryStream())
            {
                serializer.WriteObject(stream, new StrongPlantingGunConfig { Range = 15 });
                stream.Position = 0;
                var restored = (StrongPlantingGunConfig)serializer.ReadObject(stream)!;
                Assert(restored.Range == 15, "The actual config serializer must read and write the public range contract.");
            }
            using (var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("{\"Range\":6.5,\"Enabled\":false}")))
            {
                var restored = (StrongPlantingGunConfig)serializer.ReadObject(stream)!;
                Assert(StrongPlantingGunConfig.Normalize(restored.Range) == 7, "Legacy flags must not prevent fractional range fallback.");
            }
        }

        private static void Assert(
            bool condition,
            string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

    }
}
