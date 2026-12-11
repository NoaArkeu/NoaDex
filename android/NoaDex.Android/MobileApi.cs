using System.IO.Compression;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PKHeX.Core;
using PKHeX.Core.AutoMod;
using PkGenerator.Engine;

namespace NoaDex.Mobile;

internal sealed class MobileApi
{
    internal readonly string Root;
    internal string Site => Path.Combine(Root,"site");
    internal string Exports => Path.Combine(Root,"exports");
    private readonly SemaphoreSlim generate = new(1,1);
    private readonly FormPrebuilder prebuilder;
    private readonly Action<bool> exchangeLifetime;
    internal MobileApi(string root, Action<bool> exchangeLifetime)
    {
        Root=root;this.exchangeLifetime=exchangeLifetime;
        Environment.SetEnvironmentVariable("PK_DATA_DIR",Path.Combine(root,"data"));
        Environment.SetEnvironmentVariable("PK_EXPORT_DIR",Exports);
        Directory.CreateDirectory(Exports);Directory.CreateDirectory(Path.Combine(Exports,"received"));
        APILegality.SetAllLegalRibbons=true;APILegality.SetMatchingBalls=true;APILegality.ForceSpecifiedBall=true;
        APILegality.UseCompetitiveMarkings=true;APILegality.AllowTrainerOverride=false;APILegality.Timeout=6;
        Gen9StorageMigration.Run(Path.Combine(root,"data/form_vault"));
        prebuilder=new FormPrebuilder(Site);
    }
    private static JsonElement Body(string text) => JsonDocument.Parse(string.IsNullOrEmpty(text)?"{}":text).RootElement.Clone();
    private static string? Str(JsonElement value,string key) => value.TryGetProperty(key,out var p)&&p.ValueKind==JsonValueKind.String?p.GetString():null;
    private static int Num(JsonElement value,string key,int fallback=0)=>value.TryGetProperty(key,out var p)&&p.ValueKind==JsonValueKind.Number?p.GetInt32():fallback;
    private static string? Query(System.Uri uri,string key) => uri.Query.TrimStart('?').Split('&').Select(x=>x.Split('=',2)).Where(x=>x[0]==key).Select(x=>Uri.UnescapeDataString(x.Length>1?x[1].Replace('+',' '):"")).FirstOrDefault();
    private static int QueryInt(System.Uri uri,string key,int fallback)=>int.TryParse(Query(uri,key),out var n)?n:fallback;

