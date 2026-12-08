// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only
// 设备类型名映射取自 georgezhao2010/midea_ac_lan 的 midea_devices.py（MIT）。

using System.Collections.Generic;
using MiHomeHub.Models;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>美的设备类型码 → 类型名 / 米家大类 / 空调控制面板参数。</summary>
internal static class MideaDeviceCatalog
{
    // 已核对 midea_devices.py 的类型名，翻成中文。
    private static readonly Dictionary<int, string> Names = new()
    {
        [0x13] = "灯", [0x26] = "浴霸", [0x34] = "水槽洗碗机", [0x40] = "集成吊顶风扇",
        [0xA1] = "除湿机", [0xAC] = "空调", [0xB0] = "微波炉", [0xB1] = "电烤箱",
        [0xB3] = "消毒柜", [0xB4] = "烤面包机", [0xB6] = "油烟机", [0xBF] = "微波蒸烤箱",
        [0xC2] = "马桶", [0xC3] = "热泵WiFi控制器", [0xCA] = "冰箱", [0xCC] = "多联机控制器",
        [0xCD] = "热泵热水器", [0xCE] = "新风", [0xCF] = "热泵", [0xDA] = "波轮洗衣机",
        [0xDB] = "滚筒洗衣机", [0xDC] = "干衣机", [0xE1] = "洗碗机", [0xE2] = "电热水器",
        [0xE3] = "燃气热水器", [0xE6] = "燃气壁挂炉", [0xE8] = "电炖锅", [0xEA] = "电饭煲",
        [0xEC] = "电压力锅", [0xED] = "饮水机", [0xFA] = "风扇", [0xFB] = "取暖器",
        [0xFC] = "空气净化器", [0xFD] = "加湿器",
    };

    public static string TypeName(int type) => Names.TryGetValue(type, out var name) ? name : $"美的设备 0x{type:X2}";

    /// <summary>映射到米家大类：空调→air-conditioner（走空调面板），风扇→fan，其余归 other（通用设备卡）。</summary>
    public static string MiotCategory(int type) => type switch
    {
        0xAC => "air-conditioner",
        0xFA => "fan",
        _ => "other",
    };

    /// <summary>是否给整机电源开关（空调/风扇可开可关；冰箱等常电设备不给电源钮）。</summary>
    public static bool HasPower(int type) => type is 0xAC or 0xFA;

    /// <summary>合成一个可解析出 Category 的 spec_type（urn:miot-spec-v2:device:&lt;cat&gt;:&lt;model&gt;:&lt;ver&gt;）。</summary>
    public static string SpecType(int type) => $"urn:miot-spec-v2:device:{MiotCategory(type)}:0000A000:1";

    /// <summary>空调：合成一套标准控制参数，供现有空调面板（Drawer / 桌面空调）直接复用。</summary>
    public static AcControlSchema? BuildAcSchema(int type)
    {
        if (type != 0xAC) return null;
        var schema = new AcControlSchema { Valid = true, TempMin = 16, TempMax = 30, TempStep = 0.5 };
        schema.Modes.Add(new AcOptionItem { Value = 0, Label = "自动" });
        schema.Modes.Add(new AcOptionItem { Value = 1, Label = "制冷" });
        schema.Modes.Add(new AcOptionItem { Value = 2, Label = "除湿" });
        schema.Modes.Add(new AcOptionItem { Value = 3, Label = "制热" });
        schema.Modes.Add(new AcOptionItem { Value = 4, Label = "送风" });
        schema.Fans.Add(new AcOptionItem { Value = 0, Label = "自动" });
        schema.Fans.Add(new AcOptionItem { Value = 1, Label = "低" });
        schema.Fans.Add(new AcOptionItem { Value = 2, Label = "中" });
        schema.Fans.Add(new AcOptionItem { Value = 3, Label = "高" });
        schema.HasSwing = true; // 美的空调支持上下摆风（SetSwingAsync）
        return schema;
    }
}
