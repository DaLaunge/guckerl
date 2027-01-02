// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 DaLaunge
package de.stefan.guckerl;

import android.Manifest;
import android.app.Activity;
import android.content.Context;
import android.content.pm.PackageManager;
import android.graphics.ImageFormat;
import android.graphics.SurfaceTexture;
import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.MediaRecorder;
import android.hardware.camera2.CameraAccessException;
import android.hardware.camera2.CameraCaptureSession;
import android.hardware.camera2.CameraCharacteristics;
import android.hardware.camera2.CameraDevice;
import android.hardware.camera2.CameraManager;
import android.hardware.camera2.CaptureRequest;
import android.hardware.camera2.params.StreamConfigurationMap;
import android.media.Image;
import android.media.ImageReader;
import android.os.Bundle;
import android.os.Handler;
import android.os.HandlerThread;
import android.util.Size;
import android.view.Gravity;
import android.view.Surface;
import android.view.TextureView;
import android.view.View;
import android.view.WindowManager;
import android.widget.AdapterView;
import android.widget.ArrayAdapter;
import android.graphics.Matrix;
import android.os.Build;
import android.graphics.Rect;
import android.view.ScaleGestureDetector;
import android.widget.Button;
import android.widget.SeekBar;
import android.widget.ScrollView;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.Spinner;
import android.widget.TextView;

import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.NetworkInterface;
import java.nio.ByteBuffer;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

public class MainActivity extends Activity implements TextureView.SurfaceTextureListener {
    private static final int PORT = 8080;
    private static final int REQ_CAMERA = 1;

    private FrameLayout previewBox;
    private TextureView textureView;
    private TextView info;
    private Button toggleButton, switchButton;
    private Spinner sizeSpinner;

    private CameraManager cameraManager;
    private CameraDevice camera;
    private CameraCaptureSession session;
    private int cameraGen;          // raised by closeCamera(): callbacks of an earlier opening are ignored
    private boolean cameraOpening;
    private long cameraRetryMs;     // wait before the next attempt, grows while the camera stays unavailable
    private final Runnable cameraRetry = () -> {
        if (textureView.isAvailable()) openCamera();
    };
    private ImageReader reader;
    private HandlerThread thread;
    private Handler handler;

    private MjpegServer server;
    private static class Cam {
        String id;
        String physical;
        String label;
        String shortLabel;
        boolean front;
        boolean ultra;
        int eq;
    }

    private final List<Cam> cams = new ArrayList<>();
    private int camIndex = 0;
    private float pendingZoom = 0f;
    private long lastSwitch;
    private LinearLayout sizeBox;
    private TextView urlView, connectTop, connectBottom, micLabel;
    private MicView micView;
    private PlayView playView;
    private LinearLayout buttonsRow;
    private ScrollView sideScroll;
    private Button helpButton, collapseButton;
    private boolean menuOpen = true;
    private boolean screenOn = true;
    private android.content.SharedPreferences prefs;
    private volatile String camName;
    private TextView fpsView;
    private CrosshairView crossView;
    private LevelView levelView;
    private volatile boolean levelOn;
    // tilt from the gravity sensor: for the picture in the stream (sensor orientation) and for the phone's own screen
    private volatile float tiltRoll = Float.NaN, tiltPitch = Float.NaN, screenRoll = Float.NaN;
    // lying flat: the screen shows a circular level instead of the line (bubbleX to the right, bubbleY up, in degrees)
    private static final float FLAT_ENTER = 15f, FLAT_LEAVE = 20f;   // apart, so that it does not flicker between the two
    private boolean flat;
    private float flatTilt, bubbleX, bubbleY;                        // on the phone's screen
    private volatile float tiltX = Float.NaN, tiltY = Float.NaN;     // in the stream's picture, for the PC helper
    private volatile int sensorOrientation = 90;
    private android.hardware.SensorManager sensors;
    private android.hardware.SensorEventListener tiltListener;
    private boolean showFps = true;
    private final android.os.Handler ui = new android.os.Handler(android.os.Looper.getMainLooper());
    private final java.util.concurrent.atomic.AtomicInteger camFrames = new java.util.concurrent.atomic.AtomicInteger();
    private final java.util.concurrent.atomic.AtomicInteger sentFrames = new java.util.concurrent.atomic.AtomicInteger();
    private volatile int lastJpegSize;
    private int prevCam, prevSent;
    private String fpsStats = "Kamera    -- fps";
    private volatile String battery = "";       // percent, with "+" while charging

    private void readBattery() {
        android.content.Intent b = registerReceiver(null,
                new android.content.IntentFilter(android.content.Intent.ACTION_BATTERY_CHANGED));
        if (b == null) return;
        int level = b.getIntExtra(android.os.BatteryManager.EXTRA_LEVEL, -1);
        int scale = b.getIntExtra(android.os.BatteryManager.EXTRA_SCALE, 100);
        if (level < 0 || scale <= 0) return;
        boolean plugged = b.getIntExtra(android.os.BatteryManager.EXTRA_PLUGGED, 0) != 0;
        battery = (level * 100 / scale) + (plugged ? "+" : "");
    }

    /** The charge drawn as a battery inside the text: green, orange below half, red from 20 percent. */
    private class BatteryBar extends android.text.style.ReplacementSpan {
        private final int percent;
        private final boolean charging;

        BatteryBar(int percent, boolean charging) {
            this.percent = Math.max(0, Math.min(100, percent));
            this.charging = charging;
        }

        @Override
        public int getSize(android.graphics.Paint paint, CharSequence text, int start, int end, android.graphics.Paint.FontMetricsInt fm) {
            if (fm != null) paint.getFontMetricsInt(fm);
            return dp(78);
        }

        @Override
        public void draw(android.graphics.Canvas c, CharSequence text, int start, int end, float x, int top, int y, int bottom,
                         android.graphics.Paint paint) {
            android.graphics.Paint p = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
            float h = dp(12), t = y - h + dp(1), w = dp(72);
            p.setStyle(android.graphics.Paint.Style.STROKE);
            p.setStrokeWidth(dp(1));
            p.setColor(0xFFFFFFFF);
            c.drawRoundRect(new android.graphics.RectF(x, t, x + w, t + h), dp(3), dp(3), p);
            p.setStyle(android.graphics.Paint.Style.FILL);
            c.drawRect(x + w + dp(1), t + h * .28f, x + w + dp(4), t + h * .72f, p);      // the nose of the battery
            p.setColor(charging || percent > 50 ? 0xFF66BB6A : (percent > 20 ? 0xFFFFA726 : 0xFFEF5350));
            float in = dp(2);
            c.drawRect(x + in, t + in, x + in + (w - 2 * in) * percent / 100f, t + h - in, p);
        }
    }

