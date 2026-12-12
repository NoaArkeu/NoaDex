using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace NoaDex.Mobile;

internal sealed record Reply(int Status, string Type, byte[] Data, string? FileName = null, Dictionary<string,string>? Headers = null)
{
    internal static Reply Json(object data, int status = 200) => new(status, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(data, Options));
    internal static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}

/// <summary>Small loopback adapter. The generator and database stay the same C# engine.</summary>
internal sealed class LocalServer
{
    private TcpListener listener;
    private readonly int preferredPort;
    private readonly MobileApi api;
    internal int Port { get; private set; }
    internal LocalServer(MobileApi api,int preferredPort=0)
    {
        this.api=api;this.preferredPort=preferredPort;
        listener=new(IPAddress.Loopback,preferredPort);
    }
    internal void Start()
    {
        try{listener.Start();}
        catch(SocketException error)when(preferredPort>0&&error.SocketErrorCode==SocketError.AddressAlreadyInUse){
            listener.Stop();listener=new(IPAddress.Loopback,0);listener.Start();
        }
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        // Start is called by MainActivity on Android's UI synchronization
        // context. Neither accept nor request continuations may inherit it.
        _ = Task.Run(Accept);
    }
    private async Task Accept()
    {
        while (true)
        {
            var client = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
            // A synchronous vault scan or JNI call must not hold up accepting
            // other requests (including status and static page resources).
            _ = Task.Run(() => Process(client));
        }
    }
    private async Task Process(TcpClient client)
    {
        using (client)
        {
            client.ReceiveTimeout = 15000;
            using var stream = client.GetStream();
            using var readDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                var head = new List<byte>();
                var one = new byte[1];
                while (head.Count < 32768)
                {
                    if (await stream.ReadAsync(one, readDeadline.Token).ConfigureAwait(false) == 0) return;
                    head.Add(one[0]);
                    if (head.Count >= 4 && head[^4] == 13 && head[^3] == 10 && head[^2] == 13 && head[^1] == 10) break;
                }
                var lines = Encoding.UTF8.GetString(head.ToArray()).Split("\r\n");
                var request = lines[0].Split(' ');
                var headers = lines.Skip(1).Where(x => x.Contains(':')).Select(x => x.Split(':',2)).ToDictionary(x=>x[0],x=>x[1].Trim(),StringComparer.OrdinalIgnoreCase);
                if(headers.TryGetValue("Origin",out var origin)&&origin!=$"http://127.0.0.1:{Port}")throw new InvalidOperationException("仅接受本机页面请求");
                var length = headers.TryGetValue("Content-Length",out var size) ? int.Parse(size) : 0;
                if (length < 0 || length > 4_000_000) throw new InvalidDataException("请求太大");
                var body = new byte[length];
                await stream.ReadExactlyAsync(body, readDeadline.Token).ConfigureAwait(false);
                var uri = new System.Uri("http://localhost" + request[1]);
                var reply = await api.Handle(request[0], uri, Encoding.UTF8.GetString(body),headers.GetValueOrDefault("If-None-Match")).ConfigureAwait(false);
                var result = new StringBuilder($"HTTP/1.1 {reply.Status} {(reply.Status == 200 ? "OK" : reply.Status == 304 ? "Not Modified" : "Error")}\r\nContent-Type: {reply.Type}\r\nContent-Length: {reply.Data.Length}\r\nConnection: close\r\nX-Content-Type-Options: nosniff\r\n");
                if (reply.FileName != null) result.Append($"Content-Disposition: attachment; filename=\"{reply.FileName.Replace("\"", "_")}\"\r\n");
                if (reply.Headers != null) foreach (var (key,value) in reply.Headers) result.Append(key).Append(": ").Append(value).Append("\r\n");
                result.Append("\r\n");
                await stream.WriteAsync(Encoding.UTF8.GetBytes(result.ToString())).ConfigureAwait(false);
                await stream.WriteAsync(reply.Data).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Android.Util.Log.Error("NoaDex",ex.ToString());
                try
                {
                    var error = Reply.Json(new { error = ex.Message, summary = new[]{ex.Message} },400);
                    await stream.WriteAsync(Encoding.UTF8.GetBytes($"HTTP/1.1 400 Error\r\nContent-Type: application/json\r\nContent-Length: {error.Data.Length}\r\nConnection: close\r\n\r\n"));
                    await stream.WriteAsync(error.Data);
                }
                catch(IOException) { }
            }
        }
    }
}
