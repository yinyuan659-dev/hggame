using System.Net;
using System.Net.Sockets;

namespace StarSailors.Chat;

/// <summary>
/// 聊天 / 公会 TCP 服务器骨架（元数据 §8）。
/// 真实协议：长度前缀分包 + AES256 + Protobuf（C2Chat/Chat2C）。
/// 本骨架实现了连接接收、长度前缀分帧、心跳占位，业务消息留待后续实现。
/// </summary>
public sealed class ChatTcpServer
{
    private readonly int _port;
    private TcpListener _listener;
    private CancellationTokenSource _cts;

    /// <summary>NetDef：包头长度（4 字节大端长度前缀）。</summary>
    public const int HeaderSize = 4;
    public const int MaxBufSize = 64 * 1024;

    public ChatTcpServer(int port)
    {
        _port = port;
    }

    public async Task StartAsync(CancellationToken token)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        _listener = new TcpListener(IPAddress.Any, _port);
        _listener.Start();
        Console.WriteLine($"[Chat] TCP 聊天服务器已启动，监听 0.0.0.0:{_port}");

        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            _ = Task.Run(() => HandleClientAsync(client, _cts.Token));
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        _listener?.Stop();
    }

    private static async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        var remote = client.Client.RemoteEndPoint?.ToString() ?? "?";
        Console.WriteLine($"[Chat] 新连接: {remote}");
        try
        {
            using var _ = client;
            var stream = client.GetStream();
            var header = new byte[HeaderSize];

            while (!token.IsCancellationRequested)
            {
                // 读取 4 字节长度前缀
                if (!await ReadExactAsync(stream, header, HeaderSize, token)) break;
                int len = (header[0] << 24) | (header[1] << 16) | (header[2] << 8) | header[3];
                if (len <= 0 || len > MaxBufSize) break;

                var payload = new byte[len];
                if (!await ReadExactAsync(stream, payload, len, token)) break;

                // TODO: AES256 解密 -> RecvPacket{ PacketID, RecvMsg(Protobuf) } -> 路由 C2Chat.*
                // 当前骨架：原样回显作为 PingPong 占位。
                await WriteFrameAsync(stream, payload, token);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Chat] 连接异常 {remote}: {ex.Message}");
        }
        finally
        {
            Console.WriteLine($"[Chat] 断开: {remote}");
        }
    }

    private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer, int count, CancellationToken token)
    {
        int offset = 0;
        while (offset < count)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), token);
            if (read == 0) return false;
            offset += read;
        }
        return true;
    }

    private static async Task WriteFrameAsync(NetworkStream stream, byte[] payload, CancellationToken token)
    {
        var header = new byte[HeaderSize];
        int len = payload.Length;
        header[0] = (byte)(len >> 24);
        header[1] = (byte)(len >> 16);
        header[2] = (byte)(len >> 8);
        header[3] = (byte)len;
        await stream.WriteAsync(header, token);
        await stream.WriteAsync(payload, token);
    }
}
