using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Net.Wifi;
using Android.Net;

namespace NoaDex.Mobile;

[Service(Exported=false,ForegroundServiceType=ForegroundService.TypeConnectedDevice)]
public class ExchangeService:Service
{
    internal static bool Active { get; private set; }
    private readonly CancellationTokenSource lifetime=new();
    private WifiManager.MulticastLock? multicast;
    private WifiManager.WifiLock? wifi;
    public override void OnCreate()
    {
        base.OnCreate();var manager=(NotificationManager)GetSystemService(NotificationService)!;
        manager.CreateNotificationChannel(new NotificationChannel("exchange","局域网交换",NotificationImportance.Low));
        var launch=new Intent(this,typeof(MainActivity));var pending=PendingIntent.GetActivity(this,0,launch,PendingIntentFlags.Immutable|PendingIntentFlags.UpdateCurrent);
        var stop=new Intent(this,typeof(ExchangeService));stop.SetAction("stop");var stopPending=PendingIntent.GetService(this,1,stop,PendingIntentFlags.Immutable|PendingIntentFlags.UpdateCurrent);
        var notification=new Notification.Builder(this,"exchange").SetContentTitle("NoaDex 正在进行局域网交换").SetContentText("点此返回；可在应用中停止交换").SetSmallIcon(Android.Resource.Drawable.StatSysUpload).SetContentIntent(pending).AddAction(new Notification.Action.Builder(null,"停止交换",stopPending).Build()).SetOngoing(true).Build();
        if(OperatingSystem.IsAndroidVersionAtLeast(29))StartForeground(112,notification,ForegroundService.TypeConnectedDevice);
        else StartForeground(112,notification);
        Active=true;
        var wifiManager=(WifiManager)ApplicationContext!.GetSystemService(WifiService)!;
        multicast=wifiManager.CreateMulticastLock("NoaDex-LAN");multicast?.Acquire();
        wifi=wifiManager.CreateWifiLock(WifiMode.FullHighPerf,"NoaDex-LAN");wifi?.Acquire();
        _=Task.Run(async()=>{
            try{var stopped=0;while(!lifetime.IsCancellationRequested){await Task.Delay(1500,lifetime.Token);var state=PythonLan.Call("/status");if(!state.GetProperty("running").GetBoolean()){if(++stopped<2)continue;new Handler(Looper.MainLooper!).Post(()=>{if(!PythonLan.Call("/status").GetProperty("running").GetBoolean())StopSelf();});break;}stopped=0;}}
            catch(System.OperationCanceledException){}
        });
    }
    public override StartCommandResult OnStartCommand(Intent? intent,StartCommandFlags flags,int startId)
    {
        if(intent?.Action=="stop"){_ = Task.Run(()=>PythonLan.Call("/stop","POST",new{}));StopSelf();}
        return StartCommandResult.NotSticky;
    }
    public override IBinder? OnBind(Intent? intent)=>null;
    public override void OnDestroy()
    {
        Active=false;lifetime.Cancel();
        // A system/service stop must also close the Python sockets and session.
        try{var state=PythonLan.Call("/status");if(state.GetProperty("running").GetBoolean())PythonLan.Call("/stop","POST",new{});}catch(Exception error){Android.Util.Log.Warn("NoaDex",error.Message);}
        if(multicast?.IsHeld==true)multicast.Release();if(wifi?.IsHeld==true)wifi.Release();base.OnDestroy();
    }
}
