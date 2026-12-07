# 未发布 · 共用

> 两个平台都能感知到的改动写这里（例如窗口尺寸、登录流程、云端接口、性能）。
> 只影响某个平台的写进 `windows.md` / `macos.md`。

## 新增

【新增】【共用】插件设备复用现有组件与自动元数据：美的设备作为 MijiaDevice 注入上屏清单，按房间自动归纳、复用现有设备卡与抽屉空调面板（开关/模式/温度/风速）、并可加入桌面设备分区；从美的工作库映射自动读取产品类型、型号并自动命名（如「空调 22270079」），房间默认「美的设备」可在配置里改。控制路由回美的局域网协议层（离线/未填 Token 时显示离线，不影响卡片与房间分组）。

【新增】【共用】插件子系统：设置新增「插件」页管理第三方设备驱动；首个插件「美的空调（局域网）」移植自 georgezhao2010/midea_ac_lan（MIT），支持 UDP 自动发现、8370 加密链路、开关 / 模式 / 温度 / 风速 / 摆风；桌面新增「插件分区」承载插件卡片。




## 优化






## 修复

【修复】【共用】美的空调「网络发现」：UDP 发现回包未取来源地址，导致设备被发现但 IP 为空、无法自动填入；现改为取回包源 IP，并加固广播地址枚举（跳回环/链路本地、255.255.255.255 受限广播兜底、双轮发送）。实测局域网发现到 3 台美的设备（0xAC×2、0xCA×1，协议 v3），IP 正确带入。

【修复】【共用】扫码登录遇到小米风控「登录验证失败 70016」：在运行程序的同一网络、同一台机器上用浏览器登录该小米账号、走完账号密码/安全验证后，再用米家 App 扫码即可正常登录。实测：验证前扫码无「确认登录」按钮、直接 70016；验证后同一程序扫码成功并加载全部设备。本次核查确认——生成的二维码内容与小米官方 `qr` 图逐字节一致、`serviceLogin→loginUrl` 流程正常返回有效票据，`serviceLogin` 的 70016 是「未登录去登录页」的既有正常态（mijia/passport/xiaomiio/micoapi 四个 sid 一致），纯上游 mijia-api 实现复现同样结果，故 70016 属小米服务端风控拦截，非本程序流程缺陷。

## 内部

【内部】【共用】`MijiaAuth` 扫码流程加固：`lp` 长轮询与 `sts` 回调改用独立干净会话（新 CookieContainer、不带 `passToken=` 等空 passport Cookie）、`AllowAutoRedirect=true` 跟随回调 3xx、并从 CookieContainer（响应头兜底）取 `serviceToken`；`loginUrl` 拼参跳过空值、`theme`/`bizDeviceType` 不再重复拼接。整体对齐上游 mijia-api `_complete_qr_login`。
【内部】【共用】登录诊断日志：`[auth] serviceLogin / loginUrl / lp / callback` 仅在设了 `MIHOMEHUB_DESKTOP_DEBUG=1` 时写入 `%APPDATA%\Feiyu\MiHomeHub\desktop-debug.log`，便于排查扫码环节。
