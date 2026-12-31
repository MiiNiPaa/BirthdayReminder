package io.github.miinipaa.birthdayreminder;

import android.graphics.Color;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;
import org.json.JSONTokener;

import java.time.DateTimeException;
import java.time.Instant;
import java.time.MonthDay;
import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.TreeMap;

final class Catalog {
    static final String BASE_LANGUAGE = "EN-US";
    static final int DEFAULT_COLOR = 0xffeaddf8;
    static final Catalog EMPTY = new Catalog(Collections.emptyMap(), Collections.singleton(BASE_LANGUAGE),
            Collections.emptySet(), Collections.emptyList());

    record Birthday(int month, int day, int year) {
        boolean annual() {
            if (month < 1 || day < 1) return false;
            try {
                MonthDay.of(month, day);
                return true;
            } catch (DateTimeException error) {
                return false;
            }
        }
    }

    record Character(String id, String name, String description, Birthday birthday,
                     String source, Set<String> series, Set<String> names) {
        boolean matches(String query) {
            return names.stream().anyMatch(name -> name.toLowerCase(Locale.ROOT).contains(query));
        }
    }

    record Series(String id, String name, String description) {}
    record Universe(String id, String name, String description, int color,
                    List<Series> series, List<Character> characters) {
        Character character(String id) {
            for (Character item : characters) {
                if (item.id().equals(id)) return item;
            }
            return null;
        }
    }

    record Issue(int message, String detail) {}
    record Version(String id, String language, Instant timestamp, JSONObject fields,
                   String filename, boolean downloaded) {}

    final Map<String, Universe> universes;
    final Set<String> languages;
    final Set<String> downloadedIds;
    final List<Issue> issues;

    private Catalog(Map<String, Universe> universes, Set<String> languages, Set<String> downloadedIds, List<Issue> issues) {
        this.universes = universes;
        this.languages = languages;
        this.downloadedIds = downloadedIds;
        this.issues = issues;
    }

    static Object parse(String json) throws JSONException {
        JSONTokener tokenizer = new JSONTokener(json.startsWith("\ufeff") ? json.substring(1) : json);
        Object root = tokenizer.nextValue();
        if (tokenizer.nextClean() != 0) throw new JSONException("Unexpected trailing JSON data");
        return root;
    }

    static List<Version> readVersions(Object root, String filename, boolean downloaded, List<Issue> issues) {
        JSONArray items = root instanceof JSONArray ? (JSONArray) root : new JSONArray().put(root);
        List<Version> versions = new ArrayList<>();
        for (int index = 0; index < items.length(); index++) {
            JSONObject object = items.optJSONObject(index);
            String location = root instanceof JSONArray ? filename + " [" + (index + 1) + "]" : filename;
            String id = text(object, "universeId");
            String language = text(object, "language").toUpperCase(Locale.ROOT);
            if (id.trim().isEmpty() || !language.matches("[A-Z]{2,8}(-[A-Z0-9]{1,8})*")) {
                issues.add(new Issue(R.string.invalid_catalog_metadata, location));
                continue;
            }
            try {
                Instant time = OffsetDateTime.parse(text(object, "timestamp")).toInstant();
                if (!validRecords(object, "characters") || !validRecords(object, "series")) {
                    issues.add(new Issue(R.string.invalid_catalog_records, location));
                    continue;
                }
                versions.add(new Version(id, language, time, object, location, downloaded));
            } catch (DateTimeException error) {
                issues.add(new Issue(R.string.invalid_catalog_metadata, location));
            }
        }
        return versions;
    }

    private static boolean validRecords(JSONObject version, String key) {
        if (!version.has(key)) return true;
        JSONArray rows = version.optJSONArray(key);
        if (rows == null) return false;
        Set<String> ids = new LinkedHashSet<>();
        for (int i = 0; i < rows.length(); i++) {
            String id = text(rows.optJSONObject(i), "id");
            if (id.trim().isEmpty() || !ids.add(id)) return false;
        }
        return true;
    }

