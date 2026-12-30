package io.github.miinipaa.birthdayreminder;

import android.content.Context;
import android.content.SharedPreferences;
import android.content.res.Configuration;

import java.time.LocalDate;
import java.time.LocalTime;
import java.util.HashSet;
import java.util.Locale;
import java.util.Set;

final class Settings {
    static final String COLORED = "colored";
    static final String STANDARD = "standard";
    static final String MANUAL = "manual";
    static final String SYSTEM = "system";
    static final String INCLUDE = "include";
    static final String EXCLUDE = "exclude";
    static final String BY_SERIES = "series";

    private final SharedPreferences values;

    Settings(Context context) {
        values = context.getSharedPreferences("birthday-reminder", Context.MODE_PRIVATE);
    }

    String mode() { return values.getString("mode", COLORED); }
    void mode(String value) { values.edit().putString("mode", value).apply(); }
    int minutes() { return values.getInt("minutes", 9 * 60); }
    void minutes(int value) { values.edit().putInt("minutes", value).apply(); }
    LocalTime time() { return LocalTime.ofSecondOfDay(minutes() * 60L); }
    String leapPolicy() { return values.getString("leap", "feb28"); }
    void leapPolicy(String value) { values.edit().putString("leap", value).apply(); }
    String language() { return values.getString("language", SYSTEM); }
    void language(String value) { values.edit().putString("language", value).apply(); }

    static Context localized(Context base) {
        String language = new Settings(base).language();
        if (SYSTEM.equals(language)) return base;
        Configuration configuration = new Configuration(base.getResources().getConfiguration());
        configuration.setLocale(Locale.forLanguageTag(language));
        return base.createConfigurationContext(configuration);
    }

    String catalogLanguage(Context context) {
        String language = language();
        if (!SYSTEM.equals(language)) return language;
        Locale locale = locale(context);
        if ("en".equals(locale.getLanguage())) return Catalog.BASE_LANGUAGE;
        if ("ru".equals(locale.getLanguage())) return "RU-RU";
        return locale.toLanguageTag().toUpperCase(Locale.ROOT);
    }

    static Locale locale(Context context) {
        return context.getResources().getConfiguration().getLocales().get(0);
    }

    boolean universeEnabled(String universe) { return values.getBoolean(key("universe", universe), true); }
    void universeEnabled(String universe, boolean enabled) {
        values.edit().putBoolean(key("universe", universe), enabled).apply();
    }

    Set<String> selectedSeries(String universe) {
        return values.getStringSet(key("series", universe), java.util.Collections.emptySet());
    }

    void seriesEnabled(String universe, String series, boolean enabled) {
        Set<String> updated = new HashSet<>(selectedSeries(universe));
        if (enabled) updated.add(series);
        else updated.remove(series);
        values.edit().putStringSet(key("series", universe), updated).apply();
    }

    void initializeSeries(Catalog catalog, Set<String> newUniverses) {
        if (newUniverses.isEmpty()) return;

        SharedPreferences.Editor update = values.edit();
        for (String id : newUniverses) {
            Catalog.Universe universe = catalog.universes.get(id);
            String seriesKey = key("series", id);
            if (universe == null || universe.series().isEmpty() || values.contains(seriesKey)) continue;
            Set<String> ids = new HashSet<>();
            for (Catalog.Series series : universe.series()) ids.add(series.id());
            update.putStringSet(seriesKey, ids);
        }
        update.apply();
    }

    String override(String universe, String character) {
        return values.getString(key("override", universe, character), BY_SERIES);
    }

    void override(String universe, String character, String mode) {
        values.edit().putString(key("override", universe, character), mode).apply();
    }

    boolean delivered(LocalDate date) { return values.getBoolean("delivered:" + date, false); }

    @android.annotation.SuppressLint("ApplySharedPref")
    void markDelivered(LocalDate date) {
        SharedPreferences.Editor update = values.edit().putBoolean("delivered:" + date, true);
        for (String key : values.getAll().keySet()) {
            if (key.startsWith("delivered:") && key.substring(10).compareTo(date.minusDays(366).toString()) < 0) {
                update.remove(key);
            }
        }
        // Persist the delivery before the broadcast finishes and the process can be stopped.
        update.commit();
    }

    private static String key(String prefix, String... ids) {
        StringBuilder key = new StringBuilder(prefix);
        for (String id : ids) key.append(':').append(id.length()).append(':').append(id);
        return key.toString();
    }
}
