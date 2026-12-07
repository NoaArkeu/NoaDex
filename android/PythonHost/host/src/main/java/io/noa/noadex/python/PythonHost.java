package io.noa.noadex.python;
import android.content.Context;
import com.chaquo.python.Python;
import com.chaquo.python.android.AndroidPlatform;

public final class PythonHost {
    public static synchronized void init(Context context, String root) {
        if (!Python.isStarted()) Python.start(new AndroidPlatform(context));
        Python.getInstance().getModule("android_host").callAttr("initialize", root);
    }
    public static String request(String request) {
        return Python.getInstance().getModule("android_host").callAttr("request", request).toString();
    }
}
