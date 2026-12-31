package io.github.miinipaa.birthdayreminder;

import android.content.Context;
import android.net.Uri;
import android.util.AtomicFile;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

final class CatalogFiles {
    static final String PAGES = "https://miinipaa.github.io/BirthdayReminder-Catalog/";
    static final int MAX_BYTES = 12 * 1024 * 1024;
    private static final Object STORAGE_LOCK = new Object();

    record Asset(String language, String hash) {}
    record Entry(String id, JSONObject names, int count, Integer birthdayCount, List<Asset> assets) {
        String name(String language) {
            String localized = Catalog.text(names, language);
            if (!localized.isEmpty()) return localized;
            String base = Catalog.text(names, Catalog.BASE_LANGUAGE);
            return base.isEmpty() ? id : base;
        }
    }
    record DownloadBatch(Catalog catalog, Set<String> newUniverses, int downloaded) {}
    record RemovalBatch(Catalog catalog, int removed) {}

    private final File imports;
    private final File downloads;

    CatalogFiles(Context context) {
        imports = new File(context.getFilesDir(), "catalog-imports");
        downloads = new File(context.getFilesDir(), "catalog-downloads");
    }

    Catalog load(String language) {
        List<Catalog.Issue> issues = new ArrayList<>();
        List<Catalog.Version> versions = new ArrayList<>();
        synchronized (STORAGE_LOCK) {
            readDirectory(imports, false, versions, issues);
            readDirectory(downloads, true, versions, issues);
        }
        return Catalog.merge(versions, language, issues);
    }

    private static void readDirectory(File directory, boolean downloaded,
                                      List<Catalog.Version> versions, List<Catalog.Issue> issues) {
        File[] files = directory.listFiles();
        if (files == null) return;
        for (File file : files) {
            // AtomicFile may leave a .bak or .new file after an interrupted write.
            String filename = file.getName();
            if (filename.endsWith(".bak")) filename = filename.substring(0, filename.length() - 4);
            if (!filename.endsWith(".json") || (file.getName().endsWith(".bak")
                    && new File(directory, filename).exists())) continue;
            try (InputStream input = new AtomicFile(new File(directory, filename)).openRead()) {
                Object root = Catalog.parse(decode(readBytes(input)));
                if (downloaded) {
                    root = root instanceof JSONObject ? ((JSONObject) root).optJSONArray("catalogs") : null;
                    if (root == null) throw new JSONException("Expected catalog package");
                }
                versions.addAll(Catalog.readVersions(root, filename, downloaded, issues));
            } catch (IOException | JSONException error) {
                issues.add(new Catalog.Issue(R.string.invalid_catalog_file, filename));
            }
        }
    }

    void importDocument(Context context, Uri uri) throws IOException, JSONException {
        byte[] bytes;
        try (InputStream input = context.getContentResolver().openInputStream(uri)) {
            if (input == null) throw new IOException("Document is unavailable");
            bytes = readBytes(input);
        }
        if (Catalog.readVersions(Catalog.parse(decode(bytes)), "JSON", false, new ArrayList<>()).isEmpty()) {
            throw new JSONException("No readable universe");
        }
        write(imports, digest(bytes), bytes);
    }

    List<Entry> index() throws IOException, JSONException {
        return parseIndex(fetch("catalog.json"));
    }

    static List<Entry> parseIndex(byte[] contents) throws IOException, JSONException {
        Object root = Catalog.parse(decode(contents));
        if (!(root instanceof JSONObject) || ((JSONObject) root).optInt("schemaVersion") != 1) {
            throw new JSONException("Unsupported catalog index");
        }
        JSONArray universes = ((JSONObject) root).getJSONArray("universes");
        List<Entry> entries = new ArrayList<>();
        for (int i = 0; i < universes.length(); i++) {
            JSONObject item = universes.getJSONObject(i);
            List<Asset> assets = new ArrayList<>();
            JSONArray files = item.getJSONArray("files");
            for (int j = 0; j < files.length(); j++) {
                JSONObject file = files.getJSONObject(j);
                String language = Catalog.text(file, "language");
                String hash = Catalog.text(file, "sha256");
                if (!language.matches("[A-Z]{2,8}(-[A-Z0-9]{1,8})*") || !hash.matches("[a-f0-9]{64}")
                        || assets.stream().anyMatch(asset -> asset.language().equals(language))) {
                    throw new JSONException("Invalid catalog asset");
                }
                assets.add(new Asset(language, hash));
            }
            String id = Catalog.text(item, "universeId");
            if (id.isEmpty() || assets.stream().noneMatch(asset -> asset.language().equals(Catalog.BASE_LANGUAGE))
                    || entries.stream().anyMatch(entry -> entry.id().equals(id))) {
                throw new JSONException("Invalid catalog entry");
            }
            int count = Math.max(0, item.optInt("characterCount"));
            Integer birthdayCount = null;
            if (item.opt("birthdayCount") instanceof Number value) {
                double parsed = value.doubleValue();
                if (parsed >= 0 && parsed <= count && parsed == Math.floor(parsed)) birthdayCount = (int) parsed;
            }
            entries.add(new Entry(id, item.getJSONObject("names"), count, birthdayCount, assets));
        }
        return entries;
    }

