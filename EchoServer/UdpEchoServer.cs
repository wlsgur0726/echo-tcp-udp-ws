using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

public sealed class UdpEchoServer(ILogger<UdpEchoServer> logger, IConfiguration configuration) : BackgroundService
{
    private const int HeaderSize = 4;
    private readonly int _port = configuration.GetValue("UdpEcho:Port", 5002);
    private readonly int _maxBodySize = configuration.GetValue("UdpEcho:MaxBodySize", 60 * 1024);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, _port));

        logger.LogInformation("UDP echo server listening on port {Port}", _port);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var result = await udp.ReceiveAsync(stoppingToken);
                var buffer = result.Buffer;

                if (buffer.Length < HeaderSize)
                {
                    logger.LogDebug("Ignoring UDP datagram smaller than header from {RemoteEndPoint}", result.RemoteEndPoint);
                    continue;
                }

                var bodySize = BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(0, HeaderSize));
                if (bodySize < 0 || bodySize > _maxBodySize || bodySize != buffer.Length - HeaderSize)
                {
                    logger.LogDebug(
                        "Ignoring invalid UDP frame from {RemoteEndPoint}: body size {BodySize}, datagram size {DatagramSize}",
                        result.RemoteEndPoint,
                        bodySize,
                        buffer.Length);
                    continue;
                }

                await udp.SendAsync(buffer, result.RemoteEndPoint, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }
}
