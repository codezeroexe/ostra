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

Pushing a tag such as `android-v0.1` runs `.github/workflows/android.yml`, which
builds the APK and publishes it as a GitHub release. It can also be started by
hand from the Actions tab, which only uploads the APK as a run artifact.

## Status

- The shared logic in `core/` builds and its tests pass.
- The app module has not been compiled or run yet. It needs Google's Maven
  repository, which was not reachable where it was written.
- Due and Settings follow the iPhone screens in PR 9.
