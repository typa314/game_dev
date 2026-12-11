namespace Game.Core.Diagnostics
{
    public enum BootstrapFailureKind { None, MasterData, SaveData, Other }

    public sealed class BootstrapFailureMessage
    {
        public string Title { get; }
        public string Body { get; }
        public string Retry { get; }
        public string Code { get; }

        public BootstrapFailureMessage(string title, string body, string retry, string code)
        {
            Title = title; Body = body; Retry = retry; Code = code;
        }
    }

    public static class BootstrapFailureMessages
    {
        public static BootstrapFailureMessage Get(BootstrapFailureKind kind, string locale)
        {
            int index = kind == BootstrapFailureKind.MasterData ? 0 : kind == BootstrapFailureKind.SaveData ? 1 : 2;
            string code = index == 0 ? "BOOT-DATA" : index == 1 ? "BOOT-SAVE" : "BOOT-OTHER";
            switch (locale)
            {
                case "zh-TW":
                    return new BootstrapFailureMessage("無法啟動遊戲", new[]
                    {
                        "遊戲資料缺少或無效。請確認安裝檔案後重試。",
                        "存檔及其備份皆無法讀取。原有檔案已保留，請修復或還原檔案後重試。",
                        "遊戲未能完成啟動，請重試。"
                    }[index], "重新嘗試", code);
                case "zh-CN":
                    return new BootstrapFailureMessage("无法启动游戏", new[]
                    {
                        "游戏数据缺失或无效。请确认安装文件后重试。",
                        "存档及其备份均无法读取。原有文件已保留，请修复或还原文件后重试。",
                        "游戏未能完成启动，请重试。"
                    }[index], "重新尝试", code);
                case "ja":
                    return new BootstrapFailureMessage("ゲームを起動できません", new[]
                    {
                        "ゲームデータが見つからないか、無効です。インストールを確認して再試行してください。",
                        "セーブデータとバックアップを読み込めません。元のファイルは保持されています。修復または復元して再試行してください。",
                        "起動を完了できませんでした。再試行してください。"
                    }[index], "再試行", code);
                default:
                    return new BootstrapFailureMessage("Unable to start", new[]
                    {
                        "Game data is missing or invalid. Check the installation and try again.",
                        "The save file and its backups could not be read. Your files have been kept. Repair or restore them, then try again.",
                        "The game could not finish starting. Try again."
                    }[index], "Try again", code);
            }
        }
    }
}
