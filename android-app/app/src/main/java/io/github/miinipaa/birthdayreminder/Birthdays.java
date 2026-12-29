package io.github.miinipaa.birthdayreminder;

import java.text.Collator;
import java.time.LocalDate;
import java.time.Year;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.List;
import java.util.Locale;

final class Birthdays {
    enum Selection { NONE, SERIES, INCLUDED, EXCLUDED }
    record Event(Catalog.Universe universe, Catalog.Character character, LocalDate date) {}

    static Selection selection(Settings settings, Catalog.Universe universe, Catalog.Character character) {
        if (!settings.universeEnabled(universe.id())) return Selection.NONE;
        String override = settings.override(universe.id(), character.id());
        if (Settings.EXCLUDE.equals(override)) return Selection.EXCLUDED;
        if (!character.birthday().annual()) return Selection.NONE;
        if (Settings.INCLUDE.equals(override)) return Selection.INCLUDED;
        for (String id : settings.selectedSeries(universe.id())) {
            if (character.series().contains(id)) return Selection.SERIES;
        }
        return Selection.NONE;
    }

    static LocalDate occurrence(Catalog.Birthday birthday, int year, String leapPolicy) {
        if (!birthday.annual()) return null;
        if (birthday.month() == 2 && birthday.day() == 29 && !Year.isLeap(year)) {
            if ("skip".equals(leapPolicy)) return null;
            return "mar1".equals(leapPolicy) ? LocalDate.of(year, 3, 1) : LocalDate.of(year, 2, 28);
        }
        return LocalDate.of(year, birthday.month(), birthday.day());
    }

    static boolean hasSelection(Catalog catalog, Settings settings) {
        for (Catalog.Universe universe : catalog.universes.values()) {
            for (Catalog.Character character : universe.characters()) {
                Selection selected = selection(settings, universe, character);
                if (selected == Selection.SERIES || selected == Selection.INCLUDED) return true;
            }
        }
        return false;
    }

    static List<Event> events(Catalog catalog, Settings settings, LocalDate start, LocalDate end, Locale locale) {
        List<Event> events = new ArrayList<>();
        String policy = settings.leapPolicy();
        for (Catalog.Universe universe : catalog.universes.values()) {
            for (Catalog.Character character : universe.characters()) {
                Selection selection = selection(settings, universe, character);
                if (selection != Selection.INCLUDED && selection != Selection.SERIES) continue;
                for (int year = start.getYear(); year <= end.getYear(); year++) {
                    LocalDate date = occurrence(character.birthday(), year, policy);
                    if (date != null && !date.isBefore(start) && !date.isAfter(end)) events.add(new Event(universe, character, date));
                }
            }
        }
        Collator collator = Collator.getInstance(locale);
        events.sort(Comparator.comparing(Event::date)
                .thenComparing(item -> item.character().name(), collator)
                .thenComparing(item -> item.universe().id()).thenComparing(item -> item.character().id()));
        return events;
    }
}
