using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace BirthdayReminder
{
    internal sealed class TestBirthday
    {
        private readonly Func<long> timestamp;
        private long expiresAt;
        private BirthdayEvent active;
        public readonly Universe Universe;
        public readonly Character Character;

        public TestBirthday(Func<long> timestamp)
        {
            this.timestamp = timestamp ?? Stopwatch.GetTimestamp;
            var series = new CatalogEntry { Id = "test-series", Description = "" };
            Character = new Character
            {
                Id = "test-character",
                Birthday = new Birthday(),
                SeriesIds = new List<string> { series.Id }
            };
            Universe = new Universe
            {
                Id = "test-universe",
                Description = "",
                Color = 0x65379c,
                Characters = new List<Character> { Character },
                Series = new List<CatalogEntry> { series }
            };
            Localize(UiLocale.BuiltIn);
        }

        public void Localize(UiLocale ui)
        {
            Character.Name = ui.Text("Preview.CharacterName");
            Character.Description = ui.Text("Preview.CharacterDescription");
            Universe.Name = ui.Text("Preview.Universe");
            Universe.Series[0].Name = ui.Text("Preview.Series");
        }

        public void Start(DateTime date)
        {
            Character.Birthday = new Birthday { Day = date.Day, Month = date.Month };
            active = EventOn(date);
            expiresAt = timestamp() + 60 * Stopwatch.Frequency;
        }

        public BirthdayEvent For(DateTime date)
        {
            return active != null && active.Date == date.Date ? active : null;
        }

        public bool Expire(DateTime date)
        {
            if (active == null || (active.Date == date.Date && timestamp() < expiresAt))
                return false;
            Character.Birthday = new Birthday();
            active = null;
            return true;
        }

        public BirthdayEvent EventOn(DateTime date)
        {
            return new BirthdayEvent { Date = date.Date, Universe = Universe, Character = Character, IsTest = true };
        }
    }
}
