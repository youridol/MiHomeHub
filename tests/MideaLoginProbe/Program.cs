using System.Text.Json;
using MiHomeHub.Services.Plugins;
using MiHomeHub.Services.Plugins.Midea;

var path = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
    "Feiyu", "MiHomeHub", "plugins.json");
if (!File.Exists(path))
{
    Console.WriteLine("FAIL 未找到 plugins.json");
    return 2;
}

var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
var loaded = JsonSerializer.Deserialize<PluginsConfig>(File.ReadAllText(path), options);
if (loaded is null || string.IsNullOrWhiteSpace(loaded.MideaAccount) || string.IsNullOrEmpty(loaded.MideaPassword))
{
    Console.WriteLine("FAIL 配置里没有美的账号或密码");
    return 2;
}

var empty = args.Contains("--empty");
var cfg = empty
    ? new PluginsConfig { MideaAccount = loaded.MideaAccount, MideaPassword = loaded.MideaPassword }
    : loaded;

Console.WriteLine($"账号={cfg.MideaAccount} 密码长度={cfg.MideaPassword.Length} 起始设备={cfg.MideaDevices.Count} 空配置={empty}");
var result = await MideaAutoProvision.RunAsync(
    cfg,
    cfg.MideaAccount,
    cfg.MideaPassword,
    stage => Console.WriteLine("[阶段] " + stage));

Console.WriteLine($"LoginOk={result.LoginOk} 云端设备={result.CloudDevices} 新增={result.Added} 更新={result.Updated} " +
                  $"房间={result.RoomAssigned} Token={result.TokenOk}/{result.TokenFailed} IP={result.IpFilled} 本地新增={result.LanOnlyAdded}");
Console.WriteLine("摘要: " + result.BuildSummary());

foreach (var d in cfg.MideaDevices.OrderBy(x => x.Room).ThenBy(x => x.Name))
{
    var sn = string.IsNullOrWhiteSpace(d.Sn) ? "—" : "***" + d.Sn[^Math.Min(4, d.Sn.Length)..];
    Console.WriteLine($"设备: {d.Name} | 房间: {d.Room} | 类型: 0x{d.Type:X2} | SN: {sn} | " +
                      $"IP: {(string.IsNullOrWhiteSpace(d.Ip) ? "未发现" : "已发现")} | " +
                      $"Token/Key: {(string.IsNullOrWhiteSpace(d.Token) || string.IsNullOrWhiteSpace(d.Key) ? "缺" : "有")}");
}

return result.LoginOk && result.CloudDevices > 0 ? 0 : 1;
