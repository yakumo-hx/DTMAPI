using System;
using System.Linq;
using DolocTown;
using DolocTown.Config;
using DolocTown.Config.TechTree;
using DolocTown.Config.Weather;
using DolocTown.GameData;
using UnityEngine;
using UnityEngine.UI;
using static DTMAPI.DebugConsole.ConsoleSkin;
using Object = UnityEngine.Object;

namespace DTMAPI.DebugConsole
{
    internal sealed partial class DebugConsoleUi
    {
        private Text clock = null!;
        private DateInfo shownDate;
        private WeatherType shownWeather;

        private string ClockText(DateInfo date) =>
            F("debug.time.state", date.YearShown, date.MonthShown, date.DayShown, date.Hour, date.Minute, "");

        private void UpdateWorldTime()
        {
            var archive = DolocAPI.archiveHandle;
            var date = archive.DateNow;
            if (date.TotalDays != shownDate.TotalDays || archive.LocalWeatherType != shownWeather)
                World();
            else if (date.Hour != shownDate.Hour || date.Minute != shownDate.Minute)
            {
                clock.text = ClockText(date);
                shownDate = date;
            }
        }

        private void World()
        {
            Clear(right);
            var flow = new ConsoleFlow(skin, right, Gutter);
            var archive = DolocAPI.archiveHandle;
            shownRoom = archive.currentRoom;
            shownDate = archive.DateNow;
            var group = archive.currentRoom.RoomInfo.SeasonGroupId;
            shownWeather = archive.LocalWeatherType;
            void Heading(string key) => flow.Add(T(key) + (helper.Translation.Language.EndsWith("chinese") ? "：" : ":"), heading: true);
            void Option(string key, Func<string> action) => flow.Add(T(key), () => Perform(action, T(key)));
            Heading("debug.section.time");
            clock = flow.Add(ClockText(shownDate));
            clock.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, right.rect.width - clock.rectTransform.anchoredPosition.x);
            flow.Break();
            Heading("debug.advance");
            Option("debug.time.next", () => {
                var now = archive.DateNow;
                int hour = now.Hour < 6 ? 6 : now.Hour < 18 ? 18 : 24;
                Pass((hour - now.Hour) * 60 - now.Minute);
                return F("debug.time.skipped", hour % 24);
            });
            foreach (var period in new[] { ("day", 1), ("week", 7), ("month", 28) })
                Option("debug.advanced." + period.Item1, () => {
                    var units = DolocAPI.GlobalParameter;
                    Pass(period.Item2 * units.Day2Hour * units.Hour2Min);
                    return F("debug.advanced.timeChanged", T("debug.advanced." + period.Item1));
                });
            flow.Break();
            Heading("debug.rate");
            int custom = config().CustomTimeMultiplier;
            float rate = Time.timeScale;
            if (!Mathf.Approximately(rate, 1) && !Mathf.Approximately(rate, 4) && !Mathf.Approximately(rate, custom))
                flow.Add(rate.ToString("0.##") + "×", selected: true);
            TimeOption(flow, 1, "1×");
            TimeOption(flow, 4, "4×");
            TimeOption(flow, custom, T("debug.advanced.scaleCustom") + " " + custom + "×");
            flow.Break();
            Heading("debug.section.speed");
            foreach (int speed in new[] { 1, 2, 3, 4 })
                flow.Add(speed + "×", () => Perform(() => { ConsoleModes.Speed = speed; return F("debug.speed.changed", speed); }), ConsoleModes.Speed == speed);
            flow.Break();
            Heading("debug.section.weather");
            flow.Add(T("debug.weather.badge.current") + " " + WeatherName(shownWeather));
            flow.Add(T("debug.weather.badge.forecast") + " " + string.Join(" / ",
                archive.timeData.GetWeatherInfoOfDay(group, 0).Select(w => WeatherName(w.Id)).Distinct()));
            flow.Break(0);
            foreach (var weather in new[] { WeatherType.SUNNY, WeatherType.CLOUDY, WeatherType.RAIN, WeatherType.THUNDERSTORM,
                WeatherType.WINDY, WeatherType.ACID_RAIN, WeatherType.SCORCH_SUN })
            {
                flow.Add(WeatherName(weather), () => Perform(() => {
                    archive.SetWeather(group, weather, true);
                    archive.PatchWeather(group, weather, archive.DateNow.CurrentWeatherKey);
                    return F("debug.weather.changed.simple", WeatherName(weather));
                }), weather == shownWeather, DolocConfig.Tables.TbWeather.GetOrDefault(weather) != null);
            }
            flow.Break();
            Heading("debug.resources");
            Option("debug.advanced.money", () => {
                int before = archive.CurrentMoney;
                archive.CurrentMoney += 10000;
                return F("debug.advanced.moneyChanged", before, archive.CurrentMoney);
            });
            Option("debug.advanced.techPoint", () => {
                foreach (var type in new[] { TechPointType.NATURE, TechPointType.OPERATE, TechPointType.SCIENCE, TechPointType.ANIMAL })
                    DolocAPI.AddTechPoint(type, 100);
                return T("debug.advanced.techAllChanged");
            });
            Option("debug.advanced.unlockTech", () => {
                int before = archive.farmData.unlockedTechTree.Count;
                foreach (var tech in DolocConfig.Tables.TbTechTree.DataList) archive.farmData.unlockedTechTree.Add(tech.Id);
                return F("debug.advanced.techTreeChanged", archive.farmData.unlockedTechTree.Count - before);
            });
            flow.Break();
            Heading("debug.category.farm");
            Option("debug.advanced.matureCrops", () => CropMaturity.Apply(config().CropMaturityRadius, T));
            flow.Break();
            foreach (var groupOfMarks in Destinations.All.GroupBy(d => d.Label.StartsWith("station.")))
            {
                Heading(groupOfMarks.Key ? "debug.teleport.kind.station" : "debug.teleport.kind.landmark");
                foreach (var d in groupOfMarks)
                {
                    string name = T("debug.teleport." + d.Label);
                    flow.Add(name, () => Perform(() => DolocAPI.DoTransport(d.Mark, null, true, false, false)
                        ? F("debug.teleport.requested", name) : F("debug.teleport.failed", T("debug.error.room"))),
                        enabled: DolocConfig.Tables.TbMarkPoint.GetOrDefault(d.Mark) != null);
                }
                flow.Break();
            }
            Heading("debug.saveGroup");
            Option(saveUntil == 0 ? "debug.save.here" : "debug.save.confirm", () => {
                if (Time.unscaledTime >= saveUntil)
                {
                    saveUntil = Time.unscaledTime + 8;
                    return T("debug.save.confirmPrompt");
                }
                saveUntil = 0;
                return DolocAPI.SaveGame(archive.archiveIndex) ? F("debug.save.saved", archive.archiveIndex + 1) :
                    F("debug.save.failed", T("debug.error.failed"));
            });
        }
        private static void Pass(int minutes)
        {
            int seconds = Math.Max(1, Convert.ToInt32(DolocAPI.GlobalParameter.GameMinutes2Secs(minutes)));
            DolocAPI.archiveHandle.PassTimeNoControl(seconds, () => DolocAPI.OnWakeUp(false, true, false), true);
        }
        private void TimeOption(ConsoleFlow flow, int rate, string label) =>
            flow.Add(label, () => Perform(() => ConsoleModes.SetTime(rate) ? F("debug.advanced.scaleChanged", rate) :
                T("debug.time.paused")), Mathf.Approximately(Time.timeScale, rate));
        private string WeatherName(WeatherType weather) =>
            DolocConfig.Tables.TbWeather.GetOrDefault(weather)?.Title ?? weather.ToString();

        private void AskDelete()
        {
            Perform(() => {
                var stack = SelectedStack.Read();
                if (stack == null) return T("debug.delete.select-backpack-slot");
                selectedStack = stack;
                dialog = Box(panel, "Confirmation", 0, 0, width, height);
                Paint(dialog, null, DolocUiColor.BACKCOLOR_LEVEL1_095ALPHA, true);
                var content = Box(dialog, "Question", width * .22f, height * .32f, width * .56f, 0);
                var flow = new ConsoleFlow(skin, content);
                flow.Add(F("debug.delete.confirmText", stack.Item.title, stack.Count));
                if (stack.HasContents) { flow.Break(); flow.Add(T("debug.delete.includesContents")); }
                flow.Break(16);
                flow.Add(T("debug.delete.cancel"), () => { DismissDialog(); Message(T("debug.delete.cancelled")); });
                flow.Add(T("debug.delete.confirm"), () => Perform(() => {
                    DismissDialog();
                    return T(stack.Delete());
                }, T("debug.delete.confirm")));
                return "";
            });
        }

        private void DismissDialog()
        {
            selectedStack = null;
            if (dialog == null) return;
            dialog.gameObject.SetActive(false); Object.Destroy(dialog.gameObject); dialog = null;
        }
    }
}
