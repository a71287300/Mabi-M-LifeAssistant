namespace MabiLifeAssistant;

internal sealed record PortalModule(
    string Id,
    string Title,
    string Description,
    string ProgressText,
    bool IsAutomation,
    bool IsAvailable);

internal static class PortalModuleCatalog
{
    private static readonly IReadOnlyList<PortalModule> Modules =
    [
        new(
            "home",
            "首頁總覽",
            "查看 MABI HUB 的工具狀態與最近活動。",
            "入口層已就緒。",
            IsAutomation: false,
            IsAvailable: true),
        new(
            "life",
            "生活助手",
            "執行採集、採礦、伐木與其他生活技能流程。",
            "目前可使用。",
            IsAutomation: true,
            IsAvailable: true),
        new(
            "guides",
            "職業攻略",
            "在應用內查看 S1 職業符文攻略。",
            "直接載入線上攻略。",
            IsAutomation: false,
            IsAvailable: true),
        new(
            "history",
            "歷史紀錄",
            "保存生活助手的活動摘要，方便查看執行結果。",
            "第一版支援本機活動摘要，最多保留最近 100 筆。",
            IsAutomation: false,
            IsAvailable: true),
        new(
            "settings",
            "設定",
            "管理生活助手快捷鍵。",
            "支援查看本機資料位置。",
            IsAutomation: false,
            IsAvailable: true)
    ];

    public static IReadOnlyList<PortalModule> All => Modules;

    public static PortalModule Get(string id) =>
        Modules.FirstOrDefault(module => string.Equals(module.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? Modules[0];
}
