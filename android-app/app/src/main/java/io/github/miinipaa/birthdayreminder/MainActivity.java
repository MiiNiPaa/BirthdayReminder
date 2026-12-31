package io.github.miinipaa.birthdayreminder;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.app.TimePickerDialog;
import android.content.ActivityNotFoundException;
import android.content.Context;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.Editable;
import android.text.TextWatcher;
import android.text.format.DateFormat;
import android.view.Gravity;
import android.view.View;
import android.view.WindowInsets;
import android.view.inputmethod.InputMethodManager;
import android.widget.Button;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.text.Collator;
import java.time.DateTimeException;
import java.time.LocalDate;
import java.time.Month;
import java.time.format.DateTimeFormatter;
import java.time.format.FormatStyle;
import java.time.format.TextStyle;
import java.util.ArrayList;
import java.util.Collections;
import java.util.Comparator;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.Callable;
import java.util.concurrent.Executor;
import java.util.concurrent.Executors;
import java.util.function.Consumer;

public final class MainActivity extends Activity {
    private static final int BIRTHDAYS = 0;
    private static final int CATALOG = 1;
    private static final int SETTINGS = 2;
    private static final int IMPORT = 7;
    private static final int NOTIFICATION_PERMISSION = 8;
    private static final int INK = 0xff261c31;
    private static final int MUTED = 0xff63556b;
    private static final int ACCENT = 0xff654495;
    private static final int SURFACE = 0xfffff8fc;
    private static final int TINT = 0xffefe3fa;
    private static final int BORDER = 0xffe9ddea;
    private static final Executor IO = Executors.newSingleThreadExecutor();

    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Set<String> openUniverses = new HashSet<>();
    private final Set<List<String>> openSeries = new HashSet<>();
    private final Runnable dateCheck = new Runnable() {
        @Override public void run() {
            LocalDate now = LocalDate.now();
            if (!now.equals(lastShownDay) && tab == BIRTHDAYS) render();
            handler.postDelayed(this, 30_000);
        }
    };
    private Settings settings;
    private CatalogFiles files;
    private Catalog catalog = Catalog.EMPTY;
    private LinearLayout body;
    private LinearLayout catalogRows;
    private LinearLayout navigation;
    private TextView progress;
    private ScrollView scroll;
    private String query = "";
    private LocalDate shownDate;
    private LocalDate lastShownDay;
    private Intent pendingTarget;
    private boolean loaded;
    private boolean busy;
    private boolean pendingPreview;
    private int tab = BIRTHDAYS;
    private int searchLimit = 120;

    @Override protected void attachBaseContext(Context base) {
        super.attachBaseContext(Settings.localized(base));
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        settings = new Settings(this);
        files = new CatalogFiles(this);
        if (state != null) {
            tab = state.getInt("tab");
            query = state.getString("query", "");
            shownDate = parseDate(state.getString("shownDate"));
            pendingPreview = state.getBoolean("pendingPreview");
        }
        captureTarget(getIntent());
        buildLayout();
        render();
        reload();
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        out.putInt("tab", tab);
        out.putString("query", query);
        out.putBoolean("pendingPreview", pendingPreview);
        if (shownDate != null) out.putString("shownDate", shownDate.toString());
        super.onSaveInstanceState(out);
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        captureTarget(intent);
        openPendingTarget();
    }

    @Override protected void onResume() {
        super.onResume();
        if (loaded && (tab == SETTINGS || tab == BIRTHDAYS)) render();
        Notifications.refresh(this);
        handler.post(dateCheck);
    }

    @Override protected void onPause() {
        handler.removeCallbacks(dateCheck);
        super.onPause();
    }

    private void buildLayout() {
        LinearLayout root = column();
        root.setBackgroundColor(SURFACE);
        root.setOnApplyWindowInsetsListener((view, insets) -> {
            if (Build.VERSION.SDK_INT < 30) return insets;
            var bars = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
            var ime = insets.getInsets(WindowInsets.Type.ime());
            view.setPadding(bars.left, bars.top, bars.right, Math.max(bars.bottom, ime.bottom));
            return WindowInsets.CONSUMED;
        });
        if (Build.VERSION.SDK_INT >= 30) {
            getWindow().setDecorFitsSystemWindows(false);
            root.post(() -> {
                var controls = root.getWindowInsetsController();
                if (controls != null) {
                    int bars = android.view.WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS
                            | android.view.WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
                    controls.setSystemBarsAppearance(bars, bars);
                }
            });
        } else {
            getWindow().setStatusBarColor(SURFACE);
            getWindow().setNavigationBarColor(SURFACE);
            root.setOnApplyWindowInsetsListener(null);
        }
        progress = text("", 14, ACCENT, true);
        progress.setPadding(dp(20), dp(8), dp(20), dp(8));
        progress.setVisibility(View.GONE);
        progress.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        root.addView(progress);
        scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        body = column();
        body.setPadding(dp(20), dp(16), dp(20), dp(24));
        scroll.addView(body);
        root.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        View divider = new View(this);
        divider.setBackgroundColor(BORDER);
        root.addView(divider, new LinearLayout.LayoutParams(-1, dp(1)));
        navigation = row();
        navigation.setPadding(dp(12), dp(4), dp(12), dp(4));
        root.addView(navigation);
        setContentView(root);
    }

