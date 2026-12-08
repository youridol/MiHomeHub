// Copyright (C) 2026 Feiyu
// SPDX-License-Identifier: GPL-3.0-only
// 移植自 georgezhao2010/midea_ac_lan（MIT）的 midea/core/device.py 与 midea/devices/ac/device.py。

using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace MiHomeHub.Services.Plugins.Midea;

/// <summary>
/// 一台美的空调的局域网客户端：建连 → 握手（协议 3）→ 周期查询/心跳 → 解析回帧更新状态；
/// 提供开关/模式/温度/风速/摆风的下发。状态以属性字典事件抛给上层插件。
/// </summary>
internal sealed class MideaAirConditioner : IDisposable
{
    private readonly MideaDeviceConfig _cfg;
    private readonly MideaSecurity _security = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly object _stateLock = new();
    private readonly MideaAcSet _state = new();
    private byte _protocolVersion;

    private TcpClient? _tcp;
    private NetworkStream? _stream;
    private bool _authenticated;

    private const int RefreshSeconds = 30;
    private const int HeartbeatSeconds = 10;

    public MideaAirConditioner(MideaDeviceConfig cfg) => _cfg = cfg;

    /// <summary>收到一次状态回帧（已解析成属性字典）。</summary>
    public event Action<Dictionary<string, object>>? StatusReceived;

    /// <summary>在线态变化。</summary>
    public event Action<bool>? OnlineChanged;

    public MideaDeviceConfig Config => _cfg;

    // ===== 下发入口（由实体注入的回调触发） =====

    public async Task SetPowerAsync(bool on, CancellationToken ct = default)
    {
        MideaAcSet snapshot;
        lock (_stateLock) { _state.Power = on; snapshot = Clone(_state); }
        await SendSetAsync(snapshot, ct);
    }

    public async Task SetModeAsync(int mode, CancellationToken ct = default)
    {
        MideaAcSet snapshot;
        lock (_stateLock) { _state.Mode = mode; _state.Power = true; snapshot = Clone(_state); }
        await SendSetAsync(snapshot, ct);
    }

    public async Task SetTargetAsync(double temp, CancellationToken ct = default)
    {
        MideaAcSet snapshot;
        lock (_stateLock) { _state.TargetTemperature = temp; _state.Power = true; snapshot = Clone(_state); }
        await SendSetAsync(snapshot, ct);
    }

    public async Task SetFanAsync(int raw, CancellationToken ct = default)
    {
        MideaAcSet snapshot;
        lock (_stateLock) { _state.FanRaw = raw; snapshot = Clone(_state); }
        await SendSetAsync(snapshot, ct);
    }

    public async Task SetSwingAsync(bool vertical, CancellationToken ct = default)
    {
        MideaAcSet snapshot;
        lock (_stateLock) { _state.SwingVertical = vertical; snapshot = Clone(_state); }
        await SendSetAsync(snapshot, ct);
    }

    /// <summary>立即向设备请求一次状态（打开抽屉时用，减少等后台轮询的延迟）。</summary>
    public async Task RequestStatusAsync(CancellationToken ct = default)
    {
        if (_stream is null || !_authenticated) return;
        await SendQueryAsync(ct);
    }

    private static MideaAcSet Clone(MideaAcSet s) => new()
    {
        Power = s.Power,
        PromptTone = s.PromptTone,
        Mode = s.Mode,
        TargetTemperature = s.TargetTemperature,
        FanRaw = s.FanRaw,
        SwingVertical = s.SwingVertical,
        SwingHorizontal = s.SwingHorizontal,
    };

    // ===== 连接与主循环 =====

    public async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ConnectAsync(ct);
                OnlineChanged?.Invoke(true);
                await LoopAsync(ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                OnlineChanged?.Invoke(false);
            }
            finally
            {
                CloseSocket();
            }

