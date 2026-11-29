# kotlinx.serialization: keep the generated serializers of the core's @Serializable classes.
-keepattributes *Annotation*, InnerClasses
-keepclassmembers class app.ostra.core.** {
    *** Companion;
    kotlinx.serialization.KSerializer serializer(...);
}
-keep,includedescriptorclasses class app.ostra.core.**$$serializer { *; }
