# Ostra for Android

A native Kotlin and Jetpack Compose port of the iPhone app in `ios/OstraMobile`.
It has the same screens, the same look and the same Wi-Fi sync protocol.

## Layout

- `core/`: plain Kotlin with no Android code. Money formatting, entries, the
  snapshot, reminder planning, insights, pairing and the sync engine. It is a
  port of `OstraCore`, and its tests mirror `CoreTests.swift`.
- `app/`: the Android app. Room outbox, Keystore-encrypted pairing, OkHttp
  with the computer's certificate pinned, NSD discovery of `_ostra._tcp`,
  WorkManager for reminders and background refresh, and the Compose screens.

## Build

Open `android/` in Android Studio (JDK 17, Android SDK 35), or:

```
./gradlew -p core test          # shared logic, no Android SDK needed
./gradlew :app:installDebug     # the app, on a phone or emulator
```

## Demo mode

Like `-demo` on iOS, this starts with sample data and no computer:

```
adb shell am start -n app.ostra.mobile/.MainActivity --ez demo true
```

Add `--ez onboarding true` to show onboarding, or `--ez add true` to open
Add expense.

## Release

`.github/workflows/android.yml` builds the APK and runs the `core` tests on every pull
request that touches `android/`, on every push to `feat/android-app`, and by hand from the
Actions tab, and keeps the APK as a run artifact. Publishing a GitHub release (for example
tag `android-v0.1`) runs it again and attaches the APK to the release. Each build's
`versionCode` is the workflow run number, so a newer APK installs as an update.

### Release key (one-time, on your own computer)

Without a release key the APK is signed with that run's debug key, which changes every run,
so Android refuses to install a newer APK over an older one. To sign every build with one key:

1. Make a key with the JDK's keytool (keep the file and both passwords somewhere safe; losing
   them means the installed app can never be updated, only uninstalled and reinstalled):
   `keytool -genkeypair -v -keystore ostra-release.jks -keyalg RSA -keysize 4096 -validity 10000 -alias ostra`
2. In the repo on GitHub, Settings → Secrets and variables → Actions, add four secrets:
   `ANDROID_KEYSTORE_BASE64` (the output of `base64 -i ostra-release.jks`),
   `ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS` (`ostra`) and `ANDROID_KEY_PASSWORD`.
3. Never commit the `.jks` file.

The first APK signed with the release key will not install over a debug-signed one:
uninstall the old app once (entries not yet sent to the computer are lost, so sync first).

## Status

- The shared logic in `core/` builds and its tests pass.
- The app module has not been compiled or run yet. It needs Google's Maven
  repository, which was not reachable where it was written.
- Due and Settings follow the iPhone screens in PR 9.
- QR scanning uses CameraX and ML Kit's bundled model, so it works without Google Play services.
