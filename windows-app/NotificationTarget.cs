using System;
using System.Collections.Generic;
using System.Globalization;

namespace BirthdayReminder
{
    internal enum NotificationDestination
    {
        Live,
        Summary,
        Character,
        TestCharacter
    }

    internal sealed class NotificationTarget
    {
        public readonly DateTime Date;
        public readonly NotificationDestination Destination;
        public readonly string UniverseId;
        public readonly string CharacterId;

        private NotificationTarget(DateTime date, NotificationDestination destination, string universeId = null, string characterId = null)
        {
            Date = date.Date;
            Destination = destination;
            UniverseId = universeId;
            CharacterId = characterId;
        }

        public static NotificationTarget ForSummary(DateTime date, IList<BirthdayEvent> events)
        {
            if (events.Count != 1)
                return new NotificationTarget(date, NotificationDestination.Summary);
            BirthdayEvent birthday = events[0];
            return birthday.IsTest
                ? new NotificationTarget(date, NotificationDestination.TestCharacter)
                : new NotificationTarget(date, NotificationDestination.Character, birthday.Universe.Id, birthday.Character.Id);
        }

        public string Encode()
        {
            string date = Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            switch (Destination)
            {
                case NotificationDestination.TestCharacter: return date + "|test";
                case NotificationDestination.Summary: return date + "|list";
                case NotificationDestination.Character:
                    return date + "|character|" + Uri.EscapeDataString(UniverseId) + "|" + Uri.EscapeDataString(CharacterId);
                default: return date;
            }
        }

        public static NotificationTarget Parse(string arguments)
        {
            if (string.IsNullOrEmpty(arguments))
                return null;
            string[] parts = arguments.Split('|');
            DateTime date;
            if (!DateTime.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date))
                return null;
            if (parts.Length == 1)
                return new NotificationTarget(date, NotificationDestination.Live);
            if (parts.Length == 2 && parts[1] == "test")
                return new NotificationTarget(date, NotificationDestination.TestCharacter);
            if (parts.Length == 2 && parts[1] == "list")
                return new NotificationTarget(date, NotificationDestination.Summary);
            if (parts.Length == 4 && parts[1] == "character" && parts[2].Length > 0 && parts[3].Length > 0)
                return new NotificationTarget(date, NotificationDestination.Character, Uri.UnescapeDataString(parts[2]), Uri.UnescapeDataString(parts[3]));
            return null;
        }
    }
}
