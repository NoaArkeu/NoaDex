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
    private BackCallback? backCallback;

    protected override async void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window!.DecorView.SystemUiFlags=SystemUiFlags.LightStatusBar|SystemUiFlags.LightNavigationBar;
        var layout=new LinearLayout(this){Orientation=Orientation.Vertical};
        layout.SetOnApplyWindowInsetsListener(new SystemInsets());
        status=new TextView(this){Text="NoaDex 正在准备手机本地引擎和数据库…"};status.SetPadding(14,14,14,14);layout.AddView(status);
        status.TextSize=12;status.SetTextColor(Android.Graphics.Color.Rgb(40,83,73));
        var navigation=new LinearLayout(this){Orientation=Orientation.Horizontal};
        var back=new Button(this){Text="返回"};back.Click+=(_,_)=>NavigateBack();
        var home=new Button(this){Text="首页"};home.Click+=(_,_)=>browser?.EvaluateJavascript("sessionStorage.removeItem('noadex-mobile-tab');location.href='/'",null);
        navigation.AddView(back,new LinearLayout.LayoutParams(0,-2,1));
        navigation.AddView(home,new LinearLayout.LayoutParams(0,-2,1));layout.AddView(navigation);
        browser=new WebView(this);layout.AddView(browser,new LinearLayout.LayoutParams(-1,0,1));SetContentView(layout);
        if(OperatingSystem.IsAndroidVersionAtLeast(33)){
            backCallback=new BackCallback(this);OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(0,backCallback);
        }
        try
        {
            if(server==null)
            {
                root=FilesDir!.AbsolutePath;
                await Task.Run(()=>Prepare(root));
                // Chaquopy's AndroidPlatform must be initialized with the app Context.
                PythonLan.Initialize(ApplicationContext!,root);
                var api=await Task.Run(()=>new MobileApi(root,active=>RunOnUiThread(()=>SetExchangeLifetime(active))));
                server=new LocalServer(api);server.Start();
                Android.Util.Log.Info("NoaDex","NOADEX_READY "+server.Port);
                File.WriteAllText(Path.Combine(root,"mobile-port.txt"),server.Port.ToString());
            }
            browser.Settings.JavaScriptEnabled=true;browser.Settings.DomStorageEnabled=true;
            browser.Settings.AllowFileAccess=false;browser.Settings.AllowContentAccess=true;
            WebView.SetWebContentsDebuggingEnabled(false);
            browser.SetWebViewClient(new LocalClient(server.Port));
            browser.SetWebChromeClient(new Chrome(this));
            browser.AddJavascriptInterface(new SaveBridge(this),"NoaDexAndroid");
            browser.SetDownloadListener(new Downloads(this));
            browser.LoadUrl($"http://127.0.0.1:{server.Port}/");
            status.Text="手机本地运行 · Android 实验版 · 实体Switch交换待验证";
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

    private void Prepare(string directory)
    {
        void Extract(string asset)
        {
            using var stream=Assets!.Open(asset);using var zip=new ZipArchive(stream);
            foreach(var entry in zip.Entries)
            {
                string target=asset=="site.zip"?Path.Combine(directory,"site"):directory;
                string full=Path.GetFullPath(Path.Combine(target,entry.FullName));
                if(!full.StartsWith(Path.GetFullPath(target)+Path.DirectorySeparatorChar))throw new InvalidDataException("资源路径越界");
                if(string.IsNullOrEmpty(entry.Name)){Directory.CreateDirectory(full);continue;}
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                if(asset!="site.zip"&&File.Exists(full))continue;
                using var input=entry.Open();using var output=File.Create(full);input.CopyTo(output);
            }
        }
        var stamp=Path.Combine(directory,"site-version.txt");
        if(!File.Exists(stamp)||File.ReadAllText(stamp)!="android-1.2.1-moves-v1")
        {
            // Replace the entire packaged site so removed library files do not
            // survive an APK upgrade. User vault/exports/queues live elsewhere.
            string site=Path.Combine(directory,"site");
            if(Directory.Exists(site))
            {
                string backup=Path.Combine(directory,"data/tracker-backup/site-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                Directory.Move(site,backup);
            }
            Extract("site.zip");File.WriteAllText(stamp,"android-1.2.1-moves-v1");
        }
        if(!File.Exists(Path.Combine(directory,"data/master_vault/vault_index.json")))Extract("master-vault.zip");
        using var bridge=Assets!.Open("mobile-ui.js");
        using var output=File.Create(Path.Combine(directory,"site/android-bridge.js"));bridge.CopyTo(output);
    }
    private void SetExchangeLifetime(bool active)
    {
        var intent=new Intent(this,typeof(ExchangeService));
        if(active)StartForegroundService(intent);else if(ExchangeService.Active)StopService(intent);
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
    private sealed class LocalClient(int port):WebViewClient
    {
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
