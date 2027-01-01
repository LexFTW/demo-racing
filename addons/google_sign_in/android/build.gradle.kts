// The Google Sign-In plugin for Godot (Android plugin v2). Build: ./gradlew assembleRelease
// (needs the Android SDK: ANDROID_HOME or local.properties sdk.dir) and it copies the .aar to ../bin.
plugins {
    id("com.android.library") version "8.5.2"
    id("org.jetbrains.kotlin.android") version "2.1.0"   // Godot 4.7's library is built with Kotlin 2.1
}

android {
    namespace = "com.sailex.googlesignin"
    compileSdk = 34
    defaultConfig { minSdk = 24 }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

kotlin {
    compilerOptions { jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17) }
}

dependencies {
    compileOnly("org.godotengine:godot:4.7.2.stable")
    implementation("androidx.credentials:credentials:1.3.0")
    implementation("androidx.credentials:credentials-play-services-auth:1.3.0")
    implementation("com.google.android.libraries.identity.googleid:googleid:1.1.1")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.8.1")
    implementation("androidx.core:core:1.13.1")   // FileProvider, for the app updater
    implementation("com.google.firebase:firebase-messaging:24.1.0")   // phone notifications
}

val copyAar by tasks.registering(Copy::class) {
    from(layout.buildDirectory.file("outputs/aar/GoogleSignIn-release.aar"))
    into(rootDir.resolve("../bin"))
}
tasks.matching { it.name == "assembleRelease" }.configureEach { finalizedBy(copyAar) }
