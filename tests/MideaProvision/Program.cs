using System;
using System.Collections.Generic;
using System.Linq;
using MiHomeHub.Services.Plugins;
using MiHomeHub.Services.Plugins.Midea;

var failed = 0;

void Check(string name, bool ok, string? detail = null)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (string.IsNullOrEmpty(detail) ? "" : " :: " + detail));
    if (!ok) failed++;
}

static string TypeName(int type) => type switch
{
    0xAC => "空调",
    0xCA => "冰箱",
    _ => $"设备 0x{type:X2}",
};

// 场景 1：空配置 + 两台云端设备；应新增、分配房间、写入 Token/Key。
{
    var cfg = new PluginsConfig();
    var cloud = new List<MideaCloudSnapshot>
    {
        new("客厅空调", "客厅", 0xAC, "SN-AC", "KFR-35", true, 1001),
        new("厨房冰箱", "厨房", 0xCA, "SN-FR", "BCD-500", true, 1002),
    };
    var tokens = new Dictionary<long, (string token, string key)>
    {
        [1001] = ("token1", "key1"),
        [1002] = ("token2", "key2"),
    };

    var r = MideaProvisionPlanner.MergeCloud(cfg, cloud, tokens, TypeName);
    Check("场景1 新增2台", r.Added == 2 && r.Updated == 0, $"added={r.Added} updated={r.Updated}");
    Check("场景1 房间分配2台", r.RoomAssigned == 2, $"room={r.RoomAssigned}");
    Check("场景1 Token写入2台", r.TokenApplied == 2, $"token={r.TokenApplied}");

    var ac = cfg.MideaDevices.FirstOrDefault(d => d.Sn == "SN-AC");
    Check("场景1 空调房间=客厅", ac?.Room == "客厅", ac?.Room);
    Check("场景1 空调DeviceId=1001", ac?.DeviceId == 1001, ac?.DeviceId.ToString());
    Check("场景1 空调Token/Key", ac?.Token == "token1" && ac.Key == "key1");

    var fr = cfg.MideaDevices.FirstOrDefault(d => d.Sn == "SN-FR");
    Check("场景1 冰箱房间=厨房", fr?.Room == "厨房", fr?.Room);
    Check("场景1 冰箱类型=0xCA", fr?.Type == 0xCA, fr?.Type.ToString());
}

// 场景 2：同一台设备出现在两个家庭/房间；按 SN 去重。
{
    var cloud = new List<MideaCloudSnapshot>
    {
        new("空调A", "客厅", 0xAC, "SN-DUP", "KFR-35", false, 2001),
        new("空调A", "客厅", 0xAC, "SN-DUP", "KFR-35", true, 2001),
    };
    var unique = MideaProvisionPlanner.DedupeCloud(cloud);
    Check("场景2 同SN去重", unique.Count == 1, $"count={unique.Count}");
    Check("场景2 优先在线快照", unique[0].Online, $"online={unique[0].Online}");
    Check("场景2 去重后保留ApplianceCode", unique[0].ApplianceCode == 2001, unique[0].ApplianceCode.ToString());
}

// 场景 3：已有局域网设备（SN 相同、无 IP），云端登录更新房间，局域网发现补 IP。
{
    var cfg = new PluginsConfig();
    cfg.MideaDevices.Add(new MideaDeviceConfig
    {
        Name = "我改的名字",
        Room = "美的设备",
        Type = 0xAC,
        Sn = "SN-AC",
        Ip = "",
        Port = 6444,
        Protocol = 3,
    });

    var cloud = new List<MideaCloudSnapshot> { new("客厅空调", "客厅", 0xAC, "SN-AC", "KFR-35", true, 1001) };
    var r = MideaProvisionPlanner.MergeCloud(cfg, cloud, new Dictionary<long, (string, string)>(), TypeName);
    Check("场景3 更新1台", r.Added == 0 && r.Updated == 1, $"added={r.Added} updated={r.Updated}");
    Check("场景3 房间=客厅", cfg.MideaDevices[0].Room == "客厅", cfg.MideaDevices[0].Room);
    Check("场景3 保留用户改名", cfg.MideaDevices[0].Name == "我改的名字", cfg.MideaDevices[0].Name);
    Check("场景3 回填DeviceId", cfg.MideaDevices[0].DeviceId == 1001, cfg.MideaDevices[0].DeviceId.ToString());

    var lan = new List<MideaLanSnapshot> { new(1001, 0xAC, "192.168.1.9", 6444, "KFR-35", "SN-AC", 3) };
    var lr = MideaProvisionPlanner.MergeLan(cfg, lan);
    Check("场景3 补IP 1台", lr.IpFilled == 1 && lr.LanOnlyAdded == 0, $"ip={lr.IpFilled} lanOnly={lr.LanOnlyAdded}");
    Check("场景3 IP=192.168.1.9", cfg.MideaDevices[0].Ip == "192.168.1.9", cfg.MideaDevices[0].Ip);
}

// 场景 4：用户手改过的房间优先保留，不被云端覆盖。
{
    var cfg = new PluginsConfig();
    cfg.MideaDevices.Add(new MideaDeviceConfig
    {
        Name = "书房空调",
        Room = "书房",
        Type = 0xAC,
        Sn = "SN-CUSTOM",
        DeviceId = 3001,
        Protocol = 3,
    });

    var cloud = new List<MideaCloudSnapshot> { new("客厅空调", "客厅", 0xAC, "SN-CUSTOM", "KFR-35", true, 3001) };
    var r = MideaProvisionPlanner.MergeCloud(cfg, cloud, new Dictionary<long, (string, string)>(), TypeName);
    Check("场景4 保留自定义房间", cfg.MideaDevices[0].Room == "书房", cfg.MideaDevices[0].Room);
    Check("场景4 不重复分配房间", r.RoomAssigned == 0, $"room={r.RoomAssigned}");
}

// 场景 5：局域网独有设备自动新增，归入默认分组。
{
    var cfg = new PluginsConfig();
    var lan = new List<MideaLanSnapshot> { new(4001, 0xFA, "192.168.1.20", 6444, "FAN-1", "SN-FAN", 3) };
    var r = MideaProvisionPlanner.MergeLan(cfg, lan);
    Check("场景5 新增本地设备1台", r.LanOnlyAdded == 1 && cfg.MideaDevices.Count == 1, $"lanOnly={r.LanOnlyAdded} count={cfg.MideaDevices.Count}");
    Check("场景5 默认房间", cfg.MideaDevices[0].Room == "美的设备", cfg.MideaDevices[0].Room);
    Check("场景5 类型=0xFA", cfg.MideaDevices[0].Type == 0xFA, cfg.MideaDevices[0].Type.ToString());
}

// 场景 6：云端有设备但取不到 Token/Key；设备仍要写入配置，不能整批丢失。
{
    var cfg = new PluginsConfig();
    var cloud = new List<MideaCloudSnapshot> { new("客厅空调", "客厅", 0xAC, "SN-NOTOKEN", "KFR-35", true, 5001) };
    var r = MideaProvisionPlanner.MergeCloud(cfg, cloud, new Dictionary<long, (string, string)>(), TypeName);
    Check("场景6 无Token仍新增", r.Added == 1, $"added={r.Added}");
    Check("场景6 TokenApplied=0", r.TokenApplied == 0, $"token={r.TokenApplied}");
    Check("场景6 设备仍在配置里", cfg.MideaDevices.Count == 1, $"count={cfg.MideaDevices.Count}");
}

Console.WriteLine(failed == 0 ? "ALL PASS" : $"FAILED {failed}");
return failed == 0 ? 0 : 1;