    void download(Entry entry) throws IOException, JSONException {
        JSONArray documents = new JSONArray();
        for (Asset asset : entry.assets()) {
            byte[] bytes = fetch("files/" + asset.hash() + ".json");
            if (!digest(bytes).equals(asset.hash())) throw new IOException("Catalog checksum mismatch");
            Object document = Catalog.parse(decode(bytes));
            List<Catalog.Issue> issues = new ArrayList<>();
            List<Catalog.Version> versions = Catalog.readVersions(document, entry.id(), true, issues);
            if (!(document instanceof JSONObject) || !issues.isEmpty() || versions.size() != 1
                    || !versions.get(0).id().equals(entry.id()) || !versions.get(0).language().equals(asset.language())) {
                throw new JSONException("Universe or language differs from the catalog index");
            }
            documents.put(document);
        }
        byte[] packageBytes = new JSONObject().put("catalogs", documents).toString().getBytes(StandardCharsets.UTF_8);
        if (packageBytes.length > MAX_BYTES) throw new IOException("Catalog package is too large");
        write(downloads, downloadKey(entry.id()), packageBytes);
    }

    DownloadBatch downloadAll(List<Entry> entries, String language) {
        Catalog previous = load(language);
        Set<String> newUniverses = new HashSet<>();
        int downloaded = 0;
        for (Entry entry : entries) {
            boolean firstDownload = !previous.universes.containsKey(entry.id()) && !hasDownload(entry.id());
            try {
                download(entry);
                downloaded++;
                if (firstDownload) newUniverses.add(entry.id());
            } catch (IOException | JSONException | SecurityException error) {
                android.util.Log.w("BirthdayReminder", "Catalog download failed for " + entry.id(), error);
            }
        }
        return new DownloadBatch(load(language), newUniverses, downloaded);
    }

    RemovalBatch removeAll(List<String> universes, String language) {
        int removed = 0;
        for (String id : universes) {
            try {
                removeDownload(id);
                removed++;
            } catch (IOException | SecurityException error) {
                android.util.Log.w("BirthdayReminder", "Catalog removal failed for " + id, error);
            }
        }
        return new RemovalBatch(load(language), removed);
    }

    boolean hasDownload(String universe) {
        synchronized (STORAGE_LOCK) {
            File base = downloadFile(universe);
            return base.isFile() || new File(base + ".bak").isFile();
        }
    }

    private void removeDownload(String universe) throws IOException {
        synchronized (STORAGE_LOCK) {
            File base = downloadFile(universe);
            Path backup = new File(base + ".bak").toPath();
            Files.deleteIfExists(new File(base + ".new").toPath());
            if (Files.exists(backup)) {
                // Keep the last committed copy recoverable if deletion fails.
                Files.move(backup, base.toPath(), StandardCopyOption.ATOMIC_MOVE, StandardCopyOption.REPLACE_EXISTING);
            }
            Files.deleteIfExists(base.toPath());
        }
    }

    private File downloadFile(String universe) {
        return new File(downloads, downloadKey(universe) + ".json");
    }

    private static String downloadKey(String universe) {
        return digest(universe.getBytes(StandardCharsets.UTF_8));
    }

    private static void write(File directory, String key, byte[] bytes) throws IOException {
        synchronized (STORAGE_LOCK) {
            if (!directory.isDirectory() && !directory.mkdirs()) throw new IOException("Cannot create catalog directory");
            AtomicFile file = new AtomicFile(new File(directory, key + ".json"));
            FileOutputStream stream = file.startWrite();
            try {
                stream.write(bytes);
                file.finishWrite(stream);
            } catch (IOException error) {
                file.failWrite(stream);
                throw error;
            }
        }
    }

    private static byte[] fetch(String path) throws IOException {
        HttpURLConnection connection = (HttpURLConnection) new URL(PAGES + path).openConnection();
        connection.setConnectTimeout(12000);
        connection.setReadTimeout(16000);
        connection.setInstanceFollowRedirects(false);
        connection.setRequestProperty("Accept", "application/json");
        try {
            if (connection.getResponseCode() != HttpURLConnection.HTTP_OK) {
                throw new IOException("HTTP " + connection.getResponseCode());
            }
            try (InputStream input = connection.getInputStream()) {
                return readBytes(input);
            }
        } finally {
            connection.disconnect();
        }
    }

    private static byte[] readBytes(InputStream input) throws IOException {
        ByteArrayOutputStream output = new ByteArrayOutputStream();
        byte[] buffer = new byte[8192];
        for (int length; (length = input.read(buffer)) != -1;) {
            if (length > MAX_BYTES - output.size()) throw new IOException("Catalog file is too large");
            output.write(buffer, 0, length);
        }
        return output.toByteArray();
    }

    private static String decode(byte[] bytes) throws IOException {
        return StandardCharsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes)).toString();
    }

    static String digest(byte[] bytes) {
        try {
            byte[] hash = MessageDigest.getInstance("SHA-256").digest(bytes);
            StringBuilder result = new StringBuilder(hash.length * 2);
            for (byte value : hash) result.append(String.format(Locale.ROOT, "%02x", value & 0xff));
            return result.toString();
        } catch (NoSuchAlgorithmException error) {
            throw new AssertionError(error);
        }
    }
}
