using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Net.WebSockets;

var options = ClientOptions.Parse(args);
if (options is null)
{
    ClientOptions.PrintUsage();
    return 1;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

try
{
    await RunAsync(options, cancellation.Token);
    return 0;
}
catch (OperationCanceledException)
{
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static async Task RunAsync(ClientOptions options, CancellationToken cancellationToken)
{
    using var durationCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    if (options.DurationSeconds is not null)
    {
        durationCancellation.CancelAfter(TimeSpan.FromSeconds(options.DurationSeconds.Value));
    }

    cancellationToken = durationCancellation.Token;

    var body = CreateBody(options.Size);

    Console.WriteLine($"Transport: {options.Transport}");
    Console.WriteLine($"Body size: {options.Size:N0} bytes");
    Console.WriteLine("Press Ctrl+C to stop.");

    await using var reporter = new ThroughputReporter();
    switch (options.Transport)
    {
        case Transport.Tcp:
            await RunTcpAsync(options, body, reporter, cancellationToken);
            break;
        case Transport.Udp:
            await RunUdpAsync(options, body, reporter, cancellationToken);
            break;
        case Transport.WebSocket:
            await RunWebSocketAsync(options, body, reporter, cancellationToken);
            break;
    }
}

static async Task RunTcpAsync(
    ClientOptions options,
    byte[] sendBody,
    ThroughputReporter reporter,
    CancellationToken cancellationToken)
{
    using var client = new TcpClient();
    await client.ConnectAsync(options.Host, options.TcpPort, cancellationToken);
    client.NoDelay = true;

    await using var stream = client.GetStream();
    var sendFrame = CreateFrame(sendBody);
    var receiveHeader = new byte[4];
    var receiveBody = new byte[sendBody.Length];

    Console.WriteLine($"Connected to tcp://{options.Host}:{options.TcpPort}");
    reporter.Start(cancellationToken);

    while (!cancellationToken.IsCancellationRequested)
    {
        await stream.WriteAsync(sendFrame, cancellationToken);

        await ReadExactAsync(stream, receiveHeader, cancellationToken);

        var bodySize = BinaryPrimitives.ReadInt32BigEndian(receiveHeader);
        if (bodySize != receiveBody.Length)
        {
            throw new InvalidDataException($"Unexpected echo body size: {bodySize}, expected {receiveBody.Length}.");
        }

        await ReadExactAsync(stream, receiveBody, cancellationToken);
        ValidateEchoBody(sendBody, receiveBody, "TCP");

        reporter.Increment();
    }
}

static async Task RunWebSocketAsync(
    ClientOptions options,
    byte[] sendBody,
    ThroughputReporter reporter,
    CancellationToken cancellationToken)
{
    using var socket = new ClientWebSocket();
    await socket.ConnectAsync(options.WebSocketUri, cancellationToken);

    var receiveBody = new byte[sendBody.Length];

    Console.WriteLine($"Connected to {options.WebSocketUri}");
    reporter.Start(cancellationToken);

    while (!cancellationToken.IsCancellationRequested)
    {
        await socket.SendAsync(sendBody, WebSocketMessageType.Binary, endOfMessage: true, cancellationToken);
        await ReceiveWebSocketBodyAsync(socket, receiveBody, cancellationToken);
        ValidateEchoBody(sendBody, receiveBody, "WebSocket");

        reporter.Increment();
    }
}

static async Task RunUdpAsync(
    ClientOptions options,
    byte[] sendBody,
    ThroughputReporter reporter,
    CancellationToken cancellationToken)
{
    using var udp = new UdpClient();
    udp.Connect(options.Host, options.UdpPort);

    var sendFrame = CreateFrame(sendBody);
    var receiveBody = new byte[sendBody.Length];

    Console.WriteLine($"Connected to udp://{options.Host}:{options.UdpPort}");
    reporter.Start(cancellationToken);

    while (!cancellationToken.IsCancellationRequested)
    {
        await udp.SendAsync(sendFrame, cancellationToken);

        var result = await udp.ReceiveAsync(cancellationToken);
        var receiveFrame = result.Buffer;
        if (receiveFrame.Length < 4)
        {
            throw new InvalidDataException("UDP echo frame is smaller than the header.");
        }

        var bodySize = BinaryPrimitives.ReadInt32BigEndian(receiveFrame.AsSpan(0, 4));
        if (bodySize != receiveBody.Length || receiveFrame.Length != receiveBody.Length + 4)
        {
            throw new InvalidDataException(
                $"Unexpected UDP echo body size: {bodySize}, datagram size {receiveFrame.Length}, expected {receiveBody.Length}.");
        }

        receiveFrame.AsSpan(4).CopyTo(receiveBody);
        ValidateEchoBody(sendBody, receiveBody, "UDP");

        reporter.Increment();
    }
}

static byte[] CreateFrame(byte[] body)
{
    var frame = new byte[4 + body.Length];
    BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(0, 4), body.Length);
    body.CopyTo(frame, 4);
    return frame;
}

static void ValidateEchoBody(byte[] expected, byte[] actual, string transport)
{
    if (!expected.AsSpan().SequenceEqual(actual))
    {
        throw new InvalidDataException($"{transport} echo body mismatch.");
    }
}

static byte[] CreateBody(int size)
{
    var body = new byte[size];

    for (var i = 0; i < body.Length; i++)
    {
        body[i] = (byte)(i % 251);
    }

    return body;
}

static async Task ReceiveWebSocketBodyAsync(
    ClientWebSocket socket,
    byte[] receiveBody,
    CancellationToken cancellationToken)
{
    var totalRead = 0;
    ValueWebSocketReceiveResult result;

    do
    {
        var target = receiveBody.AsMemory(totalRead);
        result = await socket.ReceiveAsync(target, cancellationToken);

        if (result.MessageType == WebSocketMessageType.Close)
        {
            throw new EndOfStreamException("The server closed the WebSocket connection.");
        }

        totalRead += result.Count;
        if (totalRead > receiveBody.Length)
        {
            throw new InvalidDataException("WebSocket echo body is larger than expected.");
        }
    }
    while (!result.EndOfMessage);

    if (result.MessageType != WebSocketMessageType.Binary)
    {
        throw new InvalidDataException($"Unexpected WebSocket message type: {result.MessageType}.");
    }

    if (totalRead != receiveBody.Length)
    {
        throw new InvalidDataException($"Unexpected WebSocket body size: {totalRead}, expected {receiveBody.Length}.");
    }
}

static async Task ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken cancellationToken)
{
    var totalRead = 0;

    while (totalRead < buffer.Length)
    {
        var read = await stream.ReadAsync(
            buffer.AsMemory(totalRead, buffer.Length - totalRead),
            cancellationToken);

        if (read == 0)
        {
            throw new EndOfStreamException("The server closed the TCP connection.");
        }

        totalRead += read;
    }
}

