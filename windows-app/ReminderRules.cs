using System;
using System.Collections.Generic;
using System.Linq;

namespace BirthdayReminder
{
    internal enum SelectionReason
    {
        UniverseDisabled,
        UnknownDate,
        Included,
        Excluded,
        SelectedSeries,
        NoSelectedSeries
    }

    internal sealed class BirthdayEvent
    {
        public Universe Universe;
        public Character Character;
        public DateTime Date;
        public bool IsTest;
    }

    internal static class ReminderRules
    {
        public static SelectionReason Reason(Universe universe, Character character, AppSettings settings)
        {
            if (!settings.IsUniverseEnabled(universe.Id))
                return SelectionReason.UniverseDisabled;
            if (!character.Birthday.IsAnnual)
                return SelectionReason.UnknownDate;

            switch (settings.CharacterOverride(universe.Id, character.Id))
            {
                case "include":
                    return SelectionReason.Included;
                case "exclude":
                    return SelectionReason.Excluded;
                default:
                    return settings.EnabledSeries(universe.Id).Intersect(character.SeriesIds).Any()
                        ? SelectionReason.SelectedSeries : SelectionReason.NoSelectedSeries;
            }
        }

        public static bool IsSelected(SelectionReason reason)
        {
            return reason == SelectionReason.Included || reason == SelectionReason.SelectedSeries;
        }

        public static DateTime? BirthdayInYear(Birthday birthday, int year, string leapDayPolicy)
        {
            if (!birthday.IsAnnual)
                return null;
            if (birthday.Month == 2 && birthday.Day == 29 && !DateTime.IsLeapYear(year))
            {
                if (leapDayPolicy == "skip")
                    return null;
                return leapDayPolicy == "mar1" ? new DateTime(year, 3, 1) : new DateTime(year, 2, 28);
            }
            return new DateTime(year, birthday.Month.Value, birthday.Day.Value);
        }

        public static List<BirthdayEvent> Between(Catalog catalog, AppSettings settings, DateTime firstDay, DateTime lastDay)
        {
            var events = new List<BirthdayEvent>();
            foreach (Universe universe in catalog.Universes)
            {
                foreach (Character character in universe.Characters)
                {
                    if (!IsSelected(Reason(universe, character, settings)))
                        continue;
                    for (int year = firstDay.Year; year <= lastDay.Year; year++)
                    {
                        DateTime? date = BirthdayInYear(character.Birthday, year, settings.LeapDayPolicy);
                        if (date.HasValue && date.Value >= firstDay.Date && date.Value <= lastDay.Date)
                            events.Add(new BirthdayEvent { Universe = universe, Character = character, Date = date.Value });
                    }
                }
            }
            return events;
        }

        public static DailyDelivery PlanDelivery(DateTime localNow, AppSettings settings, int eventCount)
        {
            if (eventCount == 0 || localNow.TimeOfDay < settings.ReminderTime)
                return null;
            var delivery = new DailyDelivery(settings.CompactCard ? Delivery.Open : Delivery.Pending,
                settings.ToastBanner ? ToastDelivery.Banner : settings.NotificationCenter ? ToastDelivery.Silent : ToastDelivery.None);
            return delivery.Started ? delivery : null;
        }
    }
}
