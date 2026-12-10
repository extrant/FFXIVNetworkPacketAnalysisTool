using System;
using System.Collections.Generic;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

/// <summary>
/// 界面文本表：key -> (简体中文, English, 日本語)。
///
/// 新增语言：在 UiLanguage / Loc.Languages 里加一项，这里的元组加一列，Loc.T 里加一个分支。
/// 新增文本：加一行即可；某种语言留空字符串时会回退到简体中文。
/// </summary>
public static partial class Loc
{
    private static readonly Dictionary<string, (string Zh, string En, string Ja)> Strings = new(StringComparer.Ordinal)
    {
        // ---- 通用
        ["window.title"] = ("FFXIV NPATool", "FFXIV NPATool", "FFXIV NPATool"),
        ["settings.title"] = ("FFXIV NPATool 设置", "FFXIV NPATool Settings", "FFXIV NPATool 設定"),
        ["command.help"] = ("打开 FFXIV NPATool 主窗口", "Open the FFXIV NPATool main window", "FFXIV NPATool のメインウィンドウを開く"),
        ["common.clickToCopy"] = ("点击复制", "Click to copy", "クリックでコピー"),
        ["common.close"] = ("关闭", "Close", "閉じる"),
        ["dir.send"] = ("↑ 发送", "↑ SEND", "↑ 送信"),
        ["dir.recv"] = ("↓ 接收", "↓ RECV", "↓ 受信"),

        // ---- 工具栏
        ["state.capturing"] = ("抓包中", "Capturing", "キャプチャ中"),
        ["state.paused"] = ("已暂停", "Paused", "一時停止中"),
        ["toolbar.pause"] = ("暂停", "Pause", "一時停止"),
        ["toolbar.pause.tip"] = (
            "暂停抓包。暂停期间的网络包不会被记录。",
            "Pause capturing. Packets sent or received while paused are not recorded.",
            "キャプチャを一時停止します。停止中のパケットは記録されません。"),
        ["toolbar.resume"] = ("继续抓包", "Resume", "再開"),
        ["toolbar.resume.tip"] = ("继续记录网络包。", "Resume recording packets.", "パケットの記録を再開します。"),
        ["toolbar.newSession"] = ("新建会话", "New session", "新規セッション"),
        ["toolbar.newSession.tip"] = (
            "新开一个会话标签，之后的包记录到新会话里。旧会话会保留，可以随时切回去对比。",
            "Start a new session tab. New packets go to the new session; the old one is kept so you can switch back and compare.",
            "新しいセッションタブを開始します。以降のパケットは新しいセッションに記録され、古いセッションは残るので比較できます。"),
        ["toolbar.saveLog"] = ("保存日志", "Save log", "ログを保存"),
        ["toolbar.saveLog.tip"] = (
            "把当前会话的全部包保存为日志文件（不受过滤条件影响）。",
            "Save every packet in the current session to a log file (filters are ignored).",
            "現在のセッションの全パケットをログファイルに保存します（フィルターは無視されます）。"),
        ["toolbar.openLogDir"] = ("日志目录", "Log folder", "ログフォルダ"),
        ["toolbar.openLogDir.tip"] = ("打开保存日志的文件夹。", "Open the folder where logs are saved.", "ログの保存先フォルダを開きます。"),
        ["toolbar.copyJson"] = ("复制 JSON ({0})", "Copy JSON ({0})", "JSON をコピー ({0})"),
        ["toolbar.copyJson.tip"] = (
            "把选中的包复制为 JSON（包含完整原始数据）。快捷键 Ctrl+C。",
            "Copy the selected packets as JSON, including the full raw data. Shortcut: Ctrl+C.",
            "選択したパケットを JSON としてコピーします（生データを含む）。ショートカット: Ctrl+C。"),
        ["toolbar.needSelection.tip"] = (
            "请先在列表里选中至少一个包。",
            "Select at least one packet in the list first.",
            "先にリストでパケットを選択してください。"),
        ["toolbar.deleteSelected"] = ("删除选中 ({0})", "Delete selected ({0})", "選択を削除 ({0})"),
        ["toolbar.deleteSelected.tip"] = (
            "从当前会话删除选中的包。快捷键 Delete。删除后可以在底部状态栏撤销。",
            "Remove the selected packets from this session. Shortcut: Delete. You can undo from the status bar afterwards.",
            "選択したパケットをこのセッションから削除します。ショートカット: Delete。削除後は下のステータスバーから元に戻せます。"),
        ["toolbar.clear"] = ("清空", "Clear", "クリア"),
        ["toolbar.clear.tip"] = (
            "清空当前会话的全部包。清空后可以在底部状态栏撤销。",
            "Remove every packet from this session. You can undo from the status bar afterwards.",
            "このセッションの全パケットを消去します。消去後は下のステータスバーから元に戻せます。"),
        ["toolbar.settings"] = ("设置", "Settings", "設定"),

        // ---- 语言
        ["lang.auto"] = ("自动（跟随 Dalamud）", "Auto (follow Dalamud)", "自動（Dalamud に合わせる）"),
        ["lang.auto.current"] = ("自动（{0}）", "Auto ({0})", "自動（{0}）"),

        // ---- 过滤栏
        ["filter.hint"] = ("过滤，例如 Effect, !Ping, 0x1AB", "Filter, e.g. Effect, !Ping, 0x1AB", "フィルター 例: Effect, !Ping, 0x1AB"),
        ["filter.help"] = (
            "过滤语法（Ctrl+F 可以直接跳到过滤框）：\n" +
            "- 多个条件用逗号分隔，满足任意一个就显示：Effect, ActorControl\n" +
            "- 前面加 ! 表示排除：!Ping, !UpdatePosition\n" +
            "- 前面加 = 表示精确匹配：=DOWN_Init 不会匹配到 DOWN_InitZone，也可以写 !=DOWN_Init\n" +
            "- 可以匹配 Opcode 名称、Opcode 十六进制（0x1AB 或 1AB）、通道（Zone / Chat / Lobby）、TargetID\n" +
            "- 不区分大小写\n" +
            "也可以在列表里右键某个包，直接选择「只看」或「隐藏」这种包。\n" +
            "过滤框右侧的书签按钮可以把当前过滤保存为方案。",
            "Filter syntax (Ctrl+F jumps to the filter box):\n" +
            "- Separate terms with commas; a packet is shown if it matches any of them: Effect, ActorControl\n" +
            "- Prefix a term with ! to exclude it: !Ping, !UpdatePosition\n" +
            "- Prefix a term with = for an exact match: =DOWN_Init does not match DOWN_InitZone; !=DOWN_Init also works\n" +
            "- Terms match the opcode name, opcode in hex (0x1AB or 1AB), channel (Zone / Chat / Lobby) or TargetID\n" +
            "- Matching is case-insensitive\n" +
            "You can also right-click a packet in the list and choose \"Show only\" or \"Hide\".\n" +
            "The bookmark button next to the filter box saves the current filter as a preset.",
            "フィルターの書き方（Ctrl+F でフィルター欄に移動）：\n" +
            "- カンマ区切りで複数指定。どれか 1 つに一致すれば表示：Effect, ActorControl\n" +
            "- 先頭に ! を付けると除外：!Ping, !UpdatePosition\n" +
            "- 先頭に = を付けると完全一致：=DOWN_Init は DOWN_InitZone に一致しません。!=DOWN_Init も使えます\n" +
            "- Opcode 名、Opcode の 16 進（0x1AB または 1AB）、チャンネル（Zone / Chat / Lobby）、TargetID に一致\n" +
            "- 大文字と小文字は区別しません\n" +
            "リストのパケットを右クリックして「のみ表示」「非表示」を選ぶこともできます。\n" +
            "フィルター欄の右にあるブックマークボタンで、現在のフィルターをプリセットとして保存できます。"),
        ["filter.clear"] = ("清除", "Clear", "クリア"),
        ["filter.send.tip"] = ("显示客户端发往服务器的包。", "Show packets sent from the client to the server.", "クライアントからサーバーへ送信したパケットを表示します。"),
        ["filter.recv.tip"] = ("显示服务器发给客户端的包。", "Show packets received from the server.", "サーバーから受信したパケットを表示します。"),
        ["filter.zone.tip"] = (
            "Zone 通道：游戏内的大部分数据（移动、技能、战斗等）。",
            "Zone channel: most in-game traffic (movement, actions, combat and so on).",
            "Zone チャンネル：ゲーム内の大部分の通信（移動・アクション・戦闘など）。"),
        ["filter.chat.tip"] = ("Chat 通道：聊天相关的数据。", "Chat channel: chat-related traffic.", "Chat チャンネル：チャット関連の通信。"),
        ["filter.lobby.tip"] = (
            "Lobby 通道：登录、选择角色等大厅数据。",
            "Lobby channel: login and character-select traffic.",
            "Lobby チャンネル：ログインやキャラクター選択の通信。"),
        ["filter.knownOnly"] = ("仅已知", "Known only", "既知のみ"),
        ["filter.knownOnly.tip"] = (
            "只显示已识别出名称的 Opcode，隐藏 Unknown。",
            "Show only packets whose opcode name is known; hide Unknown ones.",
            "名前が判明している Opcode のみ表示し、Unknown を隠します。"),
        ["filter.reset"] = ("重置过滤", "Reset filters", "フィルターをリセット"),
        ["filter.reset.tip"] = (
            "清除所有过滤条件，显示全部包。",
            "Clear every filter and show all packets.",
            "すべてのフィルターを解除して全パケットを表示します。"),

        // ---- 高级选项
        ["adv.title"] = ("高级选项", "Advanced", "詳細オプション"),
        ["adv.title.active"] = ("高级选项（有选项正在生效）", "Advanced (options active)", "詳細オプション（有効な項目あり）"),
        ["adv.actorControl"] = ("ActorControl ID 过滤", "ActorControl ID filter", "ActorControl ID フィルター"),
        ["adv.actorControl.hint"] = ("例如 0x22, 34, Cooldown", "e.g. 0x22, 34, Cooldown", "例: 0x22, 34, Cooldown"),
        ["adv.actorControl.tip"] = (
            "只显示指定 ID 的 ActorControl 包（填写后，其他类型的包都会被隐藏）。\n可以填数字、0x 十六进制或枚举名的一部分，用逗号分隔。",
            "Show only ActorControl packets with the given IDs (every other packet is hidden while this is set).\nAccepts numbers, 0x hex or part of the enum name, separated by commas.",
            "指定した ID の ActorControl パケットのみ表示します（設定中は他のパケットはすべて非表示）。\n数値、0x の 16 進、列挙名の一部をカンマ区切りで指定できます。"),
        ["adv.trace.section"] = ("调用栈追踪", "Call stack tracing", "コールスタック追跡"),
        ["adv.trace"] = ("记录发包的原生调用栈", "Log native call stack of sent packets", "送信パケットのネイティブコールスタックを記録"),
        ["adv.trace.tip"] = (
            "把发包时的原生调用栈写入 Dalamud 日志（/xllog），用来定位是游戏里哪段代码发的包。\n会影响性能，用完请关闭。",
            "Writes the native call stack of a sent packet to the Dalamud log (/xllog), so you can find which game code sends it.\nThis costs performance; turn it off when you are done.",
            "送信時のネイティブコールスタックを Dalamud ログ（/xllog）に出力し、どのコードが送信したか調べられます。\n性能に影響するため、使い終わったらオフにしてください。"),
        ["adv.trace.filterLabel"] = ("要追踪的 Opcode", "Opcode to trace", "追跡する Opcode"),
        ["adv.trace.hint"] = ("Opcode，例如 0x1AB", "Opcode, e.g. 0x1AB", "Opcode 例: 0x1AB"),
        ["adv.trace.hint.tip"] = (
            "只记录这一个 Opcode 的调用栈。必须填写；留空时不会记录任何内容。",
            "Only this opcode is traced. It is required: nothing is logged while this is empty.",
            "この Opcode のみ追跡します。入力必須で、空欄のままでは何も記録されません。"),

        // ---- 会话
        ["session.tab"] = ("{0} ({1})", "{0} ({1})", "{0} ({1})"),

        // ---- 包列表
        ["col.time"] = ("时间", "Time", "時刻"),
        ["col.dir"] = ("方向", "Dir", "方向"),
        ["col.name"] = ("名称", "Name", "名前"),
        ["col.length"] = ("长度", "Len", "長さ"),
        ["col.channel"] = ("通道", "Channel", "チャンネル"),
        ["col.segment"] = ("类型", "Segment", "種別"),
        ["list.empty.filtered"] = (
            "当前会话有 {0} 个包，但都被过滤条件隐藏了。",
            "This session has {0} packets, but the current filters hide all of them.",
            "このセッションには {0} 件のパケットがありますが、フィルターですべて非表示になっています。"),
        ["list.empty.oldSession"] = ("这个会话里没有包。", "This session has no packets.", "このセッションにはパケットがありません。"),
        ["list.empty.waiting"] = (
            "正在抓包，等待网络数据... 在游戏里移动或做任何操作，包就会出现在这里。",
            "Capturing - waiting for packets. Move or do anything in game and they will show up here.",
            "キャプチャ中 - パケットを待っています。ゲーム内で移動や操作をするとここに表示されます。"),
        ["list.empty.paused"] = (
            "抓包已暂停。点击左上角的「继续抓包」开始记录。",
            "Capture is paused. Click \"Resume\" at the top left to start recording.",
            "キャプチャは一時停止中です。左上の「再開」をクリックすると記録を開始します。"),

        // ---- 右键菜单
        ["menu.copyJson"] = ("复制为 JSON（{0} 个）", "Copy as JSON ({0})", "JSON としてコピー（{0} 件）"),
        ["menu.copyHex"] = ("复制包体（十六进制）", "Copy payload (hex)", "ペイロードをコピー（16 進）"),
        ["what.hex"] = ("包体十六进制", "payload hex", "ペイロード（16 進）"),
        ["menu.copyOpcode"] = ("复制 Opcode {0}", "Copy opcode {0}", "Opcode {0} をコピー"),
        ["menu.copyName"] = ("复制名称 {0}", "Copy name {0}", "名前 {0} をコピー"),
        ["menu.filterOnly"] = ("只看 {0}", "Show only {0}", "{0} のみ表示"),
        ["menu.filterExclude"] = ("隐藏 {0}", "Hide {0}", "{0} を非表示"),
        ["menu.resend"] = ("编辑并重发...", "Edit and resend...", "編集して再送..."),
        ["menu.resend.disabled"] = (
            "只有 Zone 通道的发包（客户端发往服务器）可以重发。",
            "Only packets sent by the client on the Zone channel can be resent.",
            "再送できるのは Zone チャンネルの送信パケット（クライアントからサーバー）のみです。"),
        ["menu.delete"] = ("删除（{0} 个）", "Delete ({0})", "削除（{0} 件）"),

        // ---- 状态栏
        ["status.autoScroll"] = ("自动滚动", "Auto-scroll", "自動スクロール"),
        ["status.autoScroll.tip"] = (
            "列表停在底部时自动跟随最新的包；向上滚动查看旧包时不会被拉回底部。",
            "Follow the newest packet while the list is at the bottom. Scrolling up to read older packets is never interrupted.",
            "リストが一番下にあるとき最新パケットに追従します。上にスクロールして古いパケットを見ている間は引き戻されません。"),
        ["status.jumpLatest"] = ("回到最新", "Latest", "最新へ"),
        ["status.jumpLatest.tip"] = (
            "滚动到列表底部，查看最新的包。",
            "Scroll to the bottom to see the newest packets.",
            "一番下までスクロールして最新のパケットを表示します。"),
        ["status.shownOf"] = ("显示 {0} / 共 {1}", "Showing {0} of {1}", "{1} 件中 {0} 件を表示"),
        ["status.total"] = ("共 {0} 个包", "{0} packets", "{0} 件"),
        ["status.selected"] = ("已选 {0}", "{0} selected", "{0} 件選択中"),
        ["status.undo"] = ("撤销（恢复 {0} 个）", "Undo (restore {0})", "元に戻す（{0} 件）"),
        ["status.captureOn"] = ("已继续抓包", "Capture resumed", "キャプチャを再開しました"),
        ["status.captureOff"] = ("已暂停抓包", "Capture paused", "キャプチャを一時停止しました"),
        ["status.restored"] = ("已恢复 {0} 个包", "Restored {0} packets", "{0} 件を復元しました"),
        ["status.cleared"] = ("已清空 {0} 个包", "Cleared {0} packets", "{0} 件を消去しました"),
        ["status.deleted"] = ("已删除 {0} 个包", "Deleted {0} packets", "{0} 件を削除しました"),
        ["status.copiedJson"] = ("已复制 {0} 个包的 JSON", "Copied {0} packets as JSON", "{0} 件を JSON でコピーしました"),
        ["status.copied"] = ("已复制：{0}", "Copied: {0}", "コピーしました: {0}"),
        ["status.savedLog"] = ("已保存 {0} 个包到 {1}", "Saved {0} packets to {1}", "{0} 件を {1} に保存しました"),
        ["status.saveFailed"] = ("保存失败：{0}", "Save failed: {0}", "保存に失敗しました: {0}"),
        ["status.openedLogDir"] = ("已打开日志目录", "Opened the log folder", "ログフォルダを開きました"),
        ["status.openLogDirFailed"] = ("打开日志目录失败：{0}", "Could not open the log folder: {0}", "ログフォルダを開けませんでした: {0}"),

        // ---- 详情面板
        ["detail.empty"] = (
            "在列表里点击一个包，这里会显示它的详细内容。",
            "Click a packet in the list to see its details here.",
            "リストのパケットをクリックすると、ここに詳細が表示されます。"),
        ["detail.empty.tips"] = (
            "小提示：Ctrl / Shift + 单击可以多选；右键可以复制、过滤或重发；Ctrl+F 跳到过滤框。",
            "Tips: Ctrl / Shift + click selects several packets; right-click to copy, filter or resend; Ctrl+F jumps to the filter box.",
            "ヒント：Ctrl / Shift + クリックで複数選択、右クリックでコピー・フィルター・再送、Ctrl+F でフィルター欄に移動できます。"),
        ["detail.summary"] = ("基本信息", "Summary", "基本情報"),
        ["detail.tab.struct"] = ("结构体", "Struct", "構造体"),
        ["detail.tab.hex"] = ("十六进制", "Hex", "16 進"),
        ["detail.time"] = ("时间", "Time", "時刻"),
        ["detail.channel"] = ("通道 / 类型", "Channel / segment", "チャンネル / 種別"),
        ["detail.length"] = ("包体长度", "Payload length", "ペイロード長"),
        ["detail.totalLength"] = ("含包头长度", "Length with header", "ヘッダー込みの長さ"),

        // ---- 十六进制
        ["hex.showHeader"] = ("包含包头", "Include header", "ヘッダーを含める"),
        ["hex.showHeader.tip"] = (
            "同时显示 IPC 包头。关闭时只显示包体（结构体字段的偏移是从包体开始算的）。",
            "Also show the IPC header. When off, only the payload is shown (struct field offsets are relative to the payload).",
            "IPC ヘッダーも表示します。オフのときはペイロードのみ表示します（構造体フィールドのオフセットはペイロード基準です）。"),
        ["hex.copyDump"] = ("复制 Hex Dump", "Copy hex dump", "Hex ダンプをコピー"),
        ["hex.copyDump.tip"] = (
            "复制带偏移和 ASCII 的十六进制文本（和下面看到的一样）。",
            "Copy the hex text with offsets and ASCII, exactly as shown below.",
            "オフセットと ASCII 付きの 16 進テキストを、下の表示のままコピーします。"),
        ["hex.copyCSharp.tip"] = (
            "复制为 C# 字节数组：byte[] data = new byte[] { 0x.., 0x.. };",
            "Copy as a C# byte array: byte[] data = new byte[] { 0x.., 0x.. };",
            "C# のバイト配列としてコピー：byte[] data = new byte[] { 0x.., 0x.. };"),
        ["hex.copyRaw"] = ("纯十六进制", "Raw hex", "16 進文字列"),
        ["hex.copyRaw.tip"] = (
            "复制为连续的十六进制字符串，没有空格和偏移。",
            "Copy as one continuous hex string, without spaces or offsets.",
            "スペースやオフセットなしの連続した 16 進文字列としてコピーします。"),

        // ---- 结构体
        ["struct.notFound"] = ("没有找到 {0} 的结构体定义。", "No struct definition found for {0}.", "{0} の構造体定義が見つかりません。"),
        ["struct.notFound.hint"] = (
            "在 PacketStructures 里定义一个同名结构体，这里就会按字段解析。下面是原始数据。",
            "Define a struct with the same name in PacketStructures and it will be parsed into fields here. The raw data is shown below.",
            "PacketStructures に同名の構造体を定義すると、ここにフィールドごとに表示されます。下は生データです。"),
        ["struct.copyTemplate"] = ("复制结构体模板", "Copy struct template", "構造体テンプレートをコピー"),
        ["struct.info"] = ("{0} 字节，{1} 个字段", "{0} bytes, {1} fields", "{0} バイト、{1} フィールド"),
        ["struct.info.header"] = (
            "{0} 字节，{1} 个字段，包头偏移 +0x{2:X2}",
            "{0} bytes, {1} fields, header offset +0x{2:X2}",
            "{0} バイト、{1} フィールド、ヘッダーオフセット +0x{2:X2}"),
        ["struct.help"] = (
            "鼠标悬停在字段上，会在下方的十六进制里高亮它占用的字节；点击字段可以复制它的值。\n结构体定义不一定和当前游戏版本完全一致，显示的值仅供参考。",
            "Hover a field to highlight its bytes in the hex view below; click a field to copy its value.\nStruct definitions may not exactly match the current game version, so treat the values as a guide.",
            "フィールドにマウスを乗せると、下の 16 進表示で該当バイトが強調されます。クリックで値をコピーできます。\n構造体定義が現在のゲームバージョンと完全に一致するとは限らないため、値は参考程度にしてください。"),
        ["struct.noFields"] = ("这个结构体没有定义字段。", "This struct defines no fields.", "この構造体にはフィールドが定義されていません。"),
        ["struct.col.offset"] = ("偏移", "Offset", "オフセット"),
        ["struct.col.field"] = ("字段", "Field", "フィールド"),
        ["struct.col.type"] = ("类型", "Type", "型"),
        ["struct.col.value"] = ("值", "Value", "値"),

        // ---- 重发窗口
        ["resend.title"] = ("重发包 - {0}", "Resend packet - {0}", "パケット再送 - {0}"),
        ["resend.warning"] = (
            "注意：重发会真的把这个包发给游戏服务器，请确认你清楚它的作用。",
            "Warning: resending really sends this packet to the game server. Make sure you understand what it does.",
            "注意：再送すると実際にこのパケットがゲームサーバーへ送信されます。内容を理解したうえで実行してください。"),
        ["resend.noStruct"] = (
            "没有找到对应的结构体定义，无法编辑字段。",
            "No struct definition was found, so the fields cannot be edited.",
            "対応する構造体定義がないため、フィールドを編集できません。"),
        ["resend.noStruct.hint"] = ("只能按原始数据原样重发。", "The packet can only be resent unchanged.", "元のデータのまま再送することだけできます。"),
        ["resend.sendRaw"] = ("原样重发", "Resend unchanged", "そのまま再送"),
        ["resend.applyAndSend"] = ("应用并重发", "Apply and resend", "適用して再送"),
        ["resend.reset"] = ("恢复原始值", "Reset to original", "元の値に戻す"),
        ["resend.editHint"] = (
            "修改字段的值后点击下方的「应用并重发」。数值可以填十进制或 0x 十六进制。",
            "Edit the values, then click \"Apply and resend\" below. Numbers can be decimal or 0x hex.",
            "値を編集して下の「適用して再送」をクリックします。数値は 10 進または 0x の 16 進で入力できます。"),
        ["resend.fixedArray"] = ("[固定数组 - 暂不支持编辑]", "[fixed array - editing not supported]", "[固定長配列 - 編集は未対応]"),
        ["resend.error.field"] = ("字段 {0} 的值无效：{1}", "Invalid value for field {0}: {1}", "フィールド {0} の値が無効です: {1}"),
        ["resend.error.type"] = ("不支持的类型：{0}", "Unsupported type: {0}", "未対応の型です: {0}"),
        ["resend.error.send"] = ("重发失败：{0}", "Resend failed: {0}", "再送に失敗しました: {0}"),
        ["resend.error.range"] = ("偏移超出数据范围", "The offset is outside the packet data", "オフセットがデータ範囲外です"),
        ["resend.error.read"] = ("无法读取字段值", "Could not read the field value", "フィールド値を読み取れません"),

        // ---- 过滤方案
        ["preset.button.tip"] = (
            "过滤方案：把当前的过滤条件存起来，以后一键切换。",
            "Filter presets: save the current filter and switch back to it with one click.",
            "フィルタープリセット：現在のフィルターを保存し、ワンクリックで切り替えられます。"),
        ["preset.title"] = ("已保存的过滤方案（点击应用）", "Saved filter presets (click to apply)", "保存済みのフィルタープリセット（クリックで適用）"),
        ["preset.empty"] = (
            "还没有保存的方案。先设置好过滤条件，再在下面起个名字保存。",
            "No presets yet. Set up a filter, then give it a name below to save it.",
            "プリセットはまだありません。フィルターを設定してから、下で名前を付けて保存してください。"),
        ["preset.applied"] = ("已应用过滤方案：{0}", "Applied filter preset: {0}", "フィルタープリセットを適用しました: {0}"),
        ["preset.delete.tip"] = ("删除这个方案（可撤销）", "Delete this preset (can be undone)", "このプリセットを削除（元に戻せます）"),
        ["preset.deleted"] = ("已删除：{0}", "Deleted: {0}", "削除しました: {0}"),
        ["preset.undo"] = ("撤销", "Undo", "元に戻す"),
        ["preset.save.title"] = ("把当前过滤保存为方案：", "Save the current filter as a preset:", "現在のフィルターをプリセットとして保存："),
        ["preset.name.hint"] = ("方案名称", "Preset name", "プリセット名"),
        ["preset.save"] = ("保存", "Save", "保存"),
        ["preset.overwrite"] = ("覆盖", "Overwrite", "上書き"),
        ["preset.saved"] = ("已保存过滤方案：{0}", "Saved filter preset: {0}", "フィルタープリセットを保存しました: {0}"),
        ["preset.full"] = (
            "方案数量已达上限（{0} 个），请先删除不用的方案。",
            "The preset limit ({0}) is reached. Delete a preset you no longer need first.",
            "プリセット数が上限（{0} 個）に達しました。不要なプリセットを先に削除してください。"),
        ["preset.desc.none"] = ("无过滤条件（显示全部）", "No filter (show everything)", "フィルターなし（すべて表示）"),
        ["preset.desc.sendOnly"] = ("仅发送", "Sent only", "送信のみ"),
        ["preset.desc.recvOnly"] = ("仅接收", "Received only", "受信のみ"),
        ["preset.desc.nothing"] = ("不显示任何包", "Shows no packets", "パケットを表示しません"),
        ["preset.desc.channels"] = ("通道：{0}", "Channels: {0}", "チャンネル: {0}"),
        ["preset.default.heartbeat"] = ("隐藏心跳包", "Hide heartbeats", "ハートビートを隠す"),

        // ---- 设置窗口：MCP
        ["mcp.section.service"] = ("MCP 服务", "MCP server", "MCP サーバー"),
        ["mcp.enable"] = ("启用 MCP 服务", "Enable the MCP server", "MCP サーバーを有効にする"),
        ["mcp.enable.desc"] = (
            "让 AI 客户端（Claude Code、Codex 等）通过 MCP 读取并分析本插件抓到的包。默认关闭；只监听本机 127.0.0.1，其他设备无法连接。主窗口关着时也会继续记录。",
            "Lets AI clients (Claude Code, Codex, ...) read and analyse the packets captured by this plugin over MCP. Off by default; it only listens on 127.0.0.1, so other devices cannot connect. Packets keep being recorded while the main window is closed.",
            "AI クライアント（Claude Code、Codex など）が MCP 経由でこのプラグインのキャプチャ内容を読み取り、解析できるようにします。既定ではオフです。127.0.0.1 のみで待ち受けるため、他の端末からは接続できません。メインウィンドウを閉じていても記録は続きます。"),
        ["mcp.status.running"] = ("运行中：{0}", "Running: {0}", "実行中: {0}"),
        ["mcp.status.stats"] = ("{0} 个工具，已处理 {1} 个请求", "{0} tools, {1} requests handled", "ツール {0} 個、処理済みリクエスト {1} 件"),
        ["mcp.status.stopped"] = ("未运行", "Not running", "停止中"),
        ["mcp.status.failed"] = ("启动失败：{0}", "Failed to start: {0}", "起動に失敗しました: {0}"),
        ["mcp.status.failed.hint"] = (
            "端口可能已被占用，请换一个端口。",
            "The port may already be in use. Try another port.",
            "ポートが既に使用されている可能性があります。別のポートをお試しください。"),
        ["mcp.port"] = ("端口", "Port", "ポート"),
        ["mcp.port.desc"] = (
            "范围 1024–65535，默认 18778。DalamudMCP 默认使用 18777，两者不能相同。修改后服务会自动重启。",
            "1024–65535, default 18778. DalamudMCP uses 18777 by default; the two must differ. The server restarts when this changes.",
            "1024〜65535、既定値は 18778 です。DalamudMCP の既定値は 18777 なので、同じ番号にはできません。変更するとサーバーが再起動します。"),
        ["mcp.token"] = ("访问令牌", "Access token", "アクセストークン"),
        ["mcp.token.hint"] = ("留空则不验证", "Empty = no authentication", "空欄の場合は認証なし"),
        ["mcp.token.generate"] = ("生成随机令牌", "Generate a random token", "ランダムなトークンを生成"),
        ["mcp.token.show"] = ("显示", "Show", "表示"),
        ["mcp.token.hide"] = ("隐藏", "Hide", "非表示"),
        ["mcp.token.desc"] = (
            "可选。设置后，客户端必须带上请求头 Authorization: Bearer <令牌> 才能访问。这台电脑上的任何程序都能连到这个端口，如果有不信任的程序，建议设置令牌。",
            "Optional. When set, clients must send the header Authorization: Bearer <token>. Any program on this computer can reach the port, so set a token if you run software you do not trust.",
            "任意です。設定すると、クライアントは Authorization: Bearer <トークン> ヘッダーを送る必要があります。この PC 上のどのプログラムからもこのポートに接続できるため、信頼できないソフトがある場合は設定をおすすめします。"),
        ["mcp.section.client"] = ("连接 AI 客户端", "Connect an AI client", "AI クライアントの接続"),
        ["mcp.client.desc"] = (
            "传输方式为 Streamable HTTP。把下面的地址或配置加到客户端里即可。设置了令牌时，复制的命令和配置里会包含令牌。",
            "The transport is Streamable HTTP. Add the URL or the config below to your client. If a token is set, the copied command and config contain it.",
            "転送方式は Streamable HTTP です。下の URL または設定をクライアントに追加してください。トークンを設定している場合、コピーされるコマンドと設定にトークンが含まれます。"),
        ["mcp.copy.url"] = ("复制地址", "Copy URL", "URL をコピー"),
        ["mcp.copy.claude"] = ("复制 Claude Code 命令", "Copy Claude Code command", "Claude Code コマンドをコピー"),
        ["mcp.copy.json"] = ("复制 JSON 配置", "Copy JSON config", "JSON 設定をコピー"),
        ["mcp.copied"] = ("已复制到剪贴板", "Copied to clipboard", "クリップボードにコピーしました"),
        ["mcp.section.pair"] = ("搭配 DalamudMCP", "Using it with DalamudMCP", "DalamudMCP との併用"),
        ["mcp.pair.desc"] = (
            "DalamudMCP 负责读取游戏状态和界面、执行操作，本插件负责抓包和解析。在 AI 客户端里同时添加这两个 MCP 服务，AI 就能「做一个操作，再看它产生了哪些包」。",
            "DalamudMCP reads game state and UI and performs actions; this plugin captures and decodes packets. Add both MCP servers to your AI client and it can perform an action, then see which packets it produced.",
            "DalamudMCP はゲーム状態や UI の読み取りと操作を、このプラグインはパケットのキャプチャと解析を担当します。両方の MCP サーバーを AI クライアントに追加すると、AI が「操作を行い、それで発生したパケットを確認する」ことができます。"),
        ["mcp.pair.ipc"] = ("IPC 端点：{0}", "IPC endpoint: {0}", "IPC エンドポイント: {0}"),
        ["mcp.pair.ipc.desc"] = (
            "只连接了 DalamudMCP 的客户端，也可以用它的 call_plugin_ipc 通过这个端点调用本插件的工具（需要在 DalamudMCP 里允许变更类工具）。启用 MCP 服务后这个端点才存在。",
            "A client that is only connected to DalamudMCP can still call this plugin's tools through this endpoint with its call_plugin_ipc tool (mutating tools must be allowed in DalamudMCP). The endpoint only exists while the MCP server is enabled.",
            "DalamudMCP にだけ接続しているクライアントも、その call_plugin_ipc ツールでこのエンドポイントを通じて本プラグインのツールを呼び出せます（DalamudMCP 側で変更系ツールの許可が必要です）。このエンドポイントは MCP サーバーが有効な間だけ存在します。"),
        ["mcp.pair.guide"] = ("使用说明", "Usage guide", "使い方ガイド"),
        ["mcp.section.safety"] = ("安全说明", "Safety", "安全性について"),
        ["mcp.safety.desc"] = (
            "MCP 工具只读取已经抓到的包，不会构造、修改或发送任何包。会改变状态的只有三项：暂停 / 恢复抓包、新建会话、在主窗口里定位某个包。抓到的包里可能含有角色名、聊天内容等信息，这些内容会交给你连接的 AI 客户端。",
            "The MCP tools only read packets that were already captured. They never build, modify or send packets. Only three tools change anything: pause / resume capture, start a new session, and select a packet in the main window. Captured packets may contain character names, chat text and similar data, which is handed to the AI client you connect.",
            "MCP ツールはキャプチャ済みのパケットを読み取るだけで、パケットの作成・変更・送信は一切行いません。状態を変えるのは、キャプチャの一時停止 / 再開、新しいセッションの開始、メインウィンドウでのパケット選択の 3 つだけです。キャプチャしたパケットにはキャラクター名やチャット内容などが含まれることがあり、それらは接続した AI クライアントに渡されます。"),

        // ---- 设置窗口
        ["settings.tab.general"] = ("常规", "General", "一般"),
        ["settings.tab.capture"] = ("抓包", "Capture", "キャプチャ"),
        ["settings.tab.help"] = ("帮助", "Help", "ヘルプ"),
        ["settings.tab.about"] = ("关于", "About", "情報"),
        ["settings.language"] = ("语言", "Language", "言語"),
        ["settings.language.desc"] = (
            "切换后立即生效。「自动」会跟随 Dalamud 的界面语言。Opcode 名称、字段名等技术标识不翻译。",
            "Takes effect immediately. \"Auto\" follows the Dalamud UI language. Technical identifiers such as opcode and field names are never translated.",
            "切り替えるとすぐに反映されます。「自動」は Dalamud の表示言語に合わせます。Opcode 名やフィールド名などの技術的な識別子は翻訳されません。"),
        ["settings.interface"] = ("界面", "Interface", "インターフェース"),
        ["settings.compactToolbar"] = ("紧凑工具栏（只显示图标）", "Compact toolbar (icons only)", "コンパクトツールバー（アイコンのみ）"),
        ["settings.compactToolbar.desc"] = (
            "工具栏按钮只显示图标，鼠标悬停时显示名称。窗口较窄时会自动切换成这种样式。",
            "Toolbar buttons show icons only, with the name in a tooltip. The toolbar switches to this style automatically when the window is narrow.",
            "ツールバーのボタンをアイコンのみにし、名前はツールチップで表示します。ウィンドウが狭いときは自動的にこの表示になります。"),
        ["settings.resetLayout"] = ("重置分栏比例", "Reset split ratio", "分割比率をリセット"),
        ["settings.resetLayout.desc"] = (
            "把包列表和详情面板恢复成各占一半。也可以直接双击两者中间的分隔条。",
            "Give the packet list and the detail panel half of the window each. Double-clicking the divider between them does the same.",
            "パケットリストと詳細パネルを半分ずつに戻します。間の仕切りをダブルクリックしても同じです。"),
        ["settings.capture"] = ("抓包", "Capture", "キャプチャ"),
        ["settings.captureEnabled"] = ("启用抓包", "Enable capture", "キャプチャを有効にする"),
        ["settings.captureEnabled.desc"] = (
            "和主窗口左上角的「暂停 / 继续抓包」是同一个开关。",
            "This is the same switch as \"Pause / Resume\" at the top left of the main window.",
            "メインウィンドウ左上の「一時停止 / 再開」と同じスイッチです。"),
        ["settings.maxPackets"] = ("每个会话最多保留的包数", "Max packets per session", "セッションごとの最大パケット数"),
        ["settings.maxPackets.tip"] = ("按住 Ctrl 单击可以直接输入数字。", "Ctrl + click to type a number.", "Ctrl + クリックで数値を直接入力できます。"),
        ["settings.maxPackets.desc"] = (
            "超过这个数量后，最旧的包会被自动丢弃。数值越大，占用的内存越多。",
            "Once a session holds this many packets, the oldest ones are dropped. Larger values use more memory.",
            "この数を超えると古いパケットから自動的に破棄されます。値が大きいほどメモリを多く使います。"),
        ["settings.opcode.status"] = ("当前状态", "Current status", "現在の状態"),
        ["settings.opcode.gameVersion"] = ("游戏版本：{0}", "Game version: {0}", "ゲームバージョン: {0}"),
        ["settings.opcode.counts"] = (
            "已加载 Opcode：上行 {0} 个，下行 {1} 个",
            "Opcodes loaded: {0} client (up), {1} server (down)",
            "読み込み済み Opcode: 上り {0} 件、下り {1} 件"),
        ["settings.opcode.source"] = ("数据来源", "Data source", "データソース"),
        ["settings.opcode.source.desc"] = (
            "插件启动时会按当前游戏版本号，自动从 Yarukon/FFXIVNetworkOpcodes 拉取 Opcode 名称表。拉取完成前，或者当前版本尚未发布、网络失败时，使用内置表和本地解析兜底。",
            "On startup the plugin downloads the opcode name table for the current game version from Yarukon/FFXIVNetworkOpcodes. Until that finishes, or if the version is not published yet or the download fails, the built-in table and local parsing are used instead.",
            "起動時に、現在のゲームバージョンに対応する Opcode 名テーブルを Yarukon/FFXIVNetworkOpcodes から自動取得します。取得が完了するまで、またはそのバージョンが未公開・通信失敗の場合は、内蔵テーブルとローカル解析を使用します。"),
        ["settings.opcode.cnOnly"] = (
            "本插件只适配国服。",
            "This plugin only supports the Chinese (CN) game client.",
            "このプラグインは中国版クライアントのみ対応しています。"),
        ["settings.opcode.cnOnly.desc"] = (
            "如果需要国际服 / 韩服，请自行修改源码：Utils/OnlineOpcode.cs 里的 OnlineRegion，以及内置的兜底表。",
            "For the Global or Korean client, modify the source yourself: OnlineRegion in Utils/OnlineOpcode.cs and the built-in fallback tables.",
            "グローバル版 / 韓国版で使う場合はソースを自分で変更してください：Utils/OnlineOpcode.cs の OnlineRegion と内蔵のフォールバックテーブル。"),

        // ---- 帮助
        ["help.shortcuts"] = ("快捷操作", "Shortcuts", "ショートカット"),
        ["help.shortcuts.note"] = (
            "键盘快捷键在包列表获得焦点时生效（先在列表里点一下）。",
            "Keyboard shortcuts work while the packet list has focus (click inside the list first).",
            "キーボードショートカットはパケットリストにフォーカスがあるときに有効です（先にリスト内をクリックしてください）。"),
        ["help.key.filter"] = ("跳到过滤框", "Jump to the filter box", "フィルター欄へ移動"),
        ["help.key.move"] = ("选择上一个 / 下一个包", "Select the previous / next packet", "前 / 次のパケットを選択"),
        ["help.key.ctrlClick.keys"] = ("Ctrl + 单击", "Ctrl + click", "Ctrl + クリック"),
        ["help.key.ctrlClick"] = ("加选或取消选中单个包", "Add or remove one packet from the selection", "パケットを 1 件ずつ選択に追加 / 解除"),
        ["help.key.shiftClick.keys"] = ("Shift + 单击", "Shift + click", "Shift + クリック"),
        ["help.key.shiftClick"] = ("选中一段范围内的包", "Select a range of packets", "範囲選択"),
        ["help.key.selectAll"] = ("选中当前显示的全部包", "Select every packet currently shown", "表示中の全パケットを選択"),
        ["help.key.copy"] = ("把选中的包复制为 JSON", "Copy the selected packets as JSON", "選択したパケットを JSON でコピー"),
        ["help.key.delete"] = ("删除选中的包（可以撤销）", "Delete the selected packets (can be undone)", "選択したパケットを削除（元に戻せます）"),
        ["help.key.rightClick.keys"] = ("右键单击包", "Right-click a packet", "パケットを右クリック"),
        ["help.key.rightClick"] = (
            "打开菜单：复制、只看 / 隐藏这种包、编辑并重发、删除",
            "Open the menu: copy, show only / hide this kind of packet, edit and resend, delete",
            "メニューを開く：コピー、この種類のみ表示 / 非表示、編集して再送、削除"),
        ["help.key.header.keys"] = ("右键 / 拖动表头", "Right-click / drag a column header", "列見出しを右クリック / ドラッグ"),
        ["help.key.header"] = (
            "显示或隐藏列，调整列的顺序和宽度",
            "Show or hide columns, reorder them and change their width",
            "列の表示 / 非表示、並び順と幅の変更"),
        ["help.key.splitter.keys"] = ("拖动 / 双击分隔条", "Drag / double-click the divider", "仕切りをドラッグ / ダブルクリック"),
        ["help.key.splitter"] = (
            "调整列表和详情的比例 / 恢复成各占一半",
            "Resize the list and the detail panel / reset them to half each",
            "リストと詳細の比率を変更 / 半分ずつに戻す"),
        ["help.filter"] = ("过滤语法", "Filter syntax", "フィルターの書き方"),
        ["help.command"] = ("命令", "Command", "コマンド"),

        // ---- 关于
        ["about.description"] = (
            "一个用于分析游戏内网络包详细内容的调试工具，主要面向开发人员。",
            "A debugging tool for inspecting FFXIV network packets in detail, mainly intended for developers.",
            "FFXIV のネットワークパケットを詳しく解析するためのデバッグツールです。主に開発者向けです。"),
        ["about.authors"] = ("作者", "Authors", "作者"),
        ["about.yarukon"] = (
            "7.5 抓包重构、多通道支持、Opcode 数据",
            "7.5 capture rewrite, multi-channel support, opcode data",
            "7.5 キャプチャの再設計、マルチチャンネル対応、Opcode データ"),
        ["about.links"] = ("链接", "Links", "リンク"),

        // ---- Opcode 加载提示（聊天栏）
        ["opcode.fallbackLoaded"] = (
            "{0} 内置Opcode已加载：上行 {1}，下行固定 {2} + 解析 {3}。正在拉取在线国服Opcode...",
            "{0}: built-in opcodes loaded (up {1}, down {2} fixed + {3} parsed). Fetching online CN opcodes...",
            "{0}: 内蔵 Opcode を読み込みました（上り {1}、下り 固定 {2} + 解析 {3}）。オンラインの中国版 Opcode を取得中..."),
        ["opcode.fallbackLoaded.noParser"] = (
            "{0} 内置Opcode已加载：上行 {1}，下行固定 {2}（本地解析失败）。正在拉取在线国服Opcode...",
            "{0}: built-in opcodes loaded (up {1}, down {2} fixed; local parsing failed). Fetching online CN opcodes...",
            "{0}: 内蔵 Opcode を読み込みました（上り {1}、下り 固定 {2}、ローカル解析は失敗）。オンラインの中国版 Opcode を取得中..."),
        ["opcode.badVersion"] = (
            "无法从游戏版本号 \"{0}\" 推断在线Opcode目录，继续使用内置表。",
            "Could not work out the online opcode folder from game version \"{0}\". Using the built-in table.",
            "ゲームバージョン \"{0}\" からオンライン Opcode のフォルダを特定できません。内蔵テーブルを使用します。"),
        ["opcode.notPublished"] = (
            "在线Opcode暂无 {0} 版本，继续使用内置表。",
            "Online opcodes for {0} are not published yet. Using the built-in table.",
            "{0} のオンライン Opcode はまだ公開されていません。内蔵テーブルを使用します。"),
        ["opcode.parseFailed"] = (
            "在线Opcode格式无法解析，继续使用内置表。",
            "The online opcode file could not be parsed. Using the built-in table.",
            "オンライン Opcode を解析できません。内蔵テーブルを使用します。"),
        ["opcode.onlineLoaded"] = (
            "在线国服Opcode已加载 ({0})：上行 {1}，下行 {2} + 本地解析补充 {3}。",
            "Online CN opcodes loaded ({0}): up {1}, down {2} + {3} from local parsing.",
            "オンラインの中国版 Opcode を読み込みました（{0}）：上り {1}、下り {2} + ローカル解析 {3}。"),
        ["opcode.fetchFailed"] = (
            "拉取在线Opcode失败：{0}，继续使用内置表。",
            "Fetching online opcodes failed: {0}. Using the built-in table.",
            "オンライン Opcode の取得に失敗しました: {0}。内蔵テーブルを使用します。"),
    };
}
