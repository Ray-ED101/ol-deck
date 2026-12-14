plugins {
    id("com.android.application")
    // AGP 9 has built-in Kotlin support, so no separate Kotlin Android plugin.
    id("org.jetbrains.kotlin.plugin.compose")
}

android {
    namespace = "com.rayed.deck"
    compileSdk = 36

    defaultConfig {
        applicationId = "com.rayed.deck"
        minSdk = 26
        targetSdk = 36
        versionCode = 14
        versionName = "0.6.1"
    }

    buildTypes {
        release {
            // Optimized build for a smooth always-on panel. Signed with the
            // debug key (personal sideload, not a store release), so
            // later personal builds install over it keeping the pairing.
            isMinifyEnabled = true
            isShrinkResources = true
            signingConfig = signingConfigs.getByName("debug")
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    buildFeatures {
        compose = true
    }
}

kotlin {
    compilerOptions {
        jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17)
        // Warnings are not decoration in a panel that runs all day.
        allWarningsAsErrors.set(true)
    }
}

dependencies {
    implementation(platform("androidx.compose:compose-bom:2024.12.01"))
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.core:core:1.13.1")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.ui:ui-graphics")
    implementation("androidx.compose.material3:material3")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.7.3")
    debugImplementation("androidx.compose.ui:ui-tooling")

    testImplementation("junit:junit:4.13.2")
    // android.jar's org.json is a stub on the JVM; the real one lets the
    // parsing tests build and read JSON exactly like the app does.
    testImplementation("org.json:json:20240303")
}