sealed class ThroughputReporter : IAsyncDisposable
{
    private readonly PeriodicTimer _timer = new(TimeSpan.FromSeconds(1));
    private readonly Stopwatch _started = new();
    private long _total;
    private long _lastTotal;
    private Task? _task;

    public void Start(CancellationToken cancellationToken)
    {
        _started.Start();
        _task = Task.Run(async () =>
        {
            while (await _timer.WaitForNextTickAsync(cancellationToken))
            {
                var currentTotal = Interlocked.Read(ref _total);
                var perSecond = currentTotal - _lastTotal;
                _lastTotal = currentTotal;

                Console.WriteLine(
                    $"{DateTimeOffset.Now:HH:mm:ss} {perSecond:N0} ping-pong/sec, total {currentTotal:N0}, avg {currentTotal / Math.Max(_started.Elapsed.TotalSeconds, 1):N0}/sec");
            }
        }, cancellationToken);
    }

    public void Increment()
    {
        Interlocked.Increment(ref _total);
    }

    public async ValueTask DisposeAsync()
    {
        _timer.Dispose();

        if (_task is null)
        {
            return;
        }

        try
        {
            await _task;
        }
        catch (OperationCanceledException)
        {
        }
    }
}

enum Transport
{
    Tcp,
    Udp,
    WebSocket
}

