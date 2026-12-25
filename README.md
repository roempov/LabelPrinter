# Label Printer

<img src="windows/LabelPrinter.png" width="80" alt="Label Printer icon">

Print centered letters and numbers on 58 mm ESC/POS thermal printers. The project includes an Android app for Bluetooth Classic printers and a Windows app for installed Windows printer queues.

## Features

- Enter labels separated by spaces, such as `A31 A32 A33`. Each label can contain up to eight letters or digits.
- Preview labels, adjust the gap between them, and choose bold text and stroke darkness.
- Each print job includes an 8 mm blank tail after the final label.
- Feed additional paper with the **Feed paper** control. Settings are saved locally.

## Windows

Open [LabelPrinter.exe](windows/LabelPrinter.exe) to run the included Windows app. It requires the Windows .NET Framework 4.x, which is included with supported Windows installations.

1. Install the printer in Windows and select it in the app.
2. Choose **ESC/POS through Windows queue** for a printer that accepts RAW ESC/POS data. Enter labels and select **Print labels**.
3. If the queue does not pass RAW data, select **Windows printer driver**. Use the print dialog to select 58 mm paper. Custom paper lengths and blank feed depend on the driver.

The Windows app was used successfully with an Xprinter XP-58. The included executable is unsigned. To rebuild it, run `windows/build.ps1` in PowerShell. The source is in [windows/LabelPrinter.cs](windows/LabelPrinter.cs).

## Android

1. Open the project in Android Studio and sync Gradle. Install Android SDK Platform 33 if prompted.
2. Pair the printer in Android Bluetooth settings, then run the `app` configuration on the phone.
3. Allow Nearby devices access when prompted, choose the paired printer, and print labels.

To build a debug APK from the project folder, run `./gradlew :app:assembleDebug` on macOS or Linux, or `.\gradlew.bat :app:assembleDebug` on Windows. The APK is written to `app/build/outputs/apk/debug/app-debug.apk`.

The project uses Android Gradle Plugin 7.4.2 and Gradle 7.5.1. Use JDK 11 or 17 for this toolchain. The app supports Android 6.0 and later.

## Printer compatibility

The apps render labels at 384 dots wide, a common printable width for 58 mm printers. Android sends ESC/POS raster data over Bluetooth Classic SPP. The Windows RAW method sends the same format through the selected Windows queue. Printer protocols and driver behavior vary by model.
