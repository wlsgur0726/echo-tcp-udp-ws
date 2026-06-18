using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

public sealed class TcpEchoServer(ILogger<TcpEchoServer> logger, IConfiguration configuration) : BackgroundService
{
    private const int HeaderSize = 4;
    private readonly int _port = configuration.GetValue("TcpEcho:Port", 5001);
    private readonly int _maxBodySize = configuration.GetValue("TcpEcho:MaxBodySize", 16 * 1024 * 1024);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var listener = new TcpListener(IPAddress.Any, _port);
        listener.Start();

        logger.LogInformation("TCP echo server listening on port {Port}", _port);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(stoppingToken);
                _ = HandleClientAsync(client, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
        finally
        {
            listener.Stop();
        }
    }

    private async Task HandleClientAsync(TcpClient acceptedClient, CancellationToken stoppingToken)
    {
        using var client = acceptedClient;
        client.NoDelay = true;

        var remoteEndPoint = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
        logger.LogInformation("TCP client connected: {RemoteEndPoint}", remoteEndPoint);

        try
        {
            var stream = client.GetStream();
            var header = new byte[HeaderSize];

            while (!stoppingToken.IsCancellationRequested)
            {
                if (!await ReadExactOrEndAsync(stream, header, stoppingToken))
                {
                    break;
                }

                var bodySize = BinaryPrimitives.ReadInt32BigEndian(header);
                if (bodySize < 0 || bodySize > _maxBodySize)
                {
                    logger.LogWarning(
                        "Closing TCP client {RemoteEndPoint}: invalid body size {BodySize}",
                        remoteEndPoint,
                        bodySize);
                    break;
                }

                var body = new byte[bodySize];
                if (!await ReadExactOrEndAsync(stream, body, stoppingToken))
                {
                    break;
                }

                await stream.WriteAsync(header, stoppingToken);
                await stream.WriteAsync(body, stoppingToken);
            }
        }
        catch (IOException ex)
        {
            logger.LogDebug(ex, "TCP client disconnected with an I/O error: {RemoteEndPoint}", remoteEndPoint);
        }
        catch (SocketException ex)
        {
            logger.LogDebug(ex, "TCP client disconnected with a socket error: {RemoteEndPoint}", remoteEndPoint);
        }
        finally
        {
            logger.LogInformation("TCP client disconnected: {RemoteEndPoint}", remoteEndPoint);
        }
    }

    private static async Task<bool> ReadExactOrEndAsync(
        NetworkStream stream,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        var totalRead = 0;

        while (totalRead < buffer.Length)
        {
            var read = await stream.ReadAsync(
                buffer.AsMemory(totalRead, buffer.Length - totalRead),
                cancellationToken);

            if (read == 0)
            {
                return false;
            }

            totalRead += read;
        }

        return true;
    }
}
