using Android.Content;
using Android.Runtime;
using System.Text.Json;

namespace NoaDex.Mobile;

internal static class PythonLan
{
    private static IntPtr type;
    private static IntPtr method;
    private static Lazy<Task>? initialization;
    internal static void Configure(Context context,string root)
    {
        // Retain only the application Context. Python and module imports are
        // started once, on a worker, by the first exchange request.
        var application=context.ApplicationContext!;
        Interlocked.CompareExchange(ref initialization,new Lazy<Task>(()=>Task.Run(()=>Initialize(application,root))),null);
    }
    private static void Initialize(Context context, string root)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        type = JNIEnv.NewGlobalRef(JNIEnv.FindClass("io/noa/noadex/python/PythonHost"));
        var init = JNIEnv.GetStaticMethodID(type, "init", "(Landroid/content/Context;Ljava/lang/String;)V");
        var path = JNIEnv.NewString(root);
        try { JNIEnv.CallStaticVoidMethod(type, init, [new JValue(context), new JValue(path)]); }
        finally { JNIEnv.DeleteLocalRef(path); }
        method = JNIEnv.GetStaticMethodID(type, "request", "(Ljava/lang/String;)Ljava/lang/String;");
        Android.Util.Log.Info("NoaDex",$"NOADEX_STARTUP python-ready elapsedMs={watch.ElapsedMilliseconds}");
    }

    internal static JsonElement Call(string path, string verb = "GET", object? body = null, string? broadcast = null)
    {
        (initialization??throw new InvalidOperationException("交换模块尚未配置")).Value.GetAwaiter().GetResult();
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
