-keep class com.google.protobuf.** { *; }
-dontwarn com.google.protobuf.**
-keep class proton.drive.sdk.** { *; }

# Bound by their JNI export names; kept here so apps without AGP's default ProGuard file still link
-keepclasseswithmembernames,includedescriptorclasses class me.proton.drive.sdk.internal.** {
    native <methods>;
}

# Native code calls these by name (proton_drive_sdk.c)
-keepclassmembers class me.proton.drive.sdk.internal.ProtonDriveSdkNativeClient {
    *** on*(...);
}

# Keep Job signatures required by native code in job.c
-keep class kotlinx.coroutines.JobCancellationException
-keepclassmembers class kotlinx.coroutines.** {
    void cancel(...);
}
