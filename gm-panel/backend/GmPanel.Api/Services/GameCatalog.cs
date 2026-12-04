using System.Reflection;
using System.Text.Json;

namespace GmPanel.Api.Services;

/// <summary>一张客户端数值表（Sailor.Table.Client.T*）的列定义。</summary>
public sealed record TableSchema(string Name, IReadOnlyList<string> Columns)
{
    /// <summary>多语言文本表（*_String）。</summary>
    public bool IsStringTable => Name.EndsWith("_String", StringComparison.Ordinal);
}

/// <summary>客户端资源里出现的角色编号（PC####）。</summary>
public sealed record CharacterCatalogEntry(int Tid, string Code);

/// <summary>
/// 从程序集内嵌的种子文件加载的只读游戏元数据：
///  - 247 张数值表的列定义（来自 IL2CPP 元数据导出 cat_table_client.txt）
///  - TGameConstType 的常量键（枚举去掉 value__/NONE/MAX_COUNT 后的 74 项，顺序即枚举值 1..74）
///  - 角色编号目录（Addressables catalog 中出现的 PC####）
/// </summary>
public sealed class GameCatalog
{
    private readonly Dictionary<string, TableSchema> _tablesByName;

    public IReadOnlyList<TableSchema> Tables { get; }
    public IReadOnlyList<string> GameConstKeys { get; }
    public IReadOnlyList<CharacterCatalogEntry> Characters { get; }

    public GameCatalog()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        Tables = Load<List<TableSchema>>("Seed.table-schemas.json", options);
        GameConstKeys = Load<List<string>>("Seed.game-const-keys.json", options);
        Characters = Load<List<CharacterCatalogEntry>>("Seed.characters.json", options);

        _tablesByName = Tables.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
    }

    public TableSchema? FindTable(string name) => _tablesByName.GetValueOrDefault(name);

    /// <summary>TID 对应的资源编号；目录里没有时返回 null。</summary>
    public string? FindCharacterCode(int tid) => Characters.FirstOrDefault(c => c.Tid == tid)?.Code;

    private static T Load<T>(string resourceName, JsonSerializerOptions options)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"缺少内嵌资源 {resourceName}，请检查 GmPanel.Api.csproj 的 EmbeddedResource 配置");
        return JsonSerializer.Deserialize<T>(stream, options)
            ?? throw new InvalidOperationException($"内嵌资源 {resourceName} 内容为空");
    }
}
