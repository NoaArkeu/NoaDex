using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace NoaDex.Mobile;

/// <summary>Reuse immutable response bytes and revalidate browser copies by content.</summary>
internal sealed class StaticFiles(string site)
{
    private sealed record Cached(long Length,long Modified,Reply Reply,string Tag);
    private readonly ConcurrentDictionary<string,Cached> cache=new();
    internal Reply Read(string path,string? ifNoneMatch=null)
    {
        if(path=="/")path="/index.html";
        string file=Path.GetFullPath(Path.Combine(site,Uri.UnescapeDataString(path.TrimStart('/'))));
        if(!file.StartsWith(Path.GetFullPath(site)+Path.DirectorySeparatorChar,StringComparison.Ordinal)||!File.Exists(file))return Reply.Json(new{error="文件不存在"},404);
        var info=new FileInfo(file);
        // Library binary downloads can be numerous; retain only UI assets in memory.
        bool reusable=!file.StartsWith(Path.Combine(Path.GetFullPath(site),"library")+Path.DirectorySeparatorChar,StringComparison.Ordinal)&&info.Length<=2_000_000;
        Cached value;
        if(!reusable||!cache.TryGetValue(file,out value!)||value.Length!=info.Length||value.Modified!=info.LastWriteTimeUtc.Ticks)
        {
            string type=Path.GetExtension(file).ToLowerInvariant() switch{
                ".html"=>"text/html; charset=utf-8",".js"=>"text/javascript; charset=utf-8",".css"=>"text/css; charset=utf-8",
                ".json"=>"application/json",".png"=>"image/png",".webp"=>"image/webp",".svg"=>"image/svg+xml",_=>"application/octet-stream"};
            byte[] data=File.ReadAllBytes(file);
            if(type.StartsWith("text/html"))data=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(data).Replace("</head>","<script src='/android-bridge.js'></script></head>"));
            string tag="\""+Convert.ToHexString(SHA256.HashData(data))+"\"";
            var headers=new Dictionary<string,string>{{"ETag",tag},{"Cache-Control","private, no-cache"}};
            value=new(info.Length,info.LastWriteTimeUtc.Ticks,new(200,type,data,Headers:headers),tag);
            if(reusable)cache[file]=value;
        }
        if(ifNoneMatch?.Split(',').Any(x=>x.Trim()==value.Tag||x.Trim()=="W/"+value.Tag||x.Trim()=="*")==true)
            return new(304,value.Reply.Type,[],Headers:value.Reply.Headers);
        return value.Reply;
    }
}
