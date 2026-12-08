# FFXIV Latency Probe

独立的 Dalamud 插件项目，通过 `0x00A5`（PingReq）和 `0x024D`（PingRsp）的回显字段配对，使用 `Stopwatch.GetTimestamp()` 计算往返延迟。

## 使用

1. 将 `LatencyProbe` 作为独立项目构建并加载 `bin/Debug/FFXIVLatencyProbe.dll`。
2. 输入 `/latencyprobe` 打开窗口。
3. 点击 **立即测试** 直接构造并发送一次 `UP_PingReq`；普通模式会从 Dalamud `LocalPlayer` 填充 X/Y/Z/Rotation。
4. 勾选 **自动测试** 并设置毫秒间隔，可按固定间隔发送；范围为 10 到 3,600,000 ms。“全 0 Payload”会保留必要包头并将整个请求体清零。

网络 hook 始终先调用原始函数；detour 只读取 Opcode、回显 token 和高精度时间戳，样本统计在 `Framework.Update` 中处理。
