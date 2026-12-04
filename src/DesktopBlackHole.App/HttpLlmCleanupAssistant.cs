using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DesktopBlackHole.Core.Cleanup;

namespace DesktopBlackHole.App;

public sealed record AiAssistantConfig(string ApiUrl, string ApiKey, string Model)
{
    public const string DefaultDeepSeekUrl = "https://api.deepseek.com/v1/chat/completions";
    public const string DefaultDeepSeekModel = "deepseek-chat";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(ApiUrl);

    public static string ConfigFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DesktopBlackHole",
        "ai-config.json");

    public static AiAssistantConfig Load()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                var json = File.ReadAllText(ConfigFilePath);
                var saved = JsonSerializer.Deserialize<AiAssistantConfig>(json);
                if (saved is not null)
                {
                    return new AiAssistantConfig(
                        string.IsNullOrWhiteSpace(saved.ApiUrl) ? DefaultDeepSeekUrl : saved.ApiUrl.Trim(),
                        (saved.ApiKey ?? string.Empty).Trim(),
                        string.IsNullOrWhiteSpace(saved.Model) ? DefaultDeepSeekModel : saved.Model.Trim());
                }
            }
        }
        catch (Exception)
        {
        }

        // 支持直接读取环境变量（DeepSeek / OpenAI / 自定义），方便免填开箱即用。
        var customKey = Environment.GetEnvironmentVariable("DESKTOP_BLACKHOLE_API_KEY");
        if (!string.IsNullOrWhiteSpace(customKey))
        {
            return new AiAssistantConfig(
                Environment.GetEnvironmentVariable("DESKTOP_BLACKHOLE_API_URL") ?? DefaultDeepSeekUrl,
                customKey.Trim(),
                Environment.GetEnvironmentVariable("DESKTOP_BLACKHOLE_MODEL") ?? DefaultDeepSeekModel);
        }

        var deepseekKey = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
        if (!string.IsNullOrWhiteSpace(deepseekKey))
        {
            return new AiAssistantConfig(DefaultDeepSeekUrl, deepseekKey.Trim(), DefaultDeepSeekModel);
        }

        var openAiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (!string.IsNullOrWhiteSpace(openAiKey))
        {
            var baseUrl = (Environment.GetEnvironmentVariable("OPENAI_BASE_URL") ?? "https://api.openai.com/v1").TrimEnd('/');
            var url = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
                ? baseUrl
                : baseUrl + "/chat/completions";
            return new AiAssistantConfig(
                url,
                openAiKey.Trim(),
                Environment.GetEnvironmentVariable("OPENAI_MODEL") ?? "gpt-4o-mini");
        }

        return new AiAssistantConfig(DefaultDeepSeekUrl, string.Empty, DefaultDeepSeekModel);
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(ConfigFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(ConfigFilePath, json);
    }
}

