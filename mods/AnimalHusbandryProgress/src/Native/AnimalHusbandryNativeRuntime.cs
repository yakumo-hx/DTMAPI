using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DolocTown;
using DolocTown.Config;
using DolocTown.UI;
using global::DTMAPI.Abstractions;
using HarmonyLib;
using UnityEngine;

namespace Yuuka.DTMAPI.AnimalHusbandryProgress
{
    internal sealed class AnimalHusbandryNativeRuntime
    {
        private readonly AccessTools.FieldRef<Animal, Dictionary<string, int>> Values =
            AccessTools.FieldRefAccess<Animal, Dictionary<string, int>>("husbandryValues");
        private readonly IDtmHelper helper;
        private readonly IItemDisplayNameApi names;
        private ConditionalWeakTable<AnimalFullInfoData, Animal> animals = new ConditionalWeakTable<AnimalFullInfoData, Animal>();
        private AnimalHusbandryView? view;
        private Animal? selected;
        private AnimalFullInfoData? selectedData;
        private string color;
        private string language = "";
        private List<AnimalProgressRow> rows = new List<AnimalProgressRow>();
        private bool refreshLayout;
        private float refreshAt;

        internal AnimalHusbandryNativeRuntime(IDtmHelper helper, IItemDisplayNameApi names, string color)
        {
            this.helper = helper;
            this.names = names;
            this.color = color;
        }

        internal void Track(AnimalFullInfoData data, Animal animal) => animals.Add(data, animal);

        internal void SetColor(string value)
        {
            color = value;
            refreshLayout = true;
        }

        internal void Show(AnimalFullInfoData data, ProgressBar template)
        {
            if (data == null || !data.notEmpty || !data.visible || !animals.TryGetValue(data, out var animal) || !template || !template.transform.parent)
            {
                Hide();
                return;
            }
            if (view != null && !view.Matches(template)) Hide();
            rows = BuildRows(animal);
            if (rows.Count == 0) { Hide(); return; }
            if (view == null)
            {
                view = new AnimalHusbandryView(template);
                view.Create();
                helper.Events.GameLoop.UpdateTicked += Update;
            }
            view.Bind(rows, color, !ReferenceEquals(selectedData, data));
            selectedData = data;
            selected = animal;
            language = helper.Translation.Language;
            refreshLayout = true;
            refreshAt = Time.unscaledTime + 0.25f;
        }

        private void Update(object sender, UpdateTickedEventArgs e)
        {
            if (!view!.IsAlive) { Close(); return; }
            if (refreshLayout)
            {
                refreshLayout = false;
                view.Bind(rows, color, false);
            }
            if (Time.unscaledTime < refreshAt) return;
            refreshAt = Time.unscaledTime + 0.25f;
            var values = Values(selected!);
            bool changed = language != helper.Translation.Language;
            foreach (var row in rows)
            {
                values.TryGetValue(row.Id, out int value);
                if (value != row.Current) { changed = true; break; }
            }
            if (changed)
            {
                rows = BuildRows(selected!);
                language = helper.Translation.Language;
                view.Bind(rows, color, false);
            }
        }

        private List<AnimalProgressRow> BuildRows(Animal animal)
        {
            var table = DolocConfig.Tables.TbHusbandry.GetOrDefault(animal.protoName);
            if (table == null) return new List<AnimalProgressRow>();
            var values = Values(animal);
            var candidates = new List<AnimalProgressRow>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var output in table.HusbandryDatas)
            {
                if (output == null || string.IsNullOrWhiteSpace(output.Output) || output.Threshold <= 0 || !seen.Add(output.Output)) continue;
                values.TryGetValue(output.Output, out int current);
                string title = names.TryGetDisplayName(output.Output, out string name) && !string.IsNullOrWhiteSpace(name) ? name : output.Output;
                candidates.Add(new AnimalProgressRow(output.Output, title, current, output.Threshold));
            }
            candidates.Sort(AnimalProgressRow.Compare);
            return candidates;
        }
        private void Hide()
        {
            if (view != null)
            {
                helper.Events.GameLoop.UpdateTicked -= Update;
                view.Dispose();
                view = null;
            }
            selected = null;
            selectedData = null;
            rows.Clear();
        }

        internal void Close()
        {
            Hide();
            animals = new ConditionalWeakTable<AnimalFullInfoData, Animal>();
        }
    }
}
