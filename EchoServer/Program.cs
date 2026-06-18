var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHostedService<TcpEchoServer>();
builder.Services.AddHostedService<UdpEchoServer>();

var app = builder.Build();

app.UseWebSockets();

app.MapGet("/", (HttpContext context, IConfiguration configuration) =>
{
    var tcpPort = configuration.GetValue("TcpEcho:Port", 5001);
    var udpPort = configuration.GetValue("UdpEcho:Port", 5002);
    var host = context.Request.Host;

    return Results.Text($"""
Echo server is running.

WebSocket: ws://{host}/ws
TCP:       localhost:{tcpPort}
UDP:       localhost:{udpPort}

TCP/UDP frame format: 4-byte big-endian body length header + body bytes.
""");
});

app.Map("/ws", WebSocketEchoEndpoint.HandleAsync);

app.Run();
