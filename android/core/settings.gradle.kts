// The core is its own build so it can be tested without the Android SDK:
//   ./gradlew -p core test
// The app build pulls it in with includeBuild("core").
pluginManagement {
    repositories {
        gradlePluginPortal()
        mavenCentral()
    }
}

dependencyResolutionManagement {
    repositories { mavenCentral() }
}

rootProject.name = "core"
