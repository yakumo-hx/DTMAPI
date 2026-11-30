using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using DTMAPI.Abstractions;

namespace DTMAPI.DebugConsole
{
    internal sealed class AnimalContentSources
    {
        private readonly IDtmHelper helper;
        internal AnimalContentSources(IDtmHelper helper) => this.helper = helper;
        public IReadOnlyList<AnimalContentSource> GetAnimalContentSources()
        {
            var candidates = new List<AnimalContentSource>();
            foreach (IContentAssetInfo asset in helper.Content
                .FindAssets("json")
                .Where(IsRuntimeContentAsset))
            {
                try
                {
                    string sourceId = asset.SourceModId;
                    string displayName = FirstText(
                        helper.ModRegistry.Get(sourceId)?.Name,
                        sourceId);
                    var serializer = new DataContractJsonSerializer(
                        typeof(RuntimeContentMetadata));
                    using (FileStream stream = File.OpenRead(asset.SourcePath))
                    {
                        var content = serializer.ReadObject(stream) as RuntimeContentMetadata;
                        if (content?.SchemaVersion != 1) continue;
                        var definitions = content.Animals?.Definitions ?? Array.Empty<CustomAnimalSourceDefinition>();
                        foreach (CustomAnimalSourceDefinition definition in
                            definitions)
                        {
                            string animalId =
                                (definition.SpeciesId ?? string.Empty).Trim();
                            if (animalId.Length == 0)
                                continue;
                            candidates.Add(new AnimalContentSource
                            {
                                AnimalId = animalId,
                                SourceId = sourceId,
                                DisplayName = displayName,
                            });
                        }
                    }
                }
                catch (Exception error)
                {
                    helper.Monitor.LogOnce("source:" + asset.SourcePath,
                        "Y 无法读取动物包来源 " + asset.SourcePath + ": " +
                        error,
                        LogLevel.Warn);
                }
            }

            var result = new List<AnimalContentSource>();
            foreach (IGrouping<string, AnimalContentSource> group in
                candidates.GroupBy(
                    candidate => candidate.AnimalId,
                    StringComparer.OrdinalIgnoreCase))
            {
                AnimalContentSource[] owners = group.ToArray();
                if (owners.Select(owner => owner.SourceId)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Skip(1)
                    .Any())
                {
                    result.Add(new AnimalContentSource
                    {
                        AnimalId = group.Key,
                        SourceId = "__mods",
                    });
                    continue;
                }
                result.Add(owners[0]);
            }
            return result;
        }

        private static bool IsRuntimeContentAsset(
            IContentAssetInfo asset)
        {
            string relative = asset.RelativePath
                .Replace('\\', '/')
                .TrimStart('/');
            return relative.Equals(
                "PackData/content.json",
                StringComparison.OrdinalIgnoreCase);
        }

        private static string FirstText(params string?[] values) =>
            values.FirstOrDefault(value =>
                !string.IsNullOrWhiteSpace(value))?.Trim() ??
            string.Empty;

        [DataContract]
        private sealed class RuntimeContentMetadata
        {
            [DataMember(Name = "schemaVersion")]
            public int SchemaVersion { get; set; }
            [DataMember(Name = "animals")]
            public AnimalContentMetadata? Animals { get; set; }
        }

        [DataContract]
        private sealed class AnimalContentMetadata
        {
            [DataMember(Name = "definitions")]
            public CustomAnimalSourceDefinition[]? Definitions { get; set; }
        }

        [DataContract]
        private sealed class CustomAnimalSourceDefinition
        {
            [DataMember(Name = "speciesId")]
            public string SpeciesId { get; set; } = string.Empty;
        }

    }
}
