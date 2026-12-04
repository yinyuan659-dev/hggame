namespace StarSailors.Server.Services;

/// <summary>绑定 appsettings.json 的 GameServer 节。</summary>
public sealed class GameServerOptions
{
    public string PublicIp { get; set; } = "127.0.0.1";
    public int GamePort { get; set; } = 443;
    public int AltHttpPort { get; set; } = 56727;
    public string ChatServerIp { get; set; } = "127.0.0.1";
    public int ChatServerPort { get; set; } = 17778;
    public int ChatServerChannel { get; set; } = 1;
    public long ServerUID { get; set; } = 1;
    public long GameServerUID { get; set; } = 1;
    public long ChatServerUID { get; set; } = 2;
    public int MaxUserCnt { get; set; } = 10000;
    public string AppVersionName { get; set; } = "1.4.08";
    public int TableVersionCode { get; set; } = 10408;
    public string CdnBaseUrl { get; set; } = "https://sailor-fn.qpyou.cn";
    public string CdnUpstream { get; set; } = "https://sailor-fn.qpyou.cn";
    public string CdnLocalRoot { get; set; } = "cdn";
    public TimezoneOptions Timezone { get; set; } = new();
}

public sealed class TimezoneOptions
{
    public string CountryCode { get; set; } = "CN";
    public string Timezone { get; set; } = "Asia/Shanghai";
}