    private void render() {
        body.removeAllViews();
        navigation.removeAllViews();
        int[] labels = {R.string.nav_birthdays, R.string.nav_catalog, R.string.nav_settings};
        for (int index = 0; index < labels.length; index++) {
            final int destination = index;
            Button item = button(getString(labels[index]), destination == tab ? TINT : SURFACE, INK, () -> {
                if (tab == destination && shownDate == null) return;
                ((InputMethodManager) getSystemService(INPUT_METHOD_SERVICE)).hideSoftInputFromWindow(body.getWindowToken(), 0);
                tab = destination;
                shownDate = null;
                render();
                scroll.scrollTo(0, 0);
            });
            item.setTextSize(13);
            item.setSelected(destination == tab);
            LinearLayout.LayoutParams space = new LinearLayout.LayoutParams(0, -2, 1);
            space.setMargins(dp(2), 0, dp(2), 0);
            navigation.addView(item, space);
        }
        if (tab == BIRTHDAYS) showBirthdays();
        if (tab == CATALOG) showCatalog();
        if (tab == SETTINGS) showSettings();
    }

    private void showBirthdays() {
        LocalDate today = LocalDate.now();
        lastShownDay = today;
        Locale locale = Settings.locale(this);
        heading(shownDate == null ? getString(R.string.nav_birthdays)
                : getString(R.string.notification_day, dateText(shownDate, FormatStyle.MEDIUM)));
        if (shownDate == null) note(body, dateText(today, FormatStyle.FULL));
        if (shownDate != null) {
            List<Birthdays.Event> events = Birthdays.events(catalog, settings, shownDate, shownDate, locale);
            eventSection(null, events, R.string.no_birthdays, false);
            return;
        }
        if (loaded && catalog.universes.isEmpty()) {
            note(body, getString(R.string.empty_catalog));
            actions(body);
        }
        if (!Settings.MANUAL.equals(settings.mode()) && !Notifications.available(this)
                && Birthdays.hasSelection(catalog, settings)) {
            note(body, getString(R.string.notification_blocked));
            add(body, button(getString(R.string.notification_settings), TINT, INK, this::openSystemNotificationSettings), 4);
        }
        List<Birthdays.Event> events = Birthdays.events(catalog, settings, today.minusDays(30), today.plusDays(30), locale);
        List<Birthdays.Event> now = new ArrayList<>();
        List<Birthdays.Event> next = new ArrayList<>();
        List<Birthdays.Event> previous = new ArrayList<>();
        for (Birthdays.Event event : events) {
            if (event.date().isBefore(today)) previous.add(event);
            else if (event.date().isAfter(today)) next.add(event);
            else now.add(event);
        }
        previous.sort(Comparator.comparing(Birthdays.Event::date).reversed());
        eventSection(getString(R.string.today), now, R.string.no_today, false);
        eventSection(getString(R.string.upcoming), next, R.string.no_upcoming, true);
        eventSection(getString(R.string.recent), previous, R.string.no_recent, true);
    }

    private void eventSection(String title, List<Birthdays.Event> events, int empty, boolean includeDate) {
        if (title != null) section(body, title);
        if (events.isEmpty()) {
            note(body, getString(empty));
            return;
        }
        for (Birthdays.Event event : events) {
            LinearLayout card = row();
            card.setGravity(Gravity.CENTER_VERTICAL);
            card.setPadding(dp(12), dp(10), dp(12), dp(10));
            card.setBackground(touchBackground(Color.WHITE, INK, 18));
            card.setOnClickListener(view -> showCharacter(event.universe(), event.character(), event.date(), false));
            card.setFocusable(true);
            ImageView gift = new ImageView(this);
            gift.setImageResource(R.drawable.ic_birthday);
            gift.setColorFilter(Catalog.foreground(event.universe().color()));
            gift.setBackground(shape(event.universe().color(), 12));
            gift.setPadding(dp(9), dp(9), dp(9), dp(9));
            gift.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
            card.addView(gift, new LinearLayout.LayoutParams(dp(42), dp(42)));
            LinearLayout line = column();
            line.setPadding(dp(12), 0, 0, 0);
            line.addView(text(event.character().name(), 16, INK, true));
            String subtitle = event.universe().name();
            if (includeDate) subtitle = dateText(event.date(), FormatStyle.MEDIUM) + " · " + subtitle;
            line.addView(text(subtitle, 13, MUTED, false));
            card.addView(line, new LinearLayout.LayoutParams(0, -2, 1));
            add(body, card, 6);
        }
    }