    static Catalog merge(List<Version> versions, String selectedLanguage, List<Issue> issues) {
        Map<String, Map<String, TreeMap<Instant, List<Version>>>> grouped = new LinkedHashMap<>();
        Set<String> downloadedIds = new LinkedHashSet<>();
        for (Version version : versions) {
            if (version.downloaded()) downloadedIds.add(version.id());
            grouped.computeIfAbsent(version.id(), key -> new LinkedHashMap<>())
                    .computeIfAbsent(version.language(), key -> new TreeMap<>())
                    .computeIfAbsent(version.timestamp(), key -> new ArrayList<>()).add(version);
        }
        Map<String, Universe> universes = new LinkedHashMap<>();
        Set<String> languages = new LinkedHashSet<>(Arrays.asList(BASE_LANGUAGE, "RU-RU"));
        grouped.forEach((id, languageGroups) -> {
            Map<String, MergedVersion> translations = new LinkedHashMap<>();
            languageGroups.forEach((language, times) -> {
                MergedVersion merged = new MergedVersion();
                for (List<Version> batch : times.values()) {
                    List<Version> distinct = new ArrayList<>(batch);
                    Version imported = batch.stream().filter(item -> !item.downloaded()).findFirst().orElse(null);
                    if (imported != null) distinct.removeIf(item -> item.downloaded() && sameJson(imported.fields(), item.fields()));
                    if (distinct.size() > 1) {
                        String locations = String.join(", ", distinct.stream().map(Version::filename).collect(java.util.stream.Collectors.toList()));
                        issues.add(new Issue(R.string.conflicting_timestamp, id + " / " + language + " · " + locations));
                    } else {
                        merged.apply(distinct.get(0).fields());
                    }
                }
                if (merged.hasSource) translations.put(language, merged);
            });
            MergedVersion source = translations.get(BASE_LANGUAGE);
            if (source == null) return;
            languages.addAll(translations.keySet());
            universes.put(id, buildUniverse(id, source, translations, translations.get(selectedLanguage)));
        });
        return new Catalog(universes, languages, downloadedIds, new ArrayList<>(issues));
    }

    private static Universe buildUniverse(String id, MergedVersion source, Map<String, MergedVersion> translations, MergedVersion selected) {
        List<Series> series = new ArrayList<>();
        source.series.forEach((seriesId, record) -> {
            Map<String, Object> localized = selected == null ? null : selected.series.get(seriesId);
            series.add(new Series(seriesId, localizedText(record, localized, "name", seriesId),
                    localizedText(record, localized, "description", "")));
        });
        List<Character> characters = new ArrayList<>();
        source.characters.forEach((characterId, record) -> {
            Map<String, Object> localized = selected == null ? null : selected.characters.get(characterId);
            String name = localizedText(record, localized, "name", characterId);
            Set<String> names = new LinkedHashSet<>();
            names.add(name);
            for (MergedVersion translation : translations.values()) {
                String variant = string(translation.characters.get(characterId), "name");
                if (!variant.trim().isEmpty()) names.add(variant);
            }
            JSONObject date = record.get("birthday") instanceof JSONObject ? (JSONObject) record.get("birthday") : new JSONObject();
            Set<String> membership = new LinkedHashSet<>();
            JSONArray ids = record.get("seriesIds") instanceof JSONArray ? (JSONArray) record.get("seriesIds") : new JSONArray();
            for (int i = 0; i < ids.length(); i++) {
                if (ids.opt(i) instanceof String && source.series.containsKey(ids.optString(i))) membership.add(ids.optString(i));
            }
            int month = part(date, "month", 12);
            int day = part(date, "day", 31);
            if (month > 0 && day > java.time.Month.of(month).maxLength()) day = 0;
            characters.add(new Character(characterId, name, localizedText(record, localized, "description", ""),
                    new Birthday(month, day, part(date, "year", 9999)), string(record, "birthdaySource"), membership, names));
        });
        Map<String, Object> localized = selected == null ? null : selected.fields;
        int color = DEFAULT_COLOR;
        String background = string(source.fields, "backgroundColor").trim();
        try {
            if (!background.isEmpty()) color = Color.parseColor(background) | 0xff000000;
        } catch (IllegalArgumentException ignored) {
            // An absent or invalid universe color uses the catalog default.
        }
        return new Universe(id, localizedText(source.fields, localized, "name", id),
                localizedText(source.fields, localized, "description", ""), color, series, characters);
    }

