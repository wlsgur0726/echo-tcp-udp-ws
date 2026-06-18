# Echo Test

.NET TCP/UDP/WebSocket echo server and benchmark client.

## Local Run

Start the server:

```powershell
dotnet run --project EchoServer\EchoServer.csproj
```

Run the TCP benchmark:

```powershell
dotnet run --project EchoClient\EchoClient.csproj -c Release -- --transport tcp --host localhost --port 5001 --size 1024 --duration-seconds 10
```

Run the UDP benchmark:

```powershell
dotnet run --project EchoClient\EchoClient.csproj -c Release -- --transport udp --host localhost --port 5002 --size 1024 --duration-seconds 10
```

Run the WebSocket benchmark:

```powershell
dotnet run --project EchoClient\EchoClient.csproj -c Release -- --transport ws --host localhost --port 5279 --size 1024 --duration-seconds 10
```

## Podman

Build images from the repository root:

```powershell
podman build -t echotest-echo-server -f EchoServer\Containerfile .
podman build -t echotest-echo-client -f EchoClient\Containerfile .
```

Run the server:

```powershell
podman run --rm -p 5080:8080 -p 5001:5001 -p 5002:5002/udp echotest-echo-server
```

Run benchmarks against the containerized server:

```powershell
dotnet run --project EchoClient\EchoClient.csproj -c Release -- --transport tcp --host localhost --port 5001 --size 1024 --duration-seconds 10
dotnet run --project EchoClient\EchoClient.csproj -c Release -- --transport ws --ws-url ws://localhost:5080/ws --size 1024 --duration-seconds 10
```

On Windows Podman, UDP may not work through `localhost` port publishing. Use the Podman machine IP for UDP:

```powershell
wsl -d podman-machine-default ip -4 addr show eth0
dotnet run --project EchoClient\EchoClient.csproj -c Release -- --transport udp --host <podman-machine-ip> --port 5002 --size 1024 --duration-seconds 10
```

TCP and UDP frames use a 4-byte big-endian body-size header followed by the body bytes. UDP messages should fit in a single datagram; the server default maximum UDP body size is 60 KiB.

## Results
```powershell
> dotnet run --project EchoClient\EchoClient.csproj -c Release -- --transport tcp --host localhost --port 5001 --size 1024 --duration-seconds 10
Transport: Tcp
Body size: 1,024 bytes
Press Ctrl+C to stop.
Connected to tcp://localhost:5001
23:44:09 0 ping-pong/sec, total 0, avg 0/sec
23:44:10 2,689 ping-pong/sec, total 2,689, avg 2,689/sec
23:44:11 3,088 ping-pong/sec, total 5,777, avg 2,971/sec
23:44:12 2,966 ping-pong/sec, total 8,743, avg 2,978/sec
23:44:13 2,967 ping-pong/sec, total 11,710, avg 2,973/sec
23:44:14 2,974 ping-pong/sec, total 14,684, avg 2,971/sec
23:44:15 2,915 ping-pong/sec, total 17,599, avg 2,963/sec
23:44:16 2,931 ping-pong/sec, total 20,530, avg 2,958/sec
23:44:17 2,936 ping-pong/sec, total 23,466, avg 2,958/sec
```

```powershell
> dotnet run --no-build --project EchoClient\EchoClient.csproj -- --transport udp --host 172.23.79.196 --port 5002 --size 1024 --duration-seconds 10
Transport: Udp
Body size: 1,024 bytes
Press Ctrl+C to stop.
Connected to udp://172.23.79.196:5002
23:58:11 3,421 ping-pong/sec, total 3,421, avg 3,414/sec
23:58:12 3,555 ping-pong/sec, total 6,976, avg 3,497/sec
23:58:13 3,562 ping-pong/sec, total 10,538, avg 3,520/sec
23:58:14 3,549 ping-pong/sec, total 14,087, avg 3,527/sec
23:58:15 3,568 ping-pong/sec, total 17,655, avg 3,530/sec
23:58:16 3,615 ping-pong/sec, total 21,270, avg 3,544/sec
23:58:17 3,614 ping-pong/sec, total 24,884, avg 3,558/sec
23:58:18 3,610 ping-pong/sec, total 28,494, avg 3,563/sec
23:58:19 3,597 ping-pong/sec, total 32,091, avg 3,566/sec
23:58:20 3,615 ping-pong/sec, total 35,706, avg 3,571/sec
```

```powershell
> dotnet run --project EchoClient\EchoClient.csproj -c Release -- --transport ws --ws-url ws://localhost:5080/ws --size 1024 --duration-seconds 10
Transport: WebSocket
Body size: 1,024 bytes
Press Ctrl+C to stop.
Connected to ws://localhost:5080/ws
23:50:12 0 ping-pong/sec, total 0, avg 0/sec
23:50:13 2,468 ping-pong/sec, total 2,468, avg 2,468/sec
23:50:14 2,769 ping-pong/sec, total 5,237, avg 2,737/sec
23:50:15 2,753 ping-pong/sec, total 7,990, avg 2,743/sec
23:50:16 2,798 ping-pong/sec, total 10,788, avg 2,760/sec
23:50:17 2,777 ping-pong/sec, total 13,565, avg 2,761/sec
23:50:18 2,720 ping-pong/sec, total 16,285, avg 2,759/sec
23:50:19 2,777 ping-pong/sec, total 19,062, avg 2,759/sec
23:50:20 2,755 ping-pong/sec, total 21,817, avg 2,759/sec
```