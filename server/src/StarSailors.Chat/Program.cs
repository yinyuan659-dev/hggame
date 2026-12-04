using StarSailors.Chat;

// 聊天 / 公会 TCP 服务器入口（骨架）。
// 端口默认 17778，可用环境变量 CHAT_PORT 覆盖。

int port = 17778;
if (int.TryParse(Environment.GetEnvironmentVariable("CHAT_PORT"), out var p) && p > 0)
    port = p;

var server = new ChatTcpServer(port);
var cts = new CancellationTokenSource();

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    Console.WriteLine("[Chat] 正在关闭...");
    server.Stop();
    cts.Cancel();
};

await server.StartAsync(cts.Token);
