using System;
using System.Globalization;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

/// <summary>界面语言。Auto = 跟随 Dalamud 界面语言。</summary>
public enum UiLanguage
{
    Auto = 0,
    ChineseSimplified = 1,
    English = 2,
    Japanese = 3,
}

/// <summary>
/// 界面多语言。文本表见 LocStrings.cs。
///
/// 约定：
/// - 每条文本都是完整句子，用 {0} {1} 占位，不拼接片段（各语言语序不同）。
/// - Opcode 名、结构体字段名、十六进制、通道名 (Zone/Chat/Lobby) 等技术标识不翻译，
///   这样复制出去的内容和过滤条件与界面语言无关。
/// - 缺失的条目按 简体中文 → English → key 本身 回退。
/// </summary>
public static partial class Loc
{
    /// <summary>语言选择器里的条目：每种语言用它自己的文字显示，不用国旗。</summary>
    public static readonly (UiLanguage Language, string NativeName)[] Languages =
    [
        (UiLanguage.ChineseSimplified, "简体中文"),
        (UiLanguage.English, "English"),
        (UiLanguage.Japanese, "日本語"),
    ];

    /// <summary>用户的设置（可能是 Auto）。</summary>
    public static UiLanguage Setting { get; private set; } = UiLanguage.Auto;

    /// <summary>实际生效的语言（不会是 Auto）。</summary>
    public static UiLanguage Current { get; private set; } = UiLanguage.ChineseSimplified;

    /// <summary>语言切换后触发（窗口标题等需要刷新的地方订阅）。</summary>
    public static event Action? Changed;

    public static void Apply(UiLanguage setting)
    {
        Setting = setting;
        var resolved = setting == UiLanguage.Auto ? ResolveAuto() : setting;
        if (resolved == Current)
            return;

        Current = resolved;
        Changed?.Invoke();
    }

    /// <summary>Dalamud 界面语言变化时调用：仅在设置为 Auto 时跟随。</summary>
    public static void OnHostLanguageChanged()
    {
        if (Setting == UiLanguage.Auto)
            Apply(UiLanguage.Auto);
    }

    private static UiLanguage ResolveAuto()
    {
        string code;
        try
        {
            code = Plugin.PluginInterface.UiLanguage ?? string.Empty;
        }
        catch
        {
            code = string.Empty;
        }

        if (code.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
            code.StartsWith("tw", StringComparison.OrdinalIgnoreCase))
            return UiLanguage.ChineseSimplified;
        if (code.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
            return UiLanguage.Japanese;
        if (code.Length > 0)
            return UiLanguage.English;

        // 取不到 Dalamud 语言时（本插件面向国服）默认简体中文。
        return UiLanguage.ChineseSimplified;
    }

    /// <summary>取一条界面文本。</summary>
    public static string T(string key)
    {
        if (!Strings.TryGetValue(key, out var entry))
            return key;

        var text = Current switch
        {
            UiLanguage.English => entry.En,
            UiLanguage.Japanese => entry.Ja,
            _ => entry.Zh,
        };

        if (!string.IsNullOrEmpty(text))
            return text;
        if (!string.IsNullOrEmpty(entry.Zh))
            return entry.Zh;
        return string.IsNullOrEmpty(entry.En) ? key : entry.En;
    }

    /// <summary>取一条带占位符的界面文本并填入参数。</summary>
    public static string F(string key, params object?[] args)
    {
        var format = T(key);
        try
        {
            return string.Format(CultureInfo.InvariantCulture, format, args);
        }
        catch (FormatException)
        {
            return format;
        }
    }
}
