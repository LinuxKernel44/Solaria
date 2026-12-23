package io.github.linuxkernel44.solaria.update;

import android.app.Activity;
import android.app.PendingIntent;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.pm.PackageInfo;
import android.content.pm.PackageInstaller;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import java.io.File;
import java.io.FileInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.UUID;

/**
 * Installs a downloaded update of the game through Android's package installer.
 * The game polls status(): "" (working), "confirm" (Android is asking the player),
 * "done", "canceled" or "error:reason".
 */
public final class UpdateInstaller {
    private static volatile String status = "";
    private static BroadcastReceiver receiver;

    private UpdateInstaller() {}

    public static String status() {
        return status;
    }

    public static boolean allowed(Activity activity) {
        return activity.getPackageManager().canRequestPackageInstalls();
    }

    public static void openPermission(Activity activity) {
        activity.startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                Uri.parse("package:" + activity.getPackageName())));
    }

    public static void install(Activity activity, final String path) {
        final Context context = activity.getApplicationContext();
        status = "";
        new Thread(new Runnable() {
            @Override
            public void run() {
                try {
                    commit(context, new File(path));
                } catch (Exception e) {
                    status = "error:" + e.getMessage();
                }
            }
        }).start();
    }

    private static void commit(Context context, File apk) throws Exception {
        PackageManager packages = context.getPackageManager();
        PackageInfo next = packages.getPackageArchiveInfo(apk.getPath(), 0);
        if (next == null) throw new IOException("The downloaded file is not a valid app.");
        if (!next.packageName.equals(context.getPackageName())) throw new IOException("The downloaded file is another app.");
        if (next.getLongVersionCode() < packages.getPackageInfo(context.getPackageName(), 0).getLongVersionCode())
            throw new IOException("The downloaded version is older than the installed one.");

        PackageInstaller installer = packages.getPackageInstaller();
        // an attempt left unanswered stays pending for ever, with its copy of the file: start over
        forget(context);
        for (PackageInstaller.SessionInfo old : installer.getMySessions()) {
            try {
                installer.abandonSession(old.getSessionId());
            } catch (SecurityException e) {
                // no longer ours to drop: Android will
            }
        }
        PackageInstaller.SessionParams params = new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
        params.setAppPackageName(context.getPackageName());
        params.setSize(apk.length());
        int id = installer.createSession(params);
        try (PackageInstaller.Session session = installer.openSession(id)) {
            try (InputStream in = new FileInputStream(apk); OutputStream out = session.openWrite("base.apk", 0, apk.length())) {
                byte[] buffer = new byte[1 << 16];
                for (int n = in.read(buffer); n > 0; n = in.read(buffer)) out.write(buffer, 0, n);
                session.fsync(out);
            }
            // a name nobody can guess: before Android 13, any app can send to a registered receiver
            String action = context.getPackageName() + ".INSTALL." + UUID.randomUUID();
            listen(context, action);
            int flags = PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= 31 ? PendingIntent.FLAG_MUTABLE : 0);
            session.commit(PendingIntent.getBroadcast(context, id, new Intent(action).setPackage(context.getPackageName()), flags).getIntentSender());
        } catch (Exception e) {
            installer.abandonSession(id);
            throw e;
        }
    }

    private static synchronized void forget(Context context) {
        if (receiver != null) context.unregisterReceiver(receiver);
        receiver = null;
    }

    private static synchronized void listen(Context context, String action) {
        forget(context);
        receiver = new BroadcastReceiver() {
            @Override
            public void onReceive(Context c, Intent intent) {
                int code = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, PackageInstaller.STATUS_FAILURE);
                switch (code) {
                    case PackageInstaller.STATUS_PENDING_USER_ACTION:
                        Intent confirm = intent.getParcelableExtra(Intent.EXTRA_INTENT);
                        status = "confirm";
                        if (confirm != null) c.startActivity(confirm.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
                        break;
                    case PackageInstaller.STATUS_SUCCESS:
                        status = "done";
                        break;
                    case PackageInstaller.STATUS_FAILURE_ABORTED:
                        status = "canceled";
                        break;
                    case PackageInstaller.STATUS_FAILURE_STORAGE:
                        status = "error:Not enough free storage to install the update.";
                        break;
                    case PackageInstaller.STATUS_FAILURE_CONFLICT:
                    case PackageInstaller.STATUS_FAILURE_INCOMPATIBLE:
                        status = "error:Android refused the update: it does not match the installed game.";
                        break;
                    default:
                        String message = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE);
                        status = "error:" + (message != null ? message : "The installation failed.");
                }
            }
        };
        IntentFilter filter = new IntentFilter(action);
        if (Build.VERSION.SDK_INT >= 33) context.registerReceiver(receiver, filter, Context.RECEIVER_NOT_EXPORTED);
        else context.registerReceiver(receiver, filter);
    }
}
