namespace DesktopBlackHole.Core.Safety;

/// <summary>
/// 不访问磁盘的 Windows 路径规范化。Linux 上的测试与 Windows 运行时使用同一套规则。
/// </summary>
public static class WindowsPath
{
    public static bool TryNormalize(string? path, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(path))
        {
            error = "路径为空";
            return false;
        }

        if (path.Contains('\0'))
        {
            error = "路径含非法空字符";
            return false;
        }

        if (path.Length > 32000)
        {
            error = "路径过长";
            return false;
        }

        var trimmed = path.Trim().Replace('/', '\\');
        if (trimmed.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            trimmed = trimmed[4..];
            if (trimmed.StartsWith("UNC\\", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = @"\\" + trimmed[4..];
            }
        }

        if (trimmed.StartsWith(@"\\.\", StringComparison.OrdinalIgnoreCase))
        {
            error = "不支持设备路径";
            return false;
        }

        var isUnc = trimmed.StartsWith(@"\\", StringComparison.Ordinal);
        if (!isUnc)
        {
            if (!LooksLikeDriveAbsolute(trimmed))
            {
                error = "需要盘符绝对路径";
                return false;
            }
        }

        return TryCollapse(trimmed, isUnc, out normalized, out error);
    }

    public static string Normalize(string path)
    {
        if (!TryNormalize(path, out var normalized, out var error))
        {
            throw new ArgumentException(error, nameof(path));
        }

        return normalized;
    }

    public static string Join(string directory, string child)
    {
        if (!TryNormalize(directory, out var dir, out var error))
        {
            throw new ArgumentException(error, nameof(directory));
        }

        if (string.IsNullOrWhiteSpace(child) || !IsSafeSegment(child))
        {
            throw new ArgumentException("子路径只能是单段名称", nameof(child));
        }

        if (IsDriveRoot(dir))
        {
            return dir + child;
        }

        return dir + "\\" + child;
    }

    public static bool IsDriveRoot(string normalized)
    {
        return normalized.Length == 3
            && char.IsAsciiLetter(normalized[0])
            && normalized[1] == ':'
            && normalized[2] == '\\';
    }

    public static bool IsUnc(string normalized)
    {
        return normalized.StartsWith(@"\\", StringComparison.Ordinal);
    }

    public static string? DriveRoot(string normalized)
    {
        if (normalized.Length >= 3
            && char.IsAsciiLetter(normalized[0])
            && normalized[1] == ':'
            && normalized[2] == '\\')
        {
            return normalized[..3];
        }

        return null;
    }

    public static bool SameDrive(string path, string driveOrPath)
    {
        var left = DriveRoot(path);
        if (left is null || !TryNormalize(driveOrPath, out var other, out _))
        {
            return false;
        }

        var right = DriveRoot(other);
        return right is not null && string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsUnderOrEqual(string path, string directory)
    {
        if (string.Equals(path, directory, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = directory.EndsWith('\\') ? directory : directory + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public static string FileName(string normalized)
    {
        var slash = normalized.LastIndexOf('\\');
        if (slash < 0 || slash == normalized.Length - 1)
        {
            return string.Empty;
        }

        return normalized[(slash + 1)..];
    }

    private static bool LooksLikeDriveAbsolute(string path)
    {
        return path.Length >= 3
            && char.IsAsciiLetter(path[0])
            && path[1] == ':'
            && path[2] == '\\';
    }

    private static bool TryCollapse(string path, bool isUnc, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;
        var body = isUnc ? path[2..] : path;
        var parts = body.Split('\\');
        var stack = new List<string>();
        var minDepth = isUnc ? 2 : 1;

        foreach (var part in parts)
        {
            if (part.Length == 0 || part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (stack.Count <= minDepth)
                {
                    error = "路径跳出了根目录";
                    return false;
                }

                stack.RemoveAt(stack.Count - 1);
                continue;
            }

            if (!isUnc && stack.Count == 0)
            {
                if (part.Length != 2 || !char.IsAsciiLetter(part[0]) || part[1] != ':')
                {
                    error = "盘符无效";
                    return false;
                }

                stack.Add(part);
                continue;
            }

            if (!IsSafeSegment(part))
            {
                error = "路径含非法字符";
                return false;
            }

            stack.Add(part);
        }

        if (stack.Count < minDepth)
        {
            error = "路径不完整";
            return false;
        }

        if (isUnc)
        {
            normalized = "\\\\" + string.Join('\\', stack);
            return true;
        }

        normalized = stack.Count == 1 ? stack[0] + "\\" : string.Join('\\', stack);
        return true;
    }

    private static bool IsSafeSegment(string part)
    {
        if (part.Length == 0 || part is "." or "..")
        {
            return false;
        }

        foreach (var c in part)
        {
            if (c < 32 || c is '<' or '>' or '"' or '|' or '?' or '*' or ':' or '\\' or '/')
            {
                return false;
            }
        }

        return true;
    }
}
