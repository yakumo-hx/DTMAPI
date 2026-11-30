using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using DTMAPI.DebugConsole;

namespace DTMAPI.UnitTests
{
    internal static partial class Program
    {
        private static void CatalogFiltersIncludeEveryKind()
        {
            var source = new InventoryDebugSourceGroup { Id = "MyMod", DisplayName = "A very long source name", IsModSource = true };
            var entries = new[] {
                new CatalogEntry { Id = "Wood", Name = "木材", Category = "material" },
                new CatalogEntry { Id = "test_beast", Name = "兽", Category = "monster", Source = source },
                new CatalogEntry { Id = "test_pet", Name = "宠物", Category = "animal", Source = source }
            };
            Assert(entries.Count(e => e.Matches("", "", "")) == 3, "All categories includes monsters and animals.");
            Assert(entries.Where(e => e.Matches("", "__mods", "")).SequenceEqual(entries.Skip(1)),
                "The Mods category should show entries from every mod and exclude base items.");
            Assert(entries.Count(e => e.Matches("__mods", "", "TEST")) == 2, "Mod group and ID search must compose.");
            Assert(entries.Single(e => e.Matches("MyMod", "animal", "宠")).Id == "test_pet", "Species must be found by name.");
            Assert(entries.Count(e => e.Matches("MyMod", "", "long source name")) == 2, "Source names must remain complete.");
        }

        private static void ConsoleSettingsKeepSavedQuantities()
        {
            var defaults = new DebugConsoleConfig();
            Assert(defaults.RightClickCount == 10 && defaults.CropMaturityRadius == 25 && defaults.CustomTimeMultiplier == 4, "Default settings changed.");
            defaults.RightClickCount = 101;
            defaults.CropMaturityRadius = 0;
            defaults.SetCustomTime(7.2);
            var saved = defaults.Copy();
            defaults.SetCustomTime(double.NaN);
            Assert(saved.RightClickCount == 100 && saved.CropMaturityRadius == 5 &&
                saved.CustomTimeMultiplier == 7 && defaults.CustomTimeMultiplier == 4, "Saved settings must retain normalized values.");
        }

        private static void DebugConsoleLocalizedContentHasOneNineLanguageKeySet()
        {

            string product = Path.Combine(
                FindRepositoryRoot(),
                "mods",
                "DebugConsole");
            string[] uiLocales =
            {
                "german", "english", "french", "japanese", "koreana",
                "brazilian", "russian", "schinese", "tchinese"
            };
            Dictionary<string, string>? expected = null;
            foreach (string locale in uiLocales)
            {
                Dictionary<string, string> values = JsonSerializer.Deserialize<Dictionary<string, string>>(
                    File.ReadAllText(Path.Combine(product, "i18n", locale + ".json"))) ??
                    throw new InvalidDataException("Missing DebugConsole translation dictionary for " + locale + ".");
                Assert(
                    values.ContainsKey("config.customTime.name") &&
                    values.ContainsKey("config.customTime.description") &&
                    values.ContainsKey("debug.advanced.scaleCustom") &&
                    values.ContainsKey("debug.god.on") &&
                    values.All(pair => !string.IsNullOrWhiteSpace(pair.Value)) &&
                    values.ContainsKey("debug.spawn.complete") &&
                    values.ContainsKey("debug.spawn.partial"),
                    "Every DebugConsole UI locale needs mode, settings and spawn text.");
                if (expected == null)
                {
                    expected = values;
                    continue;
                }
                Assert(
                    values.Keys.OrderBy(value => value, StringComparer.Ordinal)
                        .SequenceEqual(expected.Keys.OrderBy(value => value, StringComparer.Ordinal), StringComparer.Ordinal),
                    "All nine DebugConsole UI locales must have an identical key set.");
                foreach (string key in expected.Keys)
                {
                    string[] expectedPlaceholders = Regex.Matches(expected[key], @"\{\d+(?::[^}]*)?\}")
                        .Select(match => match.Value)
                        .OrderBy(value => value, StringComparer.Ordinal)
                        .ToArray();
                    string[] actualPlaceholders = Regex.Matches(values[key], @"\{\d+(?::[^}]*)?\}")
                        .Select(match => match.Value)
                        .OrderBy(value => value, StringComparer.Ordinal)
                        .ToArray();
                    Assert(
                        actualPlaceholders.SequenceEqual(expectedPlaceholders, StringComparer.Ordinal),
                        "Translation placeholders drifted for " + locale + ":" + key + ".");
                }
            }

            string[] contentLocales =
            {
                "de", "en", "fr", "ja", "ko", "pt_br", "ru", "zh_cn", "zh_tw"
            };
            foreach (string locale in contentLocales)
            {
                using JsonDocument document = JsonDocument.Parse(File.ReadAllText(
                    Path.Combine(product, "Content", "localization_tbtextmapper" + locale + ".json")));
                JsonElement[] rows = document.RootElement.EnumerateArray().ToArray();
                Assert(
                    rows.Length == 2 &&
                    rows.Select(row => row.GetProperty("key").GetString()).SequenceEqual(new[]
                    {
                        "item_dtmapi_creative_generator",
                        "item_dtmapi_creative_generator_desc"
                    }) &&
                    rows.All(row => !string.IsNullOrWhiteSpace(row.GetProperty("text").GetString())),
                    "Every official-content locale must contain exactly the Infinite Fuel title and description keys.");
            }

            using JsonDocument itemDocument = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(product, "Content", "item_tbitem.json")));
            JsonElement item = itemDocument.RootElement[0];
            Assert(
                item.GetProperty("id").GetString() == "dtmapi_creative_generator" &&
                item.GetProperty("electric_energy").GetInt64() == 1_000_000_000L &&
                item.GetProperty("overlay").GetInt32() == 999 &&
                item.GetProperty("ui_sprite_asset").GetProperty("url").GetString() == "icon_item_coal" &&
                item.GetProperty("function").GetProperty("$type").GetString() == "ItemFunction" &&
                !item.GetProperty("salable").GetBoolean() &&
                !item.GetProperty("consumable").GetBoolean() &&
                !item.GetProperty("cookable").GetBoolean(),
                "Infinite Fuel must preserve its save-compatible ID, ordinary 999 stack limit, finite one-billion fuel value, coal art and fuel-only semantics.");
        }

        private static void
            DebugConsoleHarmonyOwnerFixturePasses()
        {
            string executable =
                Path.Combine(
                    AppContext.BaseDirectory,
                    "HarmonyOwnerFixture",
                    "DebugConsoleHarmonyOwnerFixture.exe");
            if (!File.Exists(executable))
            {
                throw new FileNotFoundException(
                    "The focused Unit build did not produce the DebugConsole Harmony owner fixture.",
                    executable);
            }
            var start = new ProcessStartInfo
            {
                FileName = executable,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            var result = DTMAPI.Testing.BoundedTestProcess.Run(start);
            string output = result.Output;
            string error = result.Error;
            Assert(
                result.ExitCode == 0,
                "The DebugConsole Harmony owner fixture failed. exit=" +
                result.ExitCode + "; stdout=" + output +
                "; stderr=" + error);
        }

    }
}
