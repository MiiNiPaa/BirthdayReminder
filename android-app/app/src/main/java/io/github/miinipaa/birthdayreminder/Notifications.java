package io.github.miinipaa.birthdayreminder;

import android.Manifest;
import android.app.AlarmManager;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.Build;
import android.view.View;
import android.widget.RemoteViews;

import java.time.LocalDate;
import java.time.ZonedDateTime;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

final class Notifications {
    static final String CHANNEL = "birthdays";
    static final String ACTION_ALARM = "io.github.miinipaa.birthdayreminder.DAILY_ALARM";
    static final String ACTION_OPEN = "io.github.miinipaa.birthdayreminder.OPEN_BIRTHDAY";
    static final String DATE = "date";
    static final String UNIVERSE = "universe";
    static final String CHARACTER = "character";
    static final String PREVIEW = "preview";
    static final ExecutorService QUEUE = Executors.newSingleThreadExecutor();
    static final int DAILY_ID = 1;
    static final int TEST_ID = 2;

    static void refresh(Context context) {
        Context app = context.getApplicationContext();
        QUEUE.execute(() -> scheduleAndDeliver(app));
    }

    static boolean permissionGranted(Context context) {
        return Build.VERSION.SDK_INT < 33
                || context.checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED;
    }

    static boolean available(Context context) {
        NotificationManager manager = context.getSystemService(NotificationManager.class);
        NotificationChannel channel = manager.getNotificationChannel(CHANNEL);
        return permissionGranted(context) && manager.areNotificationsEnabled()
                && (channel == null || channel.getImportance() != NotificationManager.IMPORTANCE_NONE);
    }

    static void scheduleAndDeliver(Context app) {
        Context context = Settings.localized(app);
        Settings settings = new Settings(context);
        AlarmManager alarms = context.getSystemService(AlarmManager.class);
        PendingIntent alarm = PendingIntent.getBroadcast(context, 1,
                new Intent(context, ReminderReceiver.class).setAction(ACTION_ALARM),
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        if (Settings.MANUAL.equals(settings.mode()) || !available(context)) {
            alarms.cancel(alarm);
            return;
        }

        ZonedDateTime now = ZonedDateTime.now();
        LocalDate today = now.toLocalDate();
        ZonedDateTime due = today.atTime(settings.time()).atZone(now.getZone());
        Catalog catalog = new CatalogFiles(context).load(settings.catalogLanguage(context));
        if (!Birthdays.hasSelection(catalog, settings)) {
            alarms.cancel(alarm);
            return;
        }
        if (!settings.delivered(today) && !now.isBefore(due)) {
            List<Birthdays.Event> events = Birthdays.events(catalog, settings, today, today, Settings.locale(context));
            if (!events.isEmpty() && post(context, settings.mode(), events, today, false)) settings.markDelivered(today);
        }
        ZonedDateTime next = now.isBefore(due) && !settings.delivered(today)
                ? due : today.plusDays(1).atTime(settings.time()).atZone(now.getZone());
        alarms.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, next.toInstant().toEpochMilli(), alarm);
    }

    static Birthdays.Event preview(Context context, LocalDate date) {
        Catalog.Character character = new Catalog.Character("testovna", context.getString(R.string.test_character),
                context.getString(R.string.test_description), new Catalog.Birthday(date.getMonthValue(), date.getDayOfMonth(), 0),
                "", Collections.singleton("test-series"), Collections.singleton(context.getString(R.string.test_character)));
        Catalog.Universe universe = new Catalog.Universe("test", context.getString(R.string.test_universe), "", 0xffceaff2,
                Collections.singletonList(new Catalog.Series("test-series", context.getString(R.string.test_series), "")),
                Collections.singletonList(character));
        return new Birthdays.Event(universe, character, date);
    }

    static boolean post(Context context, String mode, List<Birthdays.Event> events, LocalDate date, boolean preview) {
        if (events.isEmpty() || !available(context)) return false;
        NotificationManager manager = context.getSystemService(NotificationManager.class);
        manager.createNotificationChannel(new NotificationChannel(CHANNEL, context.getString(R.string.birthdays_channel),
                NotificationManager.IMPORTANCE_DEFAULT));

        Birthdays.Event first = events.get(0);
        Intent open = new Intent(context, MainActivity.class).setAction(ACTION_OPEN)
                .addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP | Intent.FLAG_ACTIVITY_SINGLE_TOP)
                .putExtra(DATE, date.toString()).putExtra(PREVIEW, preview);
        if (events.size() == 1) {
            open.putExtra(UNIVERSE, first.universe().id()).putExtra(CHARACTER, first.character().id());
        }
        PendingIntent click = PendingIntent.getActivity(context, preview ? TEST_ID : DAILY_ID, open,
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);

        String summary = context.getResources().getQuantityString(R.plurals.birthday_count, events.size(), events.size());
        String title = events.size() == 1 ? first.character().name() : summary;
        List<String> names = new ArrayList<>();
        for (int i = 0; i < Math.min(3, events.size()); i++) names.add(events.get(i).character().name());
        String more = events.size() > 3 ? context.getString(R.string.more_birthdays, events.size() - 3) : "";
        if (!more.isEmpty()) names.add(more);
        Notification.Builder builder = new Notification.Builder(context, CHANNEL)
                .setSmallIcon(R.drawable.ic_birthday)
                .setAutoCancel(true)
                .setCategory(Notification.CATEGORY_REMINDER)
                .setVisibility(Notification.VISIBILITY_PRIVATE)
                .setContentIntent(click)
                .setContentTitle(title);
        if (events.size() == 1) {
            builder.setContentText(first.universe().name());
        } else {
            builder.setContentText(String.join(", ", names))
                    .setStyle(new Notification.BigTextStyle().bigText(String.join("\n", names)));
        }
        if (Settings.COLORED.equals(mode)) {
            builder.setStyle(new Notification.DecoratedCustomViewStyle())
                    .setSubText(summary)
                    .setCustomContentView(coloredView(context, events, false, more))
                    .setCustomBigContentView(coloredView(context, events, true, more));
        }
        try {
            manager.notify(preview ? TEST_ID : DAILY_ID, builder.build());
            return true;
        } catch (SecurityException error) {
            return false;
        }
    }

    private static RemoteViews coloredView(Context context, List<Birthdays.Event> events, boolean expanded, String more) {
        RemoteViews views = new RemoteViews(context.getPackageName(), R.layout.notification_names);
        int[] rows = { R.id.notification_first, R.id.notification_second, R.id.notification_third };
        int count = Math.min(expanded ? rows.length : 1, events.size());
        for (int i = 0; i < count; i++) {
            Birthdays.Event event = events.get(i);
            int color = event.universe().color();
            views.setViewVisibility(rows[i], View.VISIBLE);
            views.setTextViewText(rows[i], event.character().name());
            views.setInt(rows[i], "setBackgroundColor", color);
            views.setTextColor(rows[i], Catalog.foreground(color));
        }
        if (expanded && !more.isEmpty()) {
            views.setViewVisibility(R.id.notification_more, View.VISIBLE);
            views.setTextViewText(R.id.notification_more, more);
        }
        return views;
    }
}
