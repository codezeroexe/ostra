import org.jetbrains.kotlin.gradle.dsl.JvmTarget

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
    id("com.google.devtools.ksp")
}

android {
    namespace = "app.ostra.mobile"
    compileSdk = 35

    defaultConfig {
        applicationId = "app.ostra.mobile"
        minSdk = 26
        targetSdk = 35
        // Each GitHub Actions build counts up, so a newer APK always installs as an update.
        versionCode = System.getenv("GITHUB_RUN_NUMBER")?.toIntOrNull() ?: 1
        versionName = "0.1"
    }

    signingConfigs {
        // The real release key, when ANDROID_KEYSTORE_PATH and the three passwords/alias are set
        // (the android workflow sets them from GitHub secrets). Without it the release APK is signed
        // with the debug key, which is different on every CI run, so a new APK will not install over
        // an older one: Android refuses an update signed by another key.
        val keystore = System.getenv("ANDROID_KEYSTORE_PATH")
        if (keystore != null && file(keystore).exists()) {
            create("release") {
                storeFile = file(keystore)
                storePassword = System.getenv("ANDROID_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("ANDROID_KEY_ALIAS")
                keyPassword = System.getenv("ANDROID_KEY_PASSWORD")
            }
        }
    }

    buildTypes {
        release {
            signingConfig = signingConfigs.findByName("release") ?: signingConfigs.getByName("debug")
            isMinifyEnabled = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    buildFeatures {
        compose = true
        buildConfig = true
    }
}

kotlin {
    compilerOptions { jvmTarget.set(JvmTarget.JVM_17) }
}

dependencies {
    // The shared logic, built from ../core (includeBuild in settings.gradle.kts).
    implementation("app.ostra:core:0.1")

    val composeBom = platform("androidx.compose:compose-bom:2024.12.01")
    implementation(composeBom)
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    implementation("androidx.compose.ui:ui-tooling-preview")
    debugImplementation("androidx.compose.ui:ui-tooling")

    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.8.7")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.7")

    // Offline outbox, like SwiftData on the iPhone.
    implementation("androidx.room:room-runtime:2.6.1")
    implementation("androidx.room:room-ktx:2.6.1")
    ksp("androidx.room:room-compiler:2.6.1")

    // Due reminders and the hourly refresh, like UNUserNotificationCenter and BGAppRefreshTask.
    implementation("androidx.work:work-runtime-ktx:2.10.0")

    // HTTPS to the computer with the pinned certificate.
    implementation("com.squareup.okhttp3:okhttp:4.12.0")

    // QR scanning built into the app, like VisionKit's DataScannerViewController: CameraX for
    // the camera and ML Kit's bundled barcode model, so it needs no Google Play services.
    implementation("androidx.camera:camera-camera2:1.4.1")
    implementation("androidx.camera:camera-lifecycle:1.4.1")
    implementation("androidx.camera:camera-view:1.4.1")
    implementation("com.google.mlkit:barcode-scanning:17.3.0")
}
