package io.github.miinipaa.birthdayreminder;

import android.app.Activity;
import android.app.Instrumentation;
import android.content.Context;
import android.content.ContextWrapper;
import android.content.SharedPreferences;
import android.os.Bundle;

import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.time.LocalDate;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

public final class PrototypeChecks extends Instrumentation {
    @Override public void onCreate(Bundle arguments) {
        super.onCreate(arguments);
        start();
    }

    @Override public void onStart() {
        Bundle status = new Bundle();
        status.putString("class", getClass().getName());
        status.putString("test", "catalogRules");
        status.putInt("numtests", 1);
        status.putInt("current", 1);
        sendStatus(1, status);
        Bundle result = new Bundle();
        try {
            catalogRules(getTargetContext());
            downloadedCatalogRemoval(getTargetContext());
            sendStatus(0, status);
            result.putString("stream", "\nPASS: catalog patches, translations, conflicts, downloaded series selection and removal, and leap-day policies\n");
            finish(Activity.RESULT_OK, result);
        } catch (Exception | AssertionError error) {
            status.putString("stack", android.util.Log.getStackTraceString(error));
            sendStatus(-2, status);
            result.putString("stream", "\nFAIL: " + android.util.Log.getStackTraceString(error));
            finish(Activity.RESULT_CANCELED, result);
        }
    }

    static void catalogRules(Context context) throws Exception {
        List<Catalog.Issue> issues = new ArrayList<>();
        List<Catalog.Version> versions = new ArrayList<>();
        versions.addAll(Catalog.readVersions(Catalog.parse("""
                [
                  {"universeId":"android-check","language":"EN-US","timestamp":"2026-01-01T00:00:00Z",
                   "name":"Base","series":[{"id":"first","name":"First"},{"id":"second","name":"Second"}],
                   "characters":[{"id":"leap","name":"Leap","birthday":{"month":2,"day":29},"seriesIds":["first","second"]},
                                 {"id":"partial","name":"Partial","birthday":{"month":5},"seriesIds":["first"]}]},
                  {"universeId":"unaffected","language":"EN-US","timestamp":"2026-01-02T00:00:00Z","name":"Other"},
                  {"universeId":"android-check","language":"EN-US","timestamp":"2026-01-02T00:00:00Z","name":"Conflicting"}
                ]
                """), "multiple.json", false, issues));
        versions.addAll(Catalog.readVersions(Catalog.parse("""
                {"universeId":"android-check","language":"EN-US","timestamp":"2026-01-02T01:00:00+01:00",
                 "characters":[{"id":"leap","birthday":{"month":3,"day":2}}]}
                """), "conflict.json", false, issues));
        versions.addAll(Catalog.readVersions(Catalog.parse("""
                {"universeId":"android-check","language":"EN-US","timestamp":"2026-01-03T00:00:00Z",
                 "characters":[{"id":"leap","description":"Latest patch"}]}
                """), "patch.json", false, issues));
        versions.addAll(Catalog.readVersions(Catalog.parse("""
                {"universeId":"android-check","language":"RU-RU","timestamp":"2026-01-03T00:00:00Z",
                 "characters":[{"id":"leap","name":"Високосный","birthday":{"month":5,"day":1}}]}
                """), "ru.json", false, issues));
        Catalog catalog = Catalog.merge(versions, "RU-RU", issues);
        verify(catalog.universes.size() == 2, "An unrelated universe was dropped with a conflicting object");
        verify(catalog.issues.size() == 1 && catalog.issues.get(0).message() == R.string.conflicting_timestamp,
                "Equal timestamps did not reject only the conflicting versions");
        Catalog.Universe universe = catalog.universes.get("android-check");
        Catalog.Character leap = universe.character("leap");
        verify(universe.name().equals("Base") && universe.series().size() == 2, "Base fields were lost by the patch");
        verify(leap.name().equals("Високосный") && leap.description().equals("Latest patch")
                && leap.matches("leap") && leap.birthday().day() == 29, "Language fallback or canonical dates failed");
        verify(Birthdays.occurrence(leap.birthday(), 2028, "skip").equals(LocalDate.of(2028, 2, 29)), "Leap-year date changed");
        verify(Birthdays.occurrence(leap.birthday(), 2027, "feb28").equals(LocalDate.of(2027, 2, 28)), "February 28 policy failed");
        verify(Birthdays.occurrence(leap.birthday(), 2027, "mar1").equals(LocalDate.of(2027, 3, 1)), "March 1 policy failed");
        verify(Birthdays.occurrence(leap.birthday(), 2027, "skip") == null, "Non-leap year was not skipped");

        Settings settings = new Settings(context);
        String originalPolicy = settings.leapPolicy();
        String id = universe.id();
        SharedPreferences prefs = context.getSharedPreferences("birthday-reminder", Context.MODE_PRIVATE);
        String seriesKey = "series:" + id.length() + ":" + id;
        boolean hadSeries = prefs.contains(seriesKey);
        Set<String> originalSeries = new HashSet<>(settings.selectedSeries(id));
        prefs.edit().remove(seriesKey).apply();
        try {
            settings.initializeSeries(catalog, Collections.singleton(id));
            Set<String> initial = new Settings(context).selectedSeries(id);
            verify(initial.size() == 2 && initial.contains("first") && initial.contains("second"),
                    "A newly downloaded universe did not enable all series");
            settings.seriesEnabled(id, "first", false);
            settings.seriesEnabled(id, "second", false);
            settings.initializeSeries(catalog, Collections.singleton(id));
            verify(settings.selectedSeries(id).isEmpty(), "Initializing a download reset an explicit empty selection");

            settings.leapPolicy("feb28");
            settings.seriesEnabled(id, "first", true);
            settings.seriesEnabled(id, "second", true);
            settings.override(id, "partial", Settings.INCLUDE);
            LocalDate date = LocalDate.of(2027, 2, 28);
            verify(Birthdays.events(catalog, settings, date, date, Locale.US).size() == 1,
                    "A character selected through two series was duplicated");
            verify(Birthdays.selection(settings, universe, universe.character("partial")) == Birthdays.Selection.NONE,
                    "A partial birthday was selected manually");
            settings.override(id, "leap", Settings.EXCLUDE);
            verify(!Birthdays.hasSelection(catalog, settings), "Manual exclusion did not override series");
            settings.override(id, "leap", Settings.INCLUDE);
            settings.universeEnabled(id, false);
            verify(!Birthdays.hasSelection(catalog, settings), "Disabled universe kept a manual inclusion active");
            verify(settings.selectedSeries(id).size() == 2, "Disabling a universe cleared its series");
            settings.universeEnabled(id, true);
            verify(Birthdays.hasSelection(catalog, settings), "Selection did not return after enabling the universe");
        } finally {
            settings.override(id, "leap", Settings.BY_SERIES);
            settings.override(id, "partial", Settings.BY_SERIES);
            if (hadSeries) prefs.edit().putStringSet(seriesKey, originalSeries).apply();
            else prefs.edit().remove(seriesKey).apply();
            settings.universeEnabled(id, true);
            settings.leapPolicy(originalPolicy);
        }
    }

