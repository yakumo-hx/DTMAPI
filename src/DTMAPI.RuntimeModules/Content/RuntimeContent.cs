using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DTMAPI.Abstractions;
using DTMAPI.Abstractions.Internal;
using DTMAPI.AnimalContent;
using DTMAPI.AudioContent;
using DTMAPI.Internal;
using DTMAPI.RuntimeModules.Animals;

namespace DTMAPI.RuntimeModules.Content
{
    internal static class RuntimeContent
    {
        internal static IRuntimeContentSource Prepare(IRuntimeModuleOwnerContext owner) => new Activation(owner, Read(owner));
        private static Dictionary<string, object?> Read(IRuntimeModuleOwnerContext owner)
        {
            var input = owner.Files.ReadText("PackData/content.json");
            if (input.Status != PackageFileStatus.Found || input.Value == null) throw new InvalidDataException("Runtime content: " + input.Status);
            var root = Object(StrictJson.Read(input.Value, maximumBytes: int.MaxValue));
            // Older mixed packs can still contribute animals and audio.
            root.Remove("monsters");
            if (!root.TryGetValue("schemaVersion", out var version) || !(version is double number) || number != 1 || root.Keys.Any(k => k != "schemaVersion" && k != "audio" && k != "animals"))
                throw new InvalidDataException("Runtime content requires schemaVersion 1 and only audio/animals sections.");
            return root;
        }
        private static Dictionary<string, object?> Object(object? value) => value as Dictionary<string, object?> ?? throw new InvalidDataException("Expected content object.");
        private static string Text(Dictionary<string, object?> value, string key) => value.TryGetValue(key, out var item) && item is string text ? text : throw new InvalidDataException("Expected content string: " + key);
        private sealed class Activation : IRuntimeContentSource
        {
            private readonly IRuntimeModuleOwnerContext owner;
            private readonly Dictionary<string, object?> root;
            private readonly List<IDisposable> retired = new List<IDisposable>();
            private IAudioRegistration? audio;
            private IDisposable? voices;
            private IAnimalRegistration? definitions;
            private bool closed;
            internal Activation(IRuntimeModuleOwnerContext owner, Dictionary<string, object?> root) { this.owner = owner; this.root = root; }
            public void Activate()
            {
                if (closed) throw new ObjectDisposedException("Runtime content source");
                ApplyDefinitions(root);
                ApplyAudio(root);
                ApplyVoices(root);
            }
            private void ApplyAudio(Dictionary<string, object?> candidate)
            {
                try
                {
                    candidate.TryGetValue("audio", out var section);
                    var declaration = section == null ? null : AudioContentReader.ParseSection(section);
                    var next = declaration == null ? null : (owner.GetApi<IAudioContentApi>(AudioModule.ProviderId) ?? throw new InvalidOperationException("音频模块不可用。")).Register(declaration);
                    audio = next;
                }
                catch (Exception ex) { Report("audio", ex); }
            }
            private void ApplyVoices(Dictionary<string, object?> candidate)
            {
                try
                {
                    object? values = null;
                    if (candidate.TryGetValue("animals", out var section)) Object(section).TryGetValue("voices", out values);
                    IDisposable? next = null;
                    if (values != null && audio != null)
                    {
                        var bindings = (values as List<object?> ?? throw new InvalidDataException("animals.voices 应为数组。")).Select(value =>
                        {
                            var row = Object(value); string stage = Text(row, "stage");
                            return new AnimalVoiceBinding { SpeciesId = Text(row, "speciesId"), Stage = stage == "child" ? AnimalStage.Child : stage == "adult" ? AnimalStage.Adult : throw new InvalidDataException("动物叫声阶段应为 child 或 adult。"),
                                NativeEvent = Text(row, "nativeEvent"), Sound = audio.GetSound(Text(row, "sound")) };
                        }).ToArray();
                        if (bindings.Length != 0) next = (owner.GetApi<IAnimalContentApi>(AnimalModule.ProviderId) ?? throw new InvalidOperationException("动物模块不可用。")).RegisterVoices(bindings);
                    }
                    voices = next;
                }
                catch (Exception ex) { Report("animals.voices", ex); }
            }
            private void ApplyDefinitions(Dictionary<string, object?> candidate)
            {
                try
                {
                    AnimalDefinitionBatch? batch = null;
                    if (candidate.TryGetValue("animals", out var section))
                    {
                        var animals = Object(section);
                        if (animals.Keys.Any(k => k != "definitions" && k != "voices")) throw new InvalidDataException("animals 包含未知字段。");
                        if (animals.TryGetValue("definitions", out var values))
                        {
                            var rows = values as List<object?> ?? throw new InvalidDataException("animals.definitions 应为数组。");
                            if (rows.Count != 0) batch = new AnimalDefinitionBatch { Definitions = rows.Select(ParseAnimal).ToArray() };
                        }
                    }
                    var next = batch == null ? null : (owner.GetApi<IAnimalContentApi>(AnimalModule.ProviderId) ?? throw new InvalidOperationException("动物模块不可用。")).Register(batch);
                    definitions = next;
                }
                catch (Exception ex) { Report("animals.definitions", ex); }
            }
            private static AnimalDefinition ParseAnimal(object? value)
            {
                var row = Object(value);
                string Optional(string field) => row.ContainsKey(field) ? Text(row, field) : "";
                if (row.Keys.Any(k => !new[] { "speciesId", "templateSpeciesId", "animatorMode", "adultAnimatorKey", "childAnimatorKey", "animatorBundle", "adultAnimatorAsset", "childAnimatorAsset", "frameManifest", "templateSpritePrefix", "customSpritePrefix" }.Contains(k))) throw new InvalidDataException("Unknown animal definition field.");
                return new AnimalDefinition { SpeciesId = Text(row, "speciesId"), TemplateSpeciesId = Optional("templateSpeciesId"), AnimatorMode = Optional("animatorMode"),
                    AdultAnimatorKey = Optional("adultAnimatorKey"), ChildAnimatorKey = Optional("childAnimatorKey"), AnimatorBundle = Optional("animatorBundle"), AdultAnimatorAsset = Optional("adultAnimatorAsset"), ChildAnimatorAsset = Optional("childAnimatorAsset"),
                    FrameManifest = Optional("frameManifest"), TemplateSpritePrefix = Optional("templateSpritePrefix"), CustomSpritePrefix = Optional("customSpritePrefix") };
            }
            private void Report(string section, Exception error) => owner.Report(section, error.ToString());
            private void DrainRetired(bool requireComplete = false)
            {
                while (retired.Count != 0)
                {
                    int last = retired.Count - 1;
                    try { retired[last].Dispose(); retired.RemoveAt(last); }
                    catch (Exception ex) { if (requireComplete) throw; Report("cleanup-pending", ex); return; }
                }
            }
            public void Dispose()
            {
                if (!closed)
                {
                    closed = true;
                    if (audio != null) retired.Add(audio);
                    if (voices != null) retired.Add(voices);
                    if (definitions != null) retired.Add(definitions);
                    definitions = null;
                    audio = null; voices = null;
                }
                DrainRetired(requireComplete: true);
            }
        }
    }
}