sealed record ClientOptions(
    Transport Transport,
    string Host,
    int TcpPort,
    int UdpPort,
    Uri WebSocketUri,
    int Size,
    int? DurationSeconds)
{
    public static ClientOptions? Parse(string[] args)
    {
        var transport = Transport.Tcp;
        var host = "localhost";
        int? port = null;
        var wsPath = "/ws";
        Uri? wsUri = null;
        int? size = null;
        int? durationSeconds = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--transport" when TryReadValue(args, ref i, out var value) && TryParseTransport(value, out var parsedTransport):
                    transport = parsedTransport;
                    break;
                case "--host" when TryReadValue(args, ref i, out var value):
                    host = value;
                    break;
                case "--port" when TryReadValue(args, ref i, out var value) && int.TryParse(value, out var parsedPort):
                    port = parsedPort;
                    break;
                case "--ws-url" when TryReadValue(args, ref i, out var value) && Uri.TryCreate(value, UriKind.Absolute, out var parsedUri):
                    wsUri = parsedUri;
                    break;
                case "--ws-path" when TryReadValue(args, ref i, out var value):
                    wsPath = value;
                    break;
                case "--size" when TryReadValue(args, ref i, out var value) && int.TryParse(value, out var parsedSize):
                    size = parsedSize;
                    break;
                case "--duration-seconds" when TryReadValue(args, ref i, out var value) && int.TryParse(value, out var parsedDurationSeconds):
                    durationSeconds = parsedDurationSeconds;
                    break;
                case "-h":
                case "--help":
                    return null;
                default:
                    return null;
            }
        }

        if (string.IsNullOrWhiteSpace(host) ||
            port is <= 0 or > 65535 ||
            size is null or < 0 ||
            durationSeconds is not null and <= 0 ||
            !wsPath.StartsWith('/'))
        {
            return null;
        }

        var tcpPort = port ?? 5001;
        var udpPort = port ?? 5002;
        var webSocketUri = wsUri ?? new Uri($"ws://{host}:{port ?? 8080}{wsPath}");
        if (webSocketUri.Scheme is not ("ws" or "wss"))
        {
            return null;
        }

        return new ClientOptions(transport, host, tcpPort, udpPort, webSocketUri, size.Value, durationSeconds);
    }

    public static void PrintUsage()
    {
        Console.WriteLine("""
Usage:
  dotnet run --project EchoClient -- --transport tcp --size <bytes> [--host localhost] [--port 5001] [--duration-seconds 10]
  dotnet run --project EchoClient -- --transport udp --size <bytes> [--host localhost] [--port 5002] [--duration-seconds 10]
  dotnet run --project EchoClient -- --transport ws  --size <bytes> [--host localhost] [--port 8080] [--ws-path /ws] [--duration-seconds 10]
  dotnet run --project EchoClient -- --transport ws  --size <bytes> --ws-url ws://localhost:5279/ws

Examples:
  dotnet run --project EchoClient -- --transport tcp --size 1024 --duration-seconds 10
  dotnet run --project EchoClient -- --transport udp --size 1024 --duration-seconds 10
  dotnet run --project EchoClient -- --transport ws --host localhost --port 5279 --size 1024 --duration-seconds 10
  dotnet run --project EchoClient -- --transport ws --ws-url ws://localhost:5080/ws --size 65536
""");
    }

    private static bool TryParseTransport(string value, out Transport transport)
    {
        switch (value.ToLowerInvariant())
        {
            case "tcp":
                transport = Transport.Tcp;
                return true;
            case "udp":
                transport = Transport.Udp;
                return true;
            case "ws":
            case "websocket":
                transport = Transport.WebSocket;
                return true;
            default:
                transport = Transport.Tcp;
                return false;
        }
    }

    private static bool TryReadValue(string[] args, ref int index, out string value)
    {
        if (index + 1 >= args.Length)
        {
            value = string.Empty;
            return false;
        }

        value = args[++index];
        return true;
    }
}