    private static void downloadedCatalogRemoval(Context context) throws Exception {
        File root = Files.createTempDirectory(context.getCacheDir().toPath(), "catalog-removal").toFile();
        CatalogFiles files = new CatalogFiles(new ContextWrapper(context) {
            @Override public File getFilesDir() { return root; }
        });
        File imports = new File(root, "catalog-imports");
        File downloads = new File(root, "catalog-downloads");
        verify(imports.mkdir() && downloads.mkdir(), "Could not create test directories");
        String source = """
                {"universeId":"overlap","language":"EN-US","timestamp":"2026-01-01T00:00:00Z",
                 "name":"Imported","characters":[{"id":"one","birthday":{"month":7,"day":5}}]}
                """;
        String update = source.replace("Imported", "Downloaded").replace("2026-01-01", "2026-01-02")
                .replace("\"day\":5", "\"day\":6");
        File imported = new File(imports, "manual.json");
        File overlap = downloadedFile(downloads, "overlap");
        File exclusive = downloadedFile(downloads, "exclusive");
        File retained = downloadedFile(downloads, "retained");
        File backup = new File(exclusive + ".bak");
        File unfinished = new File(exclusive + ".new");
        try {
            Files.write(imported.toPath(), source.getBytes(StandardCharsets.UTF_8));
            writePackage(overlap, update);
            writePackage(exclusive, update.replace("overlap", "exclusive"));
            writePackage(retained, update.replace("overlap", "retained"));
            Catalog before = files.load("EN-US");
            verify(before.downloadedIds.equals(new HashSet<>(Arrays.asList("overlap", "exclusive", "retained")))
                    && before.universes.get("overlap").character("one").birthday().day() == 6,
                    "Downloaded catalog IDs or patched birthday were missing");
            Files.move(exclusive.toPath(), backup.toPath());
            Files.write(unfinished.toPath(), new byte[] { 0 });
            verify(files.hasDownload("exclusive"), "An interrupted download's backup was not recognized");
            CatalogFiles.RemovalBatch result = files.removeAll(Arrays.asList("overlap", "exclusive"), "EN-US");
            verify(result.removed() == 2 && !overlap.exists() && !exclusive.exists() && !backup.exists() && !unfinished.exists(),
                    "Some files belonging to the selected downloads survived removal");
            Catalog after = result.catalog();
            verify(after.downloadedIds.equals(Collections.singleton("retained")) && !after.universes.containsKey("exclusive")
                    && imported.isFile() && retained.isFile()
                    && after.universes.get("overlap").character("one").birthday().day() == 5,
                    "Removing downloads did not restore the imported source or affected an unselected package");
        } finally {
            for (File file : Arrays.asList(imported, overlap, exclusive, retained, backup, unfinished, imports, downloads, root)) {
                Files.deleteIfExists(file.toPath());
            }
        }
    }

    private static File downloadedFile(File directory, String id) {
        return new File(directory, CatalogFiles.digest(id.getBytes(StandardCharsets.UTF_8)) + ".json");
    }

    private static void writePackage(File file, String universe) throws Exception {
        Files.write(file.toPath(), ("{\"catalogs\":[" + universe + "]}").getBytes(StandardCharsets.UTF_8));
    }

    private static void verify(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }
}
