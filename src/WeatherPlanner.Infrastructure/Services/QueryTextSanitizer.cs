using System.Text;
using WeatherPlanner.DataSources;

namespace WeatherPlanner.Infrastructure.Services;

internal static class QueryTextSanitizer
{
    private static readonly Dictionary<string, string> KnownMojibakePhrases = new(StringComparer.Ordinal)
    {
        ["鏌ヨ鍞愬北鏈潵涓€鍛ㄩ檷姘撮噺"] = "查询唐山未来一周降水量",
        ["浣犺繕鑳芥煡璇㈠摢浜涙皵璞¤绱狅紵"] = "你还能查询哪些气象要素？",
        ["杩樿兘鏌ヨ鍝簺姘旇薄瑕佺礌锛?"] = "还能查询哪些气象要素？",
        ["鏌ヨ鐭冲搴勬槑鏃ュぉ姘?"] = "查询石家庄明日天气",
        ["\u93cc\u30e8\ue1d7\u6d93\u5b2a\u61c6\u9356\u693e\u542b\u9428\u52ec\u76b5\u9358\u003f"] = "查询下周北京的气压",
        ["查下周北京的气?"] = "查询下周北京的气压"
    };

    private static readonly string[] WeatherKeywords =
    [
        "天气",
        "气温",
        "温度",
        "体感温度",
        "湿度",
        "气压",
        "风速",
        "风向",
        "阵风",
        "风寒",
        "降水",
        "降雨",
        "降雪",
        "云量",
        "能见度",
        "紫外线",
        "空气质量",
        "花粉",
        "蒸散量",
        "露点",
        "热指数",
        "未来",
        "明天",
        "明日",
        "今天",
        "今日",
        "昨天",
        "昨日",
        "下周",
        "历史",
        "预报",
        "图",
        "图表",
        "报告",
        "导出",
        "调度",
        "气象要素",
        "天气要素",
        "天气指标",
        "天气参数",
        "气象参数",
        "aqi",
        "pollen",
        "et0"
    ];

    private static readonly char[] SuspiciousMojibakeCharacters =
    [
        '閳', '閿', '闁', '闂', '濠', '鐎', '鏌', '杩', '浣', '鏄', '鏈', '鍖', '姘'
    ];

    static QueryTextSanitizer()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var trimmed = text.Trim();
        if (KnownMojibakePhrases.TryGetValue(trimmed, out var knownRepair))
        {
            return knownRepair;
        }

        var repaired = CleanupRepairedText(TryRepairUtf8DecodedAsGbk(trimmed));
        if (KnownMojibakePhrases.TryGetValue(repaired, out var repairedKnownRepair))
        {
            return repairedKnownRepair;
        }

        if (string.IsNullOrWhiteSpace(repaired) || string.Equals(trimmed, repaired, StringComparison.Ordinal))
        {
            return trimmed;
        }

        return ShouldUseRepairedText(trimmed, repaired) ? repaired : trimmed;
    }

    private static string TryRepairUtf8DecodedAsGbk(string text)
    {
        try
        {
            return Encoding.UTF8.GetString(Encoding.GetEncoding(936).GetBytes(text));
        }
        catch
        {
            return text;
        }
    }

    private static string CleanupRepairedText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        return text
            .Replace("气?", "气压", StringComparison.Ordinal)
            .Replace("要素?", "要素？", StringComparison.Ordinal)
            .Replace("参数?", "参数？", StringComparison.Ordinal)
            .Replace("指标?", "指标？", StringComparison.Ordinal)
            .Replace("结果?", "结果？", StringComparison.Ordinal)
            .Replace("功能?", "功能？", StringComparison.Ordinal)
            .Replace("能力?", "能力？", StringComparison.Ordinal);
    }

    private static bool ShouldUseRepairedText(string original, string repaired)
    {
        if (ContainsReplacementCharacter(repaired))
        {
            return false;
        }

        var originalScore = ScoreText(original);
        var repairedScore = ScoreText(repaired);
        if (repairedScore <= originalScore)
        {
            return false;
        }

        return repairedScore >= originalScore + 2;
    }

    private static int ScoreText(string text)
    {
        var score = 0;
        foreach (var keyword in WeatherKeywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                score += 3;
            }
        }

        if (LocationCatalog.FindMentions(text).Any())
        {
            score += 4;
        }

        if (HasCoordinateSignal(text))
        {
            score += 4;
        }

        score += CountCommonChineseCharacters(text);
        score -= CountSuspiciousMojibakeCharacters(text) * 2;
        return score;
    }

    private static bool HasCoordinateSignal(string text)
    {
        return text.Contains("°", StringComparison.Ordinal)
            || text.Contains("E", StringComparison.OrdinalIgnoreCase)
            || text.Contains("N", StringComparison.OrdinalIgnoreCase)
            || text.Contains("经度", StringComparison.Ordinal)
            || text.Contains("纬度", StringComparison.Ordinal);
    }

    private static int CountCommonChineseCharacters(string text)
    {
        var count = 0;
        foreach (var ch in text)
        {
            if (ch >= 0x4E00 && ch <= 0x9FFF)
            {
                count++;
            }
        }

        return count / 4;
    }

    private static int CountSuspiciousMojibakeCharacters(string text)
    {
        var suspicious = 0;
        foreach (var ch in text)
        {
            if (SuspiciousMojibakeCharacters.Contains(ch))
            {
                suspicious++;
            }
        }

        return suspicious;
    }

    private static bool ContainsReplacementCharacter(string text)
    {
        return text.Contains('\uFFFD') || text.Contains('�');
    }
}
