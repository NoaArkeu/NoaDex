using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Webkit;
using Android.Widget;
using Android.Runtime;
using Android.Views;
using Java.Interop;
using System.IO.Compression;
using System.Text;

namespace NoaDex.Mobile;

[Activity(Label="NoaDex · 诺亚图鉴",Theme="@android:style/Theme.Material.Light.NoActionBar",MainLauncher=true,Exported=true,ConfigurationChanges=ConfigChanges.Orientation|ConfigChanges.ScreenSize)]
public class MainActivity:Activity
{
    private WebView? browser;
    private TextView? status;
    private IValueCallback? chooser;
    private string? pendingSave;
    private static LocalServer? server;
    private static string? root;
    private static readonly object startupGate=new();
    private static Task<LocalServer>? startup;
    private BackCallback? backCallback;

    protected override async void OnCreate(Bundle? savedInstanceState)
    {
        var launch=System.Diagnostics.Stopwatch.StartNew();
        base.OnCreate(savedInstanceState);
        Window!.DecorView.SystemUiFlags=SystemUiFlags.LightStatusBar|SystemUiFlags.LightNavigationBar;
        var layout=new LinearLayout(this){Orientation=Orientation.Vertical};
        layout.SetOnApplyWindowInsetsListener(new SystemInsets());
        status=new TextView(this){Text="NoaDex 正在准备手机本地引擎和数据库…"};status.SetPadding(14,14,14,14);layout.AddView(status);
        status.TextSize=12;status.SetTextColor(Android.Graphics.Color.Rgb(40,83,73));
        browser=new WebView(this);layout.AddView(browser,new LinearLayout.LayoutParams(-1,0,1));SetContentView(layout);
        if(OperatingSystem.IsAndroidVersionAtLeast(33)){
            backCallback=new BackCallback(this);OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0,backCallback);
        }
        try
        {
            lock(startupGate)startup??=Task.Run(()=>StartRuntime(ApplicationContext!));
            server=await startup;
            if(IsDestroyed)return;
            browser.Settings.JavaScriptEnabled=true;browser.Settings.DomStorageEnabled=true;
            browser.Settings.AllowFileAccess=false;browser.Settings.AllowContentAccess=true;
            WebView.SetWebContentsDebuggingEnabled(false);
            browser.SetWebViewClient(new LocalClient(server.Port,()=>Android.Util.Log.Info("NoaDex",$"NOADEX_STARTUP page-visible elapsedMs={launch.ElapsedMilliseconds}")));
            browser.SetWebChromeClient(new Chrome(this));
            browser.AddJavascriptInterface(new SaveBridge(this),"NoaDexAndroid");
            browser.SetDownloadListener(new Downloads(this));
            browser.LoadUrl($"http://127.0.0.1:{server.Port}/");
            status.Visibility=ViewStates.Gone;
            if(OperatingSystem.IsAndroidVersionAtLeast(33)&&CheckSelfPermission(Android.Manifest.Permission.PostNotifications)!=Permission.Granted)
                RequestPermissions([Android.Manifest.Permission.PostNotifications],42);
        }
        catch(Exception error)
        {
            status.Text="启动失败："+error.Message;
            Android.Util.Log.Error("NoaDex",error.ToString());
            if(root!=null)File.WriteAllText(Path.Combine(root,"startup-error.txt"),error.ToString());
        }
    }

    private static LocalServer StartRuntime(Context application)
    {
        var watch=System.Diagnostics.Stopwatch.StartNew();
        root=application.FilesDir!.AbsolutePath;
        var assets=new StartupAssets(root,name=>application.Assets!.Open(name));
        assets.PrepareShell();
        Android.Util.Log.Info("NoaDex",$"NOADEX_STARTUP shell-ready elapsedMs={watch.ElapsedMilliseconds}");
        PythonLan.Configure(application,root);
        var main=new Handler(Looper.MainLooper!);
        var api=new MobileApi(root,active=>main.Post(()=>{
            var intent=new Intent(application,typeof(ExchangeService));
            if(active)application.StartForegroundService(intent);else if(ExchangeService.Active)application.StopService(intent);
        }),assets.PrepareData);
        string portFile=Path.Combine(root,"mobile-port.txt");
        int previous=File.Exists(portFile)&&int.TryParse(File.ReadAllText(portFile),out var saved)&&saved>=1024&&saved<=65535?saved:0;
        // Reuse the local origin so WebView disk caches and preferences survive
        // a process restart. A busy port falls back to a new loopback port.
        var local=new LocalServer(api,previous);local.Start();
        File.WriteAllText(Path.Combine(root,"mobile-port.txt"),local.Port.ToString());
        Android.Util.Log.Info("NoaDex","NOADEX_READY "+local.Port);
        _=ObserveReady(api,watch);
        return local;
    }
    private static async Task ObserveReady(MobileApi api,System.Diagnostics.Stopwatch watch)
    {
        try{await api.Ready.ConfigureAwait(false);Android.Util.Log.Info("NoaDex",$"NOADEX_STARTUP data-ready elapsedMs={watch.ElapsedMilliseconds}");}
        catch(Exception error){Android.Util.Log.Error("NoaDex",error.ToString());}
    }
    private void Save(byte[] bytes,string name)
    {
        name=Path.GetFileName(name);pendingSave=Path.Combine(CacheDir!.AbsolutePath,"download-"+Guid.NewGuid().ToString("N"));File.WriteAllBytes(pendingSave,bytes);
        var intent=new Intent(Intent.ActionCreateDocument);intent.AddCategory(Intent.CategoryOpenable);intent.SetType("application/octet-stream");intent.PutExtra(Intent.ExtraTitle,name);
        StartActivityForResult(intent,77);
    }
    protected override void OnActivityResult(int requestCode,Result resultCode,Intent? data)
    {
        base.OnActivityResult(requestCode,resultCode,data);
        if(requestCode==77&&pendingSave!=null)
        {
            try{if(resultCode==Result.Ok&&data?.Data!=null){using var output=ContentResolver!.OpenOutputStream(data.Data)!;using var input=File.OpenRead(pendingSave);input.CopyTo(output);Toast.MakeText(this,"已保存文件",ToastLength.Short)?.Show();}}
            finally{File.Delete(pendingSave);pendingSave=null;}
        }
        if(requestCode==78){chooser?.OnReceiveValue(resultCode==Result.Ok&&data?.Data!=null?new[]{data.Data}:null);chooser=null;}
    }
    public override void OnBackPressed()=>NavigateBack();
    private void NavigateBack()
    {
        if(browser==null){MoveTaskToBack(true);return;}
        if(OperatingSystem.IsAndroidVersionAtLeast(30)&&browser.RootWindowInsets?.IsVisible(WindowInsets.Type.Ime())==true){
            browser.WindowInsetsController?.Hide(WindowInsets.Type.Ime());return;
        }
        browser.EvaluateJavascript("Boolean(window.noadexBack && window.noadexBack())",new BackResult(this));
    }
    private void BackFallback()
    {
        if(browser?.CanGoBack()==true)browser.GoBack();
        else if(browser?.Url is string url&&new Uri(url).AbsolutePath is not ("/" or "/index.html"))browser.LoadUrl($"http://127.0.0.1:{server!.Port}/");
        else MoveTaskToBack(true);
    }
    protected override void OnDestroy()
    {
        if(OperatingSystem.IsAndroidVersionAtLeast(33)&&backCallback!=null)OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(backCallback);
        base.OnDestroy();
    }
    private sealed class BackCallback(MainActivity owner):Java.Lang.Object,Android.Window.IOnBackInvokedCallback
    {
        public void OnBackInvoked()=>owner.NavigateBack();
    }
    private sealed class BackResult(MainActivity owner):Java.Lang.Object,IValueCallback
    {
        public void OnReceiveValue(Java.Lang.Object? value){if(value?.ToString()!="true")owner.BackFallback();}
    }
    private sealed class SystemInsets:Java.Lang.Object,View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View? view,WindowInsets? insets)
        {
            if(insets==null)return null!;
            if(OperatingSystem.IsAndroidVersionAtLeast(30)){var bars=insets.GetInsets(WindowInsets.Type.SystemBars()|WindowInsets.Type.DisplayCutout()|WindowInsets.Type.Ime());view?.SetPadding(bars.Left,bars.Top,bars.Right,bars.Bottom);}
            else view?.SetPadding(insets.SystemWindowInsetLeft,insets.SystemWindowInsetTop,insets.SystemWindowInsetRight,insets.SystemWindowInsetBottom);
            return insets;
        }
    }
    private sealed class LocalClient(int port,Action visible):WebViewClient
    {
        public override void OnPageCommitVisible(WebView? view,string? url){base.OnPageCommitVisible(view,url);visible();}
        public override bool ShouldOverrideUrlLoading(WebView? view,IWebResourceRequest? request)=>request?.Url?.Host!="127.0.0.1"||request.Url.Port!=port;
        public override WebResourceResponse? ShouldInterceptRequest(WebView? view,IWebResourceRequest? request)
        {
            if(request?.Url?.Host!="127.0.0.1"||request.Url.Port!=port)return new WebResourceResponse("text/plain","utf-8",new MemoryStream(Encoding.UTF8.GetBytes("只允许手机本地页面")));
            return null;
        }
    }
    private sealed class Chrome(MainActivity owner):WebChromeClient
    {
        public override bool OnShowFileChooser(WebView? webView,IValueCallback? filePathCallback,FileChooserParams? fileChooserParams)
        {
            owner.chooser?.OnReceiveValue(null);owner.chooser=filePathCallback;var intent=new Intent(Intent.ActionOpenDocument);intent.AddCategory(Intent.CategoryOpenable);intent.SetType("text/*");owner.StartActivityForResult(intent,78);return true;
        }
    }
    private sealed class Downloads(MainActivity owner):Java.Lang.Object,IDownloadListener
    {
        public async void OnDownloadStart(string? url,string? userAgent,string? contentDisposition,string? mimetype,long contentLength)
        {
            try
            {
                if(url==null||!url.StartsWith($"http://127.0.0.1:{server!.Port}/"))throw new InvalidOperationException("只能下载本机文件");
                using var http=new HttpClient();using var response=await http.GetAsync(url);
                var name=response.Content.Headers.ContentDisposition?.FileNameStar??response.Content.Headers.ContentDisposition?.FileName?.Trim('"')??"NoaDex.bin";
                owner.Save(await response.Content.ReadAsByteArrayAsync(),name);
            }catch(Exception error){Toast.MakeText(owner,error.Message,ToastLength.Long)?.Show();}
        }
    }
    private sealed class SaveBridge(MainActivity owner):Java.Lang.Object
    {
        [JavascriptInterface,Export("save")]
        public void Save(string name,string base64)
        {
            if(base64.Length>40_000_000)return;
            var bytes=Convert.FromBase64String(base64);owner.RunOnUiThread(()=>owner.Save(bytes,name));
        }
    }
}