            if (ct.IsCancellationRequested) break;
            try { await Task.Delay(5000, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_cfg.Ip)) throw new InvalidOperationException("未配置设备 IP");
        _tcp = new TcpClient { ReceiveTimeout = 4000, SendTimeout = 4000 };
        var connect = _tcp.ConnectAsync(_cfg.Ip, _cfg.Port);
        var finished = await Task.WhenAny(connect, Task.Delay(8000, ct));
        if (finished != connect) throw new TimeoutException("连接超时");
        await connect;
        _stream = _tcp.GetStream();
        _authenticated = false;
        if (_cfg.Protocol == 3) await AuthenticateAsync(ct);
        else _authenticated = true;
    }

    private async Task AuthenticateAsync(CancellationToken ct)
    {
        if (_stream is null) throw new InvalidOperationException("未连接");
        var token = Convert.FromHexString(_cfg.Token);
        var request = _security.Encode8370(token, MideaSecurity.MsgHandshakeRequest);
        await _stream.WriteAsync(request, ct);

        var buffer = new byte[512];
        var n = await _stream.ReadAsync(buffer, 0, buffer.Length, ct);
        if (n < 20) throw new InvalidOperationException("握手响应过短");
        var response = buffer[8..72];
        var key = Convert.FromHexString(_cfg.Key);
        _security.DeriveTcpKey(response, key);
        // 关键：握手成功后必须标记已认证，否则查询 / 心跳 / 控制全部被发送前的
        // `!_authenticated` 静默丢掉；设备收不到心跳，约 30 秒后主动断开。
        _authenticated = true;
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var buffer = new List<byte>(1024);
        var tmp = new byte[1024];
        var lastRefresh = DateTime.MinValue;
        var lastHeartbeat = DateTime.MinValue;

        while (!ct.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            if ((now - lastRefresh).TotalSeconds >= RefreshSeconds)
            {
                await SendQueryAsync(ct);
                lastRefresh = now;
            }
            if ((now - lastHeartbeat).TotalSeconds >= HeartbeatSeconds)
            {
                await SendHeartbeatAsync(ct);
                lastHeartbeat = now;
            }

            if (_stream is null) throw new InvalidOperationException("连接已断开");
            if (_tcp?.Client is not { } socket) throw new InvalidOperationException("连接已断开");
            // 单路读：先 Poll，确认有数据或对端已关才 ReadAsync。
            // 此前每秒新开一个 ReadAsync 而旧读还挂着，同一流上并发读会丢包 / 触发连接异常。
            if (!socket.Poll(0, SelectMode.SelectRead))
            {
                try { await Task.Delay(200, ct); }
                catch (OperationCanceledException) { break; }
                continue;
            }
            var count = await _stream.ReadAsync(tmp, 0, tmp.Length, ct);
            if (count <= 0) throw new InvalidOperationException("连接被设备关闭");
            buffer.AddRange(tmp[..count]);
            ProcessBuffer(buffer);
        }
    }

    private void ProcessBuffer(List<byte> buffer)
    {
        try
        {
            var (messages, leftover) = _security.Decode8370(buffer.ToArray());
            buffer.Clear();
            buffer.AddRange(leftover);
            foreach (var message in messages) HandlePacket(message);
        }
        catch
        {
            // 解析失败（半包/异帧）：丢弃当前缓冲，等下一拍
            buffer.Clear();
        }
    }

    private void HandlePacket(byte[] message)
    {
        if (message.Length <= 56) return;
        var payloadType = message[2] | (message[3] << 8);
        if (payloadType is 0x1001 or 0x0001) return; // 心跳回帧

        var cryptographic = message[40..^16];
        if (cryptographic.Length == 0 || cryptographic.Length % 16 != 0) return;
        var decrypted = MideaSecurity.AesEcbDecrypt(cryptographic);
        if (decrypted.Length == 0) return;

        var attrs = MideaMessage.ParseResponse(decrypted);
        if (attrs.Count == 0) return;

        ApplyStatus(attrs);
        StatusReceived?.Invoke(attrs);
    }

    private void ApplyStatus(Dictionary<string, object> attrs)
    {
        lock (_stateLock)
        {
            if (attrs.TryGetValue("power", out var power) && power is bool p) _state.Power = p;
            if (attrs.TryGetValue("mode", out var mode) && mode is int m) _state.Mode = m;
            if (attrs.TryGetValue("target_temperature", out var temp) && temp is double t) _state.TargetTemperature = t;
            if (attrs.TryGetValue("fan_speed", out var fan) && fan is int f) _state.FanRaw = f;
            if (attrs.TryGetValue("swing_vertical", out var sv) && sv is bool s1) _state.SwingVertical = s1;
            if (attrs.TryGetValue("swing_horizontal", out var sh) && sh is bool s2) _state.SwingHorizontal = s2;
        }
    }

    // ===== 发送 =====

    private async Task SendQueryAsync(CancellationToken ct)
    {
        await SendCommandAsync(MideaMessage.Query(_protocolVersion), ct);
        await SendCommandAsync(MideaMessage.NewProtocolQuery(_protocolVersion), ct);
        await SendCommandAsync(MideaMessage.PowerQuery(_protocolVersion), ct);
    }

    private async Task SendHeartbeatAsync(CancellationToken ct)
    {
        var packet = MideaPacketBuilder.Build(_cfg.DeviceId, new byte[] { 0x00 }, msgType: 0);
        await SendRawPacketAsync(packet, ct);
    }

    private async Task SendSetAsync(MideaAcSet snapshot, CancellationToken ct)
    {
        await SendCommandAsync(MideaMessage.GeneralSet(_protocolVersion, snapshot), ct);
        // 下发后补一次查询，让界面尽快回到设备真实值
        await SendCommandAsync(MideaMessage.Query(_protocolVersion), ct);
    }

    private Task SendCommandAsync(byte[] command, CancellationToken ct)
    {
        var packet = MideaPacketBuilder.Build(_cfg.DeviceId, command);
        return SendRawPacketAsync(packet, ct);
    }

    private async Task SendRawPacketAsync(byte[] packet, CancellationToken ct)
    {
        if (_stream is null || !_authenticated) return;
        var wire = _cfg.Protocol == 3
            ? _security.Encode8370(packet, MideaSecurity.MsgEncryptedRequest)
            : packet;

        await _sendLock.WaitAsync(ct);
        try
        {
            if (_stream is not null) await _stream.WriteAsync(wire, ct);
        }
        catch
        {
            // 写失败交给主循环重连
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private void CloseSocket()
    {
        try { _stream?.Dispose(); } catch { }
        try { _tcp?.Close(); } catch { }
        _stream = null;
        _tcp = null;
        _authenticated = false;
    }

    public void Dispose() => CloseSocket();
}
