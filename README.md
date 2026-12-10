<p align="center">
  <img src="https://raw.githubusercontent.com/extrant/IMGSave/refs/heads/main/FFXivStorkLauncher/NPATool.png" alt="LOGO">
</p>

# FFXIV Network Packet Analysis Tool

FFXIV Network Packet Analysis Tool 以下简称 FFXIV NPATool 是一个用于分析最终幻想14游戏内网络数据包的调试工具，主要面向开发人员使用。

## 贡献者

<p align="center">
  <a href="https://github.com/extrant/FFXIVNetworkPacketAnalysisTool/graphs/contributors">
    <img src="https://contrib.rocks/image?repo=extrant/FFXIVNetworkPacketAnalysisTool" />
  </a>
</p>

## 功能特性



- **实时网络包捕获**：捕获游戏客户端与服务器之间的网络数据包（Zone / Chat / Lobby 通道，收包/发包），并以具体时间轴显示，下行包自动解混淆。

- **Opcode 包名解析（仅国服）**：插件启动时按当前游戏版本号，自动拉取 [Yarukon/FFXIVNetworkOpcodes](https://github.com/Yarukon/FFXIVNetworkOpcodes) 发布的国服 Opcode：\
 `output/CN_{版本日期}/opcodes_internal.json`（例如 `CN_2026.11.25`）。\
 在线表拉取完成前，或当前版本尚未发布 / 网络失败时，使用内置固定表 + 本地二进制解析兜底。\
 **本插件只适配国服。** 如果需要国际服 / 韩服，请自行修改源码：`Utils/OnlineOpcode.cs` 中的 `OnlineRegion`（以及 `ClientZoneOpcodeMap` / `ServerZoneOpcodeMap` 内置兜底表）。\
 您可以加入 `https://discord.gg/g8QKPAnCBa` 并找到其中的 FFXIV NPATool 类别进行交流。

- **多会话管理**：支持创建多个独立的捕获会话，方便对比不同时段的数据。

- **数据包过滤**：
  - 按方向过滤（发包/收包）。
  - 按Opcode名称搜索。
  - 仅显示已知Opcode。
  - 精确匹配：`=DOWN_Init` 不会匹配到 `DOWN_InitZone`，排除写作 `!=DOWN_Init`。
  - 过滤方案：过滤框右侧的书签按钮可以把当前过滤保存为方案，之后一键切换（内置示例「隐藏心跳包」）。过滤框内容在重启后保留。

- **数据包详细分析**：
  - 十六进制数据查看。
  - 自动解析为结构体（需要预先定义对应的结构体）。
  - 显示字段偏移、类型和值。

- **便捷操作**：
  - 暂停/继续捕获。
  - 多选删除数据包，清空 / 删除可撤销。
  - 复制十六进制数据或C#字节数组格式。
  - 自动滚动到最新数据包。
  - 右键一键「只看 / 隐藏」某种包，键盘快捷键操作。

- **多语言界面**：简体中文 / English / 日本語，默认跟随 Dalamud 界面语言。

- **MCP 服务**：内置 [MCP](https://modelcontextprotocol.io/) 服务（默认关闭），让 Claude Code 等 AI 客户端读取并分析抓到的包；可与 [DalamudMCP](https://github.com/NiGuangOwO/DalamudMCP) 搭配，自动完成「做一个操作 → 找出对应的包 → 解析字段」。只读取已抓到的包，不会发送任何包。详见 [MCP 使用说明](docs/mcp.md)。

## 安装

### 前置条件

- 已安装XIVLauncher和Dalamud
- C#开发环境（开发者需要）

### 使用库链接安装
- 将 `https://raw.githubusercontent.com/extrant/DalamudPlugins/main/pluginmaster.json`粘贴到第三方的库链接中，在插件安装器中寻找 FFXIV Network Packet Analysis Tool 然后进行安装。

### 从源码构建

1. 克隆本仓库
2. 使用Visual Studio 2022或JetBrains Rider打开解决方案
3. 编译项目（Debug或Release）
4. 生成的DLL位于 `bin/x64/[Debug|Release]/FFXIVNetworkPacketAnalysisTool.dll`

## 使用方法

### 基本操作

- 游戏内输入命令 `/FFNPAT` 打开主窗口
- 主窗口默认开始捕获网络数据包

<p align="center">
  <img src="https://raw.githubusercontent.com/extrant/IMGSave/refs/heads/main/FFXIV%20NPATool/%E5%9F%BA%E6%9C%AC%E4%B8%BB%E7%95%8C%E9%9D%A2.png" alt="基本主界面">
</p>

### 界面说明

> 下面的截图来自旧版界面，布局与当前版本略有不同。

#### 多语言
- 支持 简体中文 / English / 日本語，默认跟随 Dalamud 的界面语言。
- 点击工具栏右侧的地球图标，或在设置窗口（齿轮图标）的「常规」里切换，立即生效。
- Opcode 名称、结构体字段名等技术标识不翻译。
- 文本表在 `Utils/LocStrings.cs`，欢迎补充或修正翻译。

#### 工具栏
- **暂停 / 继续抓包**：唯一的抓包开关，旁边始终显示当前状态（抓包中 / 已暂停）。
- **新建会话**：之后的包记录到新会话，旧会话保留用于对比。
- **保存日志 / 日志目录**：把当前会话保存为日志文件、打开保存目录。
- **复制 JSON**：把选中的包（含完整原始数据）复制为 JSON。
- **删除选中 / 清空**：单独放在最后一组；误操作后可以在底部状态栏**撤销**。
- 窗口变窄时工具栏自动换行并只显示图标（悬停显示名称），也可以在设置里固定为紧凑模式。

#### 过滤栏
- 过滤框支持：逗号分隔多个条件（满足任意一个）、`!` 排除、Opcode 名称、`0x` 十六进制 Opcode、通道名、TargetID。`Ctrl+F` 直接跳到过滤框。
- 方向（↑ 发送 / ↓ 接收）、通道（Zone / Chat / Lobby）、仅已知 的勾选框。
- 有过滤条件生效时会出现「重置过滤」，底部状态栏显示「显示 N / 共 M」。
- 「高级选项」（默认折叠）：ActorControl ID 过滤、发包原生调用栈追踪。

#### 会话管理标签栏
- 正在接收新包的会话带小圆点标记，不能关闭；其他会话可以关闭。
- 查看旧会话时，新包仍然会记录到最新的会话里，不会丢失。

#### 数据包列表
- 方向用箭头 + 文字 + 蓝 / 橙两种颜色区分（不依赖红绿，色盲友好），选中行使用主题高亮色。
- 表头固定；右键表头可以显示 / 隐藏列，拖动可以调整顺序和宽度。
- `Ctrl` 单击加选、`Shift` 单击范围选择、`Ctrl+A` 全选、`↑/↓` 移动、`Ctrl+C` 复制 JSON、`Delete` 删除。
- 右键菜单：复制（JSON / 十六进制 / Opcode / 名称）、**只看 / 隐藏这种包**（自动写入过滤框）、编辑并重发、删除。
- 自动滚动只在列表停在底部时跟随最新的包；向上翻看旧包时不会被拉回去，可以用状态栏的「回到最新」返回。
- 列表和详情之间的分隔条可以拖动（双击恢复各占一半）；窗口较窄时自动改为上下排列。

<p align="center">
  <img src="https://raw.githubusercontent.com/extrant/IMGSave/refs/heads/main/FFXIV%20NPATool/%E6%94%B6%E5%8F%91%E5%8C%85%E7%95%8C%E9%9D%A2.png" alt="收发包界面">
</p>

#### 数据包详情
- 顶部是基本信息（时间、Opcode、通道、长度、SourceID / TargetID 等），点击任意一项即可复制。

<p align="center">
  <img src="https://raw.githubusercontent.com/extrant/IMGSave/refs/heads/main/FFXIV%20NPATool/%E9%80%89%E4%B8%AD%E5%8C%85%E4%BD%93%E8%A7%A3%E6%9E%90%E7%95%8C%E9%9D%A2.png" alt="数据包详情">
</p>

**结构体**标签页：
- 自动查找对应的结构体定义并解析字段，显示偏移、字段、类型和值。
- 鼠标悬停在字段上，下方十六进制里会高亮它占用的字节；点击字段复制它的值。
- 没有结构体定义时，会给出可复制的结构体模板，并直接显示原始数据。

**十六进制**标签页：
- 显示十六进制转储，可选择是否包含包头。
- 可复制为 Hex Dump、C# 字节数组或纯十六进制字符串。

<p align="center">
  <img src="https://raw.githubusercontent.com/extrant/IMGSave/refs/heads/main/FFXIV%20NPATool/%E7%BB%93%E6%9E%84%E4%BD%93%E7%95%8C%E9%9D%A2.png" alt="结构体">
</p>

### 定义自定义结构体

要使用结构体解析功能，需要在代码中定义对应的结构体。结构体名称必须与Opcode名称一致。

示例：
```csharp
using System.Runtime.InteropServices;

namespace FFXIVNetworkPacketAnalysisTool.PacketStructures;

[StructLayout(LayoutKind.Explicit, Size = 0x28)]
public unsafe struct YourOpcodeName
{
    [FieldOffset(0x00)] public ushort Field1;
    [FieldOffset(0x02)] public ushort Field2;
    [FieldOffset(0x04)] public uint ObjectId;
    [FieldOffset(0x08)] public fixed uint Args[4];
    // ...更多字段
}
```

### 配置选项

配置文件位于Dalamud配置目录，包含以下设置：

- `ShowSendPackets`：显示发包
- `ShowReceivePackets`：显示收包
- `ShowOnlyKnownOpcodes`：仅显示已知Opcode
- `AutoScroll`：自动滚动
- `CaptureEnabled`：启用捕获
- `MaxPacketsPerSession`：单个会话最大包数量（默认5000）
- `Language`：界面语言（0 自动 / 1 简体中文 / 2 English / 3 日本語）
- `CompactToolbar`：工具栏只显示图标
- `ListPanelRatio`：包列表占分栏的比例
- `FilterText` / `ActorControlFilterText`：上次的过滤框内容
- `FilterPresets`：保存的过滤方案
- `McpEnabled`：启用 MCP 服务（默认关闭）
- `McpPort`：MCP 服务端口（默认 18778，只监听 127.0.0.1）
- `McpToken`：MCP 访问令牌（留空则不验证）

以上选项都可以在设置窗口（工具栏右侧的齿轮图标）里修改。