    internal async Task<Reply> Handle(string method,System.Uri uri,string text)
    {
        var path=uri.AbsolutePath;var body=Body(text);
        if(!path.StartsWith("/api/"))return Static(path);
        try
        {
            switch(path)
            {
                case "/api/health":return Reply.Json(new {status="healthy",version="1.2.1-alpha4",platform="Android",vaultCount=MasterTemplateVault.Count,offline=true,trackerPolicy=HomeTrackerPolicy.Revision});
                case "/api/visual/options":
                    if(method!="POST")return Reply.Json(new{error="请使用 POST 请求"},405);
                    var options=await VisualEditorOptions.GetAsync(new VisualOptionsRequest(Str(body,"header")??"",Str(body,"forceContainer"),Str(body,"honorMode"),Num(body,"level",100),body.TryGetProperty("shiny",out var optionsShiny)&&optionsShiny.ValueKind==JsonValueKind.True,Str(body,"ball")));
                    return Reply.Json(options,options.StatusCode);
                case "/api/legality/check":
                    if(method!="POST")return Reply.Json(new{error="请使用 POST 请求"},405);
                    var check=await VisualLegalityChecker.CheckAsync(new VisualLegalityRequest(Str(body,"text")??"",Str(body,"forceContainer"),Str(body,"honorMode"),Str(body,"targetTrainerName"),Str(body,"targetLanguage")));
                    return Reply.Json(check,check.StatusCode);
                case "/api/generate":return await Generate(body);
                case "/api/templates":return Reply.Json(new {vaultCount=MasterTemplateVault.Count,prebuild=prebuilder.State,templates=MasterTemplateVault.GetAll().Take(100)});
                case "/api/templates/prebuild":
                    var start=(ushort)Num(body,"startSpecies",1);var end=(ushort)Num(body,"endSpecies",1025);var mode=Str(body,"honorMode")??"HighestHonor";
                    if(start<1||end>1025||start>end)return Reply.Json(new {error="编号范围应为1–1025"},400);
                    if(body.TryGetProperty("dryRun",out var dry)&&dry.ValueKind==JsonValueKind.True){var plan=prebuilder.Plan(start,end,mode);return Reply.Json(new{dryRun=true,total=plan.Length,variants=plan.Select(t=>t.Variant.Key).Distinct().Count()});}
                    if(!prebuilder.TryStart(start,end,mode,out var tasks))return Reply.Json(new {error="预构建正在运行"},409);
                    return Reply.Json(new{started=true,total=tasks.Length,variants=tasks.Select(t=>t.Variant.Key).Distinct().Count()},202);
                case "/api/vault/sample-audit":return Reply.Json(new VaultSampler(Site).Sample(Math.Clamp(Num(body,"count",24),6,60),body.TryGetProperty("seed",out var seed)?seed.GetInt32():null));
                case "/api/vault/index":return Reply.Json(VaultBrowseIndex.Status());
                case "/api/vault/index/refresh":VaultBrowseIndex.Refresh();return Reply.Json(VaultBrowseIndex.Status());
                case "/api/vault":return Vault(uri);
                case "/api/vault/download-zip":return VaultZip(uri);
                case "/api/vault/regenerate":return await Regenerate(body);
                case "/api/audit":return Reply.Json(new{error="Android 实验版暂不运行桌面版45项回归。请使用随机抽测或手机本地生成自检。"},501);
                case "/api/swsh/netinfo":return Reply.Json(new{ip=Networks().FirstOrDefault()?.Ip??"",iface="Android",source="android-interfaces",candidates=Networks()});
                case "/api/swsh/files":return Reply.Json(new{files=Directory.GetFiles(Exports,"*.pk8").Select(f=>new FileInfo(f)).OrderByDescending(f=>f.LastWriteTimeUtc).Select(f=>new{name=f.Name,size=f.Length,modified=f.LastWriteTimeUtc})});
                case "/api/swsh/received/list":return Received();
                case "/api/swsh/received":
                    var last=Directory.GetFiles(Path.Combine(Exports,"received"),"*.pk8").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
                    return last==null?Reply.Json(new{error="尚未收到精灵"},404):FileReply(last);
                case "/api/swsh/status":
                    var status=PythonLan.Call("/status");if(status.TryGetProperty("running",out var running)&&!running.GetBoolean())exchangeLifetime(false);
                    var picked=Networks().FirstOrDefault();return Reply.Json(new{success=true,available=true,data=status,detectedIp=picked?.Ip??"",detectedIface=picked?.Name??"",detectedSource="android-interfaces",ipStale=false});
                case "/api/swsh/queue":return Lan("/queue",body);
                case "/api/swsh/queue/manage":return Lan("/queue/manage",body);
                case "/api/swsh/next":
                    var restart=!body.TryGetProperty("restart",out var restartFlag)||restartFlag.ValueKind==JsonValueKind.True;
                    if(restart){PythonLan.Call("/stop","POST",new{});await Task.Delay(250);}
                    var next=PythonLan.Call("/next","POST",body);
                    if(restart)exchangeLifetime(next.TryGetProperty("success",out var nextOk)&&nextOk.GetBoolean());
                    return Reply.Json(new{success=next.TryGetProperty("success",out var nextSuccess)&&nextSuccess.GetBoolean(),available=true,data=next});
                case "/api/swsh/stop":var stopped=Lan("/stop",body);exchangeLifetime(false);return stopped;
                case "/api/swsh/start":
                    var ip=Str(body,"ourIp");if(string.IsNullOrWhiteSpace(ip))ip=Networks().FirstOrDefault()?.Ip;
                    if(!SwshNetwork.IsPrivateLanIpv4(ip))return Reply.Json(new{success=false,available=true,message="没有可用的Wi-Fi/热点地址，请连接局域网或开启热点后重试"});
                    var network=Networks().FirstOrDefault(x=>x.Ip==ip);
                    var started=PythonLan.Call("/start","POST",new{ourIp=ip,playerName=Str(body,"playerName")??"NoaDex",idleSeconds=Num(body,"idleSeconds",600)},network?.Broadcast);
                    if(started.TryGetProperty("success",out var ok))exchangeLifetime(ok.GetBoolean());
                    return Reply.Json(new{success=started.GetProperty("success").GetBoolean(),available=true,data=started,usedIp=ip,ipSource="Android"});
                case "/api/mobile/networks":return Reply.Json(new{interfaces=Networks(),note="同路由器优先；热点需选择热点接口。UDP诊断通过不代表实体Switch交换通过。"});
                case "/api/mobile/udp-test":return await UdpTest();
                case "/api/mobile/selftest":case "/api/selftest":return await SelfTest();
                case "/api/lan/presets":return Reply.Json(Array.Empty<object>());
                case "/api/lan/status":return Reply.Json(new{available=false,running=false,logs=new[]{"Android使用局域网直连，不提供Docker公网中继控制"}});
                default:
                    if(path.StartsWith("/api/vault/file/"))return SafeFile(MasterTemplateVault.StorageDirectory,Uri.UnescapeDataString(path[16..]));
                    if(path.StartsWith("/api/swsh/received/"))return SafeFile(Path.Combine(Exports,"received"),Uri.UnescapeDataString(path[19..]));
                    return Reply.Json(new {error="Android实验版尚未接入此入口："+path},404);
            }
        }
        catch(Exception ex)
        {
            Android.Util.Log.Error("NoaDex",ex.ToString());
            return Reply.Json(new{error=ex.Message,summary=ex is LegalityFailureException failure?failure.Reasons:LegalityFeedback.Shorten(ex.Message),legalityReport=ex is LegalityFailureException legal?legal.LegalityReport:null},400);
        }
    }