    /** The box in the corner: the battery is always there, the numbers only with the switch "FPS". */
    private void showStatus() {
        if (fpsView == null) return;
        String b = battery;
        boolean charging = b.endsWith("+");
        int percent = intOf(charging ? b.substring(0, b.length() - 1) : b, -1);
        android.text.SpannableStringBuilder t = new android.text.SpannableStringBuilder("Akku      ");
        if (percent < 0) {
            t.append("--");
        } else {
            int start = t.length();
            t.append(" ");                    // the place of the bar
            t.setSpan(new BatteryBar(percent, charging), start, t.length(), android.text.Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
            t.append(" " + percent + " %" + (charging ? " ⚡" : ""));
        }
        if (showFps) t.append("\n").append(fpsStats);
        fpsView.setText(t);
    }
    private long prevTime;
    private final Runnable fpsTick = new Runnable() {
        @Override
        public void run() {
            long now = android.os.SystemClock.elapsedRealtime();
            int c = camFrames.get(), sent = sentFrames.get();
            float dt = (now - prevTime) / 1000f;
            MjpegServer sv = server;
            if (sv != null) quality.update(sv.takeMinRatio());
            boolean watched = sv != null && sv.clientCount() > 0;
            int delay = dimEnabled ? DIM_AFTER_SECONDS : 0;
            if (!dimmed && delay > 0 && watched && now - lastTouch > delay * 1000L) setDimmed(true);
            else if (dimmed && (!watched || delay == 0)) setDimmed(false);
            if (streaming && urlView != null) {
                String addr = addressText();
                if (!addr.contentEquals(urlView.getText())) urlView.setText(addr);
            }
            readBattery();
            if (sv != null) sv.setBattery(battery);
            if (showFps && prevTime > 0 && dt > 0) {
                fpsStats = String.format(java.util.Locale.US,
                        "Kamera    %.0f fps%nGesendet  %.0f fps%nBild      %d KB%nQualit\u00E4t  %d%s%nZuschauer %d",
                        (c - prevCam) / dt, (sent - prevSent) / dt, lastJpegSize / 1024,
                        quality.quality(), quality.isAuto() ? " (Auto)" : "",
                        sv != null ? sv.clientCount() : 0);
            }
            showStatus();
            prevCam = c;
            prevSent = sent;
            prevTime = now;
            ui.postDelayed(this, 1000);
        }
    };
    private Thread announceThread;
    private volatile boolean announcing;
    private TextView nameView;
    private Button nameButton;
    private android.net.nsd.NsdManager nsd;
    private android.net.nsd.NsdManager.RegistrationListener nsdListener;
    private Button keepButton;
    private TextView flashView;
    private LinearLayout menuPanel;
    private Button sizeButton, camButton;
    private List<String> sizeLabels = new ArrayList<>();
    private TextView playLabel;
    private long lastIdleFrame;
    private android.util.Range<Integer> fpsRange;
    private static final int ENCODERS = 3;
    private volatile int camFpsCap = 60;      // the chosen rate, one of FpsPicker.RATES
    private long frameDue;                     // camera time from which the next picture is wanted (rates below 30)
    private Button camFpsButton;
    private FrameLayout.LayoutParams previewLp, menuLp, columnLp;
    private LinearLayout buttonColumn;
    private FrameLayout rotLayer;   // buttons, menu and messages, above the picture
    private FrameLayout rootView;
    private int menuSlideX, menuSlideY;
    private final java.util.concurrent.atomic.AtomicInteger inflight = new java.util.concurrent.atomic.AtomicInteger();
    private final java.util.concurrent.ExecutorService encoder = java.util.concurrent.Executors.newFixedThreadPool(ENCODERS, r -> {
        Thread t = new Thread(r, "jpeg-encoder");
        t.setDaemon(true);
        return t;
    });
    private final ThreadLocal<Nv21.Scratch> scratch = new ThreadLocal<Nv21.Scratch>() {
        @Override
        protected Nv21.Scratch initialValue() {
            return new Nv21.Scratch();
        }
    };
    private final Object publishLock = new Object();
    private long lastPublishedTs;
    private final QualityController quality = new QualityController();
    private static final int[] QUALITY_MODES = {0, 90, 75, 55};
    private Button qualityButton;
    private Thread audioThread;
    private volatile boolean audioRunning;
    private volatile boolean muted;
    private Spinner camSpinner;
    private boolean streaming = true;
    private List<Size> sizes = new ArrayList<>();
    private int sizeIndex = -1;
    private Size current;

    private CaptureRequest.Builder requestBuilder;
    private SeekBar zoomBar;
    private TextView zoomLabel;
    private ScaleGestureDetector pinch;
    private float zoom = 1f, minZoom = 1f, maxZoom = 1f;
    private Rect sensorRect;

    @Override
    protected void attachBaseContext(Context base) {
        // ignore the user's font size so the layout looks identical on every phone
        android.content.res.Configuration cfg = new android.content.res.Configuration(base.getResources().getConfiguration());
        cfg.fontScale = 1f;
        super.attachBaseContext(base.createConfigurationContext(cfg));
    }

    private void hideSystemBars() {
        if (Build.VERSION.SDK_INT >= 30) {
            getWindow().setDecorFitsSystemWindows(false);
            android.view.WindowInsetsController c = getWindow().getInsetsController();
            if (c != null) {
                c.hide(android.view.WindowInsets.Type.systemBars());
                c.setSystemBarsBehavior(android.view.WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
            }
        } else {
            getWindow().getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_LAYOUT_STABLE
                    | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN
                    | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION | View.SYSTEM_UI_FLAG_FULLSCREEN
                    | View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY);
        }
    }

    @Override
    public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        if (hasFocus) hideSystemBars();
    }

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        cameraManager = (CameraManager) getSystemService(Context.CAMERA_SERVICE);
        prefs = getSharedPreferences("guckerl", MODE_PRIVATE);
        camName = cleanName(prefs.getString("name", ""));
        if (camName.isEmpty()) {
            camName = "Handy-" + (1000 + new java.util.Random().nextInt(9000));
            prefs.edit().putString("name", camName).apply();
        }
        if (Build.VERSION.SDK_INT >= 28) {
            WindowManager.LayoutParams wlp = getWindow().getAttributes();
            wlp.layoutInDisplayCutoutMode = Build.VERSION.SDK_INT >= 30
                    ? WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
                    : WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
            getWindow().setAttributes(wlp);
        }
        quality.setMode(prefs.getInt("quality", 0));
        camFpsCap = FpsPicker.snap(prefs.getInt("camfps", 60));
        // screen mode: 0 = stays on and is dimmed when somebody watches, 1 = stays on and bright, 2 = may switch off
        // standard: on and dimmed
        screenMode = prefs.getInt("screenmode", 0);
        kiosk = Kiosk.isOwner(this);
        // the screen turns like any app's: with Android's rotation setting and its rotation lock (a kiosk phone, whose
        // settings cannot be reached, follows the sensor).
        setRequestedOrientation(freeOrientation());
        if (b == null && getIntent() != null && getIntent().getBooleanExtra(BootReceiver.EXTRA_BOOT, false)) wakeAfterBoot();
        // the setup program hands over the update address: adb shell am start -n de.stefan.guckerl/.MainActivity --es updateurl http://pc:9001
        String giv = getIntent() != null ? getIntent().getStringExtra("updateurl") : null;
        if (giv != null) prefs.edit().putString("updateurl", Updater.normalize(giv)).apply();
        if (kiosk && screenMode == 2) screenMode = 0;   // a kiosk phone never switches its screen off
        screenOn = screenMode != 2;
        dimEnabled = screenMode == 0;
        buildCamList();
        buildUi();
        // start with the menu closed, so that only the picture is shown (the button with the three bars opens it)
        menuOpen = false;
        menuPanel.setVisibility(View.GONE);
        hideSystemBars();
    }

    private void buildUi() {
        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(0xFF111111);
        root.setOnApplyWindowInsetsListener((v, insets) -> {
            int l, t, r, b;
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets i = insets.getInsets(
                        android.view.WindowInsets.Type.displayCutout());
                l = i.left; t = i.top; r = i.right; b = i.bottom;
            } else {
                android.view.DisplayCutout dc = Build.VERSION.SDK_INT >= 28 ? insets.getDisplayCutout() : null;
                l = dc != null ? dc.getSafeInsetLeft() : 0;
                t = dc != null ? dc.getSafeInsetTop() : 0;
                r = dc != null ? dc.getSafeInsetRight() : 0;
                b = dc != null ? dc.getSafeInsetBottom() : 0;
            }
            v.setPadding(Math.max(l, dp(6)), Math.max(t, dp(6)), Math.max(r, dp(6)), Math.max(b, dp(6)));
            return insets;
        });

        // camera preview fills the screen; pinch with two fingers to zoom
        previewBox = new FrameLayout(this);
        textureView = new TextureView(this);
        textureView.setSurfaceTextureListener(this);
        pinch = new ScaleGestureDetector(this, new ScaleGestureDetector.SimpleOnScaleGestureListener() {
            @Override
            public boolean onScale(ScaleGestureDetector d) {
                if (System.currentTimeMillis() - lastSwitch < 1200) return true;
                float target = zoom * d.getScaleFactor();
                Cam cur = cams.get(camIndex);
                if (!cur.ultra && target < minZoom - 0.001f) {
                    int u = findCam(cur.front, true);
                    if (u >= 0 && u != camIndex) {
                        pendingZoom = 1f;
                        switchCam(u);
                        return true;
                    }
                } else if (cur.ultra && target > 2f) {
                    int n = findCam(cur.front, false);
                    if (n >= 0) {
                        pendingZoom = 1f;
                        switchCam(n);
                        return true;
                    }
                }
                setZoom(target);
                return true;
            }
        });
        final android.view.GestureDetector tap = new android.view.GestureDetector(this,
                new android.view.GestureDetector.SimpleOnGestureListener() {
                    @Override
                    public boolean onSingleTapUp(android.view.MotionEvent e) {
                        if (menuOpen) setMenu(false);
                        return true;
                    }
                });
        previewBox.setOnTouchListener((v, e) -> {
            if (kiosk) cornerTaps(e);
            pinch.onTouchEvent(e);
            tap.onTouchEvent(e);
            return true;
        });
        previewBox.addView(textureView, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT, Gravity.CENTER));
        crossView = new CrosshairView(this);
        crossView.setVisibility(prefs.getBoolean("cross", true) ? View.VISIBLE : View.GONE);
        previewBox.addView(crossView, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT, Gravity.CENTER));
        levelOn = prefs.getBoolean("level", true);
        levelView = new LevelView(this);
        levelView.setVisibility(levelOn ? View.VISIBLE : View.GONE);
        previewBox.addView(levelView, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT, Gravity.CENTER));
        previewBox.addOnLayoutChangeListener((v, l, t, r, bt, ol, ot, or, ob) -> fitPreview());
        previewBox.setBackgroundColor(0xFF000000);
        FrameLayout.LayoutParams plp = new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT);
        plp.rightMargin = dp(96);
        previewLp = plp;
        root.addView(previewBox, plp);
        rotLayer = new FrameLayout(this);
        root.addView(rotLayer, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT));

        // zoom is controlled by the gesture only; keep the state views detached
        zoomLabel = new TextView(this);
        zoomBar = new SeekBar(this);

        // sliding menu overlay, minimize button on its left edge
        menuPanel = new LinearLayout(this);
        menuPanel.setOrientation(LinearLayout.HORIZONTAL);
        android.graphics.drawable.GradientDrawable card = new android.graphics.drawable.GradientDrawable();
        card.setCornerRadius(dp(18));
        card.setColor(0xE6121212);
        menuPanel.setBackground(card);
        menuPanel.setClickable(true);


        LinearLayout content = new LinearLayout(this);
        content.setOrientation(LinearLayout.VERTICAL);
        content.setPadding(dp(16), dp(12), dp(16), dp(12));

        info = new TextView(this);
        info.setTextColor(0xFF69F0AE);
        info.setTextSize(20);
        info.setTypeface(null, android.graphics.Typeface.BOLD);
        content.addView(info);

        urlView = text("", 14, 0xFF80D8FF);
        urlView.setTypeface(android.graphics.Typeface.MONOSPACE, android.graphics.Typeface.BOLD);
        urlView.setTextIsSelectable(true);
        urlView.setSingleLine(false);
        content.addView(urlView);

        nameView = text("", 15, 0xFF80D8FF);
        nameView.setTypeface(android.graphics.Typeface.MONOSPACE);
        nameView.setTextIsSelectable(true);
        nameView.setSingleLine(true);
        content.addView(nameView);

        // the switches come first, the buttons that open a selection below them
        LinearLayout.LayoutParams spLp = new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        spLp.topMargin = dp(8);
        LinearLayout switchRow = new LinearLayout(this);
        switchRow.setOrientation(LinearLayout.HORIZONTAL);
        switchRow.setGravity(Gravity.CENTER_VERTICAL);
        showFps = prefs.getBoolean("fps", true);
        LinearLayout.LayoutParams swLp = new LinearLayout.LayoutParams(0, dp(46), 1f);
        swLp.rightMargin = dp(6);
        LinearLayout.LayoutParams swLp2 = new LinearLayout.LayoutParams(0, dp(46), 1f);
        switchRow.addView(switchItem("FPS", showFps, on -> {
            showFps = on;
            prefs.edit().putBoolean("fps", on).apply();
            showStatus();
        }), swLp);
        switchRow.addView(switchItem("Fadenkreuz", prefs.getBoolean("cross", true), on -> {
            prefs.edit().putBoolean("cross", on).apply();
            crossView.setVisibility(on ? View.VISIBLE : View.GONE);
        }), swLp2);
        content.addView(switchRow, spLp);

        LinearLayout switchRow2 = new LinearLayout(this);
        switchRow2.setOrientation(LinearLayout.HORIZONTAL);
        switchRow2.setGravity(Gravity.CENTER_VERTICAL);
        LinearLayout.LayoutParams swLp3 = new LinearLayout.LayoutParams(0, dp(46), 1f);
        switchRow2.addView(switchItem("Wasserwaage", levelOn, on -> setLevel(on)), swLp3);
        content.addView(switchRow2, spLp);

        LinearLayout switchRow3 = new LinearLayout(this);
        switchRow3.setOrientation(LinearLayout.HORIZONTAL);
        switchRow3.setGravity(Gravity.CENTER_VERTICAL);
        LinearLayout.LayoutParams swLp4 = new LinearLayout.LayoutParams(0, dp(46), 1f);
        if (!kiosk) swLp4.rightMargin = dp(6);
        remoteAllowed = prefs.getBoolean("remote", true);
        switchRow3.addView(switchItem("Fernsteuern", remoteAllowed, on -> {
            remoteAllowed = on;
            prefs.edit().putBoolean("remote", on).apply();
            flash(on ? "Der PC darf Kamera, Aufl\u00F6sung und mehr \u00E4ndern" : "Fernsteuerung aus", on ? 0xFF2E7D32 : 0xFF455A64);
        }), swLp4);
        if (!kiosk) {   // a kiosk phone starts Guckerl by itself anyway
            LinearLayout bootRow = (LinearLayout) switchItem("Autostart",
                    prefs.getBoolean(BootReceiver.PREF_BOOT, false) && BootReceiver.allowed(this), this::bootSwitchChanged);
            bootSwitch = (android.widget.Switch) bootRow.getChildAt(1);
            switchRow3.addView(bootRow, new LinearLayout.LayoutParams(0, dp(46), 1f));
        }
        content.addView(switchRow3, spLp);

        nameButton = dropButton();
        nameButton.setText("Name: " + camName + "  ✎");
        nameButton.setOnClickListener(v -> askName());
        content.addView(nameButton, spLp);

        keepButton = dropButton();
        keepButton.setOnClickListener(v -> setScreenMode((screenMode + 1) % 3, null));
        content.addView(keepButton, spLp);

        camButton = dropButton();
        camButton.setOnClickListener(v -> {
            List<String> labels = new ArrayList<>();
            for (Cam c : cams) labels.add(c.label);
            pick("Kamera", labels, camIndex, i -> {
                if (i != camIndex) {
                    camIndex = i;
                    sizeIndex = -1;
                    saveCamChoice();
                    updateCamButton();
                    restartCamera();
                }
            });
        });
        updateCamButton();
        content.addView(camButton, spLp);

        sizeButton = dropButton();
        sizeButton.setOnClickListener(v -> pick("Auflösung", sizeLabels, sizeIndex, i -> {
            if (i != sizeIndex) {
                sizeIndex = i;
                saveSizeChoice();
                restartCamera();
            }
        }));
        content.addView(sizeButton, spLp);

        qualityButton = dropButton();
        qualityButton.setOnClickListener(v -> pick("Bildqualit\u00E4t",
                java.util.Arrays.asList("Auto (empfohlen)", "Hoch (90)", "Mittel (75)", "Niedrig (55)"),
                quality.mode() == QUALITY_MODES[qualityIndex()] ? qualityIndex() : -1, i -> setQualityMode(QUALITY_MODES[i])));
        updateQualityButton();
        content.addView(qualityButton, spLp);

        camFpsButton = dropButton();
        camFpsButton.setOnClickListener(v -> {
            java.util.List<String> names = new java.util.ArrayList<>();
            int chosen = 0;
            for (int i = 0; i < FpsPicker.RATES.length; i++) {
                int r = FpsPicker.RATES[i];
                names.add(r == 60 ? "Bis 60 FPS (fl\u00FCssiger, braucht Licht)"
                        : r == 30 ? "30 FPS (ruhig, auch bei wenig Licht)" : r + " FPS (weniger Daten)");
                if (r == camFpsCap) chosen = i;
            }
            pick("Kamera-Bildrate", names, chosen, i -> setCamFps(FpsPicker.RATES[i]));
        });
        updateCamFpsButton();
        content.addView(camFpsButton, spLp);

        if (kiosk) {
            updateButton = dropButton();
            updateButton.setOnClickListener(v -> askUpdateUrl());
            updateButtonText();
            content.addView(updateButton, spLp);
        }

        LinearLayout helpRow = new LinearLayout(this);
        helpRow.setOrientation(LinearLayout.HORIZONTAL);
        helpRow.setBaselineAligned(false);
        Button helpMenu = rowButton("Hilfe");
        helpMenu.setOnClickListener(v -> showHelp());
        Button sendPc = rowButton("PC-Programm\nsenden");
        sendPc.setOnClickListener(v -> sendHelper());
        Button quitButton = rowButton("Beenden");
        quitButton.setBackgroundColor(0xFF8C2B2B);
        quitButton.setOnClickListener(v -> quitApp());
        LinearLayout.LayoutParams gapLp = new LinearLayout.LayoutParams(0, dp(60), 1f);
        gapLp.rightMargin = dp(6);
        helpRow.addView(helpMenu, gapLp);
        LinearLayout.LayoutParams gapLp2 = new LinearLayout.LayoutParams(0, dp(60), 1f);
        gapLp2.rightMargin = dp(6);
        helpRow.addView(sendPc, gapLp2);
        helpRow.addView(quitButton, new LinearLayout.LayoutParams(0, dp(60), 1f));
        content.addView(helpRow, spLp);


        ScrollView contentScroll = new ScrollView(this);
        contentScroll.addView(content);
        menuPanel.addView(contentScroll, new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT));

        FrameLayout.LayoutParams mlp = new FrameLayout.LayoutParams(
                Math.min(dp(340), Math.round(getResources().getDisplayMetrics().widthPixels * 0.5f)),
                FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.END | Gravity.CENTER_VERTICAL);
        mlp.rightMargin = dp(100);
        menuLp = mlp;
        rotLayer.addView(menuPanel, mlp);

        // the four always-visible buttons on the right
        LinearLayout column = new LinearLayout(this);
        column.setOrientation(LinearLayout.VERTICAL);
        column.setGravity(Gravity.CENTER_HORIZONTAL);
        column.setBackgroundColor(0x88000000);
        column.setPadding(dp(8), dp(8), dp(8), dp(8));

        playView = new PlayView(this);
        playView.setOnClickListener(v -> {
            streaming = !streaming;
            applyStreamState();
            updateInfo();
            pulse(playView);
            flash(streaming ? "\u25B6  Stream gestartet" : "\u25A0  Stream gestoppt",
                    streaming ? 0xFF2E7D32 : 0xFFC62828);
        });
        micView = new MicView(this);
        muted = prefs.getBoolean("muted", false);
        micView.muted = muted;
        micView.setOnClickListener(v -> {
            muted = !muted;
            prefs.edit().putBoolean("muted", muted).apply();
            micView.muted = muted;
            micView.invalidate();
            pulse(micView);
            flash(muted ? "Mikrofon aus" : "Mikrofon an", muted ? 0xFFC62828 : 0xFF2E7D32);
        });
        helpButton = roundButton("?");
        helpButton.setOnClickListener(v -> showHelp());
        collapseButton = roundButton("\u2261");
        collapseButton.setOnClickListener(v -> setMenu(!menuOpen));

        for (View v : new View[]{playView, micView, collapseButton}) {
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(dp(60), dp(60));
            lp.topMargin = dp(5);
            lp.bottomMargin = dp(5);
            column.addView(v, lp);
        }
        FrameLayout.LayoutParams clp = new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.WRAP_CONTENT, FrameLayout.LayoutParams.WRAP_CONTENT,
                Gravity.END | Gravity.CENTER_VERTICAL);
        clp.rightMargin = dp(12);
        columnLp = clp;
        buttonColumn = column;
        rotLayer.addView(column, clp);

        flashView = new TextView(this);
        flashView.setTextSize(26);
        flashView.setTextColor(0xFFFFFFFF);
        flashView.setTypeface(null, android.graphics.Typeface.BOLD);
        flashView.setGravity(Gravity.CENTER);
        flashView.setPadding(dp(28), dp(16), dp(28), dp(16));
        flashView.setVisibility(View.GONE);
        rotLayer.addView(flashView, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.WRAP_CONTENT, FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.CENTER));

        fpsView = new TextView(this);
        fpsView.setTextColor(0xFFFFFFFF);
        fpsView.setTextSize(13);
        fpsView.setTypeface(android.graphics.Typeface.MONOSPACE);
        fpsView.setBackgroundColor(0xAA000000);
        fpsView.setPadding(dp(10), dp(6), dp(10), dp(6));
        readBattery();
        showStatus();
        FrameLayout.LayoutParams flp = new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.WRAP_CONTENT, FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.START | Gravity.TOP);
        flp.leftMargin = dp(12);
        flp.topMargin = dp(12);
        rotLayer.addView(fpsView, flp);

        dimOverlay = new FrameLayout(this);
        dimOverlay.setBackgroundColor(0xFF000000);
        dimOverlay.setClickable(true);
        dimOverlay.setVisibility(View.GONE);
        TextView dimHint = text("Antippen zum Aufwecken", 14, 0xFF2A2A2A);
        dimHint.setGravity(Gravity.CENTER);
        dimOverlay.addView(dimHint, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.WRAP_CONTENT, FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.CENTER));
        dimOverlay.setOnClickListener(v -> {
            setDimmed(false);
            lastTouch = android.os.SystemClock.elapsedRealtime();
        });
        root.addView(dimOverlay, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT));

        applyScreenOn();
        setContentView(root);
        rootView = root;
        arrangeUi();
        root.addOnLayoutChangeListener((v, l, t, r, bt, ol, ot, or, ob) -> {
            if (r - l != or - ol || bt - t != ob - ot) root.post(this::arrangeUi);
        });
        // turning the phone by half a turn changes no size, but the preview has to be turned with it
        ((android.hardware.display.DisplayManager) getSystemService(Context.DISPLAY_SERVICE)).registerDisplayListener(
                displayListener, ui);
    }

    private final android.hardware.display.DisplayManager.DisplayListener displayListener =
            new android.hardware.display.DisplayManager.DisplayListener() {
                @Override
                public void onDisplayAdded(int id) {
                }

                @Override
                public void onDisplayRemoved(int id) {
                }

                @Override
                public void onDisplayChanged(int id) {
                    fitPreview();
                }
            };

    private int freeOrientation() {
        return kiosk ? android.content.pm.ActivityInfo.SCREEN_ORIENTATION_FULL_SENSOR
                : android.content.pm.ActivityInfo.SCREEN_ORIENTATION_FULL_USER;
    }

    /** Places the buttons and the menu: at the right edge on a wide screen, at the bottom on a tall one. */
    private void arrangeUi() {
        if (buttonColumn == null || previewLp == null || rotLayer == null || rootView == null) return;
        // the free area of the screen (without the display cut-outs the root keeps free)
        int aw = rootView.getWidth() - rootView.getPaddingLeft() - rootView.getPaddingRight();
        int ah = rootView.getHeight() - rootView.getPaddingTop() - rootView.getPaddingBottom();
        if (aw <= 0 || ah <= 0) {
            android.util.DisplayMetrics dm = new android.util.DisplayMetrics();
            getWindowManager().getDefaultDisplay().getRealMetrics(dm);
            aw = dm.widthPixels - 2 * dp(6);
            ah = dm.heightPixels - 2 * dp(6);
        }
        boolean portrait = ah > aw;
        for (int i = 0; i < buttonColumn.getChildCount(); i++) {
            View v = buttonColumn.getChildAt(i);
            LinearLayout.LayoutParams lp = (LinearLayout.LayoutParams) v.getLayoutParams();
            lp.topMargin = lp.bottomMargin = portrait ? 0 : dp(5);
            lp.leftMargin = lp.rightMargin = portrait ? dp(8) : 0;
            v.setLayoutParams(lp);
        }
        buttonColumn.setOrientation(portrait ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);

        columnLp.leftMargin = columnLp.rightMargin = columnLp.topMargin = columnLp.bottomMargin = 0;
        menuLp.leftMargin = menuLp.rightMargin = menuLp.topMargin = menuLp.bottomMargin = 0;
        menuSlideX = menuSlideY = 0;
        if (portrait) {
            columnLp.gravity = Gravity.BOTTOM | Gravity.CENTER_HORIZONTAL;
            columnLp.bottomMargin = dp(12);
            menuLp.width = FrameLayout.LayoutParams.MATCH_PARENT;
            menuLp.height = Math.min(Math.round(ah * 0.6f), ah - dp(112));
            menuLp.gravity = Gravity.BOTTOM;
            menuLp.leftMargin = menuLp.rightMargin = dp(8);
            menuLp.bottomMargin = dp(100);
            menuSlideY = dp(140);
        } else {
            columnLp.gravity = Gravity.END | Gravity.CENTER_VERTICAL;
            columnLp.rightMargin = dp(12);
            menuLp.width = Math.min(dp(340), Math.round(aw * 0.5f));
            menuLp.height = FrameLayout.LayoutParams.WRAP_CONTENT;
            menuLp.gravity = Gravity.END | Gravity.CENTER_VERTICAL;
            menuLp.rightMargin = dp(100);
            menuSlideX = dp(140);
        }
        // the strip for the buttons stays free of the picture
        previewLp.leftMargin = previewLp.topMargin = 0;
        previewLp.rightMargin = portrait ? 0 : dp(96);
        previewLp.bottomMargin = portrait ? dp(96) : 0;
        buttonColumn.setLayoutParams(columnLp);
        previewBox.setLayoutParams(previewLp);
        menuPanel.setLayoutParams(menuLp);
        previewBox.post(this::fitPreview);
    }

    private static String hostOf(String name) {
        String n = name.toLowerCase(java.util.Locale.ROOT)
                .replace("\u00E4", "ae").replace("\u00F6", "oe").replace("\u00FC", "ue").replace("\u00DF", "ss");
        n = n.replaceAll("[^a-z0-9]+", "-").replaceAll("^-+|-+$", "");
        if (n.isEmpty()) n = "guckerl";
        return n.length() > 40 ? n.substring(0, 40) : n;
    }

    private void askName() {
        final android.widget.EditText et = new android.widget.EditText(this);
        et.setText(camName);
        et.setSingleLine(true);
        et.setSelection(et.getText().length());
        android.app.AlertDialog dialog = new android.app.AlertDialog.Builder(this, android.app.AlertDialog.THEME_DEVICE_DEFAULT_DARK)
                .setTitle("Kameraname")
                .setView(et)
                .setPositiveButton("OK", (d, w) -> {
                    String n = cleanName(et.getText().toString());
                    if (n.isEmpty()) return;
                    rename(n);
                })
                .setNegativeButton("Abbrechen", null)
                .create();
        showWithKeyboard(dialog);
    }

    /** '|' and line breaks separate the fields of the announcements, so a name must not contain them. */
    private static String cleanName(String n) {
        n = n.replace('|', ' ').replace('\n', ' ').replace('\r', ' ').trim();
        return n.length() > 40 ? n.substring(0, 40).trim() : n;
    }

    private void rename(String n) {
        camName = n;
        if (server != null) server.setInfoName(n);
        prefs.edit().putString("name", n).apply();
        nameButton.setText("Name: " + camName + "  \u270E");
        registerNsd();
        updateInfo();
    }

    /** Shows a dialog with a text field, with the keyboard already open. */
    private void showWithKeyboard(android.app.AlertDialog dialog) {
        dialog.getWindow().setSoftInputMode(android.view.WindowManager.LayoutParams.SOFT_INPUT_STATE_VISIBLE);
        dialog.show();
    }

    /** Announce the camera name as a DNS-SD service (_http._tcp) so a PC helper can find it by name. */
    private void registerNsd() {
        unregisterNsd();
        try {
            if (nsd == null) nsd = (android.net.nsd.NsdManager) getSystemService(Context.NSD_SERVICE);
            android.net.nsd.NsdServiceInfo info = new android.net.nsd.NsdServiceInfo();
            info.setServiceName(camName);
            info.setServiceType("_http._tcp.");
            info.setPort(PORT);
            nsdListener = new android.net.nsd.NsdManager.RegistrationListener() {
                @Override
                public void onRegistrationFailed(android.net.nsd.NsdServiceInfo i, int code) {
                }

                @Override
                public void onUnregistrationFailed(android.net.nsd.NsdServiceInfo i, int code) {
                }

                @Override
                public void onServiceRegistered(android.net.nsd.NsdServiceInfo i) {
                }

                @Override
                public void onServiceUnregistered(android.net.nsd.NsdServiceInfo i) {
                }
            };
            nsd.registerService(info, android.net.nsd.NsdManager.PROTOCOL_DNS_SD, nsdListener);
        } catch (Exception e) {
            nsdListener = null;
        }
    }

    private void unregisterNsd() {
        if (nsd != null && nsdListener != null) {
            try {
                nsd.unregisterService(nsdListener);
            } catch (Exception ignored) {
            }
            nsdListener = null;
        }
    }

    // ---- PC helper: announce on the LAN and share the helper program ----

    private static final int ANNOUNCE_PORT = 9876;

    /** Broadcasts the camera name every 2 s so the PC helper can map the name to the current IP. */
    private void startAnnounce() {
        if (announceThread != null) return;
        announcing = true;
        announceThread = new Thread(() -> {
            java.net.DatagramSocket sock = null;
            try {
                sock = new java.net.DatagramSocket();
                sock.setBroadcast(true);
                while (announcing) {
                    byte[] msg = ("WIFICAM1|" + camName + "|" + PORT + "|" + versionName() + "|" + battery).getBytes(java.nio.charset.StandardCharsets.UTF_8);
                    sendAnnounce(sock, msg);
                    Thread.sleep(2000);
                }
            } catch (Exception ignored) {
            } finally {
                if (sock != null) sock.close();
            }
        }, "announce");
        announceThread.setDaemon(true);
        announceThread.start();
    }

    private void sendAnnounce(java.net.DatagramSocket sock, byte[] msg) {
        try {
            sock.send(new java.net.DatagramPacket(msg, msg.length,
                    InetAddress.getByName("255.255.255.255"), ANNOUNCE_PORT));
        } catch (Exception ignored) {
        }
        try {
            for (NetworkInterface ni : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!ni.isUp() || ni.isLoopback()) continue;
                for (java.net.InterfaceAddress ia : ni.getInterfaceAddresses()) {
                    InetAddress b = ia.getBroadcast();
                    if (b == null) continue;
                    try {
                        sock.send(new java.net.DatagramPacket(msg, msg.length, b, ANNOUNCE_PORT));
                    } catch (Exception ignored) {
                    }
                }
            }
        } catch (Exception ignored) {
        }
    }

    private void stopAnnounce() {
        announcing = false;
        if (announceThread != null) {
            announceThread.interrupt();
            announceThread = null;
        }
    }

    /** Copies the zip from the app's assets and opens the share sheet (mail, messengers, cloud). */
    private void sendHelper() {
        try {
            java.io.File dir = new java.io.File(getCacheDir(), "share");
            dir.mkdirs();
            java.io.File out = new java.io.File(dir, ShareProvider.FILE_NAME);
            try (java.io.InputStream in = getAssets().open(ShareProvider.FILE_NAME);
                 java.io.FileOutputStream fo = new java.io.FileOutputStream(out)) {
                byte[] buf = new byte[16384];
                int n;
                while ((n = in.read(buf)) > 0) fo.write(buf, 0, n);
            }
            android.net.Uri uri = android.net.Uri.parse("content://" + ShareProvider.AUTHORITY + "/" + ShareProvider.FILE_NAME);
            android.content.Intent send = new android.content.Intent(android.content.Intent.ACTION_SEND);
            send.setType("application/zip");
            send.putExtra(android.content.Intent.EXTRA_STREAM, uri);
            send.putExtra(android.content.Intent.EXTRA_SUBJECT, "Guckerl - Programm f\u00FCr den PC");
            send.putExtra(android.content.Intent.EXTRA_TEXT,
                    "Zip-Datei auf dem PC entpacken (z. B. nach Dokumente) und Start.bat doppelklicken. Die Anleitung liegt bei.");
            send.addFlags(android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION);
            startActivity(android.content.Intent.createChooser(send, "Programm an den PC senden"));
        } catch (Exception e) {
            flash("Senden nicht m\u00F6glich", 0xFFC62828);
        }
    }

    /** Screen setting: 0 on + dimmed (standard), 1 on + bright, 2 may switch off (not on a kiosk phone). */
    private void setScreenMode(int mode, String origin) {
        screenMode = mode;
        if (kiosk && screenMode == 2) screenMode = 0;
        screenOn = screenMode != 2;
        dimEnabled = screenMode == 0;
        prefs.edit().putInt("screenmode", screenMode).apply();
        setDimmed(false);
        lastTouch = android.os.SystemClock.elapsedRealtime();
        applyScreenOn();
        String text = screenMode == 0 ? "Bildschirm bleibt an und wird abgedunkelt"
                : (screenMode == 1 ? "Bildschirm bleibt hell an" : "Bildschirm darf ausgehen");
        flash(origin != null ? text + " (" + origin + ")" : text, screenMode == 2 ? 0xFFC62828 : 0xFF2E7D32);
    }

    private void applyScreenOn() {
        if (screenOn) {
            getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        } else {
            getWindow().clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        }
        keepButton.setText(screenMode == 0 ? "Bildschirm: an, wird abgedunkelt"
                : (screenMode == 1 ? "Bildschirm: bleibt hell an" : "Bildschirm: darf ausgehen"));
        // orange: on but dimmed, green: stays bright, grey: may switch off
        keepButton.setBackgroundColor(screenMode == 0 ? 0xFFEF6C00 : (screenOn ? 0xFF2E7D32 : 0xFF37474F));
    }

    /** Short fade-in/fade-out message in the middle of the picture. */
    private void flash(String text, int color) {
        android.graphics.drawable.GradientDrawable bg = new android.graphics.drawable.GradientDrawable();
        bg.setCornerRadius(dp(14));
        bg.setColor((color & 0x00FFFFFF) | 0xE6000000);
        flashView.setBackground(bg);
        flashView.setText(text);
        flashView.animate().cancel();
        flashView.setAlpha(0f);
        flashView.setVisibility(View.VISIBLE);
        flashView.animate().alpha(1f).setDuration(120).setStartDelay(0).withEndAction(() ->
                flashView.animate().alpha(0f).setStartDelay(800).setDuration(300)
                        .withEndAction(() -> flashView.setVisibility(View.GONE)).start()).start();
    }

    private void pulse(View v) {
        v.animate().cancel();
        v.animate().scaleX(0.82f).scaleY(0.82f).setDuration(90).withEndAction(() ->
                v.animate().scaleX(1f).scaleY(1f).setDuration(120).start()).start();
    }

    private int dp(int v) {
        return Math.round(v * getResources().getDisplayMetrics().density);
    }

    private TextView text(String t, int sp, int color) {
        TextView v = new TextView(this);
        v.setText(t);
        v.setTextSize(sp);
        v.setTextColor(color);
        return v;
    }

    private TextView heading(String t) {
        TextView v = text(t, 15, 0xFFB0BEC5);
        v.setAllCaps(true);
        v.setPadding(0, dp(18), 0, dp(4));
        return v;
    }

    private Button bigButton(String t) {
        Button b = new Button(this);
        b.setText(t);
        b.setAllCaps(false);
        b.setTextSize(18);
        b.setMinHeight(dp(56));
        return b;
    }

    private ArrayAdapter<String> adapter(List<String> items) {
        return new ArrayAdapter<String>(this, android.R.layout.simple_spinner_dropdown_item, items) {
            @Override
            public View getView(int pos, View v, android.view.ViewGroup parent) {
                TextView t = (TextView) super.getView(pos, v, parent);
                t.setText(getItem(pos) + "  \u25BE");
                t.setTextSize(17);
                t.setTextColor(0xFFFFFFFF);
                t.setBackgroundColor(0xFF37474F);
                t.setMinimumHeight(dp(52));
                t.setGravity(Gravity.CENTER_VERTICAL);
                t.setPadding(dp(12), 0, dp(12), 0);
                return t;
            }

            @Override
            public View getDropDownView(int pos, View v, android.view.ViewGroup parent) {
                TextView t = (TextView) super.getDropDownView(pos, v, parent);
                t.setTextSize(17);
                t.setTextColor(0xFFFFFFFF);
                t.setBackgroundColor(0xFF263238);
                t.setMinimumHeight(dp(56));
                t.setGravity(Gravity.CENTER_VERTICAL);
                t.setPadding(dp(12), 0, dp(12), 0);
                return t;
            }
        };
    }

    private void setMenu(boolean open) {
        menuOpen = open;
        if (open) {
            menuPanel.setVisibility(View.VISIBLE);
            menuPanel.setAlpha(0f);
            menuPanel.setTranslationX(menuSlideX);
            menuPanel.setTranslationY(menuSlideY);
            menuPanel.animate().alpha(1f).translationX(0f).translationY(0f).setDuration(250).start();
        } else {
            menuPanel.animate().alpha(0f).translationX(menuSlideX).translationY(menuSlideY).setDuration(220)
                    .withEndAction(() -> menuPanel.setVisibility(View.GONE)).start();
        }
    }

    // ---- start after the phone has booted: needs the permission "display over other apps", see BootReceiver ----

    private android.widget.Switch bootSwitch;
    private boolean bootGuard;               // the switch is being set by the app, not by the user
    private boolean bootPending;             // the user is in the settings to give the permission

    private void setBootSwitch(boolean on) {
        if (bootSwitch == null) return;
        bootGuard = true;
        bootSwitch.setChecked(on);
        bootGuard = false;
    }

    private void setBoot(boolean on) {
        prefs.edit().putBoolean(BootReceiver.PREF_BOOT, on).apply();
        flash(on ? "Guckerl startet nach dem Hochfahren von selbst" : "Kein Start beim Hochfahren",
                on ? 0xFF2E7D32 : 0xFF455A64);
    }

    private void bootSwitchChanged(boolean on) {
        if (bootGuard) return;
        if (!on || BootReceiver.allowed(this)) {
            setBoot(on);
            return;
        }
        new android.app.AlertDialog.Builder(this, android.app.AlertDialog.THEME_DEVICE_DEFAULT_DARK)
                .setTitle("Erlaubnis nötig")
                .setMessage("Android lässt Guckerl nur dann von selbst starten, wenn es „Über anderen Apps einblenden“ darf."
                        + "\n\nSchalte das auf der nächsten Seite für Guckerl ein und komm dann hierher zurück."
                        + "\n\nIst der Schalter dort gesperrt: In den Android-Einstellungen unter Apps > Guckerl oben rechts auf"
                        + " die drei Punkte tippen und „Eingeschränkte Einstellungen zulassen“ wählen."
                        + "\n\nMit PIN oder Muster startet Guckerl erst, nachdem du das Handy entsperrt hast.")
                .setPositiveButton("Einstellungen öffnen", (d, w) -> {
                    bootPending = true;
                    try {
                        startActivity(new android.content.Intent(android.provider.Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                                android.net.Uri.parse("package:" + getPackageName())));
                    } catch (RuntimeException e) {
                        bootPending = false;
                        setBootSwitch(false);
                        flash("Einstellung nicht gefunden", 0xFFC62828);
                    }
                })
                .setNegativeButton("Abbrechen", (d, w) -> setBootSwitch(false))
                .setOnCancelListener(d -> setBootSwitch(false))
                .show();
    }

    /** Back in the app: was the permission given, or taken away in the meantime? */
    private void checkBootPermission() {
        if (bootSwitch == null) return;
        boolean allowed = BootReceiver.allowed(this);
        if (bootPending) {
            bootPending = false;
            if (allowed) setBoot(true);
            else flash("Ohne die Erlaubnis geht es nicht", 0xFFC62828);
        }
        setBootSwitch(allowed && prefs.getBoolean(BootReceiver.PREF_BOOT, false));
    }

    /**
     * Started by BootReceiver: the screen may have gone off already, and without a PIN the swipe lock screen would cover
     * the app, so the camera would not start. A phone with PIN or pattern keeps its lock screen.
     */
    private void wakeAfterBoot() {
        android.app.KeyguardManager km = (android.app.KeyguardManager) getSystemService(Context.KEYGUARD_SERVICE);
        if (km == null || km.isKeyguardSecure()) return;
        if (Build.VERSION.SDK_INT >= 27) {
            setTurnScreenOn(true);
            km.requestDismissKeyguard(this, null);
        } else {
            getWindow().addFlags(WindowManager.LayoutParams.FLAG_TURN_SCREEN_ON
                    | WindowManager.LayoutParams.FLAG_DISMISS_KEYGUARD);
        }
    }

    private View switchItem(String label, boolean checked, java.util.function.Consumer<Boolean> onChange) {
        final LinearLayout row = new LinearLayout(this);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.setPadding(dp(10), 0, dp(10), 0);
        row.addView(text(label, 14, 0xFFFFFFFF), new LinearLayout.LayoutParams(
                0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));
        final android.widget.Switch sw = new android.widget.Switch(this);
        styleSwitch(sw);
        sw.setChecked(checked);
        row.setBackground(switchPlate(checked));
        sw.setOnCheckedChangeListener((b, on) -> {
            row.setBackground(switchPlate(on));
            onChange.accept(on);
        });
        row.addView(sw, new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT));
        row.setOnClickListener(v -> sw.toggle());
        return row;
    }

    // ---- switch colours: taken from the phone's system accent colour, always with enough contrast ----

    private int blend(int color, int with, float amount) {
        int r = Math.round(android.graphics.Color.red(color) * (1 - amount) + android.graphics.Color.red(with) * amount);
        int g = Math.round(android.graphics.Color.green(color) * (1 - amount) + android.graphics.Color.green(with) * amount);
        int b = Math.round(android.graphics.Color.blue(color) * (1 - amount) + android.graphics.Color.blue(with) * amount);
        return android.graphics.Color.rgb(r, g, b);
    }

    /** The system accent colour (Material You on Android 12+, otherwise the theme's accent). */
    private int systemAccent(boolean light) {
        if (Build.VERSION.SDK_INT >= 31) {
            try {
                return getColor(light ? android.R.color.system_accent1_200 : android.R.color.system_accent1_700);
            } catch (Exception ignored) {
            }
        }
        android.util.TypedValue tv = new android.util.TypedValue();
        int base = getTheme().resolveAttribute(android.R.attr.colorAccent, tv, true) ? tv.data : 0xFF4CAF50;
        base = 0xFF000000 | base;
        for (int i = 0; i < 12; i++) {
            float lum = android.graphics.Color.luminance(base);
            if (light && lum < 0.35f) base = blend(base, 0xFFFFFFFF, 0.15f);
            else if (!light && lum > 0.12f) base = blend(base, 0xFF000000, 0.15f);
            else break;
        }
        return base;
    }

    private android.graphics.drawable.Drawable switchPlate(boolean on) {
        android.graphics.drawable.GradientDrawable d = new android.graphics.drawable.GradientDrawable();
        d.setCornerRadius(dp(8));
        d.setColor(on ? systemAccent(false) : 0xFF37474F);
        d.setStroke(dp(1), on ? systemAccent(true) : 0xFF607D8B);
        return d;
    }

    private void styleSwitch(android.widget.Switch sw) {
        android.graphics.drawable.GradientDrawable trackOn = new android.graphics.drawable.GradientDrawable();
        trackOn.setCornerRadius(dp(7));
        trackOn.setColor(systemAccent(true));
        trackOn.setSize(dp(36), dp(14));
        android.graphics.drawable.GradientDrawable trackOff = new android.graphics.drawable.GradientDrawable();
        trackOff.setCornerRadius(dp(7));
        trackOff.setColor(0xFF7D858C);
        trackOff.setSize(dp(36), dp(14));
        android.graphics.drawable.StateListDrawable track = new android.graphics.drawable.StateListDrawable();
        track.addState(new int[]{android.R.attr.state_checked}, trackOn);
        track.addState(new int[]{}, trackOff);

        android.graphics.drawable.GradientDrawable thumbOn = new android.graphics.drawable.GradientDrawable();
        thumbOn.setShape(android.graphics.drawable.GradientDrawable.OVAL);
        thumbOn.setColor(0xFFFFFFFF);
        thumbOn.setSize(dp(22), dp(22));
        android.graphics.drawable.GradientDrawable thumbOff = new android.graphics.drawable.GradientDrawable();
        thumbOff.setShape(android.graphics.drawable.GradientDrawable.OVAL);
        thumbOff.setColor(0xFFE3E6EA);
        thumbOff.setStroke(dp(1), 0xFF5E666C);
        thumbOff.setSize(dp(22), dp(22));
        android.graphics.drawable.StateListDrawable thumb = new android.graphics.drawable.StateListDrawable();
        thumb.addState(new int[]{android.R.attr.state_checked}, thumbOn);
        thumb.addState(new int[]{}, thumbOff);

        sw.setTrackDrawable(track);
        sw.setThumbDrawable(thumb);
        sw.setSwitchMinWidth(0);
    }

    private Button roundButton(String label) {
        Button b = new Button(this);
        b.setText(label);
        b.setTextSize(28);
        b.setTextColor(0xFFFFFFFF);
        b.setPadding(0, 0, 0, 0);
        android.graphics.drawable.GradientDrawable oval = new android.graphics.drawable.GradientDrawable();
        oval.setShape(android.graphics.drawable.GradientDrawable.OVAL);
        oval.setColor(0xFF455A64);
        b.setBackground(oval);
        return b;
    }

    /** The list entry of the chosen quality; a value set from the PC in between counts as the nearest one. */
    private int qualityIndex() {
        int mode = quality.mode(), best = 0;
        if (mode == 0) return 0;
        for (int i = 1; i < QUALITY_MODES.length; i++) {
            if (best == 0 || Math.abs(QUALITY_MODES[i] - mode) < Math.abs(QUALITY_MODES[best] - mode)) best = i;
        }
        return best;
    }

    private void setQualityMode(int mode) {
        quality.setMode(mode);
        prefs.edit().putInt("quality", mode).apply();
        updateQualityButton();
    }

    private void updateQualityButton() {
        String[] names = {"Auto", "Hoch", "Mittel", "Niedrig"};
        int mode = quality.mode();
        String name = mode == QUALITY_MODES[qualityIndex()] ? names[qualityIndex()] : String.valueOf(mode);
        qualityButton.setText("Qualit\u00E4t: " + name + "  \u25BE");
    }

    private Button dropButton() {
        Button b = new Button(this);
        b.setAllCaps(false);
        b.setTextSize(17);
        b.setTextColor(0xFFFFFFFF);
        b.setBackgroundColor(0xFF37474F);
        b.setGravity(Gravity.CENTER_VERTICAL | Gravity.START);
        b.setMinHeight(dp(46));
        b.setPadding(dp(12), dp(6), dp(12), dp(6));
        b.setSingleLine(false);
        b.setMaxLines(3);
        return b;
    }

    /** Centered button for a row of equally wide buttons; two lines of text fit without clipping. */
    private Button rowButton(String text) {
        Button b = dropButton();
        b.setText(text);
        b.setTextSize(13);
        b.setGravity(Gravity.CENTER);
        b.setMinWidth(0);
        b.setMinimumWidth(0);
        b.setMinHeight(0);
        b.setMinimumHeight(0);
        b.setPadding(dp(4), dp(6), dp(4), dp(6));
        b.setMaxLines(2);
        return b;
    }

    private void pick(String title, List<String> items, int checked, java.util.function.IntConsumer onPick) {
        LinearLayout rows = new LinearLayout(this);
        rows.setOrientation(LinearLayout.VERTICAL);
        for (int n = 0; n < items.size(); n++) {
            final int which = n;
            // the system's own radio buttons, so the list looks like an Android selection dialog
            android.widget.RadioButton row = new android.widget.RadioButton(dialogTheme());
            row.setText(items.get(n));
            row.setChecked(n == checked);
            row.setTextSize(16);
            row.setTextColor(0xFFF2F2F2);
            row.setMinHeight(dp(48));
            row.setPadding(dp(14), dp(4), dp(8), dp(4));
            row.setBackgroundResource(themeResource(android.R.attr.selectableItemBackground));
            row.setOnClickListener(v -> {
                closeSheet();
                onPick.accept(which);
            });
            rows.addView(row, new LinearLayout.LayoutParams(
                    LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT));
        }
        showSheet(title, rows, null, null);
    }

    private Context dialogTheme() {
        return new android.view.ContextThemeWrapper(this, android.R.style.Theme_DeviceDefault_Dialog);
    }

    private int themeResource(int attr) {
        android.util.TypedValue v = new android.util.TypedValue();
        dialogTheme().getTheme().resolveAttribute(attr, v, true);
        return v.resourceId;
    }

    private Object backCallback;   // an OnBackInvokedCallback (Object: the class does not exist before Android 13)
    private View sheet;     // the open list or help text; it lives in the turned layer, so it reads like the menu

    /** A window inside the app's own layer (a system dialog would always appear in landscape). */
    private void showSheet(String title, View body, String extra, Runnable onExtra) {
        closeSheet();
        FrameLayout shade = new FrameLayout(this);
        shade.setOnClickListener(v -> closeSheet());                    // a tap beside the window closes it

        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        android.graphics.drawable.GradientDrawable shape = new android.graphics.drawable.GradientDrawable();
        shape.setColor(0xFF2A2A2E);
        shape.setCornerRadius(dp(26));
        box.setBackground(shape);
        box.setElevation(dp(16));                   // a shadow instead of greying out the whole screen
        box.setPadding(dp(22), dp(18), dp(22), dp(8));
        box.setClickable(true);
        TextView head = text(title, 20, 0xFFFFFFFF);
        head.setTypeface(null, android.graphics.Typeface.BOLD);
        head.setPadding(0, 0, 0, dp(8));
        box.addView(head);
        ScrollView scroll = new ScrollView(this);
        scroll.addView(body);
        box.addView(scroll, new LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT, 1f));
        LinearLayout buttons = new LinearLayout(this);
        buttons.setGravity(Gravity.END);
        if (extra != null) {
            Button more = new Button(dialogTheme(), null, android.R.attr.buttonBarButtonStyle);
            more.setText(extra);
            more.setOnClickListener(v -> onExtra.run());
            buttons.addView(more);
        }
        Button close = new Button(dialogTheme(), null, android.R.attr.buttonBarButtonStyle);
        close.setText("Schließen");
        close.setOnClickListener(v -> closeSheet());
        buttons.addView(close);
        // a selection list closes by choosing (or tapping beside it) and needs no buttons; the help texts keep theirs
        if (body instanceof TextView) box.addView(buttons);
        else box.setPadding(dp(22), dp(18), dp(22), dp(14));

        // narrow enough for the short side of the screen, so it fits held upright as well
        int side = Math.min(rootView.getWidth(), rootView.getHeight());
        FrameLayout.LayoutParams lp = new FrameLayout.LayoutParams(Math.min(dp(360), side - dp(32)),
                FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.CENTER);     // only as big as its content
        lp.topMargin = lp.bottomMargin = dp(16);
        shade.addView(box, lp);
        rotLayer.addView(shade, new FrameLayout.LayoutParams(
                FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT));
        sheet = shade;
        // from Android 13 on the back gesture no longer calls onBackPressed(); registered only while a window is open
        if (Build.VERSION.SDK_INT >= 33) {
            android.window.OnBackInvokedCallback cb = this::closeSheet;
            getOnBackInvokedDispatcher().registerOnBackInvokedCallback(
                    android.window.OnBackInvokedDispatcher.PRIORITY_DEFAULT, cb);
            backCallback = cb;
        }
    }

    private boolean closeSheet() {
        if (sheet == null) return false;
        rotLayer.removeView(sheet);
        sheet = null;
        if (Build.VERSION.SDK_INT >= 33 && backCallback != null) {
            getOnBackInvokedDispatcher().unregisterOnBackInvokedCallback((android.window.OnBackInvokedCallback) backCallback);
            backCallback = null;
        }
        return true;
    }

    @Override
    @android.annotation.SuppressLint("GestureBackNavigation")   // newer Android uses the callback in showSheet()
    public void onBackPressed() {
        if (!closeSheet()) super.onBackPressed();
    }

    private void updateCamButton() {
        if (cams.isEmpty() || camIndex >= cams.size()) return;
        camButton.setText("Kamera: " + cams.get(camIndex).shortLabel + "  \u25BE");
    }

    private void rebuildSizeButtons() {
        sizeLabels = new ArrayList<>();
        for (Size z : sizes) {
            String name = "";
            if (z.getWidth() == 3840) name = "  (4K)";
            else if (z.getWidth() == 2560) name = "  (QHD)";
            else if (z.getWidth() == 1920) name = "  (Full HD)";
            else if (z.getWidth() == 1280) name = "  (HD)";
            sizeLabels.add(z.getWidth() + " \u00D7 " + z.getHeight() + name);
        }
        if (sizeIndex >= 0 && sizeIndex < sizeLabels.size()) {
            sizeButton.setText("Auflösung: " + sizeLabels.get(sizeIndex) + "  \u25BE");
        }
        updateCamButton();
    }

    /** Crosshair over the camera picture to help aiming the phone. */
    private static class CrosshairView extends View {
        private final android.graphics.Paint outline = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
        private final android.graphics.Paint line = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
        private final float d;

        CrosshairView(Context c) {
            super(c);
            d = c.getResources().getDisplayMetrics().density;
            outline.setColor(0x99000000);
            outline.setStrokeWidth(3.5f * d);
            outline.setStyle(android.graphics.Paint.Style.STROKE);
            line.setColor(0xF0FFFFFF);
            line.setStrokeWidth(1.5f * d);
            line.setStyle(android.graphics.Paint.Style.STROKE);
        }

        @Override
        protected void onDraw(android.graphics.Canvas c) {
            float w = getWidth(), h = getHeight(), cx = w / 2, cy = h / 2, gap = 12 * d, r = 26 * d;
            for (android.graphics.Paint p : new android.graphics.Paint[]{outline, line}) {
                c.drawLine(0, cy, cx - gap, cy, p);
                c.drawLine(cx + gap, cy, w, cy, p);
                c.drawLine(cx, 0, cx, cy - gap, p);
                c.drawLine(cx, cy + gap, cx, h, p);
                c.drawCircle(cx, cy, r, p);
            }
        }
    }

    /** Round play/stop button: red square while streaming, green triangle while stopped. */
    private static class PlayView extends View {
        boolean streaming;
        private final android.graphics.Paint p = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);

        PlayView(Context c) {
            super(c);
        }

        @Override
        protected void onDraw(android.graphics.Canvas c) {
            float w = getWidth(), h = getHeight();
            p.setStyle(android.graphics.Paint.Style.FILL);
            p.setColor(streaming ? 0xFFC62828 : 0xFF2E7D32);
            c.drawCircle(w / 2, h / 2, Math.min(w, h) / 2, p);
            p.setColor(0xFFFFFFFF);
            if (streaming) {
                c.drawRoundRect(new android.graphics.RectF(w * .32f, h * .32f, w * .68f, h * .68f), w * .04f, w * .04f, p);
            } else {
                android.graphics.Path tri = new android.graphics.Path();
                tri.moveTo(w * .38f, h * .28f);
                tri.lineTo(w * .74f, h * .5f);
                tri.lineTo(w * .38f, h * .72f);
                tri.close();
                c.drawPath(tri, p);
            }
        }
    }

    /** Round microphone button: green when on, red with a slash when muted. */
    private static class MicView extends View {
        boolean muted;
        private final android.graphics.Paint p = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);

        MicView(Context c) {
            super(c);
        }

        @Override
        protected void onDraw(android.graphics.Canvas c) {
            float w = getWidth(), h = getHeight();
            p.setStyle(android.graphics.Paint.Style.FILL);
            p.setColor(muted ? 0xFFC62828 : 0xFF2E7D32);
            c.drawCircle(w / 2, h / 2, Math.min(w, h) / 2, p);
            p.setColor(0xFFFFFFFF);
            c.drawRoundRect(new android.graphics.RectF(w * .39f, h * .2f, w * .61f, h * .55f), w * .11f, w * .11f, p);
            p.setStyle(android.graphics.Paint.Style.STROKE);
            p.setStrokeWidth(w * .05f);
            p.setStrokeCap(android.graphics.Paint.Cap.ROUND);
            c.drawArc(new android.graphics.RectF(w * .3f, h * .33f, w * .7f, h * .66f), 0, 180, false, p);
            c.drawLine(w * .5f, h * .66f, w * .5f, h * .78f, p);
            c.drawLine(w * .38f, h * .78f, w * .62f, h * .78f, p);
            if (muted) {
                p.setColor(0xFF7F0000);
                p.setStrokeWidth(w * .12f);
                c.drawLine(w * .26f, h * .2f, w * .74f, h * .8f, p);
                p.setColor(0xFFFFFFFF);
                p.setStrokeWidth(w * .06f);
                c.drawLine(w * .26f, h * .2f, w * .74f, h * .8f, p);
            }
        }
    }

    // ---- lifecycle ----

    // ---- kiosk mode (only when Guckerl is device owner, see Kiosk) ----
    private boolean kiosk;
    private boolean exitPending;      // emergency exit taken: the settings are open, the kiosk returns afterwards
    private boolean exitLeft;
    private int cornerCount;
    private long cornerFirst;

    /** Emergency exit: five taps in the top left corner within four seconds. */
    private void cornerTaps(android.view.MotionEvent e) {
        if (e.getActionMasked() != android.view.MotionEvent.ACTION_DOWN) return;
        if (e.getX() > dp(110) || e.getY() > dp(110)) {
            cornerCount = 0;
            return;
        }
        long now = android.os.SystemClock.elapsedRealtime();
        if (cornerCount == 0 || now - cornerFirst > 4000) {
            cornerCount = 0;
            cornerFirst = now;
        }
        if (++cornerCount >= 5) {
            cornerCount = 0;
            showKioskExit();
        }
    }

    /** Time the screen gets to finish turning before the app is pinned, see Kiosk.lock(). */
    private static final long PIN_DELAY_MS = 4000;

    private final Runnable lockTick = () -> {
        if (kiosk && !exitPending) Kiosk.lock(MainActivity.this);
    };

    private android.widget.Button updateButton;
    private static final long UPDATE_EVERY_MS = 24L * 60 * 60 * 1000;
    private static final long UPDATE_RETRY_MS = 15L * 60 * 1000;

    /** Checks the update service now and then once a day; when it is not reachable, again after 15 minutes. */
    private final Runnable updateTick = new Runnable() {
        @Override
        public void run() {
            Updater.check(MainActivity.this, prefs.getString("updateurl", ""),
                    ok -> ui.postDelayed(updateTick, ok ? UPDATE_EVERY_MS : UPDATE_RETRY_MS));
        }
    };

    private void updateButtonText() {
        if (updateButton == null) return;
        String u = prefs.getString("updateurl", "");
        updateButton.setText(u.isEmpty() ? "Update-Adresse: nicht gesetzt  ✎" : "Update: " + u + "  ✎");
    }

    private void askUpdateUrl() {
        final android.widget.EditText et = new android.widget.EditText(this);
        et.setText(prefs.getString("updateurl", ""));
        et.setHint("z. B. 192.168.1.20");
        et.setSingleLine(true);
        android.app.AlertDialog dialog = new android.app.AlertDialog.Builder(this, android.app.AlertDialog.THEME_DEVICE_DEFAULT_DARK)
                .setTitle("Adresse des Update-Dienstes (PC mit Guckerl Helper)")
                .setView(et)
                .setPositiveButton("OK", (d, w) -> {
                    prefs.edit().putString("updateurl", Updater.normalize(et.getText().toString())).apply();
                    updateButtonText();
                    ui.removeCallbacks(updateTick);
                    ui.post(updateTick);
                })
                .setNegativeButton("Abbrechen", null)
                .create();
        showWithKeyboard(dialog);
    }

    private void showKioskExit() {
        new android.app.AlertDialog.Builder(this, android.app.AlertDialog.THEME_DEVICE_DEFAULT_DARK)
                .setTitle("Kiosk")
                .setMessage("Einstellungen öffnen: Der Kiosk kommt zurück, sobald du wieder zu Guckerl wechselst."
                        + "\n\nKiosk aufheben: Guckerl gibt die Geräteverwaltung ab, das Handy ist wieder ein normales Handy.")
                .setPositiveButton("Einstellungen", (dlg, which) -> {
                    exitPending = true;
                    exitLeft = false;
                    Kiosk.leave(this);
                })
                .setNeutralButton("Kiosk aufheben", (dlg, which) -> new android.app.AlertDialog.Builder(this,
                        android.app.AlertDialog.THEME_DEVICE_DEFAULT_DARK)
                        .setTitle("Kiosk wirklich aufheben?")
                        .setMessage("Guckerl startet danach nicht mehr von selbst und aktualisiert sich nicht mehr automatisch.")
                        .setPositiveButton("Aufheben", (d2, w2) -> {
                            if (Kiosk.release(this)) {
                                kiosk = false;
                                flash("Kiosk aufgehoben", 0xFF2E7D32);
                            } else {
                                flash("Kiosk konnte nicht aufgehoben werden", 0xFFC62828);
                            }
                        })
                        .setNegativeButton("Abbrechen", null)
                        .show())
                .setNegativeButton("Abbrechen", null)
                .show();
    }

    @Override
    protected void onResume() {
        super.onResume();
        if (exitPending && exitLeft) exitPending = exitLeft = false;
        if (kiosk && !exitPending) {
            Kiosk.apply(this);
            ui.removeCallbacks(lockTick);
            ui.postDelayed(lockTick, PIN_DELAY_MS);
        }
        if (kiosk) {
            ui.removeCallbacks(updateTick);
            ui.post(updateTick);   // at every start of the app, then once a day
        }
        startTilt();
        thread = new HandlerThread("camera");
        thread.start();
        handler = new Handler(thread.getLooper());
        applyStreamState();
        registerNsd();
        startAnnounce();
        prevTime = 0;
        setDimmed(false);
        lastTouch = android.os.SystemClock.elapsedRealtime();
        ui.post(fpsTick);
        startAudio();
        acquireWifiLock();
        if (textureView.isAvailable()) openCamera();
        updateInfo();
        checkBootPermission();
    }

    private boolean quitting;

    // ---- dimming: once somebody watches, the screen turns black and as dark as possible ----
    private static final int DIM_AFTER_SECONDS = 10;
    private int screenMode;                  // see onCreate: 0 on + dimmed, 1 on + bright, 2 may switch off
    private boolean dimEnabled = true;       // the switch in the menu: dim when somebody watches, or stay bright
    private boolean dimmed;
    private long lastTouch = android.os.SystemClock.elapsedRealtime();
    private FrameLayout dimOverlay;

    private void setDimmed(boolean on) {
        if (dimmed == on || dimOverlay == null) return;
        dimmed = on;
        dimOverlay.setVisibility(on ? View.VISIBLE : View.GONE);
        WindowManager.LayoutParams lp = getWindow().getAttributes();
        lp.screenBrightness = on ? 0.01f : WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE;
        getWindow().setAttributes(lp);
    }

    @Override
    public void onUserInteraction() {
        super.onUserInteraction();
        lastTouch = android.os.SystemClock.elapsedRealtime();
    }

    /** Closes the app completely: onPause stops the stream, camera and microphone; the process ends in onDestroy. */
    private void quitApp() {
        quitting = true;
        finishAndRemoveTask();
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        ((android.hardware.display.DisplayManager) getSystemService(Context.DISPLAY_SERVICE))
                .unregisterDisplayListener(displayListener);
        ui.removeCallbacks(updateTick);
        encoder.shutdownNow();
        if (quitting) android.os.Process.killProcess(android.os.Process.myPid());
    }

    @Override
    protected void onPause() {
        if (exitPending) exitLeft = true;
        ui.removeCallbacks(lockTick);
        ui.removeCallbacks(fpsTick);
        stopTilt();
        releaseWifiLock();
        unregisterNsd();
        stopAnnounce();
        stopAudio();
        closeCamera();
        stopServer();
        if (thread != null) {
            thread.quitSafely();
            thread = null;
            handler = null;
        }
        super.onPause();
    }

    @Override
    public void onSurfaceTextureAvailable(SurfaceTexture s, int w, int h) {
        openCamera();
    }

    @Override
    public void onSurfaceTextureSizeChanged(SurfaceTexture s, int w, int h) {
    }

    @Override
    public boolean onSurfaceTextureDestroyed(SurfaceTexture s) {
        return true;
    }

    @Override
    public void onSurfaceTextureUpdated(SurfaceTexture s) {
    }

    @Override
    public void onRequestPermissionsResult(int code, String[] perms, int[] results) {
        startAudio();
        if (code == REQ_CAMERA && results.length > 0 && results[0] == PackageManager.PERMISSION_GRANTED) {
            openCamera();
        } else {
            info.setText("Kamera-Berechtigung fehlt.");
        }
    }

    // ---- WiFi: no power saving while streaming (it causes pauses of 100 to 300 ms) ----

    private android.net.wifi.WifiManager.WifiLock wifiLock;

    private void acquireWifiLock() {
        try {
            if (wifiLock == null) {
                android.net.wifi.WifiManager wm = (android.net.wifi.WifiManager)
                        getApplicationContext().getSystemService(WIFI_SERVICE);
                if (wm == null) return;
                int mode = Build.VERSION.SDK_INT >= 29 ? android.net.wifi.WifiManager.WIFI_MODE_FULL_LOW_LATENCY
                        : android.net.wifi.WifiManager.WIFI_MODE_FULL_HIGH_PERF;
                wifiLock = wm.createWifiLock(mode, "guckerl");
                wifiLock.setReferenceCounted(false);
            }
            if (!wifiLock.isHeld()) wifiLock.acquire();
        } catch (Exception ignored) {
            // not available on this phone: streaming works without it
        }
    }

    private void releaseWifiLock() {
        try {
            if (wifiLock != null && wifiLock.isHeld()) wifiLock.release();
        } catch (Exception ignored) {
        }
    }

    // ---- tilt: horizontal line ----

    private void setLevel(boolean on) {
        levelOn = on;
        prefs.edit().putBoolean("level", on).apply();
        if (levelView != null) levelView.setVisibility(on ? View.VISIBLE : View.GONE);
    }

    private void startTilt() {
        if (tiltListener != null) return;
        sensors = (android.hardware.SensorManager) getSystemService(SENSOR_SERVICE);
        if (sensors == null) return;
        android.hardware.Sensor g = sensors.getDefaultSensor(android.hardware.Sensor.TYPE_GRAVITY);
        final boolean smooth = g == null;
        if (g == null) g = sensors.getDefaultSensor(android.hardware.Sensor.TYPE_ACCELEROMETER);
        if (g == null) return;
        final float[] sm = new float[3];
        tiltListener = new android.hardware.SensorEventListener() {
            private boolean init;

            @Override
            public void onSensorChanged(android.hardware.SensorEvent e) {
                float x = e.values[0], y = e.values[1], z = e.values[2];
                if (smooth) {      // without a gravity sensor the accelerometer is smoothed
                    if (!init) {
                        sm[0] = x;
                        sm[1] = y;
                        sm[2] = z;
                        init = true;
                    } else {
                        sm[0] += 0.15f * (x - sm[0]);
                        sm[1] += 0.15f * (y - sm[1]);
                        sm[2] += 0.15f * (z - sm[2]);
                    }
                    x = sm[0];
                    y = sm[1];
                    z = sm[2];
                }
                updateTilt(x, y, z);
            }

            @Override
            public void onAccuracyChanged(android.hardware.Sensor sensor, int accuracy) {
            }
        };
        sensors.registerListener(tiltListener, g, android.hardware.SensorManager.SENSOR_DELAY_UI);
    }

    private void stopTilt() {
        if (sensors != null && tiltListener != null) sensors.unregisterListener(tiltListener);
        tiltListener = null;
    }

    /** x, y, z: the direction "up" in the phone's coordinates (about 9.8 along the axis that points up). */
    private void updateTilt(float x, float y, float z) {
        double n = Math.sqrt((double) x * x + (double) y * y + (double) z * z);
        if (n < 1) return;
        boolean front = !cams.isEmpty() && camIndex < cams.size() && cams.get(camIndex).front;
        double sinP = Math.max(-1, Math.min(1, (front ? -z : z) / n));
        tiltPitch = (float) Math.toDegrees(Math.asin(sinP));    // 0 = looks at the horizon, 90 = straight down
        // roll of the picture in the stream: its axes sit in the phone as the sensor orientation says
        // the front camera looks the other way: its sensor counts the other way round, and left and right are swapped
        tiltRoll = front ? -rollFor(x, y, n, (360 - sensorOrientation) % 360) : rollFor(x, y, n, sensorOrientation);
        // roll on the phone's screen: the preview is turned upright for the display rotation
        int rot = getWindowManager().getDefaultDisplay().getRotation();
        int screenDeg = rot == Surface.ROTATION_90 ? 90 : (rot == Surface.ROTATION_180 ? 180 : (rot == Surface.ROTATION_270 ? 270 : 0));
        screenRoll = rollFor(x, y, n, screenDeg);
        flatTilt = (float) Math.toDegrees(Math.acos(Math.min(1, Math.abs(z) / n)));
        flat = flatTilt < (flat ? FLAT_LEAVE : FLAT_ENTER);
        if (flat) {
            double side = Math.hypot(x, y);
            float scale = side > 0 ? (float) (flatTilt / side) : 0;      // degrees per unit of x and y
            float[] up = onAxes(x, y, screenDeg);
            bubbleX = up[0] * scale;
            bubbleY = up[1] * scale;
            float[] pic = onAxes(x, y, front ? (360 - sensorOrientation) % 360 : sensorOrientation);
            tiltX = (front ? -pic[0] : pic[0]) * scale;                  // front camera: left and right swapped
            tiltY = pic[1] * scale;
        } else {
            tiltX = tiltY = Float.NaN;
        }
        LevelView lv = levelView;
        if (lv != null && levelOn) lv.postInvalidateOnAnimation();
    }

    /** Angle of the horizon against the picture's horizontal, in degrees (NaN when the phone points almost straight up or down). */
    private static float rollFor(float x, float y, double n, int orientation) {
        float[] s = onAxes(x, y, orientation);
        if (Math.hypot(s[0], s[1]) / n < 0.25) return Float.NaN;
        return (float) Math.toDegrees(Math.atan2(s[0], s[1]));
    }

    /** The phone's x and y turned by the given angle: {to the right, up} of a picture or screen turned that way. */
    private static float[] onAxes(float x, float y, int orientation) {
        switch (orientation) {
            case 90:
                return new float[]{-y, x};
            case 180:
                return new float[]{-x, -y};
            case 270:
                return new float[]{y, -x};
            default:
                return new float[]{x, y};
        }
    }

    /** A line that stays level whatever the phone does, with the numbers (tilt and rotation) above it. */
    private class LevelView extends View {
        private final android.graphics.Paint outline = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
        private final android.graphics.Paint line = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
        private final android.graphics.Paint text = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
        private final float d;

        LevelView(Context c) {
            super(c);
            d = c.getResources().getDisplayMetrics().density;
            outline.setColor(0x99000000);
            outline.setStrokeWidth(4f * d);
            outline.setStyle(android.graphics.Paint.Style.STROKE);
            line.setStrokeWidth(2f * d);
            line.setStyle(android.graphics.Paint.Style.STROKE);
            text.setTextSize(15f * d);
            text.setTextAlign(android.graphics.Paint.Align.CENTER);
            text.setShadowLayer(3f * d, 0, 0, 0xFF000000);
        }

        @Override
        protected void onDraw(android.graphics.Canvas c) {
            if (flat) {
                drawBubble(c);
                return;
            }
            float roll = screenRoll;
            float w = getWidth(), h = getHeight(), cx = w / 2, cy = h / 2;
            boolean level = !Float.isNaN(roll) && Math.abs(roll) <= 0.5f;
            int color = level ? 0xFF7CFC00 : 0xFFFFD54F;
            line.setColor(color);
            text.setColor(color);
            if (!Float.isNaN(roll)) {
                double r = Math.toRadians(roll);
                float dx = (float) Math.cos(r) * (w + h), dy = (float) Math.sin(r) * (w + h);
                for (android.graphics.Paint p : new android.graphics.Paint[]{outline, line}) {
                    c.drawLine(cx - dx, cy - dy, cx + dx, cy + dy, p);
                }
            }
            String pitch = Float.isNaN(tiltPitch) ? "-" : String.format(java.util.Locale.US, "%.0f\u00B0", tiltPitch);
            String rollText = Float.isNaN(roll) ? "-" : String.format(java.util.Locale.US, "%+.1f\u00B0", roll);
            c.drawText("Neigung " + pitch + "   Verdrehung " + rollText, cx, h - 14 * d, text);
        }

        /** Circular level: the bubble moves to the side that is higher; in the middle ring the phone lies level. */
        private void drawBubble(android.graphics.Canvas c) {
            float cx = getWidth() / 2f, cy = getHeight() / 2f;
            float outer = Math.min(90 * d, Math.min(cx, cy) * 0.8f), bubble = outer * 0.16f;
            float range = 5f;                                     // degrees from the middle to the rim
            float perDegree = (outer - bubble) / range;
            boolean level = flatTilt <= 0.5f;
            int color = level ? 0xFF7CFC00 : 0xFFFFD54F;
            line.setColor(color);
            text.setColor(color);
            for (android.graphics.Paint p : new android.graphics.Paint[]{outline, line}) {
                c.drawCircle(cx, cy, outer, p);
                c.drawCircle(cx, cy, bubble + 0.5f * perDegree, p);
            }
            float k = flatTilt > range ? range / flatTilt : 1;    // stays at the rim when the tilt is larger
            float bx = cx + bubbleX * k * perDegree, by = cy - bubbleY * k * perDegree;
            line.setStyle(android.graphics.Paint.Style.FILL);
            line.setAlpha(190);
            c.drawCircle(bx, by, bubble, line);
            line.setAlpha(255);
            line.setStyle(android.graphics.Paint.Style.STROKE);
            c.drawCircle(bx, by, bubble, outline);
            c.drawText(String.format(java.util.Locale.US, "Neigung %.1f\u00B0", flatTilt), cx, getHeight() - 14 * d, text);
        }
    }

    // ---- remote control from the PC helper ----

    private volatile boolean remoteAllowed = true;

    private final MjpegServer.Control control = new MjpegServer.Control() {
        @Override
        public boolean enabled() {
            return remoteAllowed;
        }

        @Override
        public String state() {
            return onUi(() -> controlState());
        }

        @Override
        public String apply(java.util.Map<String, String> query) {
            return onUi(() -> {
                applyControl(query);
                return controlState();
            });
        }
    };

    /** Runs on the UI thread (all the settings live there) and waits for the answer. */
    private String onUi(java.util.concurrent.Callable<String> job) {
        final java.util.concurrent.atomic.AtomicReference<String> result =
                new java.util.concurrent.atomic.AtomicReference<>("enabled=1\nerror=busy\n");
        final java.util.concurrent.CountDownLatch done = new java.util.concurrent.CountDownLatch(1);
        runOnUiThread(() -> {
            try {
                result.set(job.call());
            } catch (Exception e) {
                result.set("enabled=1\nerror=" + clean(String.valueOf(e.getMessage())) + "\n");
            }
            done.countDown();
        });
        try {
            done.await(3, java.util.concurrent.TimeUnit.SECONDS);
        } catch (InterruptedException ignored) {
        }
        return result.get();
    }

    private static String clean(String s) {
        return s.replace('|', '/').replace('\n', ' ').replace('\r', ' ');
    }

    private static String join(List<String> items) {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < items.size(); i++) {
            if (i > 0) sb.append('|');
            sb.append(clean(items.get(i)));
        }
        return sb.toString();
    }

    private String controlState() {
        StringBuilder sb = new StringBuilder();
        sb.append("enabled=1\n");
        sb.append("version=").append(versionName()).append('\n');
        sb.append("name=").append(clean(camName)).append('\n');
        List<String> camLabels = new ArrayList<>();
        for (Cam c : cams) camLabels.add(c.label);
        sb.append("camera=").append(camIndex).append('\n');
        sb.append("cameras=").append(join(camLabels)).append('\n');
        sb.append("size=").append(sizeIndex).append('\n');
        sb.append("sizes=").append(join(sizeLabels)).append('\n');
        sb.append("camfps=").append(camFpsCap).append('\n');
        sb.append("quality=").append(qualityIndex()).append('\n');
        sb.append("qvalue=").append(quality.mode()).append('\n');    // 0 = automatic
        sb.append("qualities=Auto (empfohlen)|Hoch (90)|Mittel (75)|Niedrig (55)\n");
        sb.append("screen=").append(screenMode).append('\n');
        sb.append("screens=Bildschirm an, wird abgedunkelt (Standard)|Bildschirm an, bleibt hell")
                .append(kiosk ? "" : "|Bildschirm darf ausgehen").append('\n');
        sb.append("canupdate=1\n");
        sb.append("canrename=1\n");
        sb.append("canreboot=").append(Kiosk.isOwner(this) ? 1 : 0).append('\n');
        sb.append("muted=").append(muted ? 1 : 0).append('\n');
        sb.append("streaming=").append(streaming ? 1 : 0).append('\n');
        sb.append("level=").append(levelOn ? 1 : 0).append('\n');
        sb.append(String.format(java.util.Locale.US, "zoom=%.2f\nminzoom=%.2f\nmaxzoom=%.2f\n", zoom, minZoom, maxZoom));
        return sb.toString();
    }

    private static int intOf(String v, int def) {
        try {
            return Integer.parseInt(v.trim());
        } catch (Exception e) {
            return def;
        }
    }

    /** "App aktualisieren" in the PC helper: fetch the newer APK from that PC. */
    private void updateFromPc(String host, int port) {
        if (host == null || port <= 0 || port > 65535) return;
        if (Build.VERSION.SDK_INT >= 26 && !Kiosk.isOwner(this) && !getPackageManager().canRequestPackageInstalls()) {
            // once per phone: Guckerl has to be allowed to install apps
            flash("Bitte Guckerl das Installieren erlauben, dann am PC nochmal klicken", 0xFFEF6C00);
            try {
                startActivity(new android.content.Intent(android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                        android.net.Uri.parse("package:" + getPackageName())));
            } catch (RuntimeException ignored) {
            }
            return;
        }
        if (Build.VERSION.SDK_INT >= 29 && !Kiosk.isOwner(this) && !android.provider.Settings.canDrawOverlays(this)
                && !prefs.getBoolean("overlayAsked", false)) {
            // once per phone: without "display over other apps" Android does not let Guckerl open itself again after the
            // update. Asked only once; if the user says no, the update still works, the app just stays closed.
            prefs.edit().putBoolean("overlayAsked", true).apply();
            flash("Bitte \u201E\u00DCber anderen Apps einblenden\u201C erlauben, damit Guckerl nach dem Update wieder aufgeht. Dann am PC nochmal klicken", 0xFFEF6C00);
            try {
                startActivity(new android.content.Intent(android.provider.Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                        android.net.Uri.parse("package:" + getPackageName())));
            } catch (RuntimeException ignored) {
            }
            return;
        }
        if (dimmed) setDimmed(false);
        lastTouch = android.os.SystemClock.elapsedRealtime();
        prefs.edit().putLong(Updater.PREF_REOPEN, System.currentTimeMillis()).commit();
        flash("Update wird geladen ...", 0xFF455A64);
        String url = "http://" + (host.contains(":") ? "[" + host + "]" : host) + ":" + port;
        Updater.request(this, url, message -> {
            if (message != null) ui.post(() -> flash(message, 0xFF455A64));
        });
    }

    private void applyControl(java.util.Map<String, String> q) {
        String v;
        if ((v = q.get("name")) != null) {
            String n = cleanName(v);
            if (!n.isEmpty() && !n.equals(camName)) {
                rename(n);
                flash("Name vom PC ge\u00E4ndert: " + n, 0xFF455A64);
            }
            return;
        }
        if ((v = q.get("update")) != null) {
            updateFromPc(q.get("_from"), intOf(v, 0));
            return;
        }
        if ("1".equals(q.get("reboot")) && Kiosk.isOwner(this)) {
            flash("Neustart vom PC", 0xFF455A64);
            // a moment later, so that the answer still reaches the PC
            ui.postDelayed(() -> {
                if (!Kiosk.reboot(MainActivity.this)) flash("Neustart nicht möglich", 0xFFC62828);
            }, 2000);
            return;
        }
        boolean cameraChanged = false;
        if ((v = q.get("camera")) != null) {
            int i = intOf(v, -1);
            if (i >= 0 && i < cams.size() && i != camIndex) {
                switchCam(i);
                cameraChanged = true;
                flash("Kamera vom PC gewechselt", 0xFF455A64);
            }
        }
        if (!cameraChanged && (v = q.get("size")) != null) {
            int i = intOf(v, -1);
            if (i >= 0 && i < sizes.size() && i != sizeIndex) {
                sizeIndex = i;
                saveSizeChoice();
                restartCamera();
            }
        }
        if ((v = q.get("camfps")) != null) {
            int cap = FpsPicker.snap(intOf(v, 60));
            if (cap != camFpsCap) setCamFps(cap);
        }
        if ((v = q.get("quality")) != null) {
            int i = intOf(v, -1);
            if (i >= 0 && i < QUALITY_MODES.length) setQualityMode(QUALITY_MODES[i]);
        }
        if ((v = q.get("qvalue")) != null) {             // any quality, 0 = automatic
            int n = intOf(v, -1);
            if (n == 0 || (n >= QualityController.MIN && n <= QualityController.MAX)) setQualityMode(n);
        }
        if ((v = q.get("screen")) != null) {
            int i = intOf(v, -1);
            if (i >= 0 && i <= (kiosk ? 1 : 2) && i != screenMode) setScreenMode(i, "vom PC");
        }
        if ((v = q.get("zoom")) != null) {
            try {
                setZoom(Float.parseFloat(v.trim()));
            } catch (NumberFormatException ignored) {
            }
        }
        if ((v = q.get("mute")) != null) {
            boolean m = intOf(v, 0) != 0;
            if (m != muted) {
                muted = m;
                micView.muted = muted;
                micView.invalidate();
                flash(muted ? "Mikrofon aus (vom PC)" : "Mikrofon an (vom PC)", muted ? 0xFFC62828 : 0xFF2E7D32);
            }
        }
        if ((v = q.get("level")) != null) {
            boolean on = intOf(v, 0) != 0;
            if (on != levelOn) setLevel(on);
        }
        if ((v = q.get("stream")) != null) {
            boolean on = intOf(v, 1) != 0;
            if (on != streaming) {
                streaming = on;
                applyStreamState();
                updateInfo();
            }
        }
    }

    // ---- audio ----

    private void startAudio() {
        if (audioThread != null || checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED)
            return;
        audioRunning = true;
        audioThread = new Thread(() -> {
            Thread me = Thread.currentThread();
            // a recorder that fails (another app took the microphone, the audio service restarted) is opened anew
            while (audioRunning && !me.isInterrupted()) {
                record(me);
                try {
                    Thread.sleep(AUDIO_RETRY_MS);
                } catch (InterruptedException e) {
                    return;
                }
            }
        }, "audio");
        audioThread.setDaemon(true);
        audioThread.start();
    }

    private static final long AUDIO_RETRY_MS = 2000;

    /** Records until stopAudio() or until the recorder fails. Runs on the audio thread. */
    @android.annotation.SuppressLint("MissingPermission")    // startAudio() checks it
    private void record(Thread me) {
        int rate = MjpegServer.AUDIO_RATE;
        int chunk = rate / 50 * 2;
        AudioRecord rec = null;
        try {
            int min = AudioRecord.getMinBufferSize(rate, AudioFormat.CHANNEL_IN_MONO, AudioFormat.ENCODING_PCM_16BIT);
            rec = new AudioRecord(MediaRecorder.AudioSource.MIC, rate, AudioFormat.CHANNEL_IN_MONO,
                    AudioFormat.ENCODING_PCM_16BIT, Math.max(min, chunk * 4));
            if (rec.getState() != AudioRecord.STATE_INITIALIZED) return;
            rec.startRecording();
            byte[] buf = new byte[chunk];
            android.media.AudioTimestamp at = new android.media.AudioTimestamp();
            long framesRead = 0;
            while (audioRunning && !me.isInterrupted()) {
                int n = rec.read(buf, 0, chunk);
                if (n <= 0) return;
                // when the first sample of this piece was recorded: from the recorder's own time stamp, which knows
                // how long the microphone path takes; if a phone gives none (or nonsense), from the time of reading
                long first = framesRead;
                framesRead += n / 2;
                long timeUs = MjpegServer.nowUs() - (n / 2) * 1000000L / rate;
                if (rec.getTimestamp(at, android.media.AudioTimestamp.TIMEBASE_BOOTTIME) == AudioRecord.SUCCESS) {
                    long exact = at.nanoTime / 1000 + (first - at.framePosition) * 1000000L / rate;
                    if (Math.abs(exact - timeUs) < 500000) timeUs = exact;
                }
                MjpegServer sv = server;
                if (sv != null) sv.publishAudio(muted || sv.isPaused() ? new byte[n] : Arrays.copyOf(buf, n), timeUs);
            }
        } catch (Exception ignored) {
        } finally {
            if (rec != null) {
                try {
                    rec.stop();
                } catch (IllegalStateException ignored) {
                }
                rec.release();
            }
        }
    }

    private void stopAudio() {
        audioRunning = false;
        if (audioThread != null) {
            audioThread.interrupt();
            try {
                audioThread.join(500);
            } catch (InterruptedException ignored) {
            }
            audioThread = null;
        }
    }

    // ---- server ----

    /** The server keeps running; "stop" only pauses the picture so OBS stays connected. */
    private void applyStreamState() {
        startServer();
        MjpegServer sv = server;
        if (sv == null) return;
        sv.setPaused(!streaming);
        if (!streaming) sv.publish(pausedFrame());
    }

    private byte[] pausedFrame() {
        android.graphics.Bitmap bmp = android.graphics.Bitmap.createBitmap(1280, 720, android.graphics.Bitmap.Config.ARGB_8888);
        android.graphics.Canvas c = new android.graphics.Canvas(bmp);
        c.drawColor(0xFF111111);
        android.graphics.Paint p = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);
        p.setColor(0xFFFFFFFF);
        p.setTextSize(72);
        p.setTextAlign(android.graphics.Paint.Align.CENTER);
        c.drawText("Stream pausiert", 640, 380, p);
        java.io.ByteArrayOutputStream bos = new java.io.ByteArrayOutputStream();
        bmp.compress(android.graphics.Bitmap.CompressFormat.JPEG, 85, bos);
        bmp.recycle();
        return bos.toByteArray();
    }

    private void startServer() {
        if (server != null) return;
        try {
            server = new MjpegServer(PORT);
            server.setInfoName(camName);
            server.setVersion(versionName());
            server.setControl(control);
            server.start();
        } catch (Exception e) {
            server = null;
            streaming = false;
            info.setText("Server konnte nicht starten: " + e.getMessage());
        }
    }

    private void stopServer() {
        if (server != null) {
            server.stop();
            server = null;
        }
    }

    // ---- camera ----

    private void buildCamList() {
        try {
            String[] ids = cameraManager.getCameraIdList();
            List<String> listed = Arrays.asList(ids);
            for (String id : ids) {
                CameraCharacteristics ch = cameraManager.getCameraCharacteristics(id);
                Integer facing = ch.get(CameraCharacteristics.LENS_FACING);
                boolean front = facing != null && facing == CameraCharacteristics.LENS_FACING_FRONT;
                boolean back = facing != null && facing == CameraCharacteristics.LENS_FACING_BACK;
                String side = front ? "Front" : (back ? "Rück" : "Extern");
                Cam c = new Cam();
                c.id = id;
                c.front = front;
                c.eq = equivalentMm(ch);
                c.ultra = c.eq > 0 && c.eq < 20;
                c.label = side + " " + id + " (" + describe(ch) + ")";
                c.shortLabel = side + ": " + kindOf(c.eq);
                if (back && cams.stream().noneMatch(x -> x.label.startsWith("Rück"))) camIndex = cams.size();
                cams.add(c);
                if (Build.VERSION.SDK_INT >= 28) {
                    for (String pid : ch.getPhysicalCameraIds()) {
                        if (listed.contains(pid)) continue;
                        Cam p = new Cam();
                        p.id = id;
                        p.front = front;
                        p.eq = equivalentMm(cameraManager.getCameraCharacteristics(pid));
                        p.ultra = p.eq > 0 && p.eq < 20;
                        p.physical = pid;
                        p.label = side + " " + id + "/" + pid + " (" + describe(cameraManager.getCameraCharacteristics(pid)) + ")";
                        p.shortLabel = side + ": " + kindOf(p.eq);
                        cams.add(p);
                    }
                }
            }
        } catch (CameraAccessException ignored) {
        }
        String savedCam = prefs.getString("cam", null);
        if (savedCam != null) {
            for (int i = 0; i < cams.size(); i++) if (cams.get(i).label.equals(savedCam)) camIndex = i;
        }
    }

    private static String kindOf(int eq) {
        if (eq <= 0) return "Kamera";
        return eq < 20 ? "Ultraweitwinkel" : (eq <= 32 ? "Standard" : (eq < 60 ? "leichtes Tele" : "Tele"));
    }

    private static int equivalentMm(CameraCharacteristics ch) {
        float[] fl = ch.get(CameraCharacteristics.LENS_INFO_AVAILABLE_FOCAL_LENGTHS);
        android.util.SizeF sz = ch.get(CameraCharacteristics.SENSOR_INFO_PHYSICAL_SIZE);
        if (fl == null || fl.length == 0 || sz == null) return 0;
        return (int) Math.round(fl[0] * 43.27 / Math.hypot(sz.getWidth(), sz.getHeight()));
    }

    private int findCam(boolean front, boolean ultra) {
        int fallback = -1;
        for (int i = 0; i < cams.size(); i++) {
            Cam c = cams.get(i);
            if (c.front != front || c.ultra != ultra) continue;
            if (ultra || (c.eq > 0 && c.eq < 45 && c.physical == null)) return i;
            if (fallback < 0) fallback = i;
        }
        return fallback;
    }

    private void switchCam(int i) {
        lastSwitch = System.currentTimeMillis();
        camIndex = i;
        sizeIndex = -1;
        saveCamChoice();
        updateCamButton();
        restartCamera();
    }

    /** Remembers the chosen camera (and, per camera, the resolution) for the next start. */
    private void saveCamChoice() {
        if (camIndex < 0 || camIndex >= cams.size()) return;
        prefs.edit().putString("cam", cams.get(camIndex).label).apply();
    }

    private void saveSizeChoice() {
        if (camIndex < 0 || camIndex >= cams.size() || sizeIndex < 0 || sizeIndex >= sizes.size()) return;
        prefs.edit().putString("size_" + cams.get(camIndex).label,
                sizes.get(sizeIndex).getWidth() + "x" + sizes.get(sizeIndex).getHeight()).apply();
    }

    private static String describe(CameraCharacteristics ch) {
        float[] fl = ch.get(CameraCharacteristics.LENS_INFO_AVAILABLE_FOCAL_LENGTHS);
        android.util.SizeF sz = ch.get(CameraCharacteristics.SENSOR_INFO_PHYSICAL_SIZE);
        if (fl == null || fl.length == 0 || sz == null) return "Kamera";
        double diag = Math.hypot(sz.getWidth(), sz.getHeight());
        int eq = (int) Math.round(fl[0] * 43.27 / diag);
        String kind = eq < 20 ? "Ultraweitwinkel" : (eq <= 32 ? "Standard" : (eq < 60 ? "leichtes Tele" : "Tele"));
        return kind + ", ~" + eq + " mm";
    }

    private void restartCamera() {
        closeCamera();
        if (textureView.isAvailable() && handler != null) openCamera();
    }

    private void openCamera() {
        if (checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[]{Manifest.permission.CAMERA, Manifest.permission.RECORD_AUDIO}, REQ_CAMERA);
            return;
        }
        if (camera != null || cameraOpening || handler == null) return;
        try {
            if (cams.isEmpty()) {
                info.setText("Keine Kamera gefunden.");
                return;
            }
            Cam cam = cams.get(camIndex);
            String id = cam.id;
            CameraCharacteristics chars = cameraManager.getCameraCharacteristics(id);
            CameraCharacteristics sizeChars = cam.physical != null
                    ? cameraManager.getCameraCharacteristics(cam.physical) : chars;
            StreamConfigurationMap map = sizeChars.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP);
            readZoomLimits(chars, cam.physical != null);
            loadSizes(map);
            current = sizes.get(sizeIndex);
            fpsRange = chooseFpsRange(chars, map, current);
            fitPreview();
            final int gen = cameraGen;
            cameraOpening = true;
            // callbacks on the UI thread: no race with closeCamera(), and none gets lost when the camera thread ends
            cameraManager.openCamera(id, new CameraDevice.StateCallback() {
                @Override
                public void onOpened(CameraDevice c) {
                    if (gen != cameraGen) {
                        c.close();
                        return;
                    }
                    cameraOpening = false;
                    camera = c;
                    startSession();
                }

                @Override
                public void onDisconnected(CameraDevice c) {
                    c.close();
                    if (gen == cameraGen) cameraFailed("Kamera getrennt");
                }

                @Override
                public void onError(CameraDevice c, int error) {
                    c.close();
                    if (gen == cameraGen) cameraFailed("Kamerafehler " + error);
                }
            }, ui);
        } catch (CameraAccessException | RuntimeException e) {
            cameraFailed("Kamera konnte nicht geöffnet werden: " + e.getMessage());
        }
    }

    /** Releases the camera and tries again: another app may have taken it, or the camera service failed. */
    private void cameraFailed(String why) {
        closeCamera();
        if (handler == null) return;
        pendingZoom = zoom;          // the next attempt keeps the zoom
        info.setText(why + " – neuer Versuch");
        cameraRetryMs = cameraRetryMs == 0 ? 2000 : Math.min(30000, cameraRetryMs * 2);
        ui.postDelayed(cameraRetry, cameraRetryMs);
    }

    private void loadSizes(StreamConfigurationMap map) {
        List<Size> all = new ArrayList<>(Arrays.asList(map.getOutputSizes(ImageFormat.YUV_420_888)));
        List<Size> wide = new ArrayList<>();
        for (Size s : all) {
            if (s.getWidth() <= 3840 && s.getWidth() >= 640 && s.getWidth() * 9 == s.getHeight() * 16) wide.add(s);
        }
        if (wide.isEmpty()) {
            for (Size s : all) if (s.getWidth() <= 3840 && s.getWidth() >= 640) wide.add(s);
        }
        if (wide.isEmpty()) wide = all;
        Collections.sort(wide, (a, b) -> b.getWidth() * b.getHeight() - a.getWidth() * a.getHeight());
        sizes = wide;
        List<String> labels = new ArrayList<>();
        int def = 0;
        for (int i = 0; i < sizes.size(); i++) {
            labels.add(sizes.get(i).getWidth() + " x " + sizes.get(i).getHeight());
            if (sizes.get(i).getWidth() == 1280 && sizes.get(i).getHeight() == 720) def = i;
        }
        if (sizeIndex < 0 || sizeIndex >= sizes.size()) {
            sizeIndex = def;
            String savedSize = prefs.getString("size_" + cams.get(camIndex).label, null);
            if (savedSize != null) {
                for (int i = 0; i < sizes.size(); i++) {
                    if ((sizes.get(i).getWidth() + "x" + sizes.get(i).getHeight()).equals(savedSize)) sizeIndex = i;
                }
            }
        }
        runOnUiThread(this::rebuildSizeButtons);
    }

    private void startSession() {
        try {
            SurfaceTexture st = textureView.getSurfaceTexture();
            // the phone's own view stays at Full HD at most: a larger one next to the large stream is not supported everywhere
            int viewWidth = Math.min(current.getWidth(), 1920);
            st.setDefaultBufferSize(viewWidth, current.getHeight() * viewWidth / current.getWidth());
            Surface preview = new Surface(st);
            reader = ImageReader.newInstance(current.getWidth(), current.getHeight(), ImageFormat.YUV_420_888, ENCODERS + 2);
            reader.setOnImageAvailableListener(r -> {
                Image img = r.acquireLatestImage();
                if (img == null) return;
                camFrames.incrementAndGet();
                MjpegServer sv = server;
                long now = System.currentTimeMillis();
                boolean wanted = sv != null && !sv.isPaused() && (sv.clientCount() > 0 || now - lastIdleFrame > 1000);
                if (!wanted || inflight.get() >= ENCODERS) {
                    img.close();
                    return;
                }
                int rate = camFpsCap;
                if (rate < 30) {
                    long next = FpsPicker.nextDue(frameDue, img.getTimestamp(), rate);
                    if (next < 0) {
                        img.close();
                        return;
                    }
                    frameDue = next;
                }
                inflight.incrementAndGet();
                lastIdleFrame = now;
                final Image frame = img;
                try {
                    encoder.execute(() -> encode(frame));
                } catch (RuntimeException e) {
                    inflight.decrementAndGet();
                    frame.close();
                }
            }, handler);

            final CaptureRequest.Builder rb = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW);
            requestBuilder = rb;
            rb.addTarget(preview);
            rb.addTarget(reader.getSurface());
            applyFocus(rb);
            if (fpsRange != null) rb.set(CaptureRequest.CONTROL_AE_TARGET_FPS_RANGE, fpsRange);
            applyZoom(rb);

            Cam cam = cams.get(camIndex);
            final int gen = cameraGen;
            CameraCaptureSession.StateCallback cb = new CameraCaptureSession.StateCallback() {
                        @Override
                        public void onConfigured(CameraCaptureSession s) {
                            if (gen != cameraGen) return;
                            session = s;
                            try {
                                s.setRepeatingRequest(rb.build(), null, handler);
                                cameraRetryMs = 0;
                            } catch (CameraAccessException | IllegalStateException e) {
                                cameraFailed("Kamera-Session fehlgeschlagen");
                            }
                        }

                        @Override
                        public void onConfigureFailed(CameraCaptureSession s) {
                            if (gen != cameraGen) return;
                            if (current.getWidth() > 1920) {      // this camera cannot do it after all: back to the default
                                prefs.edit().remove("size_" + cams.get(camIndex).label).apply();
                                sizeIndex = -1;
                                restartCamera();
                                return;
                            }
                            cameraFailed("Kamera-Session fehlgeschlagen");
                        }
                    };
            if (cam.physical != null && Build.VERSION.SDK_INT >= 28) {
                android.hardware.camera2.params.OutputConfiguration o1 =
                        new android.hardware.camera2.params.OutputConfiguration(preview);
                android.hardware.camera2.params.OutputConfiguration o2 =
                        new android.hardware.camera2.params.OutputConfiguration(reader.getSurface());
                o1.setPhysicalCameraId(cam.physical);
                o2.setPhysicalCameraId(cam.physical);
                camera.createCaptureSession(new android.hardware.camera2.params.SessionConfiguration(
                        android.hardware.camera2.params.SessionConfiguration.SESSION_REGULAR,
                        Arrays.asList(o1, o2), ui::post, cb));
            } else {
                camera.createCaptureSession(Arrays.asList(preview, reader.getSurface()), cb, ui);
            }
            updateInfo();
        } catch (CameraAccessException | RuntimeException e) {
            cameraFailed("Fehler: " + e.getMessage());
        }
    }

    /**
     * A camera time stamp on the clock of MjpegServer.nowUs(). Depending on the phone, cameras count either that clock
     * or System.nanoTime() (which stands still while the phone sleeps); the closer one is taken.
     */
    private static long captureUs(long sensorNs) {
        long boot = android.os.SystemClock.elapsedRealtimeNanos(), mono = System.nanoTime();
        if (Math.abs(boot - sensorNs) > Math.abs(mono - sensorNs)) sensorNs += boot - mono;
        return sensorNs / 1000;
    }

    /** Runs on an encoder thread: converts one camera image to JPEG and hands it to the server. */
    private void encode(Image image) {
        Image img = image;
        try {
            final int w = img.getWidth(), h = img.getHeight();
            final long ts = img.getTimestamp();
            Image.Plane[] p = img.getPlanes();
            byte[] nv21 = Nv21.convert(w, h,
                    p[0].getBuffer(), p[0].getRowStride(),
                    p[1].getBuffer(), p[1].getRowStride(), p[1].getPixelStride(),
                    p[2].getBuffer(), p[2].getRowStride(), p[2].getPixelStride(),
                    scratch.get());
            img.close();
            img = null;
            java.io.ByteArrayOutputStream bos = new java.io.ByteArrayOutputStream(w * h / 4);
            new android.graphics.YuvImage(nv21, ImageFormat.NV21, w, h, null)
                    .compressToJpeg(new Rect(0, 0, w, h), quality.quality(), bos);
            byte[] jpg = TiltTag.embed(bos.toByteArray(), tiltRoll, tiltPitch, tiltX, tiltY);
            MjpegServer cur = server;
            if (cur == null) return;
            synchronized (publishLock) {
                if (ts <= lastPublishedTs) return;   // an older frame that finished late
                lastPublishedTs = ts;
                cur.publish(jpg, captureUs(ts));
            }
            lastJpegSize = jpg.length;
            sentFrames.incrementAndGet();
        } catch (Exception ignored) {
            // the reader can be closed while a frame is still being converted
        } finally {
            if (img != null) {
                try {
                    img.close();
                } catch (Exception ignored) {
                }
            }
            inflight.decrementAndGet();
        }
    }

    private void closeCamera() {
        cameraGen++;
        cameraOpening = false;
        ui.removeCallbacks(cameraRetry);
        requestBuilder = null;
        if (session != null) {
            session.close();
            session = null;
        }
        if (camera != null) {
            camera.close();
            camera = null;
        }
        if (reader != null) {
            reader.close();
            reader = null;
        }
    }

    // ---- zoom ----

    /** The camera's frame rate range: up to the chosen limit, and not more than the stream size can deliver. */
    private android.util.Range<Integer> chooseFpsRange(CameraCharacteristics chars, StreamConfigurationMap map, Size size) {
        android.util.Range<Integer>[] ranges = chars.get(CameraCharacteristics.CONTROL_AE_AVAILABLE_TARGET_FPS_RANGES);
        if (ranges == null || ranges.length == 0) return null;
        int cap = camFpsCap >= 60 ? 60 : 30;
        try {
            int m = FpsPicker.maxFps(map.getOutputMinFrameDuration(ImageFormat.YUV_420_888, size));
            if (m > 0) cap = Math.min(cap, m);
            int mp = FpsPicker.maxFps(map.getOutputMinFrameDuration(SurfaceTexture.class, size));
            if (mp > 0) cap = Math.min(cap, mp);
        } catch (Exception ignored) {
        }
        int[][] pairs = new int[ranges.length][];
        for (int i = 0; i < ranges.length; i++) {
            pairs[i] = new int[]{ranges[i].getLower(), ranges[i].getUpper()};
        }
        int[] p = FpsPicker.pick(pairs, cap);
        return p == null ? null : new android.util.Range<>(p[0], p[1]);
    }

    private void setCamFps(int cap) {
        boolean cameraRateChanges = (cap >= 60) != (camFpsCap >= 60);
        camFpsCap = cap;
        prefs.edit().putInt("camfps", cap).apply();
        updateCamFpsButton();
        if (cameraRateChanges) restartCamera();
    }

    private void updateCamFpsButton() {
        camFpsButton.setText("Kamera-Bildrate: " + (camFpsCap >= 60 ? "bis 60 FPS" : camFpsCap + " FPS") + "  \u25BE");
    }

    private void readZoomLimits(CameraCharacteristics chars, boolean physical) {
        fpsRange = null;
        Integer so = chars.get(CameraCharacteristics.SENSOR_ORIENTATION);
        if (so != null) sensorOrientation = so;
        sensorRect = chars.get(CameraCharacteristics.SENSOR_INFO_ACTIVE_ARRAY_SIZE);
        afModes = chars.get(CameraCharacteristics.CONTROL_AF_AVAILABLE_MODES);
        Integer mr = chars.get(CameraCharacteristics.CONTROL_MAX_REGIONS_AF);
        maxAfRegions = mr != null ? mr : 0;
        minZoom = 1f;
        maxZoom = 1f;
        if (Build.VERSION.SDK_INT >= 30) {
            android.util.Range<Float> r = chars.get(CameraCharacteristics.CONTROL_ZOOM_RATIO_RANGE);
            if (r != null) {
                minZoom = r.getLower();
                maxZoom = r.getUpper();
            }
        } else {
            Float max = chars.get(CameraCharacteristics.SCALER_AVAILABLE_MAX_DIGITAL_ZOOM);
            if (max != null) maxZoom = max;
        }
        if (physical) minZoom = Math.max(minZoom, 1f);
        zoom = Math.max(minZoom, 1f);
        if (pendingZoom > 0f) {
            zoom = Math.max(minZoom, Math.min(maxZoom, pendingZoom));
            pendingZoom = 0f;
        }
        runOnUiThread(() -> {
            zoomBar.setEnabled(maxZoom > minZoom);
            updateZoomUi();
        });
    }

    private int[] afModes;
    private int maxAfRegions;

    private boolean hasAfMode(int mode) {
        if (afModes == null) return false;
        for (int m : afModes) if (m == mode) return true;
        return false;
    }

    /**
     * Focus for a webcam: continuous video autofocus (it moves slowly and does not hunt like the photo mode, whose
     * pumping makes the picture look as if it grew and shrank) and always measured on the middle of the picture.
     */
    private void applyFocus(CaptureRequest.Builder rb) {
        if (hasAfMode(CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_VIDEO)) {
            rb.set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_VIDEO);
        } else if (hasAfMode(CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE)) {
            rb.set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE);
        } else {
            return;                         // fixed focus: nothing to set
        }
        if (maxAfRegions > 0 && sensorRect != null) {
            // the middle fifth in both directions (the region is given in the active array, which is centred like the picture)
            int w = sensorRect.width(), h = sensorRect.height();
            rb.set(CaptureRequest.CONTROL_AF_REGIONS, new android.hardware.camera2.params.MeteringRectangle[]{
                    new android.hardware.camera2.params.MeteringRectangle(w * 2 / 5, h * 2 / 5, w / 5, h / 5,
                            android.hardware.camera2.params.MeteringRectangle.METERING_WEIGHT_MAX)});
        }
    }

    private void applyZoom(CaptureRequest.Builder rb) {
        if (Build.VERSION.SDK_INT >= 30) {
            rb.set(CaptureRequest.CONTROL_ZOOM_RATIO, zoom);
        } else if (sensorRect != null) {
            int w = Math.round(sensorRect.width() / zoom), h = Math.round(sensorRect.height() / zoom);
            int x = sensorRect.centerX() - w / 2, y = sensorRect.centerY() - h / 2;
            rb.set(CaptureRequest.SCALER_CROP_REGION, new Rect(x, y, x + w, y + h));
        }
    }

    private void setZoom(float z) {
        zoom = Math.max(minZoom, Math.min(maxZoom, z));
        updateZoomUi();
        final CaptureRequest.Builder rb = requestBuilder;
        final CameraCaptureSession s = session;
        final Handler h = handler;
        if (rb == null || s == null || h == null) return;
        applyZoom(rb);
        h.post(() -> {
            try {
                s.setRepeatingRequest(rb.build(), null, h);
            } catch (CameraAccessException | IllegalStateException ignored) {
            }
        });
    }

    private void updateZoomUi() {
        zoomLabel.setText(String.format(java.util.Locale.US, "Zoom: %.1fx (mit zwei Fingern im Bild)", zoom));
        if (maxZoom > minZoom) zoomBar.setProgress(Math.round((zoom - minZoom) / (maxZoom - minZoom) * 1000));
    }

    // ---- UI helpers ----

    /**
     * Sets the size only when it differs. fitPreview() runs after every layout pass; setting the layout parameters each
     * time would ask for the next pass and keep the screen laying itself out without end.
     */
    private static void sizeCentered(View v, int w, int h) {
        android.view.ViewGroup.LayoutParams p = v.getLayoutParams();
        if (p instanceof FrameLayout.LayoutParams && p.width == w && p.height == h
                && ((FrameLayout.LayoutParams) p).gravity == Gravity.CENTER) return;
        v.setLayoutParams(new FrameLayout.LayoutParams(w, h, Gravity.CENTER));
    }

    private void fitPreview() {
        if (current == null || previewBox.getWidth() == 0) return;
        // the picture is shown the way the screen is turned: tall on a tall screen
        int rot = getWindowManager().getDefaultDisplay().getRotation();
        boolean turned = rot == Surface.ROTATION_90 || rot == Surface.ROTATION_270;
        boolean sideways = sensorOrientation % 180 != 0;       // the sensor lies across the phone's natural position
        float ar = sideways != turned ? (float) current.getHeight() / current.getWidth()
                : (float) current.getWidth() / current.getHeight();
        int w = previewBox.getWidth(), h = previewBox.getHeight();
        int tw = w, th = Math.round(w / ar);
        if (th > h) {
            th = h;
            tw = Math.round(h * ar);
        }
        sizeCentered(textureView, tw, th);
        if (crossView != null) sizeCentered(crossView, tw, th);
        if (levelView != null) sizeCentered(levelView, tw, th);
        // TextureView shows the camera upright for the natural position of the phone; turn it with the screen
        Matrix m = new Matrix();
        float cx = tw / 2f, cy = th / 2f;
        if (turned) {
            m.setScale((float) th / tw, (float) tw / th, cx, cy);
            m.postRotate(90 * (rot - 2), cx, cy);
        } else if (rot == Surface.ROTATION_180) {
            m.setRotate(180, cx, cy);
        }
        textureView.setTransform(m);
    }

    private void updateInfo() {
        playView.streaming = streaming;
        playView.invalidate();
        if (!streaming) {
            info.setText("Stream pausiert");
            info.setTextColor(0xFFFFAB91);
            urlView.setText("");
            nameView.setText("");
            return;
        }
        info.setText("Stream läuft");
        info.setTextColor(0xFF69F0AE);
        urlView.setText(addressText());
    }

    private static final String BSN = "\n";
    private static final String Q = "\"";

    private void showFixedIpHelp() {
        String ip = localIp();
        String net = ip == null ? "192.168.1" : ip.substring(0, ip.lastIndexOf('.'));
        TextView body = text("Damit sich die Adresse in OBS nie ändert, bekommt jedes Handy eine feste IP. "
                        + "Die Menünamen unterscheiden sich je nach Hersteller."
                        + BSN + BSN + "VARIANTE A: im Router (empfohlen)"
                        + BSN + "1. Handy: Einstellungen > WLAN > dein Netz antippen > Datenschutz bzw. MAC-Adresstyp"
                        + " auf " + Q + "Geräte-MAC verwenden" + Q + " stellen, WLAN kurz aus- und einschalten."
                        + BSN + "2. Im Router anmelden (FRITZ!Box: fritz.box, sonst oft 192.168.0.1 oder 192.168.1.1)."
                        + BSN + "3. Das Handy in der Geräteliste suchen. FRITZ!Box: Heimnetz > Netzwerk > Gerät > Bearbeiten >"
                        + " " + Q + "Diesem Netzwerkgerät immer die gleiche IPv4-Adresse zuweisen" + Q + "."
                        + " Andere Router: " + Q + "DHCP-Reservierung" + Q + " oder " + Q + "Static Lease" + Q + "."
                        + BSN + "4. Speichern, am Handy WLAN aus- und einschalten, neue IP oben im Menü prüfen."
                        + BSN + BSN + "VARIANTE B: direkt am Handy"
                        + BSN + "1. Einstellungen > WLAN > dein Netz antippen > Erweitert (oder Stift-Symbol)."
                        + BSN + "2. IP-Einstellungen auf " + Q + "Statisch" + Q + " stellen."
                        + BSN + "3. IP-Adresse: z. B. " + net + ".50 (die ersten drei Zahlen wie dein Netz, die letzte frei"
                        + " zwischen 2 und 254, für jedes Handy eine andere und nicht im automatischen Bereich des Routers,"
                        + " z. B. ab .50 aufwärts)."
                        + BSN + "4. Gateway bzw. Router: die Adresse deines Routers, meist " + net + ".1."
                        + BSN + "5. Netzwerkpräfixlänge: 24. DNS: ebenfalls die Router-Adresse oder 8.8.8.8."
                        + BSN + "6. Speichern. Danach die neue Adresse in OBS eintragen."
                        + BSN + BSN + "Tipp: Beschrifte jedes Handy mit seiner IP, damit du die Kameras in OBS zuordnen kannst.", 14, 0xFFFFFFFF);
        showSheet("Feste IP-Adresse einrichten", body, null, null);
    }

    private String versionName() {
        try {
            return getPackageManager().getPackageInfo(getPackageName(), 0).versionName;
        } catch (Exception e) {
            return "";
        }
    }

    private String versionText() {
        try {
            android.content.pm.PackageInfo pi = getPackageManager().getPackageInfo(getPackageName(), 0);
            long code = Build.VERSION.SDK_INT >= 28 ? pi.getLongVersionCode() : pi.versionCode;
            return "Guckerl Version " + pi.versionName + " (Build " + code + ")";
        } catch (Exception e) {
            return "Guckerl";
        }
    }

    private void showHelp() {
        String ip = localIp();
        String base = "http://" + (ip == null ? "<WLAN-IP>" : ip) + ":" + PORT;
        int w = current != null ? current.getWidth() : 1280;
        int h = current != null ? current.getHeight() : 720;
        TextView body = text(versionText() + BSN + BSN + "Handy und PC müssen im selben WLAN sein."
                        + BSN + BSN + "1. In OBS unter " + Q + "Quellen" + Q + " auf + tippen und " + Q + "Browser" + Q + " wählen."
                        + BSN + "2. Bei " + Q + "URL" + Q + " eintragen:" + BSN + base + "/"
                        + BSN + "3. Breite " + w + " und Höhe " + h + " eintragen, mit OK bestätigen."
                        + BSN + BSN + "Für den Ton in der Quelle " + Q + "Audio über OBS steuern" + Q + " aktivieren."
                        + BSN + BSN + "Alternative nur Bild: Medienquelle, " + Q + "Lokale Datei" + Q + " aus, Eingabe " + base + "/video"
                        + BSN + BSN + "Feste Namen statt IP: Im Men\u00FC " + Q + "PC-Programm senden" + Q
                        + " ausw\u00E4hlen und die Datei per Mail oder Messenger an den PC schicken."
                        + BSN + BSN + "USB-Kabel: Am Handy USB-Tethering einschalten (Einstellungen > Netzwerk > Hotspot und Tethering)."
                        + " Das Hilfsprogramm am PC schaltet dann automatisch zwischen USB und WLAN um."
                        + BSN + BSN + "Display: Sobald jemand zuschaut, wird der Bildschirm nach kurzer Zeit schwarz und so dunkel wie m\u00F6glich."
                        + " Antippen weckt ihn. Das spart Strom und Hitze; die App streamt weiter."
                        + " Der Button \"Bildschirm\" im Men\u00FC schaltet bei jedem Tippen weiter: an und abgedunkelt, dauerhaft hell,"
                        + " oder der Bildschirm darf ausgehen (dann pausiert die Kamera)."
                        + (kiosk ? "" : BSN + BSN + "Neustart: Mit dem Schalter \"Autostart\" im Men\u00FC \u00F6ffnet sich Guckerl nach"
                        + " dem Einschalten des Handys von selbst und sendet. Android braucht daf\u00FCr einmalig die Erlaubnis"
                        + " \u201E\u00DCber anderen Apps einblenden\u201C. Mit PIN oder Muster startet Guckerl erst nach dem Entsperren.")
                        + BSN + BSN + "Wasserwaage (waagerechte Linie): Im Men\u00FC ein- und ausschaltbar. Die Linie bleibt waagerecht, egal wie du das Handy neigst oder"
                        + " drehst, mit Neigung und Verdrehung als Zahl. So richtest du die Kamera gerade aus. Die Linie erscheint nur hier und im"
                        + " Hilfsprogramm, nicht im Strom f\u00FCr OBS."
                        + " Liegt das Handy fast flach, zeigt sein Bildschirm statt der Linie einen Kreis mit einer Blase: Sie wandert zur"
                        + " h\u00F6heren Seite. Ist sie in der Mitte und gr\u00FCn, liegt das Handy waagerecht. Das PC-Programm zeigt"
                        + " denselben Kreis.", 14, 0xFFFFFFFF);
        showSheet("Mit OBS verbinden", body, "Feste IP-Adresse", this::showFixedIpHelp);
    }

    /** One line per connection of the phone: WLAN, hotspot, USB or cable. */
    private String addressText() {
        StringBuilder sb = new StringBuilder();
        try {
            for (NetworkInterface ni : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!ni.isUp() || ni.isLoopback()) continue;
                String n = ni.getName().toLowerCase(java.util.Locale.ROOT);
                String label;
                if (n.startsWith("rndis") || n.startsWith("ncm") || n.startsWith("usb")) label = "USB";
                else if (n.startsWith("wlan0")) label = "WLAN";
                else if (n.startsWith("wlan") || n.startsWith("ap") || n.startsWith("swlan")) label = "Hotspot";
                else if (n.startsWith("eth")) label = "LAN";
                else continue;
                for (InetAddress a : Collections.list(ni.getInetAddresses())) {
                    if (a instanceof Inet4Address && a.isSiteLocalAddress()) {
                        if (sb.length() > 0) sb.append('\n');
                        sb.append(label).append(": http://").append(a.getHostAddress()).append(':').append(PORT).append('/');
                    }
                }
            }
        } catch (Exception ignored) {
        }
        return sb.length() == 0 ? "Kein Netzwerk gefunden" : sb.toString();
    }

    private static String localIp() {
        try {
            for (NetworkInterface ni : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!ni.isUp() || ni.isLoopback()) continue;
                for (InetAddress a : Collections.list(ni.getInetAddresses())) {
                    if (a instanceof Inet4Address && a.isSiteLocalAddress()) return a.getHostAddress();
                }
            }
        } catch (Exception ignored) {
        }
        return null;
    }
}