/// <summary>
/// 支持 DeepSeek / OpenAI 兼容接口的量子清理大模型助手。
/// 未配置 API Key 或网络失败时无缝退回 <see cref="LocalCleanupAssistant"/>；永远不能越权执行删除。
/// </summary>
public sealed class HttpLlmCleanupAssistant : ICleanupAssistant
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(25) };
    private readonly LocalCleanupAssistant _fallback = new();
    private AiAssistantConfig _config;

    public HttpLlmCleanupAssistant(AiAssistantConfig? initialConfig = null)
    {
        _config = initialConfig ?? AiAssistantConfig.Load();
    }

    public AiAssistantConfig Config => _config;

    public string ModeLabel => _config.IsConfigured
        ? $"AI 已连接 ({_config.Model})"
        : _fallback.ModeLabel;

    public void UpdateConfig(AiAssistantConfig config)
    {
        _config = config;
        config.Save();
    }

    public async Task<CleanupAssistantReply> ReplyAsync(
        string userMessage,
        CleanupAssistantContext context,
        CancellationToken cancellationToken = default)
    {
        if (!_config.IsConfigured)
        {
            return await _fallback.ReplyAsync(userMessage, context, cancellationToken);
        }

        // 只有在用户明确表达磁盘操作意图（如「扫 D 盘」「只看大文件」「清空勾选」）时才触发面板动作，避免普通聊天误触发扫描。
        var uiAction = ExtractExplicitUiAction(userMessage, context);
        try
        {
            var llmText = await CallChatCompletionsAsync(userMessage, context, cancellationToken);
            if (!string.IsNullOrWhiteSpace(llmText))
            {
                return uiAction with { Message = llmText.Trim() };
            }
        }
        catch (Exception)
        {
            // 网络超时或接口报错时静默回退到本地智能回复，不打断用户流程。
        }

        return await _fallback.ReplyAsync(userMessage, context, cancellationToken);
    }

    private CleanupAssistantReply ExtractExplicitUiAction(string userMessage, CleanupAssistantContext context)
    {
        var lower = (userMessage ?? string.Empty).Trim().ToLowerInvariant();
        var explicitAction = lower.Contains("扫描", StringComparison.Ordinal)
            || lower.Contains("扫一下", StringComparison.Ordinal)
            || lower.Contains("扫一扫", StringComparison.Ordinal)
            || lower.Contains("扫 c", StringComparison.Ordinal)
            || lower.Contains("扫 d", StringComparison.Ordinal)
            || lower.Contains("扫 e", StringComparison.Ordinal)
            || lower.Contains("扫c", StringComparison.Ordinal)
            || lower.Contains("扫d", StringComparison.Ordinal)
            || lower.Contains("扫e", StringComparison.Ordinal)
            || lower.Contains("只看", StringComparison.Ordinal)
            || lower.Contains("筛选", StringComparison.Ordinal)
            || lower.Contains("显示全部", StringComparison.Ordinal)
            || lower.Contains("清空勾选", StringComparison.Ordinal)
            || lower.Contains("全不选", StringComparison.Ordinal);

        if (!explicitAction)
        {
            return new CleanupAssistantReply(string.Empty);
        }

        return _fallback.ReplyAsync(userMessage ?? string.Empty, context).GetAwaiter().GetResult() with { Message = string.Empty };
    }

    private async Task<string?> CallChatCompletionsAsync(
        string userMessage,
        CleanupAssistantContext context,
        CancellationToken cancellationToken)
    {
        var summary = BuildContextPrompt(context);
        var messages = new List<object>
        {
            new
            {
                role = "system",
                content = $"你是 Windows 桌面黑洞应用里的智能助手「量子」，当前底层模型为 {_config.Model}（如果用户询问你是什么模型，请如实说明）。\n" +
                          "1. 你可以像正常 AI 助手一样自由、自然地回答用户的任何日常、学习、编程、百科或聊天问题，不要把无关话题硬拉回磁盘清理。\n" +
                          "2. 当用户询问电脑清理、缓存、大文件或当前清单时，请结合下面提供的实时磁盘上下文给出清晰实用的中文建议。\n" +
                          "3. 安全红线：你只能分析和建议，不能宣称自己已经删除了文件；真正清理只能由用户勾选并点击「确认送入回收站」，所有文件只进回收站、绝不永久删除。\n\n" +
                          "【当前桌面黑洞实时状态】\n" + summary
            }
        };

        if (context.History is { Count: > 0 })
        {
            foreach (var line in context.History)
            {
                if (string.IsNullOrWhiteSpace(line.Text))
                {
                    continue;
                }

                messages.Add(new
                {
                    role = line.Speaker == CleanupSpeaker.User ? "user" : "assistant",
                    content = line.Text,
                });
            }
        }

        messages.Add(new
        {
            role = "user",
            content = userMessage,
        });

        var payload = new
        {
            model = _config.Model,
            temperature = 0.6,
            max_tokens = 1024,
            messages,
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, _config.ApiUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _config.ApiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

        using var response = await Http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("choices", out var choices)
            && choices.GetArrayLength() > 0
            && choices[0].TryGetProperty("message", out var msg)
            && msg.TryGetProperty("content", out var content))
        {
            return content.GetString();
        }

        return null;
    }

    private static string BuildContextPrompt(CleanupAssistantContext context)
    {
        var sb = new StringBuilder();
        sb.Append("可用磁盘：");
        sb.Append(string.Join(", ", context.Drives.Select(d => d.DisplayName)));
        sb.Append($"\n当前选盘：{context.SelectedDrive ?? "未选"}");
        if (context.LastReview is null)
        {
            sb.Append("\n当前尚未扫描。");
            return sb.ToString();
        }

        var totalBytes = context.Rows.Sum(r => r.Candidate.SizeBytes ?? 0);
        sb.Append($"\n当前扫描清单：共 {context.Rows.Count} 项，总计 {CleanupRow.FormatBytes(totalBytes)}。");
        var groups = context.Rows
            .GroupBy(r => r.Category)
            .Select(g => $"{g.Key}({g.Count()}项/{CleanupRow.FormatBytes(g.Sum(x => x.Candidate.SizeBytes ?? 0))})");
        sb.Append("\n分类汇总：" + string.Join("；", groups));
        sb.Append("\n体积前 6 项：");
        foreach (var row in context.Rows.Take(6))
        {
            sb.Append($"\n- {row.FileName} | {row.SizeLabel} | {row.Category} | {row.RiskLabel}");
        }

        return sb.ToString();
    }
}
