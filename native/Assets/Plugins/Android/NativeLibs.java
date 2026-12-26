package com.eclip5e.revival;

// System.loadLibrary from a class of this app, for native code that loads libraries through JNI (FMOD for Unity,
// RuntimeUtils.EnforceLibraryOrder, patched by Revival.Pipeline.FmodSetup). Called from Unity's main thread, which in Unity 6
// (GameActivity) is a native thread: java.lang.System.loadLibrary then has no calling class, Android searches the
// system namespace ("Load libfmod.so using system ns (caller=<unknown>)") and never finds the app's libraries. Called
// from here, the caller is an app class and the library is found in the app's namespace (Unity 2018 ran the player on
// the Java UI thread, where FMOD's own call worked).
public final class NativeLibs {
    private NativeLibs() {}

    public static void loadLibrary(String name) {
        System.loadLibrary(name);
    }
}
