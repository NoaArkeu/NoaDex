using Android.Content;
using Android.Runtime;
using System.Text.Json;

namespace NoaDex.Mobile;

internal static class PythonLan
{
    private static IntPtr type;
    private static IntPtr method;
    internal static void Initialize(Context context, string root)
    {
        type = JNIEnv.NewGlobalRef(JNIEnv.FindClass("io/noa/noadex/python/PythonHost"));
        var init = JNIEnv.GetStaticMethodID(type, "init", "(Landroid/content/Context;Ljava/lang/String;)V");
        var path = JNIEnv.NewString(root);
        try { JNIEnv.CallStaticVoidMethod(type, init, [new JValue(context), new JValue(path)]); }
        finally { JNIEnv.DeleteLocalRef(path); }
        method = JNIEnv.GetStaticMethodID(type, "request", "(Ljava/lang/String;)Ljava/lang/String;");
    }

    internal static JsonElement Call(string path, string verb = "GET", object? body = null, string? broadcast = null)
    {
        var text = JNIEnv.NewString(JsonSerializer.Serialize(new { path, method = verb, body, broadcast }));
        try
        {
            var result = JNIEnv.CallStaticObjectMethod(type, method, [new JValue(text)]);
            var json = JNIEnv.GetString(result, JniHandleOwnership.TransferLocalRef)!;
            return JsonDocument.Parse(json).RootElement.Clone();
        }
        finally { JNIEnv.DeleteLocalRef(text); }
    }
}