    private static int part(JSONObject date, String key, int maximum) {
        Object part = date.opt(key);
        if (!(part instanceof Number)) return 0;
        Number value = (Number) part;
        int number = value.intValue();
        return number > 0 && number <= maximum && number == value.doubleValue() ? number : 0;
    }

    private static String localizedText(Map<String, Object> base, Map<String, Object> localized, String key, String fallback) {
        String translation = string(localized, key);
        if (!translation.trim().isEmpty()) return translation;
        String original = string(base, key);
        return original.trim().isEmpty() ? fallback : original;
    }

    static String text(JSONObject object, String key) {
        Object value = object == null ? null : object.opt(key);
        return value instanceof String ? (String) value : "";
    }

    private static String string(Map<String, Object> object, String key) {
        Object value = object == null ? null : object.get(key);
        return value instanceof String ? (String) value : "";
    }

    static int foreground(int background) {
        double luminance = 0.2126 * linear(Color.red(background)) + 0.7152 * linear(Color.green(background))
                + 0.0722 * linear(Color.blue(background));
        return luminance > 0.179 ? Color.BLACK : Color.WHITE;
    }

    private static double linear(int channel) {
        double value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.pow((value + 0.055) / 1.055, 2.4);
    }

    private static boolean sameJson(Object first, Object second) {
        if (first instanceof JSONObject && second instanceof JSONObject) {
            JSONObject left = (JSONObject) first;
            JSONObject right = (JSONObject) second;
            if (left.length() != right.length()) return false;
            for (var keys = left.keys(); keys.hasNext();) {
                String key = keys.next();
                if (!right.has(key) || !sameJson(left.opt(key), right.opt(key))) return false;
            }
            return true;
        }
        if (first instanceof JSONArray && second instanceof JSONArray) {
            JSONArray left = (JSONArray) first;
            JSONArray right = (JSONArray) second;
            if (left.length() != right.length()) return false;
            for (int i = 0; i < left.length(); i++) {
                if (!sameJson(left.opt(i), right.opt(i))) return false;
            }
            return true;
        }
        return java.util.Objects.equals(first, second);
    }

    private static final class MergedVersion {
        final Map<String, Object> fields = new LinkedHashMap<>();
        final Map<String, Map<String, Object>> series = new LinkedHashMap<>();
        final Map<String, Map<String, Object>> characters = new LinkedHashMap<>();
        boolean hasSource;

        void apply(JSONObject patch) {
            hasSource = true;
            copy(fields, patch, "name", "description", "backgroundColor");
            mergeRecords(series, patch.optJSONArray("series"), "name", "description");
            mergeRecords(characters, patch.optJSONArray("characters"), "name", "description", "birthday", "birthdaySource", "seriesIds");
        }

        private static void mergeRecords(Map<String, Map<String, Object>> into, JSONArray rows, String... keys) {
            if (rows == null) return;
            for (int i = 0; i < rows.length(); i++) {
                JSONObject row = rows.optJSONObject(i);
                copy(into.computeIfAbsent(text(row, "id"), key -> new LinkedHashMap<>()), row, keys);
            }
        }

        private static void copy(Map<String, Object> into, JSONObject patch, String... keys) {
            for (String key : keys) {
                if (patch.has(key)) into.put(key, patch.opt(key));
            }
        }
    }
}
