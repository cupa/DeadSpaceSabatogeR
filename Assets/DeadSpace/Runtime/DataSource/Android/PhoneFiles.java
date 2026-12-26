package com.deadspacemobile.files;

import android.app.Activity;
import android.app.Fragment;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.provider.MediaStore;
import android.provider.OpenableColumns;

import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;

/**
 * The phone's own file chooser, and its photo gallery. Apps get no path to a chosen file, only a stream, so the game
 * file is copied into the game's own folder (in the background) and used from there. The game polls the state.
 */
@SuppressWarnings("deprecation")
public final class PhoneFiles extends Fragment {
    public static final int IDLE = 0, CHOOSING = 1, COPYING = 2, DONE = 3, CANCELLED = 4, FAILED = 5;

    private static final int REQUEST = 0x4453;
    private static final String TAG = "dead_space_files";

    private static volatile int state = IDLE;
    private static volatile long copied, total;
    private static volatile String path = "", error = "";
    private static String folder;

    private boolean asked;

    public static int state() { return state; }
    public static String path() { return path; }
    public static String error() { return error; }

    /** How much is copied, 0 to 1, or -1 when the size isn't known. */
    public static float progress() { return total > 0 ? (float) ((double) copied / total) : -1f; }

    /** Opens the chooser; the file ends up in copyTo. */
    public static void choose(final Activity activity, final String copyTo) {
        if (state == CHOOSING || state == COPYING) return;
        state = CHOOSING;
        path = "";
        error = "";
        copied = 0;
        total = 0;
        folder = copyTo;
        activity.runOnUiThread(new Runnable() {
            @Override public void run() {
                try {
                    activity.getFragmentManager().beginTransaction().add(new PhoneFiles(), TAG).commitAllowingStateLoss();
                } catch (Exception e) {
                    fail(e);
                }
            }
        });
    }

    @Override public void onCreate(Bundle saved) {
        super.onCreate(saved);
        setRetainInstance(true);
        // Made again by Android after the game was closed behind the chooser: nothing is waiting for it.
        if (saved != null || state != CHOOSING) {
            leave();
            return;
        }
        if (asked) return;
        asked = true;
        try {
            Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
            intent.addCategory(Intent.CATEGORY_OPENABLE);
            intent.setType("*/*"); // an .ipa has no type of its own
            startActivityForResult(intent, REQUEST);
        } catch (Exception e) {
            fail(e);
            leave();
        }
    }

    @Override public void onActivityResult(int request, int result, Intent data) {
        if (request != REQUEST) return;
        final Uri uri = result == Activity.RESULT_OK && data != null ? data.getData() : null;
        if (uri == null) {
            state = CANCELLED;
        } else {
            final ContentResolver resolver = getActivity().getApplicationContext().getContentResolver();
            final File into = new File(folder);
            state = COPYING;
            new Thread(new Runnable() {
                @Override public void run() { copy(resolver, uri, into); }
            }, "game file copy").start();
        }
        leave();
    }

    private void leave() {
        try {
            getFragmentManager().beginTransaction().remove(this).commitAllowingStateLoss();
        } catch (Exception ignored) {
            // the activity is going away
        }
    }

    private static void copy(ContentResolver resolver, Uri uri, File into) {
        File part = new File(into, "copying.part");
        try {
            String name = null;
            Cursor cursor = resolver.query(uri, null, null, null, null);
            if (cursor != null) {
                try {
                    if (cursor.moveToFirst()) {
                        int nameAt = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME);
                        int sizeAt = cursor.getColumnIndex(OpenableColumns.SIZE);
                        if (nameAt >= 0) name = cursor.getString(nameAt);
                        if (sizeAt >= 0 && !cursor.isNull(sizeAt)) total = cursor.getLong(sizeAt);
                    }
                } finally {
                    cursor.close();
                }
            }
            if (name == null || name.trim().isEmpty()) name = "game file";
            name = name.replaceAll("[\\\\/:*?\"<>|\\p{Cntrl}]", "_");
            if (name.startsWith(".") || name.equals(part.getName())) name = "_" + name;
            if (!into.isDirectory() && !into.mkdirs()) throw new Exception("Can't make the game's folder.");
            if (total > 0 && into.getUsableSpace() < total + (16L << 20))
                throw new Exception("Not enough free space: the game file needs " + ((total >> 20) + 16) + " MB.");
            InputStream in = resolver.openInputStream(uri);
            if (in == null) throw new Exception("The file can't be opened.");
            try {
                OutputStream out = new FileOutputStream(part);
                try {
                    byte[] buffer = new byte[1 << 20];
                    int n;
                    while ((n = in.read(buffer)) > 0) {
                        out.write(buffer, 0, n);
                        copied += n;
                    }
                } finally {
                    out.close();
                }
            } finally {
                in.close();
            }
            File kept = new File(into, name);
            if (!part.renameTo(kept)) throw new Exception("The copy can't be saved.");
            path = kept.getAbsolutePath();
            state = DONE;
        } catch (Exception e) {
            part.delete();
            fail(e);
        }
    }

    private static void fail(Exception e) {
        error = e.getMessage() != null ? e.getMessage() : e.toString();
        state = FAILED;
    }

    /** Puts a picture in the phone's gallery (Pictures/Dead Space); false before Android 10, which needs a permission. */
    public static boolean savePicture(Activity activity, String name, byte[] png) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return false;
        ContentResolver resolver = activity.getContentResolver();
        ContentValues values = new ContentValues();
        values.put(MediaStore.MediaColumns.DISPLAY_NAME, name);
        values.put(MediaStore.MediaColumns.MIME_TYPE, "image/png");
        values.put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_PICTURES + "/Dead Space");
        Uri uri = resolver.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, values);
        if (uri == null) return false;
        try {
            OutputStream out = resolver.openOutputStream(uri);
            if (out == null) throw new Exception("no stream");
            try {
                out.write(png);
            } finally {
                out.close();
            }
            return true;
        } catch (Exception e) {
            resolver.delete(uri, null, null);
            return false;
        }
    }
}
