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

    protected override async void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window!.DecorView.SystemUiFlags=SystemUiFlags.LightStatusBar|SystemUiFlags.LightNavigationBar;
        var layout=new LinearLayout(this){Orientation=Orientation.Vertical};
        layout.SetOnApplyWindowInsetsListener(new SystemInsets());
        status=new TextView(this){Text="NoaDex 正在准备手机本地引擎和数据库…"};status.SetPadding(14,14,14,14);layout.AddView(status);
        status.TextSize=12;status.SetTextColor(Android.Graphics.Color.Rgb(40,83,73));
        browser=new WebView(this);layout.AddView(browser,new LinearLayout.LayoutParams(-1,0,1));SetContentView(layout);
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
        File.WriteAllText(Path.Combine(directory,"site/android-bridge.js"),BridgeScript);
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
    public override void OnBackPressed(){if(browser?.CanGoBack()==true)browser.GoBack();else base.OnBackPressed();}
    private sealed class SystemInsets:Java.Lang.Object,View.IOnApplyWindowInsetsListener
    {
        public WindowInsets OnApplyWindowInsets(View? view,WindowInsets? insets)
        {
            if(insets==null)return null!;
            if(OperatingSystem.IsAndroidVersionAtLeast(30)){var bars=insets.GetInsets(WindowInsets.Type.SystemBars());view?.SetPadding(bars.Left,bars.Top,bars.Right,bars.Bottom);}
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
    private const string BridgeScript="""
    (()=>{'use strict';const objects=new Map(),original=URL.createObjectURL.bind(URL),revoke=URL.revokeObjectURL.bind(URL);URL.createObjectURL=blob=>{const url=original(blob);objects.set(url,blob);return url};URL.revokeObjectURL=url=>{objects.delete(url);return revoke(url)};
    const save=(name,blob)=>{const reader=new FileReader();reader.onload=()=>NoaDexAndroid.save(name,String(reader.result).split(',')[1]);reader.readAsDataURL(blob)};
    const click=HTMLAnchorElement.prototype.click;HTMLAnchorElement.prototype.click=function(){if(objects.has(this.href)){save(this.download||'NoaDex.bin',objects.get(this.href));return}return click.call(this)};
    addEventListener('DOMContentLoaded',()=>{
    // Keep slow status reads from accumulating when a user reopens the LAN tab
    // or a polling interval fires before the previous request has completed.
    for(const name of ['swshRefresh','swshRefreshReceived','swshInit']){
      const original=window[name];if(typeof original!=='function')continue;let pending=null;
      window[name]=function(...args){if(pending)return pending;pending=Promise.resolve().then(()=>original.apply(this,args)).finally(()=>{pending=null});return pending};
    }
    const toggle=window.swshToggleAuto;
    const lanVisible=()=>!document.hidden&&!document.getElementById('lanPanel')?.classList.contains('hidden');
    if(typeof toggle==='function')window.swshToggleAuto=function(){
      if(!lanVisible()){if(swshState.timer){clearInterval(swshState.timer);swshState.timer=null}return}
      return toggle.apply(this,arguments);
    };
    document.addEventListener('visibilitychange',()=>{if(lanVisible())window.swshInit();else window.swshToggleAuto()});
    const note=document.createElement('div');note.className='preview-note';note.style.padding='12px';note.textContent='NoaDex Android 实验版：生成与数据库在手机本机运行。先用同一Wi-Fi验证交换，热点模式需实机确认。';document.querySelector('.container')?.prepend(note);
    const auditDesktop=document.querySelector('button[onclick="runAudit()"]');if(auditDesktop){auditDesktop.disabled=true;auditDesktop.textContent='桌面版45项回归（手机请使用随机抽测）'}
    for(const id of ['lanStartBtn','lanStopBtn']){const control=document.getElementById(id);if(control){control.disabled=true;control.title='Android实验版使用上方局域网直连；不提供Docker公网中继'}}
    const ipInput=document.getElementById('swshOurIp');if(ipInput?.parentElement?.parentElement?.firstChild?.nodeType===3)ipInput.parentElement.parentElement.firstChild.textContent='手机Wi-Fi或热点IP（留空自动探测）';const player=document.getElementById('swshPlayerName');if(player)player.value='NoaDex';
    const panel=document.createElement('div');panel.className='panel';const button=document.createElement('button'),output=document.createElement('pre'),select=document.createElement('select');output.style.whiteSpace='pre-wrap';output.style.overflowWrap='anywhere';select.style.maxWidth='100%';select.setAttribute('aria-label','选择Wi-Fi或热点网卡');select.onchange=()=>{const input=document.querySelector('#swshOurIp');if(input)input.value=select.value};
    button.textContent='刷新手机网络与UDP诊断';button.onclick=async()=>{output.textContent='诊断中…';try{const [net,udp]=await Promise.all([fetch('/api/mobile/networks').then(r=>r.json()),fetch('/api/mobile/udp-test').then(r=>r.json())]);select.replaceChildren();for(const n of net.interfaces){const option=document.createElement('option');option.value=n.ip;option.textContent=n.name+' · '+n.ip+' /'+n.prefixLength;select.append(option)}output.textContent=(udp.passed?'UDP内部回环正常':'UDP异常')+'\n选择手机Wi-Fi或热点网卡。热点/实体Switch仍需实测。';}catch(e){output.textContent=String(e)}};panel.append(select,button,output);document.querySelector('#lanPanel')?.prepend(panel);
    const audit=document.createElement('button');audit.textContent='手机本地生成与合法性自检';audit.onclick=async()=>{output.textContent='正在手机本机生成与抽测…';try{const data=await fetch('/api/mobile/selftest').then(r=>r.json());output.textContent='生成自检：'+(data.allPassed?'通过':'有异常')+'\n'+JSON.stringify(data,null,2)}catch(e){output.textContent=String(e)}};panel.append(audit);});})();
    """;
}
