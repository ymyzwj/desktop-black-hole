namespace DesktopBlackHole.Core.Safety;

/// <summary>
/// 当前机器上用于判定系统关键路径的目录。测试注入固定布局，Windows 启动时再读取真实环境。
/// </summary>
public interface ISystemLayout
{
    string SystemDriveRoot { get; }

    string WindowsDirectory { get; }

    string ProgramFiles { get; }

    string ProgramFilesX86 { get; }

    string ProgramData { get; }

    string UserProfile { get; }

    string LocalAppData { get; }

    string TempPath { get; }
}
