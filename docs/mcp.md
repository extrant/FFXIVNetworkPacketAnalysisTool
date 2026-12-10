# MCP 服务与 DalamudMCP 搭配使用

插件内置了一个 [MCP](https://modelcontextprotocol.io/) 服务。开启后，Claude Code、Codex 等 AI 客户端可以直接读取并分析插件抓到的包。

它和 [DalamudMCP](https://github.com/NiGuangOwO/DalamudMCP) 互补：DalamudMCP 能看到游戏状态、界面，并能执行操作；本插件能看到这些操作在网络上产生了什么。两个一起用，AI 就可以自己完成「做一个操作 → 找出对应的包 → 解析字段」这一整套流程。

## 开启

1. 打开设置窗口（主窗口工具栏右侧的齿轮），切到 **MCP** 标签页。
2. 勾选「启用 MCP 服务」。状态显示「运行中：`http://127.0.0.1:18778/mcp`」即可。
3. 在同一页点「复制 Claude Code 命令」或「复制 JSON 配置」，加到你的 AI 客户端里。

Claude Code：

```
claude mcp add --transport http npatool http://127.0.0.1:18778/mcp
```

其他支持 Streamable HTTP 的客户端：

```json
{
  "mcpServers": {
    "npatool": {
      "type": "http",
      "url": "http://127.0.0.1:18778/mcp"
    }
  }
}
```

说明：

- 默认关闭，默认端口 `18778`（DalamudMCP 默认是 `18777`，两者不能相同）。
- 只监听本机 `127.0.0.1`，其他设备连不上；带有外部网页来源（Origin）的请求会被拒绝。
- 可以设置访问令牌。设置后客户端要带请求头 `Authorization: Bearer <令牌>`。
- 开启后，主窗口关着也会继续记录包。
- `GET http://127.0.0.1:18778/health` 可以用来确认服务是否在线。

## 工具

所有工具以 `npa_` 开头，避免和 DalamudMCP 自带的 `network_capture_*` 混淆。字节偏移默认相对**包体**（跳过 IPC 包头之后），和结构体字段偏移一致。

| 工具 | 作用 |
| --- | --- |
| `npa_status` | 抓包状态、游戏版本、Opcode 表大小、各会话包数，以及 `lastPacketId`（用作游标）。 |
| `npa_list_packets` | 列出包的元数据。可按会话、方向、通道、Opcode、名称、`afterId` / `beforeId` 过滤。 |
| `npa_wait_packets` | 等待 `afterId` 之后出现符合条件的包，最长 30 秒。用在「触发操作之后」。 |
| `npa_get_packet` | 读取一个包：元数据、十六进制（可分页）、按结构体定义解析出的字段。 |
| `npa_opcode_stats` | 按方向 / 通道 / Opcode 统计数量和长度，用来区分周期性噪音和真正相关的包。 |
| `npa_diff_packets` | 逐字节比较两个包，结构体相同时再逐字段比较。 |
| `npa_find_value` | 在包体里搜索已知的值（实体 ID、物品 ID、坐标、名字、十六进制字节）。 |
| `npa_decode_fields` | 按你声明的布局解码包体，用来验证对未知包的猜测。 |
| `npa_lookup_opcode` | 按编号或名称查询当前版本的 Opcode 表。 |
| `npa_describe_struct` | 查看某个 Opcode 对应结构体的字段布局。 |
| `npa_get_filter` | 查看插件窗口当前的过滤条件、已保存的过滤方案和过滤语法。 |
| `npa_set_filter` | 修改插件窗口的过滤条件：应用某个方案、重置，或只改其中几项。 |
| `npa_save_filter_preset` | 把一组过滤条件保存为方案（默认不覆盖同名方案）。 |
| `npa_set_capture` | 暂停 / 恢复抓包。 |
| `npa_new_session` | 新建一个会话标签，之后的包记到新会话里。 |
| `npa_show_packet` | 打开主窗口并选中某个包，方便你自己看。 |

**这些工具不会构造、修改或发送任何包。** 重发功能没有通过 MCP 开放，只能在插件界面里手动使用。会改变状态的只有最后五个工具（过滤条件、过滤方案、抓包开关、会话、选中的包）；MCP 不能删除过滤方案。

## 过滤

查询类工具（`npa_list_packets`、`npa_wait_packets`、`npa_opcode_stats`、`npa_find_value`）都可以带过滤参数，规则和插件过滤框完全相同：

| 参数 | 作用 |
| --- | --- |
| `filter` | 过滤表达式，例如 `!=UP_PingSync, !=DOWN_Init, !KeepAlive`。 |
| `preset` | 已保存的过滤方案的名称。 |
| `useUiFilter` | 同时套用插件窗口当前的过滤，结果与你在窗口里看到的一致。 |

过滤语法：

- 多个条件用逗号分隔，满足任意一个就显示：`Effect, ActorControl`
- 前面加 `!` 表示排除：`!Ping`
- 前面加 `=` 表示精确匹配 Opcode 名称、`0x` 开头的 Opcode 编号或通道：`=DOWN_Init` 不会匹配到 `DOWN_InitZone`
- 不加 `=` 时是子串匹配，可匹配 Opcode 名称、十六进制 Opcode、TargetID

过滤方案在插件里管理：过滤框右侧的书签按钮可以保存、应用和删除方案。首次运行会带一个示例方案「隐藏心跳包」。AI 可以直接说「用隐藏心跳包这个方案列出最近的包」，也可以让它把分析时用到的过滤条件存成新方案。

## 和 DalamudMCP 的分工

| | DalamudMCP | 本插件 |
| --- | --- | --- |
| 游戏状态、目标、背包、界面文字 | 有 | 没有 |
| 执行操作（聊天、斜杠命令、点击界面） | 有，需开启「Allow mutating tools」 | 没有 |
| 开发插件的构建 / 重载确认 | 有 | 没有 |
| 抓包通道 | 仅 Zone | Zone / Chat / Lobby |
| 抓包方式 | 限时窗口（最长 120 秒），需变更权限 | 持续记录，读取不需要额外权限 |
| Opcode 名称 | 国际服社区表，标为未验证 | 按当前国服版本号拉取 |
| 结构体解析 | 少量内置布局 | 插件内的全部结构体定义 |

DalamudMCP 自带的抓包更适合「不装别的插件，临时看一眼」。需要长时间、多通道、带结构体解析的分析时，用本插件的工具。

## 安装 DalamudMCP

DalamudMCP 是另一个独立的 Dalamud 插件（API 15），通过它自己的插件库安装：

1. 游戏里输入 `/xlsettings`，进入「实验性功能 → 自定义插件仓库」，添加下面的地址并保存：

   ```
   https://raw.githubusercontent.com/NiGuangOwO/DalamudPlugins/main/pluginmaster.json
   ```

2. 输入 `/xlplugins`，刷新列表，安装作者为 NiGuangOwO 的 **DalamudMCP**。
3. 输入 `/dalamudmcp status` 确认监听器已启动。默认地址是 `http://127.0.0.1:18777/mcp`，默认自动启动。
4. 需要让 AI 执行操作（聊天、斜杠命令、点击界面）时，输入 `/dalamudmcp` 打开设置，开启「Allow mutating tools」。只读取状态则不需要。

以它仓库里的说明为准：<https://github.com/NiGuangOwO/DalamudMCP>

## 同时连接两个服务

在 AI 客户端里把两个都加上：

```
claude mcp add --transport http dalamud http://127.0.0.1:18777/mcp
claude mcp add --transport http npatool http://127.0.0.1:18778/mcp
```

然后直接用自然语言下任务即可。下面是几种典型流程，可以原样交给 AI。

### 1. 找出某个操作对应的包

> 用 npatool 记下当前的 lastPacketId，然后让我在游戏里打开一次雇员铃。等我说「好了」之后，列出这期间出现的包，排除移动之类的周期性包，告诉我哪些包是这次操作产生的。

AI 实际执行的步骤：

1. `npa_status` → 记下 `lastPacketId`。
2. 等你操作；或者在 DalamudMCP 允许变更类工具时，由它来操作（例如 `slash_command`、`click_addon_element`）。
3. `npa_wait_packets`（或 `npa_list_packets`）带上 `afterId`。
4. `npa_opcode_stats` 对比操作前后的统计，把一直在出现的包排除掉（或者直接带上 `preset: "隐藏心跳包"`）。
5. 对剩下的包调用 `npa_get_packet` 查看内容。

### 2. 定位字段含义

> 用 dalamud 读取我的角色实体 ID 和当前坐标，再用 npatool 在最近的包里搜索这两个值，告诉我它们出现在哪些 Opcode 的哪个偏移。

1. DalamudMCP 的 `get_local_player` / `get_targets` → 得到实体 ID、坐标等已知值。
2. `npa_find_value` 搜索这些值（坐标用 `type: "f32"` 加 `tolerance`）。
3. 换一个目标或移动后再抓一次，用 `npa_diff_packets` 比较两个样本，确认该偏移确实随之变化。
4. `npa_decode_fields` 按猜测的布局解码，核对其余字段。

### 3. 结构体开发闭环

> 根据刚才的分析，在 PacketStructures 里为这个 Opcode 写一个结构体，编译，等插件重载后用新抓到的包验证每个字段。

1. AI 在 `PacketStructures/` 下写结构体并编译。
2. DalamudMCP 的 `get_dev_plugin_state` / `wait_for_dev_plugin` 确认新版本已加载。
3. 再触发一次操作，`npa_get_packet` 查看解析出的字段，与 DalamudMCP 读到的游戏状态对照。

### 4. 版本更新后的检查

> 游戏更新了。让我依次做这几个操作：打开背包、使用一个技能、发一句小队聊天。每一步之后检查有没有出现未命名的 Opcode，列出可能改了编号的包。

依靠 `npa_list_packets` 的 `knownOnly` 和 `npa_opcode_stats`，可以很快找出新版本里还没有名字的包。

## 只连接 DalamudMCP 时

如果客户端只能连一个服务，也可以通过 DalamudMCP 的 IPC 桥接调用本插件的工具。启用 MCP 服务后，插件会注册一个 Dalamud IPC 端点：

```
FFXIVNetworkPacketAnalysisTool.McpCall    （Func<string, string>）
```

先在 DalamudMCP 里注册（只需一次）：

```json
{"pluginName":"FFXIVNetworkPacketAnalysisTool","methodName":"McpCall","signature":"Func<string, string>","description":"NPATool packet analysis tools"}
```

再用 `call_plugin_ipc` 调用，`value` 是一个 JSON 字符串：

```json
{"pluginName":"FFXIVNetworkPacketAnalysisTool","methodName":"McpCall","value":"{\"tool\":\"npa_list_packets\",\"arguments\":{\"limit\":20}}"}
```

返回值形如 `{"ok":true,"result":{...}}` 或 `{"ok":false,"error":"..."}`。用 `{"tool":"npa_list_tools"}` 可以拿到工具列表。

这条路径的限制：

- `register_ipc_endpoint` 和 `call_plugin_ipc` 在 DalamudMCP 里属于变更类工具，需要开启「Allow mutating tools」。
- 参数字符串最长 4096 个字符。
- `npa_wait_packets` 不可用（IPC 调用不能长时间等待），改为带 `afterId` 轮询 `npa_list_packets`。

能直接连接时，优先直接连接本插件的 MCP 服务。

## 注意事项

- **Opcode 名称和结构体布局都可能滞后于游戏版本。** 工具返回的字段含义应当视为假设，用第二个样本或游戏状态确认。
- **记录到发包不代表服务器接受了它。** 它只表示客户端把这个包交给了发送队列。
- **每个会话有包数上限**（默认 5000，可在设置里改）。超出后最旧的包会被丢弃，对应的包 ID 会失效。长时间分析前可以先 `npa_new_session`。
- **隐私。** 包里可能有角色名、聊天内容等信息。使用 MCP 时，这些内容会交给你连接的 AI 客户端。
- **包头长度。** Zone 发包的包头是 32 字节，其他 IPC 包是 16 字节。需要看包头时给 `npa_get_packet` 传 `includeHeader: true`。
