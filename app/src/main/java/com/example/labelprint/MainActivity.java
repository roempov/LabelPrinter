package com.example.labelprint;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothSocket;
import android.content.Intent;
import android.content.SharedPreferences;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Rect;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Build;
import android.os.Bundle;
import android.text.InputFilter;
import android.view.inputmethod.EditorInfo;
import android.view.Gravity;
import android.view.View;
import android.view.WindowInsets;
import android.view.inputmethod.InputMethodManager;
import android.content.Context;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;

import java.io.OutputStream;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;
import java.util.Set;
import java.util.UUID;

public class MainActivity extends Activity {
    private static final int REQUEST_CONNECT = 20;
    private static final int REQUEST_ENABLE = 21;
    private static final int PAPER_DOTS = 384; // Typical printable width for 58 mm, 203 dpi printers.
    private static final int DOTS_PER_MM = 8; // Approximate at 203 dpi.
    private static final int DEFAULT_FEED_MM = 4;
    private static final int MAX_FEED_MM = 15;
    private static final int DEFAULT_GAP_MM = 5;
    private static final int MAX_GAP_MM = 15;
    private static final int FINAL_JOB_FEED_MM = 8; // Blank tail added to the last label so it clears the tear bar.
    private static final int DEFAULT_DARKNESS_PERCENT = 20;
    private static final UUID SPP_UUID = UUID.fromString("00001101-0000-1000-8000-00805F9B34FB");
    private static final byte[] PRINTER_RESET = {0x1B, 0x40};
    private static final byte[] PRINTER_CENTER = {0x1B, 0x61, 0x01};
    private final Paint labelPaint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final Rect textBounds = new Rect();
    private SharedPreferences preferences;
    private Typeface boldType;
    private Typeface regularType;
    private int[] pixelScratch;
    private byte[] inkScratch;
    private byte[] horizontalScratch;
    private byte[] coverageScratch;
    private BluetoothAdapter bluetooth;
    private BluetoothDevice selectedDevice;
    private EditText input;
    private TextView deviceLabel;
    private TextView statusLabel;
    private TextView preview;
    private TextView feedLabel;
    private TextView gapLabel;
    private TextView darknessLabel;
    private Button connectButton;
    private Button printButton;
    private Button feedButton;
    private SeekBar darknessSeekBar;
    private int feedMm = DEFAULT_FEED_MM;
    private int gapMm = DEFAULT_GAP_MM;
    private int darknessPercent = 50;
    private boolean bold = true;
    private boolean printing = false;
    private volatile boolean cancelRequested = false;
    private volatile BluetoothSocket activeSocket;
    private Thread printThread;
    private Runnable pendingBluetoothAction;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        bluetooth = BluetoothAdapter.getDefaultAdapter();
        preferences = getPreferences(MODE_PRIVATE);
        boldType = Typeface.create("sans-serif", Typeface.BOLD);
        regularType = Typeface.create("sans-serif", Typeface.NORMAL);
        labelPaint.setColor(Color.BLACK);
        if(preferences.getInt("blank_feed_control_version",0)<2) {
            feedMm=DEFAULT_FEED_MM;
            preferences.edit().putInt("blank_feed_mm",DEFAULT_FEED_MM).putInt("blank_feed_control_version",2).apply();
        } else feedMm=Math.max(0,Math.min(MAX_FEED_MM,preferences.getInt("blank_feed_mm",DEFAULT_FEED_MM)));
        if(preferences.getInt("label_gap_control_version",0)<1) {
            gapMm=DEFAULT_GAP_MM;
            preferences.edit().putInt("label_gap_mm",DEFAULT_GAP_MM).putInt("label_gap_control_version",1).apply();
        } else gapMm=Math.max(0,Math.min(MAX_GAP_MM,preferences.getInt("label_gap_mm",DEFAULT_GAP_MM)));
        bold = preferences.getBoolean("bold", true);
        darknessPercent = preferences.getInt("darkness_percent", DEFAULT_DARKNESS_PERCENT);
        if(preferences.getInt("bold_darkness_version",0)<2) {
            if(bold) darknessPercent=DEFAULT_DARKNESS_PERCENT;
            preferences.edit().putInt("bold_darkness_version",2).putInt("darkness_percent",darknessPercent).apply();
        }
        buildScreen();
        if (bluetooth == null) setStatus("This phone does not support Bluetooth.");
        else if (Build.VERSION.SDK_INT >= 31 && checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[]{Manifest.permission.BLUETOOTH_CONNECT}, REQUEST_CONNECT);
        } else restoreDevice();
    }

    private void buildScreen() {
        int ink = Color.rgb(31, 42, 38), muted = Color.rgb(104, 113, 107), green = Color.rgb(29, 107, 85);
        LinearLayout page = new LinearLayout(this); page.setOrientation(LinearLayout.VERTICAL); page.setPadding(dp(16), dp(10), dp(16), dp(8)); page.setBackgroundColor(Color.rgb(246,244,239));
        page.setOnApplyWindowInsetsListener((view, insets) -> {
            int left, top, right, bottom;
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets bars=insets.getInsets(WindowInsets.Type.systemBars());
                left=bars.left; top=bars.top; right=bars.right; bottom=bars.bottom;
            } else {
                left=insets.getSystemWindowInsetLeft(); top=insets.getSystemWindowInsetTop();
                right=insets.getSystemWindowInsetRight(); bottom=insets.getSystemWindowInsetBottom();
            }
            view.setPadding(dp(16)+left, dp(10)+top, dp(16)+right, dp(8)+bottom);
            return insets;
        });
        ScrollView scroll = new ScrollView(this); scroll.setFillViewport(true);
        LinearLayout body = new LinearLayout(this); body.setOrientation(LinearLayout.VERTICAL);
        TextView title = new TextView(this); title.setText("Label Printer"); title.setTextSize(23); title.setTypeface(Typeface.DEFAULT, Typeface.BOLD); title.setTextColor(ink);
        LinearLayout.LayoutParams titleParams=new LinearLayout.LayoutParams(-1,-2); titleParams.setMargins(0,0,0,dp(8)); body.addView(title,titleParams);

        deviceLabel = new TextView(this); deviceLabel.setText("No printer selected"); deviceLabel.setTextSize(14); deviceLabel.setTextColor(ink); body.addView(deviceLabel);
        connectButton = new Button(this); connectButton.setText("Choose paired printer"); connectButton.setOnClickListener(v -> choosePrinter()); body.addView(connectButton);

        TextView inputTitle = new TextView(this); inputTitle.setText("LABELS"); inputTitle.setTextSize(12); inputTitle.setTextColor(muted); inputTitle.setPadding(0,dp(10),0,dp(4)); body.addView(inputTitle);
        input = new EditText(this); input.setSingleLine(true); input.setInputType(android.text.InputType.TYPE_CLASS_TEXT | android.text.InputType.TYPE_TEXT_FLAG_CAP_CHARACTERS | android.text.InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS); input.setTextSize(20); input.setTypeface(Typeface.DEFAULT, Typeface.BOLD); input.setFilters(new InputFilter[]{new InputFilter.AllCaps(), new InputFilter.LengthFilter(250)}); input.setImeOptions(EditorInfo.IME_ACTION_GO); input.setHint("Enter here"); input.setHintTextColor(muted);
        GradientDrawable inputBackground=new GradientDrawable(); inputBackground.setColor(Color.WHITE); inputBackground.setCornerRadius(dp(10)); inputBackground.setStroke(dp(1),Color.rgb(210,216,211)); input.setBackground(inputBackground); input.setPadding(dp(14),dp(10),dp(14),dp(10));
        LinearLayout.LayoutParams inputParams=new LinearLayout.LayoutParams(-1,dp(54)); inputParams.setMargins(0,0,0,dp(4)); body.addView(input,inputParams);
        TextView hint = new TextView(this); hint.setText("Separate labels with spaces. Each item prints on its own label."); hint.setTextSize(12); hint.setTextColor(muted); body.addView(hint);

        Switch boldSwitch = new Switch(this); boldSwitch.setText("Bold"); boldSwitch.setTextColor(ink); boldSwitch.setChecked(bold); body.addView(boldSwitch);
        boldSwitch.setOnCheckedChangeListener((button, checked) -> {
            bold = checked;
            if(checked) {
                darknessPercent=DEFAULT_DARKNESS_PERCENT;
                if(darknessSeekBar!=null) darknessSeekBar.setProgress(DEFAULT_DARKNESS_PERCENT);
            }
            if(darknessSeekBar!=null) darknessSeekBar.setEnabled(checked);
            updatePreviewTypeface(); updateDarknessLabel();
            android.content.SharedPreferences.Editor edit=preferences.edit().putBoolean("bold",bold);
            if(checked) edit.putInt("darkness_percent",DEFAULT_DARKNESS_PERCENT);
            edit.apply();
        });

        preview = new TextView(this); preview.setText(""); preview.setTextSize(42); preview.setSingleLine(true); preview.setTypeface(bold ? boldType : regularType); preview.setTextColor(Color.BLACK); preview.setGravity(Gravity.CENTER); preview.setBackgroundColor(Color.WHITE); preview.setMinHeight(dp(90)); preview.setElevation(dp(1));
        LinearLayout.LayoutParams previewParams = new LinearLayout.LayoutParams(-1, dp(112)); previewParams.setMargins(0,dp(8),0,dp(6)); body.addView(preview, previewParams);
        input.addTextChangedListener(new android.text.TextWatcher() {
            public void beforeTextChanged(CharSequence s,int st,int count,int after) {}
            public void onTextChanged(CharSequence s,int st,int before,int count) { preview.setText(s.toString()); }
            public void afterTextChanged(android.text.Editable e) {}
        });
        input.setOnEditorActionListener((view, actionId, event) -> {
            if (actionId == EditorInfo.IME_ACTION_GO || actionId == EditorInfo.IME_ACTION_DONE) { printCustom(); return true; }
            return false;
        });

        gapLabel = new TextView(this); gapLabel.setTextSize(12); gapLabel.setTextColor(muted); gapLabel.setPadding(0,dp(5),0,0); body.addView(gapLabel);
        SeekBar gapSeekBar = new SeekBar(this); gapSeekBar.setMax(MAX_GAP_MM); gapSeekBar.setProgress(gapMm); body.addView(gapSeekBar);
        updateGapLabel();
        gapSeekBar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar seekBar, int progress, boolean fromUser) {
                gapMm=progress; updateGapLabel();
            }
            @Override public void onStartTrackingTouch(SeekBar seekBar) {}
            @Override public void onStopTrackingTouch(SeekBar seekBar) {
                preferences.edit().putInt("label_gap_mm", gapMm).apply();
            }
        });

        feedLabel = new TextView(this); feedLabel.setTextSize(12); feedLabel.setTextColor(muted); feedLabel.setPadding(0,dp(6),0,0); body.addView(feedLabel);
        SeekBar feedSeekBar = new SeekBar(this); feedSeekBar.setMax(MAX_FEED_MM); feedSeekBar.setProgress(feedMm); body.addView(feedSeekBar);
        TextView feedHint = new TextView(this); feedHint.setText("Auto feed: 4 mm after printing. Slider sets extra manual feed."); feedHint.setTextSize(12); feedHint.setTextColor(muted); body.addView(feedHint);
        updateFeedLabel();
        feedSeekBar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar seekBar, int progress, boolean fromUser) {
                feedMm = progress; updateFeedLabel();
            }
            @Override public void onStartTrackingTouch(SeekBar seekBar) {}
            @Override public void onStopTrackingTouch(SeekBar seekBar) {
                preferences.edit().putInt("blank_feed_mm", feedMm).apply();
            }
        });

        darknessLabel = new TextView(this); darknessLabel.setTextSize(12); darknessLabel.setTextColor(muted); darknessLabel.setPadding(0,dp(6),0,0); body.addView(darknessLabel);
        darknessSeekBar = new SeekBar(this); darknessSeekBar.setMax(100); darknessSeekBar.setProgress(darknessPercent); body.addView(darknessSeekBar);
        darknessSeekBar.setEnabled(bold);
        TextView darknessHint = new TextView(this); darknessHint.setText("Move right to thicken strokes; move left to use fewer black dots."); darknessHint.setTextSize(12); darknessHint.setTextColor(muted); body.addView(darknessHint);
        updateDarknessLabel();
        darknessSeekBar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override public void onProgressChanged(SeekBar seekBar, int progress, boolean fromUser) {
                darknessPercent = progress; updateDarknessLabel();
            }
            @Override public void onStartTrackingTouch(SeekBar seekBar) {}
            @Override public void onStopTrackingTouch(SeekBar seekBar) {
                preferences.edit().putInt("darkness_percent", darknessPercent).apply();
            }
        });

        statusLabel = new TextView(this); statusLabel.setText("Pair your printer in Android Bluetooth settings first."); statusLabel.setTextSize(12); statusLabel.setTextColor(muted); statusLabel.setGravity(Gravity.CENTER); statusLabel.setPadding(0,dp(2),0,dp(2));
        scroll.addView(body); page.addView(scroll, new LinearLayout.LayoutParams(-1,0,1));
        LinearLayout actionRow=new LinearLayout(this); actionRow.setOrientation(LinearLayout.HORIZONTAL);
        feedButton = new Button(this); feedButton.setText("Feed paper"); feedButton.setOnClickListener(v -> feedBlankPaper());
        printButton = new Button(this); printButton.setText("Print labels"); printButton.setTextColor(Color.WHITE); printButton.setBackgroundTintList(android.content.res.ColorStateList.valueOf(green)); printButton.setOnClickListener(v -> { if(printing) cancelCurrentJob(); else printCustom(); });
        actionRow.addView(feedButton,new LinearLayout.LayoutParams(0,dp(48),1));
        actionRow.addView(printButton,new LinearLayout.LayoutParams(0,dp(48),1));
        page.addView(actionRow);
        page.addView(statusLabel);
        setContentView(page);
        page.requestApplyInsets();
    }

    private int dp(float value) { return (int)(value * getResources().getDisplayMetrics().density + 0.5f); }
    private void updateFeedLabel() { if (feedLabel != null) feedLabel.setText("BLANK FEED LENGTH · " + feedMm + " mm"); }
    private void updateGapLabel() { if (gapLabel != null) gapLabel.setText("GAP BETWEEN LABELS · " + gapMm + " mm"); }
    private void updateDarknessLabel() { if (darknessLabel != null) darknessLabel.setText("TEXT DARKNESS · " + darknessPercent + "%"); }
    private void updatePreviewTypeface() { if (preview != null) preview.setTypeface(bold ? boldType : regularType); }
    private void setStatus(String message) { if (statusLabel != null) statusLabel.setText(message); }
    private boolean hasConnectPermission() {
        return Build.VERSION.SDK_INT < 31 || checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT) == PackageManager.PERMISSION_GRANTED;
    }
    @Override public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(requestCode, permissions, results);
        if (requestCode == REQUEST_CONNECT && results.length > 0 && results[0] == PackageManager.PERMISSION_GRANTED) {
            restoreDevice();
            Runnable action=pendingBluetoothAction; pendingBluetoothAction=null;
            if(action!=null) action.run();
        } else if (requestCode == REQUEST_CONNECT) {
            pendingBluetoothAction=null;
            setStatus("Allow Nearby devices to connect to a Bluetooth printer.");
        }
    }
    @Override protected void onDestroy() {
        cancelRequested=true;
        closeActiveSocket();
        if(printThread!=null) printThread.interrupt();
        super.onDestroy();
    }
    private void closeActiveSocket() {
        BluetoothSocket socket=activeSocket;
        activeSocket=null;
        if(socket!=null) try { socket.close(); } catch(Exception ignored) {}
    }
    private void cancelCurrentJob() {
        cancelRequested=true;
        setStatus("Stopping print job…");
        closeActiveSocket();
        if(printThread!=null) printThread.interrupt();
    }
    private void restoreDevice() {
        if (bluetooth == null || !hasConnectPermission()) return;
        String address = preferences.getString("printer_address", null);
        if (address != null) try { selectedDevice = bluetooth.getRemoteDevice(address); updateDeviceLabel(); } catch (IllegalArgumentException ignored) { }
    }
    private void updateDeviceLabel() {
        if (selectedDevice == null) deviceLabel.setText("No printer selected");
        else try { deviceLabel.setText("Printer: " + selectedDevice.getName()); } catch (SecurityException e) { deviceLabel.setText("Printer selected"); }
    }
    private void choosePrinter() {
        if (bluetooth == null) { setStatus("Bluetooth is not available on this phone."); return; }
        if (!hasConnectPermission()) { pendingBluetoothAction=this::choosePrinter; requestPermissions(new String[]{Manifest.permission.BLUETOOTH_CONNECT}, REQUEST_CONNECT); return; }
        if (!bluetooth.isEnabled()) {
            try { startActivityForResult(new Intent(BluetoothAdapter.ACTION_REQUEST_ENABLE), REQUEST_ENABLE); }
            catch (Exception e) { setStatus("Turn on Bluetooth in Android settings, then try again."); }
            return;
        }
        try {
            Set<BluetoothDevice> bonded = bluetooth.getBondedDevices();
            if (bonded == null || bonded.isEmpty()) {
                new AlertDialog.Builder(this).setTitle("No paired printers").setMessage("Pair the printer in Android Settings → Bluetooth, then return here.")
                    .setPositiveButton("Bluetooth settings", (d,w) -> startActivity(new Intent(android.provider.Settings.ACTION_BLUETOOTH_SETTINGS))).setNegativeButton("Cancel", null).show();
                return;
            }
            List<BluetoothDevice> devices = new ArrayList<>(bonded); String[] labels = new String[devices.size()];
            for (int i=0;i<devices.size();i++) { BluetoothDevice d=devices.get(i); String name=d.getName(); labels[i]=(name==null?"Bluetooth device":name)+"\n"+d.getAddress(); }
            new AlertDialog.Builder(this).setTitle("Choose your printer").setItems(labels,(dialog,which)->{
                selectedDevice=devices.get(which); preferences.edit().putString("printer_address",selectedDevice.getAddress()).apply(); updateDeviceLabel(); setStatus("Printer selected. Ready to print.");
            }).show();
        } catch (SecurityException e) { setStatus("Bluetooth permission is needed to list paired printers."); }
    }
    private void printCustom() {
        String text=input.getText().toString().trim().toUpperCase();
        if (text.isEmpty() || !text.matches("[A-Z0-9]{1,8}(\\s+[A-Z0-9]{1,8})*")) {
            input.setError("Use letters or digits; separate labels with spaces (max 8 characters each)"); return;
        }
        hideKeyboard(); startPrinting(text.split("\\s+"));
    }
    private void hideKeyboard() {
        try { ((InputMethodManager)getSystemService(Context.INPUT_METHOD_SERVICE)).hideSoftInputFromWindow(input.getWindowToken(),0); input.clearFocus(); } catch(Exception ignored) {}
    }
    private void setBusy(boolean busy) {
        printing=busy; printButton.setEnabled(true); feedButton.setEnabled(!busy); connectButton.setEnabled(!busy);
        printButton.setText(busy?"Cancel job":"Print labels");
        feedButton.setText(busy?"Feeding…":"Feed paper");
    }
    private void startPrinting(String[] labels) {
        if (printing) return;
        if (selectedDevice == null) { setStatus("Choose a paired Bluetooth printer first."); choosePrinter(); return; }
        if (!hasConnectPermission()) { pendingBluetoothAction=()->startPrinting(labels); requestPermissions(new String[]{Manifest.permission.BLUETOOTH_CONNECT},REQUEST_CONNECT); return; }
        final boolean jobBold = bold;
        final int jobDarknessPercent = jobBold ? darknessPercent : 50;
        final int jobGapMm = gapMm;
        cancelRequested=false;
        setBusy(true); setStatus("Connecting to printer…");
        printThread=new Thread(() -> {
            BluetoothSocket socket=null;
            int labelsSentCount=0;
            boolean autoFeedSent=false;
            try {
                if(cancelRequested) throw new InterruptedException("Canceled");
                BluetoothDevice printer=selectedDevice;
                socket=printer.createRfcommSocketToServiceRecord(SPP_UUID); activeSocket=socket;
                if(cancelRequested) { closeActiveSocket(); throw new InterruptedException("Canceled"); }
                socket.connect(); OutputStream out=socket.getOutputStream();
                int totalRasterRows=0;
                for(int i=0;i<labels.length;i++) {
                    if(cancelRequested) throw new InterruptedException("Canceled");
                    boolean lastLabel=i==labels.length-1;
                    byte[] raster=renderLabel(labels[i], jobBold, jobDarknessPercent, jobGapMm, lastLabel); out.write(PRINTER_RESET); out.write(PRINTER_CENTER);
                    totalRasterRows+=(raster[6]&0xFF)|((raster[7]&0xFF)<<8);
                    out.write(raster); out.flush();
                    labelsSentCount++;
                    final int done=i+1; runOnUiThread(()->setStatus(labels.length==1?"Label sent to printer.":"Printing "+done+" of "+labels.length+"…"));
                }
                out.flush();
                runOnUiThread(()->setStatus("Waiting for printer to finish…"));
                long waitMs=2500L+(long)Math.ceil(totalRasterRows/(double)DOTS_PER_MM/20.0*1000.0);
                Thread.sleep(Math.max(6000L,waitMs));
                if(cancelRequested) throw new InterruptedException("Canceled");
                autoFeedSent=true; // The feed is already part of the last label's raster image.
                socket.close(); activeSocket=null; socket=null;
                runOnUiThread(()->setStatus("Print job sent: "+labels.length+(labels.length==1?" label":" labels")+" and automatic feed."));
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
                String message=labelsSentCount==labels.length?(autoFeedSent?"Labels and automatic feed command sent; check the printer before retrying.":"Labels sent; the print job stopped before automatic feed. Tap Feed paper if needed."):labelsSentCount>0?"Print job stopped after sending "+labelsSentCount+" of "+labels.length+" labels. Check the printer before retrying.":"Print job stopped.";
                runOnUiThread(()->setStatus(message));
            } catch (Exception e) {
                String message=e.getMessage(); final String readable=(message==null||message.isEmpty())?e.getClass().getSimpleName():message;
                final int sentCount=labelsSentCount;
                final boolean feedSent=autoFeedSent;
                if(cancelRequested) runOnUiThread(()->setStatus(sentCount==labels.length?(feedSent?"Labels and automatic feed command sent; check the printer before retrying.":"Labels sent; the print job stopped before automatic feed. Tap Feed paper if needed."):sentCount>0?"Print job stopped after sending "+sentCount+" of "+labels.length+" labels. Check the printer before retrying.":"Print job stopped."));
                else if(sentCount==labels.length && feedSent) runOnUiThread(()->setStatus("Labels and automatic feed command sent, but the connection ended unexpectedly: "+readable));
                else if(sentCount==labels.length) runOnUiThread(()->setStatus("Labels sent, but auto-feed failed: "+readable+". Tap Feed paper to advance it."));
                else if(sentCount>0) runOnUiThread(()->setStatus("Print may be incomplete: "+sentCount+" of "+labels.length+" labels sent. Check the output before retrying. "+readable));
                else runOnUiThread(()->setStatus("Print failed: "+readable+". Check printer power and pairing."));
            } finally {
                if(socket!=null) try{socket.close();}catch(Exception ignored){}
                if(activeSocket==socket) activeSocket=null;
                printThread=null;
                runOnUiThread(()->setBusy(false));
            }
        },"thermal-printer");
        printThread.start();
    }
    private void feedBlankPaper() {
        if(printing) return;
        hideKeyboard();
        if(feedMm<=0) { setStatus("Set blank feed length above 0 mm first."); return; }
        if(selectedDevice==null) { setStatus("Choose a paired printer first."); choosePrinter(); return; }
        if(!hasConnectPermission()) { pendingBluetoothAction=this::feedBlankPaper; requestPermissions(new String[]{Manifest.permission.BLUETOOTH_CONNECT},REQUEST_CONNECT); return; }
        final int lengthMm=feedMm;
        final BluetoothDevice printer=selectedDevice;
        cancelRequested=false;
        setBusy(true); setStatus("Feeding "+lengthMm+" mm of blank paper…");
        printThread=new Thread(() -> {
            BluetoothSocket socket=null;
            boolean feedCommandSent=false;
            try {
                if(cancelRequested) throw new InterruptedException("Canceled");
                socket=printer.createRfcommSocketToServiceRecord(SPP_UUID); activeSocket=socket;
                if(cancelRequested) { closeActiveSocket(); throw new InterruptedException("Canceled"); }
                socket.connect();
                OutputStream out=socket.getOutputStream();
                feedPaper(out,lengthMm);
                feedCommandSent=true;
                Thread.sleep(350);
                runOnUiThread(()->setStatus(cancelRequested?"Feed command sent; paper may have advanced.":"Feed command sent: "+lengthMm+" mm."));
            } catch(Exception e) {
                String message=e.getMessage(); final String readable=(message==null||message.isEmpty())?e.getClass().getSimpleName():message;
                final boolean sent=feedCommandSent;
                runOnUiThread(()->setStatus(cancelRequested?(sent?"Feed command sent; paper may have advanced.":"Feed stopped."):sent?"Feed command sent, but the connection ended unexpectedly: "+readable:"Feed failed: "+readable+". Check printer power and pairing."));
            } finally {
                if(socket!=null) try{socket.close();}catch(Exception ignored){}
                if(activeSocket==socket) activeSocket=null;
                printThread=null;
                runOnUiThread(()->setBusy(false));
            }
        },"thermal-paper-feed");
        printThread.start();
    }
    private byte[] renderLabel(String text, boolean useBold, int darkness, int gap, boolean lastLabel) {
        labelPaint.setTypeface(useBold ? boldType : regularType);
        float size=245f;
        while(true) {
            labelPaint.setTextSize(size);
            labelPaint.getTextBounds(text, 0, text.length(), textBounds);
            if (textBounds.width() <= PAPER_DOTS - 20 || size <= 36f) break;
            size=Math.max(36f,size-2f);
        }
        int gapDots=gap*DOTS_PER_MM;
        int topPadding=gapDots/2;
        int bottomPadding=lastLabel ? FINAL_JOB_FEED_MM*DOTS_PER_MM : gapDots-topPadding;
        int height=Math.max(1, textBounds.height()+topPadding+bottomPadding);
        int width=PAPER_DOTS;
        int count=width*height;
        if (pixelScratch==null || pixelScratch.length<count) pixelScratch=new int[count];
        if (inkScratch==null || inkScratch.length<count) inkScratch=new byte[count];
        Bitmap bitmap=Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888);
        try {
            Canvas canvas=new Canvas(bitmap);
            canvas.drawColor(Color.WHITE);
            labelPaint.setTextAlign(Paint.Align.CENTER);
            canvas.drawText(text, width/2f, topPadding-textBounds.top, labelPaint);
            bitmap.getPixels(pixelScratch, 0, width, 0, 0, width, height);
        } finally {
            bitmap.recycle();
        }
        for (int i=0; i<count; i++) {
            int pixel=pixelScratch[i];
            int luminance=(((pixel>>16)&0xFF)*299 + ((pixel>>8)&0xFF)*587 + (pixel&0xFF)*114)/1000;
            inkScratch[i]=(byte)(luminance<160 ? 1 : 0);
        }
        byte[] ink=inkScratch;
        int radius=Math.round((darkness-50)/10.0f);
        if (radius!=0) ink=adjustDotCoverage(ink, width, height, radius);
        int bytesPerRow=width/8;
        byte[] data=new byte[8+bytesPerRow*height];
        data[0]=0x1D; data[1]=0x76; data[2]=0x30; data[3]=0;
        data[4]=(byte)(bytesPerRow&0xFF); data[5]=(byte)((bytesPerRow>>8)&0xFF);
        data[6]=(byte)(height&0xFF); data[7]=(byte)((height>>8)&0xFF);
        int offset=8;
        for (int y=0; y<height; y++) {
            int row=y*width;
            for (int xByte=0; xByte<bytesPerRow; xByte++) {
                int bits=0;
                int base=row+xByte*8;
                for (int bit=0; bit<8; bit++) if (ink[base+bit]!=0) bits|=0x80>>bit;
                data[offset++]=(byte)bits;
            }
        }
        return data;
    }

    private byte[] adjustDotCoverage(byte[] source, int width, int height, int signedRadius) {
        int count=width*height;
        int radius=Math.abs(signedRadius);
        boolean thicken=signedRadius>0;
        if (horizontalScratch==null || horizontalScratch.length<count) horizontalScratch=new byte[count];
        if (coverageScratch==null || coverageScratch.length<count) coverageScratch=new byte[count];
        Arrays.fill(horizontalScratch, 0, count, (byte)0);
        Arrays.fill(coverageScratch, 0, count, (byte)0);
        // A square thicken/thin is the same as a horizontal pass followed by a vertical pass.
        coverAxis(source, horizontalScratch, width, height, radius, thicken, true);
        coverAxis(horizontalScratch, coverageScratch, width, height, radius, thicken, false);
        return coverageScratch;
    }

    private static void coverAxis(byte[] source, byte[] dest, int width, int height, int radius, boolean thicken, boolean horizontal) {
        int span=horizontal ? width : height;
        int lines=horizontal ? height : width;
        int need=radius*2+1;
        for (int line=0; line<lines; line++) {
            int count=0;
            int last=Math.min(span-1, radius);
            for (int i=0; i<=last; i++) if (inkAt(source, width, line, i, horizontal)!=0) count++;
            for (int i=0; i<span; i++) {
                if (thicken ? count>0 : count==need) dest[inkIndex(width, line, i, horizontal)]=1;
                int remove=i-radius;
                if (remove>=0 && inkAt(source, width, line, remove, horizontal)!=0) count--;
                int add=i+radius+1;
                if (add<span && inkAt(source, width, line, add, horizontal)!=0) count++;
            }
        }
    }

    private static int inkIndex(int width, int line, int i, boolean horizontal) {
        return horizontal ? line*width+i : i*width+line;
    }

    private static byte inkAt(byte[] data, int width, int line, int i, boolean horizontal) {
        return data[inkIndex(width, line, i, horizontal)];
    }

    private void feedPaper(OutputStream out, int millimeters) throws java.io.IOException {
        // ESC J advances by dots, giving finer control than ESC d's line pitch.
        int dots=Math.max(0,Math.round(millimeters*DOTS_PER_MM));
        while(dots>0) {
            int chunk=Math.min(255,dots);
            out.write(new byte[]{0x1B,0x4A,(byte)chunk});
            dots-=chunk;
        }
        out.flush();
    }
}
