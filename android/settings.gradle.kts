pluginManagement {
    repositories {
        google()
        mavenCentral()
        gradlePluginPortal()
    }
}

dependencyResolutionManagement {
    repositoriesMode.set(RepositoriesMode.FAIL_ON_PROJECT_REPOS)
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "OstraAndroid"

// The shared logic, the twin of the iPhone's OstraCore package. Test it alone with ./gradlew -p core test
includeBuild("core")
include(":app")