    private void showCatalog() {
        heading(getString(R.string.catalog_title));
        actions(body);
        if (!catalog.issues.isEmpty()) {
            add(body, button(getString(R.string.catalog_issues), TINT, INK, this::showIssues), 6);
        }
        if (catalog.universes.isEmpty()) {
            if (loaded) note(body, getString(R.string.empty_catalog));
            return;
        }
        EditText search = new EditText(this);
        search.setSingleLine(true);
        search.setTextSize(16);
        search.setTextColor(INK);
        search.setHintTextColor(MUTED);
        search.setHint(R.string.search_characters);
        search.setPadding(dp(14), dp(8), dp(14), dp(8));
        search.setMinHeight(dp(50));
        search.setBackground(shape(Color.WHITE, 16));
        search.setText(query);
        search.setInputType(android.text.InputType.TYPE_CLASS_TEXT);
        add(body, search, 10);
        catalogRows = column();
        add(body, catalogRows, 6);
        search.addTextChangedListener(new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence text, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence text, int start, int before, int count) {
                query = text.toString();
                searchLimit = 120;
                showCatalogRows();
            }
            @Override public void afterTextChanged(Editable text) {}
        });
        body.setFocusableInTouchMode(true);
        body.requestFocus();
        showCatalogRows();
    }

    private void showCatalogRows() {
        catalogRows.removeAllViews();
        String match = query.trim().toLowerCase(Locale.ROOT);
        Collator collator = Collator.getInstance(Settings.locale(this));
        List<Catalog.Universe> universes = new ArrayList<>(catalog.universes.values());
        universes.sort(Comparator.comparing(Catalog.Universe::name, collator));
        int remaining = match.isEmpty() ? Integer.MAX_VALUE : searchLimit;
        boolean hasMore = false;
        for (Catalog.Universe universe : universes) {
            List<Catalog.Character> characters = new ArrayList<>();
            for (Catalog.Character person : universe.characters()) {
                if (person.matches(match)) characters.add(person);
            }
            if (!match.isEmpty() && characters.isEmpty()) continue;
            characters.sort(Comparator.comparing(Catalog.Character::name, collator));
            int foreground = Catalog.foreground(universe.color());
            boolean expanded = !match.isEmpty() || openUniverses.contains(universe.id());
            LinearLayout branch = column();
            branch.setPadding(dp(8), dp(6), dp(8), dp(6));
            branch.setBackground(shape(universe.color(), 18));
            branch.addView(treeHeader(universe.name(), universe.color(), foreground, expanded, match.isEmpty(),
                    settings.universeEnabled(universe.id()), R.string.toggle_universe, () -> {
                        toggle(openUniverses, universe.id());
                        showCatalogRows();
                    }, enabled -> {
                        settings.universeEnabled(universe.id(), enabled);
                        if (enabled) openUniverses.add(universe.id());
                        showCatalogRows();
                        Notifications.refresh(this);
                    }));
            if (expanded) {
                List<Catalog.Series> groups = new ArrayList<>(universe.series());
                groups.sort(Comparator.comparing(Catalog.Series::name, collator));
                for (Catalog.Series group : groups) {
                    List<Catalog.Character> inSeries = new ArrayList<>();
                    for (Catalog.Character person : characters) {
                        if (person.series().contains(group.id())) inSeries.add(person);
                    }
                    if (!match.isEmpty() && inSeries.isEmpty()) continue;
                    List<String> key = java.util.Arrays.asList(universe.id(), group.id());
                    boolean seriesExpanded = !match.isEmpty() || openSeries.contains(key);
                    LinearLayout seriesRows = column();
                    seriesRows.setPadding(dp(14), 0, 0, 0);
                    seriesRows.addView(treeHeader(group.name(), universe.color(), foreground, seriesExpanded, match.isEmpty(),
                            settings.selectedSeries(universe.id()).contains(group.id()), R.string.toggle_series, () -> {
                                toggle(openSeries, key);
                                showCatalogRows();
                            }, enabled -> {
                                settings.seriesEnabled(universe.id(), group.id(), enabled);
                                showCatalogRows();
                                Notifications.refresh(this);
                            }));
                    if (seriesExpanded) {
                        for (Catalog.Character person : inSeries) {
                            if (remaining == 0) { hasMore = true; break; }
                            seriesRows.addView(characterRow(universe, person, foreground));
                            remaining--;
                        }
                    }
                    branch.addView(seriesRows);
                }
                for (Catalog.Character person : characters) {
                    if (!person.series().isEmpty()) continue;
                    if (remaining == 0) { hasMore = true; break; }
                    branch.addView(characterRow(universe, person, foreground));
                    remaining--;
                }
            }
            add(catalogRows, branch, 8);
            if (remaining == 0) {
                hasMore = true;
                break;
            }
        }
        if (catalogRows.getChildCount() == 0) note(catalogRows, getString(R.string.no_search_results));
        if (hasMore) add(catalogRows, button(getString(R.string.show_more), TINT, INK, () -> {
            searchLimit += 120;
            showCatalogRows();
        }), 8);
    }

    private LinearLayout treeHeader(String name, int surface, int color, boolean open, boolean toggleAvailable,
                                    boolean checked, int checkLabel, Runnable onToggle, Consumer<Boolean> onCheck) {
        LinearLayout heading = row();
        heading.setGravity(Gravity.CENTER_VERTICAL);
        TextView label = text((toggleAvailable ? (open ? "▾  " : "▸  ") : "") + name, 15, color, true);
        label.setMinHeight(dp(48));
        label.setGravity(Gravity.CENTER_VERTICAL);
        label.setPadding(dp(8), 0, dp(6), 0);
        if (toggleAvailable) {
            label.setBackground(touchBackground(surface, color, 10));
            label.setOnClickListener(view -> onToggle.run());
            label.setFocusable(true);
            label.setContentDescription(getString(open ? R.string.collapse : R.string.expand, name));
        }
        heading.addView(label, new LinearLayout.LayoutParams(0, -2, 1));
        CheckBox check = new CheckBox(this);
        check.setButtonTintList(ColorStateList.valueOf(color));
        check.setMinWidth(dp(48));
        check.setMinHeight(dp(48));
        check.setContentDescription(getString(checkLabel, name));
        check.setChecked(checked);
        check.setOnCheckedChangeListener((view, selected) -> onCheck.accept(selected));
        heading.addView(check);
        return heading;
    }

    private TextView characterRow(Catalog.Universe universe, Catalog.Character person, int color) {
        Birthdays.Selection state = Birthdays.selection(settings, universe, person);
        String mark = "";
        int status = 0;
        if (state == Birthdays.Selection.SERIES) { mark = "✓"; status = R.string.selection_series; }
        if (state == Birthdays.Selection.INCLUDED) { mark = "✓✓"; status = R.string.selection_included; }
        if (state == Birthdays.Selection.EXCLUDED) { mark = "×"; status = R.string.selection_excluded; }
        TextView name = text(person.name() + (mark.isEmpty() ? "" : "  " + mark), 15, color, false);
        if (status != 0) name.setContentDescription(person.name() + ", " + getString(status));
        name.setMinHeight(dp(48));
        name.setPadding(dp(22), dp(4), dp(6), dp(4));
        name.setGravity(Gravity.CENTER_VERTICAL);
        name.setBackground(touchBackground(universe.color(), color, 10));
        name.setOnClickListener(view -> showCharacter(universe, person, null, false));
        name.setFocusable(true);
        return name;
    }

    private void showCharacter(Catalog.Universe universe, Catalog.Character person, LocalDate date, boolean preview) {
        LinearLayout detail = column();
        detail.setPadding(dp(20), dp(2), dp(20), dp(12));
        if (!preview) {
            String[] modes = {Settings.BY_SERIES, Settings.INCLUDE, Settings.EXCLUDE};
            String[] labels = {getString(R.string.by_series), getString(R.string.always), getString(R.string.never)};
            String selected = settings.override(universe.id(), person.id());
            Button choice = button(labels[index(modes, selected)], TINT, INK, null);
            choice.setContentDescription(getString(R.string.character_mode) + ", " + choice.getText());
            add(detail, choice, 4);
            choice.setOnClickListener(view -> choose(R.string.character_mode, labels,
                    index(modes, settings.override(universe.id(), person.id())), selection -> {
                        settings.override(universe.id(), person.id(), modes[selection]);
                        choice.setText(labels[selection]);
                        choice.setContentDescription(getString(R.string.character_mode) + ", " + labels[selection]);
                        if (tab == CATALOG) showCatalogRows();
                        if (tab == BIRTHDAYS) render();
                        Notifications.refresh(this);
                    }));
            if (!settings.universeEnabled(universe.id())) note(detail, getString(R.string.universe_disabled));
        }

        detailField(detail, R.string.birthday_label, birthdayText(person.birthday()));
        Catalog.Birthday birthday = person.birthday();
        if (date != null && birthday.annual() && (date.getMonthValue() != birthday.month() || date.getDayOfMonth() != birthday.day())) {
            note(detail, getString(R.string.date_has_shift, dateText(date, FormatStyle.MEDIUM)));
        }
        detailField(detail, R.string.universe_label, universe.name());
        List<String> seriesNames = new ArrayList<>();
        for (Catalog.Series group : universe.series()) {
            if (person.series().contains(group.id())) seriesNames.add(group.name());
        }
        if (!seriesNames.isEmpty()) detailField(detail, R.string.series_label, String.join(", ", seriesNames));
        if (!person.description().isEmpty()) {
            add(detail, text(person.description(), 16, INK, false), 16);
        }
        Uri source = Uri.parse(person.source());
        if ("https".equalsIgnoreCase(source.getScheme()) || "http".equalsIgnoreCase(source.getScheme())) {
            add(detail, button(getString(R.string.open_source), TINT, INK, () -> {
                try {
                    startActivity(new Intent(Intent.ACTION_VIEW, source));
                } catch (ActivityNotFoundException error) {
                    toast(R.string.source_unavailable);
                }
            }), 12);
        }
        ScrollView wrapper = new ScrollView(this);
        wrapper.addView(detail);
        new AlertDialog.Builder(this).setTitle(person.name()).setView(wrapper)
                .setPositiveButton(R.string.close, null).show();
    }

    private void showSettings() {
        heading(getString(R.string.nav_settings));

        section(body, getString(R.string.notification_mode));
        String[] modes = {Settings.COLORED, Settings.STANDARD, Settings.MANUAL};
        String[] modeLabels = {getString(R.string.colored_notification), getString(R.string.standard_notification),
                getString(R.string.manual_mode)};
        add(body, button(modeLabels[index(modes, settings.mode())], Color.WHITE, INK, () ->
                choose(R.string.notification_mode, modeLabels, index(modes, settings.mode()), selection -> {
                    settings.mode(modes[selection]);
                    render();
                    Notifications.refresh(this);
                    if (selection != 2 && !Notifications.permissionGranted(this)) requestPermission(false);
                })), 4);
        if (!Settings.MANUAL.equals(settings.mode()) && !Notifications.available(this)) {
            note(body, getString(R.string.notification_blocked));
            add(body, button(getString(R.string.notification_settings), TINT, INK, () -> {
                if (!Notifications.permissionGranted(this)
                        && shouldShowRequestPermissionRationale(Manifest.permission.POST_NOTIFICATIONS)) {
                    requestPermission(false);
                } else {
                    openSystemNotificationSettings();
                }
            }), 4);
        }

        section(body, getString(R.string.reminder_time));
        String time = settings.time().format(DateTimeFormatter.ofPattern(
                DateFormat.is24HourFormat(this) ? "HH:mm" : "h:mm a", Settings.locale(this)));
        add(body, button(time, Color.WHITE, INK, () -> {
            int minutes = settings.minutes();
            new TimePickerDialog(this, (picker, hour, minute) -> {
                settings.minutes(hour * 60 + minute);
                render();
                Notifications.refresh(this);
            }, minutes / 60, minutes % 60, DateFormat.is24HourFormat(this)).show();
        }), 4);
        note(body, getString(R.string.time_help));

        section(body, getString(R.string.leap_setting));
        String[] leap = {"feb28", "mar1", "skip"};
        String[] leapLabels = {getString(R.string.february_28), getString(R.string.march_1), getString(R.string.skip_year)};
        add(body, button(leapLabels[index(leap, settings.leapPolicy())], Color.WHITE, INK, () ->
                choose(R.string.leap_setting, leapLabels, index(leap, settings.leapPolicy()), selection -> {
                    settings.leapPolicy(leap[selection]);
                    render();
                    Notifications.refresh(this);
                })), 4);

        section(body, getString(R.string.app_language));
        Set<String> localeSet = new java.util.LinkedHashSet<>();
        localeSet.add(Settings.SYSTEM);
        localeSet.add(Catalog.BASE_LANGUAGE);
        localeSet.add("RU-RU");
        localeSet.addAll(catalog.languages);
        String[] languages = localeSet.toArray(new String[0]);
        String[] languageLabels = new String[languages.length];
        for (int i = 0; i < languages.length; i++) {
            Locale locale = Locale.forLanguageTag(languages[i]);
            languageLabels[i] = i == 0 ? getString(R.string.system_language) : locale.getDisplayName(locale);
        }
        add(body, button(languageLabels[index(languages, settings.language())], Color.WHITE, INK, () ->
                choose(R.string.app_language, languageLabels, index(languages, settings.language()), selection -> {
                    settings.language(languages[selection]);
                    recreate();
                })), 4);
        add(body, button(getString(R.string.test_notification), ACCENT, Color.WHITE, this::sendPreview), 20);
    }

    private void sendPreview() {
        if (!Notifications.permissionGranted(this)) {
            requestPermission(true);
            return;
        }
        if (!Notifications.available(this)) {
            toast(R.string.notification_blocked);
            return;
        }
        LocalDate date = LocalDate.now();
        String mode = Settings.MANUAL.equals(settings.mode()) ? Settings.COLORED : settings.mode();
        if (Notifications.post(this, mode, Collections.singletonList(Notifications.preview(this, date)), date, true)) {
            toast(R.string.test_sent);
        }
    }

    private void requestPermission(boolean preview) {
        if (Build.VERSION.SDK_INT < 33 || Notifications.permissionGranted(this)) return;
        pendingPreview = preview;
        requestPermissions(new String[]{Manifest.permission.POST_NOTIFICATIONS}, NOTIFICATION_PERMISSION);
    }

    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] grants) {
        super.onRequestPermissionsResult(request, permissions, grants);
        if (request != NOTIFICATION_PERMISSION) return;
        boolean preview = pendingPreview;
        pendingPreview = false;
        render();
        Notifications.refresh(this);
        if (Notifications.permissionGranted(this) && preview) sendPreview();
    }

    private void openSystemNotificationSettings() {
        startActivity(new Intent(android.provider.Settings.ACTION_APP_NOTIFICATION_SETTINGS)
                .putExtra(android.provider.Settings.EXTRA_APP_PACKAGE, getPackageName()));
    }

    private void actions(LinearLayout container) {
        LinearLayout shortcuts = row();
        Button download = button(getString(R.string.download_catalogs), ACCENT, Color.WHITE, this::openRepository);
        Button upload = button(getString(R.string.import_json), TINT, INK, this::chooseDocuments);
        LinearLayout.LayoutParams left = new LinearLayout.LayoutParams(0, -2, 1);
        left.setMarginEnd(dp(8));
        shortcuts.addView(download, left);
        shortcuts.addView(upload, new LinearLayout.LayoutParams(0, -2, 1));
        add(container, shortcuts, 10);
    }

    private record RepositoryRow(String id, String name, CatalogFiles.Entry online, boolean downloaded) {}
    private record RepositoryIndex(List<CatalogFiles.Entry> entries, boolean offline) {}

    private void openRepository() {
        work(getString(R.string.loading_repository), () -> {
            try {
                return new RepositoryIndex(files.index(), false);
            } catch (java.io.IOException | org.json.JSONException | SecurityException error) {
                android.util.Log.w("BirthdayReminder", "Catalog repository unavailable", error);
                return new RepositoryIndex(Collections.emptyList(), true);
            }
        }, this::showRepository, R.string.repository_failed);
    }

    private void showRepository(RepositoryIndex index) {
        String language = settings.catalogLanguage(this);
        Set<String> localOnly = new HashSet<>(catalog.downloadedIds);
        List<RepositoryRow> rows = new ArrayList<>();
        for (CatalogFiles.Entry entry : index.entries()) {
            localOnly.remove(entry.id());
            rows.add(new RepositoryRow(entry.id(), entry.name(language), entry, files.hasDownload(entry.id())));
        }
        for (String id : localOnly) {
            Catalog.Universe universe = catalog.universes.get(id);
            rows.add(new RepositoryRow(id, universe == null ? id : universe.name(), null, true));
        }
        if (index.offline()) toast(R.string.repository_failed);
        if (rows.isEmpty()) {
            if (!index.offline()) toast(R.string.repository_empty);
            return;
        }

        rows.sort(Comparator.comparing(RepositoryRow::name, Collator.getInstance(Settings.locale(this))));
        String[] labels = rows.stream().map(this::repositoryLabel).toArray(String[]::new);
        boolean[] checkedRows = new boolean[rows.size()];
        AlertDialog.Builder builder = new AlertDialog.Builder(this).setTitle(R.string.download_catalogs)
                .setMultiChoiceItems(labels, checkedRows, (picker, position, checked) -> {
                    checkedRows[position] = checked;
                    updateRepositoryActions((AlertDialog) picker, selectedRepositoryRows(rows, checkedRows));
                })
                .setNegativeButton(R.string.close, null)
                .setPositiveButton(R.string.download_selected_catalogs, (picker, button) -> {
                    List<CatalogFiles.Entry> downloads = new ArrayList<>();
                    for (RepositoryRow row : selectedRepositoryRows(rows, checkedRows)) {
                        if (row.online() != null) downloads.add(row.online());
                    }
                    downloadCatalogs(downloads, language);
                });
        if (rows.stream().anyMatch(RepositoryRow::downloaded)) builder.setNeutralButton(R.string.remove_catalogs_action, null);
        AlertDialog dialog = builder.show();
        Button remove = dialog.getButton(AlertDialog.BUTTON_NEUTRAL);
        if (remove != null) remove.setOnClickListener(view -> {
            List<String> ids = new ArrayList<>();
            for (RepositoryRow row : selectedRepositoryRows(rows, checkedRows)) {
                if (row.downloaded()) ids.add(row.id());
            }
            new AlertDialog.Builder(this).setTitle(R.string.remove_catalogs_action)
                    .setMessage(getString(R.string.remove_catalogs_confirm, ids.size()))
                    .setNegativeButton(android.R.string.cancel, null)
                    .setPositiveButton(R.string.remove_catalogs_action, (confirmation, button) -> {
                        dialog.dismiss();
                        removeCatalogs(ids, language);
                    }).show();
        });
        updateRepositoryActions(dialog, Collections.emptyList());
    }

    private String repositoryLabel(RepositoryRow row) {
        String label = row.name();
        CatalogFiles.Entry entry = row.online();
        if (entry != null) {
            Integer count = entry.birthdayCount();
            String birthdays = count == null ? getString(R.string.repo_birthday_count_unavailable)
                    : getResources().getQuantityString(R.plurals.birthday_count, count, count);
            label = getString(R.string.repo_entry, label,
                    getResources().getQuantityString(R.plurals.character_count, entry.count(), entry.count()), birthdays);
        }
        if (row.downloaded()) return getString(R.string.repo_downloaded_entry, label);
        if (catalog.universes.containsKey(row.id())) return getString(R.string.repo_installed_entry, label);
        return label;
    }

    private static List<RepositoryRow> selectedRepositoryRows(List<RepositoryRow> rows, boolean[] checked) {
        List<RepositoryRow> selected = new ArrayList<>();
        for (int i = 0; i < checked.length; i++) {
            if (checked[i]) selected.add(rows.get(i));
        }
        return selected;
    }

    private static void updateRepositoryActions(AlertDialog picker, List<RepositoryRow> selected) {
        picker.getButton(AlertDialog.BUTTON_POSITIVE).setEnabled(selected.stream().anyMatch(row -> row.online() != null));
        Button remove = picker.getButton(AlertDialog.BUTTON_NEUTRAL);
        if (remove != null) remove.setEnabled(selected.stream().anyMatch(RepositoryRow::downloaded));
    }

    private void downloadCatalogs(List<CatalogFiles.Entry> downloads, String language) {
        work(getString(R.string.downloading_catalogs), () -> {
            CatalogFiles.DownloadBatch result = files.downloadAll(downloads, language);
            settings.initializeSeries(result.catalog(), result.newUniverses());
            return result;
        }, result -> {
            installCatalog(result.catalog(), result.downloaded() > 0);
            int failed = downloads.size() - result.downloaded();
            if (failed == 0) toast(R.string.ready_catalog);
            else if (result.downloaded() == 0) toast(R.string.download_failed);
            else Toast.makeText(this, getString(R.string.download_batch_result, result.downloaded(), failed),
                    Toast.LENGTH_LONG).show();
        }, R.string.download_failed);
    }

    private void removeCatalogs(List<String> ids, String language) {
        work(getString(R.string.removing_catalogs), () -> files.removeAll(ids, language), result -> {
            installCatalog(result.catalog(), false);
            int failed = ids.size() - result.removed();
            String message = failed == 0 ? getResources().getQuantityString(R.plurals.catalogs_removed, result.removed(), result.removed())
                    : getString(R.string.catalog_removal_batch_result, result.removed(), failed);
            Toast.makeText(this, message, Toast.LENGTH_LONG).show();
        }, R.string.catalog_removal_failed);
    }

    private void chooseDocuments() {
        if (busy) return;
        Intent open = new Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE)
                .setType("*/*").putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
        try {
            startActivityForResult(open, IMPORT);
        } catch (ActivityNotFoundException error) {
            toast(R.string.import_failed);
        }
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != IMPORT || result != RESULT_OK || data == null) return;
        List<Uri> selected = new ArrayList<>();
        if (data.getClipData() != null) {
            for (int i = 0; i < data.getClipData().getItemCount(); i++) {
                selected.add(data.getClipData().getItemAt(i).getUri());
            }
        } else if (data.getData() != null) {
            selected.add(data.getData());
        }
        if (selected.isEmpty()) return;
        work(getString(R.string.importing), () -> {
            int failed = 0;
            for (Uri uri : selected) {
                try {
                    files.importDocument(this, uri);
                } catch (java.io.IOException | org.json.JSONException | SecurityException error) {
                    failed++;
                }
            }
            return new ImportResult(files.load(settings.catalogLanguage(this)), failed);
        }, resultFiles -> {
            boolean imported = resultFiles.failed() < selected.size();
            installCatalog(resultFiles.catalog(), imported);
            if (imported) toast(R.string.ready_catalog);
            if (resultFiles.failed() > 0) toast(R.string.import_failed);
        }, R.string.import_failed);
    }

    private record ImportResult(Catalog catalog, int failed) {}

    private void reload() {
        work(getString(R.string.loading_catalog), () -> files.load(settings.catalogLanguage(this)),
                value -> installCatalog(value, false), R.string.import_failed);
    }

    private void installCatalog(Catalog value, boolean changed) {
        catalog = value;
        loaded = true;
        if (changed) {
            tab = CATALOG;
            shownDate = null;
        }
        render();
        openPendingTarget();
        Notifications.refresh(this);
    }

    private <T> void work(String message, Callable<T> task, Consumer<T> done, int errorMessage) {
        if (busy) return;
        busy = true;
        progress.setText(message);
        progress.setVisibility(View.VISIBLE);
        IO.execute(() -> {
            try {
                T value = task.call();
                runOnUiThread(() -> {
                    if (isDestroyed() || isFinishing()) return;
                    finishWork();
                    done.accept(value);
                });
            } catch (Exception error) {
                android.util.Log.w("BirthdayReminder", message, error);
                runOnUiThread(() -> {
                    if (isDestroyed() || isFinishing()) return;
                    finishWork();
                    toast(errorMessage);
                });
            }
        });
    }

    private void finishWork() {
        busy = false;
        progress.setVisibility(View.GONE);
    }

    private void showIssues() {
        List<String> issues = new ArrayList<>();
        for (Catalog.Issue issue : catalog.issues) issues.add(getString(issue.message(), issue.detail()));
        new AlertDialog.Builder(this).setTitle(R.string.catalog_issues).setMessage(String.join("\n\n", issues))
                .setPositiveButton(R.string.close, null).show();
    }

    private void captureTarget(Intent intent) {
        if (!Notifications.ACTION_OPEN.equals(intent.getAction())) return;
        pendingTarget = intent;
        setIntent(new Intent(this, MainActivity.class));
    }

    private void openPendingTarget() {
        if (!loaded || pendingTarget == null) return;
        Intent target = pendingTarget;
        pendingTarget = null;
        LocalDate date = parseDate(target.getStringExtra(Notifications.DATE));
        if (date == null) date = LocalDate.now();
        if (target.getBooleanExtra(Notifications.PREVIEW, false)) {
            Birthdays.Event event = Notifications.preview(this, date);
            showCharacter(event.universe(), event.character(), date, true);
            return;
        }
        tab = BIRTHDAYS;
        shownDate = date.equals(LocalDate.now()) ? null : date;
        render();
        scroll.scrollTo(0, 0);
        Catalog.Universe universe = catalog.universes.get(target.getStringExtra(Notifications.UNIVERSE));
        Catalog.Character character = universe == null ? null : universe.character(target.getStringExtra(Notifications.CHARACTER));
        if (character != null) showCharacter(universe, character, date, false);
    }

    private String birthdayText(Catalog.Birthday birthday) {
        int month = birthday.month();
        int day = birthday.day();
        int year = birthday.year();
        Locale locale = Settings.locale(this);
        if (birthday.annual()) {
            LocalDate date = LocalDate.of(2000, month, day);
            String pattern = DateFormat.getBestDateTimePattern(locale, "MMMMd");
            String visible = date.format(DateTimeFormatter.ofPattern(pattern, locale));
            return year == 0 ? visible : visible + " " + year;
        }
        String visible = year > 0 ? getString(R.string.birthday_partial_year, year) : getString(R.string.birthday_unknown);
        if (month > 0) {
            String name = Month.of(month).getDisplayName(TextStyle.FULL_STANDALONE, locale);
            visible = getString(R.string.birthday_partial_month, year == 0 ? name : name + " " + year);
        }
        if (day > 0) {
            visible = getString(R.string.birthday_partial_day, day) + (year > 0 ? " · " + year : "");
        }
        return visible;
    }

    private String dateText(LocalDate date, FormatStyle style) {
        return date.format(DateTimeFormatter.ofLocalizedDate(style).withLocale(Settings.locale(this)));
    }

    private static LocalDate parseDate(String value) {
        try {
            return value == null ? null : LocalDate.parse(value);
        } catch (DateTimeException error) {
            return null;
        }
    }

    private void choose(int title, String[] labels, int selected, Consumer<Integer> onChoice) {
        new AlertDialog.Builder(this).setTitle(title).setSingleChoiceItems(labels, selected, (dialog, value) -> {
            dialog.dismiss();
            onChoice.accept(value);
        }).setNegativeButton(android.R.string.cancel, null).show();
    }

    private static int index(String[] choices, String value) {
        for (int i = 0; i < choices.length; i++) if (choices[i].equals(value)) return i;
        return 0;
    }

    private static <T> void toggle(Set<T> items, T item) {
        if (!items.remove(item)) items.add(item);
    }

    private void heading(String value) {
        TextView title = text(value, 31, INK, true);
        title.setAccessibilityHeading(true);
        add(body, title, 0);
    }

    private void section(LinearLayout parent, String value) {
        TextView heading = text(value, 20, INK, true);
        heading.setAccessibilityHeading(true);
        add(parent, heading, 20);
    }

    private void detailField(LinearLayout parent, int label, String value) {
        add(parent, text(getString(label), 13, MUTED, true), 12);
        add(parent, text(value, 16, INK, false), 2);
    }

    private void note(LinearLayout parent, String value) {
        add(parent, text(value, 15, MUTED, false), 5);
    }

    private void add(LinearLayout parent, View view, int top) {
        LinearLayout.LayoutParams layout = new LinearLayout.LayoutParams(-1, -2);
        layout.topMargin = dp(top);
        parent.addView(view, layout);
    }

    private LinearLayout column() {
        LinearLayout column = new LinearLayout(this);
        column.setOrientation(LinearLayout.VERTICAL);
        return column;
    }
    private LinearLayout row() {
        LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        return row;
    }

    private TextView text(String value, int size, int color, boolean bold) {
        TextView view = new TextView(this);
        view.setText(value);
        view.setTextSize(size);
        view.setTextColor(color);
        if (bold) view.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        return view;
    }

    private Button button(String label, int surface, int foreground, Runnable action) {
        Button button = new Button(this);
        button.setText(label);
        button.setTextColor(foreground);
        button.setTextSize(14);
        button.setAllCaps(false);
        button.setMinHeight(dp(48));
        button.setMinWidth(0);
        button.setMinimumWidth(0);
        button.setPadding(dp(8), dp(4), dp(8), dp(4));
        button.setBackground(touchBackground(surface, foreground, 14));
        if (action != null) button.setOnClickListener(view -> action.run());
        return button;
    }

    private RippleDrawable touchBackground(int surface, int foreground, int radius) {
        return new RippleDrawable(ColorStateList.valueOf(0x22000000 | (foreground & 0x00ffffff)),
                shape(surface, radius), null);
    }

    private GradientDrawable shape(int color, int radius) {
        GradientDrawable drawable = new GradientDrawable();
        drawable.setColor(color);
        drawable.setCornerRadius(dp(radius));
        return drawable;
    }

    private void toast(int message) {
        Toast.makeText(this, message, Toast.LENGTH_SHORT).show();
    }

    private int dp(int densityIndependent) {
        return Math.round(densityIndependent * getResources().getDisplayMetrics().density);
    }
}