    private Reply Static(string path)
    {
        if(path=="/")path="/index.html";
        var file=Path.GetFullPath(Path.Combine(Site,Uri.UnescapeDataString(path.TrimStart('/'))));
        if(!file.StartsWith(Path.GetFullPath(Site)+Path.DirectorySeparatorChar)||!File.Exists(file))return Reply.Json(new{error="文件不存在"},404);
        var type=Path.GetExtension(file).ToLowerInvariant() switch{".html"=>"text/html; charset=utf-8",".js"=>"text/javascript; charset=utf-8",".css"=>"text/css; charset=utf-8",".json"=>"application/json",".png"=>"image/png",".svg"=>"image/svg+xml",_=>"application/octet-stream"};
        var data=File.ReadAllBytes(file);
        if(type.StartsWith("text/html"))data=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(data).Replace("</head>","<script src='/android-bridge.js'></script></head>"));
        return new(200,type,data);
    }

    private async Task<Reply> Generate(JsonElement request)
    {
        var text=Str(request,"text");if(string.IsNullOrWhiteSpace(text))throw new ArgumentException("输入不能为空");
        await generate.WaitAsync();
        try
        {
            var results=new List<CollectorResult>();
            foreach(var block in Regex.Split(text.Trim(),@"\r?\n\s*\r?\n").Where(x=>!string.IsNullOrWhiteSpace(x)))
            {
                var lines=block.Split('\n').Select(x=>x.Trim()).Where(x=>x.Length>0).ToList();var container=Str(request,"forceContainer");var mode=Str(request,"honorMode")??"HighestHonor";
                var game=lines.FirstOrDefault(x=>x.StartsWith("// Game:",StringComparison.OrdinalIgnoreCase));
                if(game!=null){var value=game.Split(':',2)[1].Trim().ToUpperInvariant();if(value!="AUTO")container=value;lines.Remove(game);}
                var modeLine=lines.FirstOrDefault(x=>x.StartsWith("// Mode:",StringComparison.OrdinalIgnoreCase));if(modeLine!=null){mode=modeLine.Split(':',2)[1].Trim();lines.Remove(modeLine);}
                if(!lines.Any(x=>x.StartsWith("Shiny:",StringComparison.OrdinalIgnoreCase))&&!lines.Any(x=>x.StartsWith("Ball:",StringComparison.OrdinalIgnoreCase)&&x.Contains("Cherish",StringComparison.OrdinalIgnoreCase))&&
                    (request.TryGetProperty("defaultShiny",out var shiny)&&shiny.ValueKind==JsonValueKind.True||mode=="ForceShiny"))lines.Add("Shiny: Yes");
                var result=CollectorEngine.GenerateBest(string.Join('\n',lines),container,mode,Str(request,"targetTrainerName"),Str(request,"targetLanguage"));
                var check=new LegalityAnalysis(result.Pokemon);if(!check.Valid)throw new LegalityFailureException("最终文件不合法",check);
                using(var stream=new FileStream(Path.Combine(Exports,result.FileName),FileMode.CreateNew))await stream.WriteAsync(result.RawBytes);
                results.Add(result);
            }
            var summary=string.Join('\n',results.Select(r=>$"{r.FileName} | {r.OriginDescription} | 综合评分:{r.Score} | {string.Join(" · ",r.Highlights)}"));
            var headers=new Dictionary<string,string>{{"X-Pk-Summary",Uri.EscapeDataString(summary)}};
            if(results.Count==1)return new(200,"application/octet-stream",results[0].RawBytes,results[0].FileName,headers);
            using var ms=new MemoryStream();using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true))foreach(var r in results){using var entry=zip.CreateEntry(r.FileName).Open();entry.Write(r.RawBytes);}
            return new(200,"application/zip",ms.ToArray(),$"NoaDex_Batch_{Guid.NewGuid():N}.zip",headers);
        }
        finally{generate.Release();}
    }

    private VaultBrowseEntry[] Filter(System.Uri uri,VaultBrowseEntry[]? snapshot=null)
    {
        var q=(Query(uri,"q")??"").Trim();var gen=QueryInt(uri,"gen",0);var ball=Query(uri,"ball");var shiny=Query(uri,"shiny");
        return (snapshot??VaultBrowseIndex.Snapshot()).Where(x=>(gen<=0||x.Gen==gen)&&(string.IsNullOrEmpty(ball)||x.BallEn.Contains(ball,StringComparison.OrdinalIgnoreCase)||x.BallZh.Contains(ball))&&
            (string.IsNullOrEmpty(shiny)||x.IsShiny==(shiny=="1"))&&(q.Length==0||x.SpeciesZh.Contains(q)||x.SpeciesEn.Contains(q,StringComparison.OrdinalIgnoreCase)||x.FileName.Contains(q,StringComparison.OrdinalIgnoreCase)||x.Species.ToString()==q||x.OriginZh.Contains(q)||x.BallZh.Contains(q))).ToArray();
    }
    private Reply Vault(System.Uri uri)
    {
        var snapshot=VaultBrowseIndex.Snapshot();var filtered=Filter(uri,snapshot);var offset=Math.Max(0,QueryInt(uri,"offset",0));var limit=Math.Clamp(QueryInt(uri,"limit",50),1,500);
        return Reply.Json(new{totalVaultFiles=snapshot.Length,totalMatched=filtered.Length,offset,limit,items=filtered.Skip(offset).Take(limit).Select(x=>new{
            fileName=x.FileName,parseError=x.ParseError,species=x.Species,form=x.Form,gender=x.Gender,speciesName=x.SpeciesZh,speciesNameEn=x.SpeciesEn,gen=x.Gen,originGen=x.OriginGen,
            ball=x.BallEn,ballZh=x.BallZh,originGame=x.OriginEn,originGameZh=x.OriginZh,language=x.Language,isShiny=x.IsShiny,hasEarthRibbon=x.HasEarthRibbon,ribbonsCount=x.RibbonsCount,metLocation=x.MetLocation,sizeBytes=x.SizeBytes})});
    }
    private Reply VaultZip(System.Uri uri)
    {
        using var ms=new MemoryStream();using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true))foreach(var x in Filter(uri)){if(x.ParseError||!File.Exists(x.FullPath))continue;using var target=zip.CreateEntry(x.FileName).Open();target.Write(File.ReadAllBytes(x.FullPath));}
        return new(200,"application/zip",ms.ToArray(),$"NoaDex_Vault_{Guid.NewGuid():N}.zip");
    }
    private async Task<Reply> Regenerate(JsonElement body)
    {
        var text=Str(body,"showdown")??Str(body,"text")??Str(body,"species")??"";
        if(string.IsNullOrWhiteSpace(text))throw new ArgumentException("缺少物种或Showdown配置");
        var lines=text.Split('\n').Select(x=>x.Trim()).Where(x=>x.Length>0).ToList();
        var zh=GameInfo.GetStrings("zh-Hans");
        // Match the desktop entry's name/ball translation without changing engine policy.
        var species=Array.IndexOf(zh.Species.ToArray(),lines[0]);
        if(species>0)lines[0]=GameInfo.Strings.Species[species];
        if(!lines.Any(x=>x.StartsWith("Level:",StringComparison.OrdinalIgnoreCase)))lines.Add("Level: 100");
        if(body.TryGetProperty("shiny",out var shiny)){lines.RemoveAll(x=>x.StartsWith("Shiny:",StringComparison.OrdinalIgnoreCase));lines.Add("Shiny: "+(shiny.ValueKind==JsonValueKind.True?"Yes":"No"));}
        var ball=Str(body,"ball");if(!string.IsNullOrEmpty(ball)){var ballId=Array.IndexOf(zh.balllist,ball);if(ballId>0)ball=((Ball)ballId).ToString();lines.RemoveAll(x=>x.StartsWith("Ball:",StringComparison.OrdinalIgnoreCase));lines.Add("Ball: "+ball);}
        text=string.Join('\n',lines);var mode=Str(body,"honorMode")??"HighestHonor";
        var normalizedMode=string.Equals(mode,"ForceShiny",StringComparison.OrdinalIgnoreCase)?"ForceShiny":"HighestHonor";
        await generate.WaitAsync();
        try{
            var parsed=new ShowdownSet(CollectorEngine.NormalizeChampionsFormat(text));
            if(parsed.Species==0)throw new ArgumentException("无法识别物种");
            foreach(var format in new[]{"PK8","PK7","PK9"})foreach(var isShiny in new[]{true,false}){
                MasterTemplateVault.Invalidate(parsed.Species,parsed.Form,format,CollectorEngine.GetVaultHonorMode(normalizedMode,isShiny));
                if(parsed.Species==774&&parsed.Form==0)MasterTemplateVault.Invalidate(parsed.Species,7,format,CollectorEngine.GetVaultHonorMode(normalizedMode,isShiny));
            }
            var result=CollectorEngine.GenerateBest(text,Str(body,"forceContainer"),mode);
            var la=new LegalityAnalysis(result.Pokemon);if(!la.Valid)throw new LegalityFailureException("重铸结果不合法",la);
            MasterTemplateVault.SaveTemplate(result.Pokemon,result.ContainerFormat,CollectorEngine.GetVaultHonorMode(normalizedMode,result.Pokemon.IsShiny),result.HasEarthRibbon,result.RibbonAndMarkCount,result.Score);
            using(var output=new FileStream(Path.Combine(Exports,result.FileName),FileMode.CreateNew))await output.WriteAsync(result.RawBytes);
            return Reply.Json(new{success=true,fileName=result.FileName,containerFormat=result.ContainerFormat,vaultCount=MasterTemplateVault.Count,species=result.Pokemon.Species,speciesName=zh.Species[result.Pokemon.Species],originGame=result.Pokemon.Version.ToString(),originGen=(int)result.Pokemon.Generation,ball=((Ball)result.Pokemon.Ball).ToString(),isShiny=result.Pokemon.IsShiny,hasEarthRibbon=result.HasEarthRibbon,ribbonsCount=result.RibbonAndMarkCount,isValid=true,summary=LegalityFeedback.Reasons(la),legality="本地合法性校验通过"});
        }finally{generate.Release();}
    }
    private static Reply FileReply(string file)=>new(200,"application/octet-stream",File.ReadAllBytes(file),Path.GetFileName(file));
    private static Reply SafeFile(string root,string name)=>Path.GetFileName(name)==name&&File.Exists(Path.Combine(root,name))?FileReply(Path.Combine(root,name)):Reply.Json(new{error="文件不存在"},404);
    private Reply Received()
    {
        var zh=GameInfo.GetStrings("zh-Hans");var items=Directory.GetFiles(Path.Combine(Exports,"received"),"*.pk8").Select(f=>new FileInfo(f)).OrderByDescending(f=>f.LastWriteTimeUtc).Take(50).Select(f=>{
            var pk=EntityFormat.GetFromBytes(File.ReadAllBytes(f.FullName),EntityContext.Gen8);return new{fileName=f.Name,parseError=pk==null,species=pk?.Species??0,speciesName=pk==null?f.Name:zh.Species[pk.Species],speciesNameEn=pk==null?f.Name:GameInfo.Strings.Species[pk.Species],level=pk?.CurrentLevel??0,isShiny=pk?.IsShiny??false,gender=pk?.Gender??2,ball=pk==null?"Unknown":((Ball)pk.Ball).ToString(),ballZh=pk==null?"未知":zh.balllist[pk.Ball],ot=pk?.OriginalTrainerName??"-",tid=pk?.DisplayTID.ToString()??"-",nature=pk?.Nature.ToString()??"-",sizeBytes=f.Length,receivedAt=f.LastWriteTimeUtc.ToString("O")};}).ToArray();return Reply.Json(new{success=true,count=items.Length,items});
    }
    private static Reply Lan(string path,JsonElement body){var data=PythonLan.Call(path,"POST",body);var success=data.TryGetProperty("success",out var ok)&&ok.GetBoolean();return Reply.Json(new{success,available=true,data,message=data.TryGetProperty("message",out var msg)?msg.GetString():""});}

    internal sealed record NetworkRow(string Name,string Ip,string Broadcast,int PrefixLength);
    internal static List<NetworkRow> Networks()
    {
        var result=new List<NetworkRow>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())foreach(var address in nic.GetIPProperties().UnicastAddresses){
            if(address.Address.AddressFamily!=AddressFamily.InterNetwork||!SwshNetwork.IsPrivateLanIpv4(address.Address.ToString()))continue;
            var bytes=address.Address.GetAddressBytes();var prefix=address.PrefixLength;var mask=prefix<=0?0u:uint.MaxValue<<(32-prefix);var value=(uint)(bytes[0]<<24|bytes[1]<<16|bytes[2]<<8|bytes[3]);var broadcast=value|~mask;
            result.Add(new(nic.Name,address.Address.ToString(),$"{broadcast>>24}.{(broadcast>>16)&255}.{(broadcast>>8)&255}.{broadcast&255}",prefix));
        }
        return result.OrderBy(x=>x.Name.StartsWith("wlan")?0:x.Name.StartsWith("ap")||x.Name.Contains("swlan")?1:2).ToList();
    }
    private static async Task<Reply> UdpTest()
    {
        using var receiver=new UdpClient(new IPEndPoint(IPAddress.Loopback,0));using var sender=new UdpClient();var payload=Encoding.ASCII.GetBytes("NoaDex-UDP-"+Guid.NewGuid());
        await sender.SendAsync(payload,(IPEndPoint)receiver.Client.LocalEndPoint!);var got=await receiver.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(3));
        return Reply.Json(new{passed=got.Buffer.SequenceEqual(payload),scope="手机内部UDP回环",interfaces=Networks(),physicalSwitchTested=false});
    }
    private async Task<Reply> SelfTest()
    {
        if(!await generate.WaitAsync(0))return Reply.Json(new{error="本地引擎正忙，请等待当前生成或自检完成后重试。"},409);
        try{
            var results=new List<object>();var passed=true;
            foreach(var sample in new[]{("Indeedee-F (F)\nShiny: No","PK8",(ushort)876,(byte)1), ("Ninetales-Alola\nShiny: Yes","PK8",(ushort)38,(byte)1), ("Gholdengo\nShiny: No","PK9",(ushort)1000,(byte)0)}){
                try{var result=CollectorEngine.GenerateBest(sample.Item1,sample.Item2,"HighestHonor",persistTemplate:false);var la=new LegalityAnalysis(result.Pokemon);var ok=la.Valid&&result.Pokemon.Species==sample.Item3&&result.Pokemon.Form==sample.Item4&&result.Pokemon.IsShiny==(sample.Item3==38)&&(sample.Item3!=876||result.Pokemon.Gender==1);passed&=ok;
                    results.Add(new{name=sample.Item1.Split('\n')[0],passed=ok,species=result.Pokemon.Species,form=result.Pokemon.Form,gender=result.Pokemon.Gender,isShiny=result.Pokemon.IsShiny,container=result.ContainerFormat,fromMasterVault=result.FromMasterVault,summary=LegalityFeedback.Reasons(la)});
                }catch(Exception e){passed=false;results.Add(new{name=sample.Item1,passed=false,error=e.Message});}}
            var audit=new VaultSampler(Site).Sample(24,1153088367);var auditJson=JsonSerializer.SerializeToElement(audit,Reply.Options);passed&=auditJson.GetProperty("failed").GetInt32()==0;
            return Reply.Json(new{allPassed=passed,platform="Android",reports=results,audit});
        }finally{generate.Release();}
    }
}
