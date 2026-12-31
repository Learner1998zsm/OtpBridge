using System.Text;
using System.Text.RegularExpressions;

namespace OtpBridge.Core;

/// <summary>
/// 从短信正文中提取验证码。解析只依赖文本，便于用 xUnit 做模板回归。
/// </summary>
public static partial class OtpParser
{
    private const int HighConfidenceThreshold = 70;
    private const int HighConfidenceMargin = 15;
    private const int AmbiguousThreshold = 50;
    private const int KeywordWindow = 16;
    private const int PrefixWindow = 12;
    private const int SuffixWindow = 8;

    private static readonly IReadOnlyDictionary<string, int> KeywordWeights =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["验证码"] = 70,
            ["校验码"] = 68,
            ["验证代码"] = 68,
            ["校验代码"] = 66,
            ["动态码"] = 68,
            ["动态密码"] = 68,
            ["安全码"] = 65,
            ["确认码"] = 65,
            ["登录码"] = 65,
            ["登陆码"] = 65,
            ["激活码"] = 60,
            ["短信码"] = 60,
            ["一次性密码"] = 65,
            ["verification code"] = 70,
            ["verify code"] = 68,
            ["security code"] = 66,
            ["login code"] = 65,
            ["sign-in code"] = 65,
            ["sign in code"] = 65,
            ["one-time code"] = 68,
            ["one time code"] = 68,
            ["authentication code"] = 68,
            ["confirmation code"] = 66,
            ["access code"] = 58,
            ["passcode"] = 62,
            ["otp"] = 56,
            ["code"] = 60
        };

    public static OtpParseResult Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return OtpParseResult.None();
        }

        var normalized = Normalize(text);
        var serviceName = ExtractServiceName(normalized);
        var excludedSpans = CollectExcludedSpans(normalized);
        var keywordHits = CollectKeywordHits(normalized);

        var bestByCode = new Dictionary<string, ScoredCandidate>(StringComparer.Ordinal);
        foreach (Match match in CandidateRegex().Matches(normalized))
        {
            if (Overlaps(match, excludedSpans) || FormattedDateRegex().IsMatch(match.Value))
            {
                continue;
            }

            var code = DigitsOnly(match.Value);
            if (code.Length is < 4 or > 8)
            {
                continue;
            }

            var score = Score(normalized, match, code, keywordHits);
            if (score <= 0)
            {
                continue;
            }

            var candidate = new ScoredCandidate(code, score, match.Index);
            if (!bestByCode.TryGetValue(code, out var existing) ||
                candidate.Score > existing.Score ||
                (candidate.Score == existing.Score && candidate.Start < existing.Start))
            {
                bestByCode[code] = candidate;
            }
        }

        if (bestByCode.Count == 0)
        {
            return OtpParseResult.None(serviceName);
        }

        var ordered = bestByCode.Values
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Start)
            .ToList();

        var top = ordered[0];
        ScoredCandidate? second = ordered.Count > 1 ? ordered[1] : null;

        if (top.Score >= HighConfidenceThreshold &&
            (second is null || top.Score - second.Value.Score >= HighConfidenceMargin))
        {
            return new OtpParseResult(
                OtpParseKind.HighConfidence,
                top.Code,
                [new OtpCandidate(top.Code, top.Score)],
                serviceName);
        }

        var plausible = ordered
            .Where(candidate => candidate.Score >= AmbiguousThreshold)
            .Take(2)
            .ToArray();

        return plausible.Length > 0
            ? new OtpParseResult(OtpParseKind.Ambiguous, null, ToPublicCandidates(plausible), serviceName)
            : OtpParseResult.None(serviceName);
    }

    /// <summary>
    /// 解析剪贴板文本：整段是裸验证码时直接高置信，否则复用短信解析规则。
    /// 剪贴板没有“验证码”等上下文关键词，因此 4–8 位纯数字需要单独放行，并排除年份与日期。
    /// </summary>
    public static OtpParseResult ParseClipboard(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return OtpParseResult.None();
        }

        var normalized = Normalize(text).Trim();
        if (TryParseBareCode(normalized, out var code))
        {
            return new OtpParseResult(
                OtpParseKind.HighConfidence,
                code,
                [new OtpCandidate(code, 100)],
                ServiceName: null);
        }

        return Parse(text);
    }

    private static bool TryParseBareCode(string normalized, out string code)
    {
        code = string.Empty;
        if (normalized.Length == 0)
        {
            return false;
        }

        string digits;
        if (BareCodeRegex().IsMatch(normalized))
        {
            digits = normalized;
        }
        else if (GroupedBareCodeRegex().IsMatch(normalized))
        {
            digits = DigitsOnly(normalized);
        }
        else
        {
            return false;
        }

        if (digits.Length is < 4 or > 8)
        {
            return false;
        }

        // 4 位年份（19xx / 20xx）和 8 位日期不作为裸验证码，避免把剪贴板里的年份、日期误报成验证码。
        if (digits.Length == 4 &&
            (digits.StartsWith("19", StringComparison.Ordinal) || digits.StartsWith("20", StringComparison.Ordinal)))
        {
            return false;
        }

        if (digits.Length == 8 && IsPlainDate(digits))
        {
            return false;
        }

        code = digits;
        return true;
    }

    private static int Score(string text, Match match, string code, IReadOnlyList<KeywordHit> keywordHits)
    {
        var candidateStart = match.Index;
        var candidateEnd = match.Index + match.Length;

        var keywordScore = 0;
        foreach (var hit in keywordHits)
        {
            int gap;
            if (hit.End <= candidateStart)
            {
                gap = candidateStart - hit.End;
            }
            else if (hit.Start >= candidateEnd)
            {
                gap = hit.Start - candidateEnd;
            }
            else
            {
                continue;
            }

            if (gap <= KeywordWindow)
            {
                keywordScore = Math.Max(keywordScore, hit.Weight - gap);
            }
        }

        var score = keywordScore + LengthPrior(code.Length);

        var prefixStart = Math.Max(0, candidateStart - PrefixWindow);
        var prefix = text[prefixStart..candidateStart];

        var suffixEnd = Math.Min(text.Length, candidateEnd + SuffixWindow);
        var suffix = text[candidateEnd..suffixEnd];

        if (PrefixBlacklistRegex().IsMatch(prefix))
        {
            score -= 80;
        }

        if (SuffixBlacklistRegex().IsMatch(suffix))
        {
            score -= 45;
        }

        if (CurrencyPrefixRegex().IsMatch(prefix))
        {
            score -= 60;
        }

        if (code.All(character => character == code[0]))
        {
            score -= 25;
        }

        if (IsPlainDate(code))
        {
            score -= 25;
        }

        return score;
    }

    private static int LengthPrior(int length) => length switch
    {
        6 => 20,
        4 => 12,
        8 => 14,
        5 or 7 => 8,
        _ => 0
    };

    private static bool IsPlainDate(string code)
    {
        if (code.Length != 8)
        {
            return false;
        }

        if (!code.StartsWith("19", StringComparison.Ordinal) &&
            !code.StartsWith("20", StringComparison.Ordinal))
        {
            return false;
        }

        var month = ((code[4] - '0') * 10) + (code[5] - '0');
        var day = ((code[6] - '0') * 10) + (code[7] - '0');
        return month is >= 1 and <= 12 && day is >= 1 and <= 31;
    }

    private static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var character in text)
        {
            if (character is >= '\uFF10' and <= '\uFF19')
            {
                builder.Append((char)('0' + (character - '\uFF10')));
            }
            else if (character is '\u200B' or '\u200C' or '\u200D' or '\uFEFF' or '\u2060')
            {
                continue;
            }
            else if (character == '\u00A0')
            {
                builder.Append(' ');
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private static string? ExtractServiceName(string text)
    {
        foreach (Match match in ServiceNameRegex().Matches(text))
        {
            var name = match.Groups[1].Value.Trim();
            if (name.Length == 0 || name.All(char.IsAsciiDigit))
            {
                continue;
            }

            return name;
        }

        return null;
    }

    private static List<TextSpan> CollectExcludedSpans(string text)
    {
        var spans = new List<TextSpan>();
        foreach (Match match in PhoneRegex().Matches(text))
        {
            spans.Add(new TextSpan(match.Index, match.Index + match.Length));
        }

        foreach (Match match in UrlOrEmailRegex().Matches(text))
        {
            spans.Add(new TextSpan(match.Index, match.Index + match.Length));
        }

        return spans;
    }

    private static List<KeywordHit> CollectKeywordHits(string text)
    {
        var hits = new List<KeywordHit>();
        foreach (Match match in KeywordRegex().Matches(text))
        {
            var key = WhitespaceRegex().Replace(match.Value, " ").Trim().ToLowerInvariant();
            if (KeywordWeights.TryGetValue(key, out var weight))
            {
                hits.Add(new KeywordHit(match.Index, match.Index + match.Length, weight));
            }
        }

        return hits;
    }

    private static bool Overlaps(Match match, IReadOnlyList<TextSpan> spans)
    {
        var start = match.Index;
        var end = match.Index + match.Length;
        foreach (var span in spans)
        {
            if (start < span.End && end > span.Start)
            {
                return true;
            }
        }

        return false;
    }

    private static string DigitsOnly(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (char.IsAsciiDigit(character))
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private static OtpCandidate[] ToPublicCandidates(IEnumerable<ScoredCandidate> candidates) =>
        candidates.Select(candidate => new OtpCandidate(candidate.Code, candidate.Score)).ToArray();

    private readonly record struct ScoredCandidate(string Code, int Score, int Start);

    private readonly record struct KeywordHit(int Start, int End, int Weight);

    private readonly record struct TextSpan(int Start, int End);

    [GeneratedRegex(
        @"(?<![0-9A-Za-z])(?<![0-9][ \t\u00A0\-–—])(?:[0-9]{2,4}(?:[ \t\u00A0\-–—][0-9]{2,4}){1,3}|[0-9]{4,8})(?![0-9A-Za-z])(?![ \t\u00A0\-–—][0-9]{2,})",
        RegexOptions.CultureInvariant)]
    private static partial Regex CandidateRegex();

    [GeneratedRegex(@"^[0-9]{4,8}$", RegexOptions.CultureInvariant)]
    private static partial Regex BareCodeRegex();

    [GeneratedRegex(@"^[0-9]{2,4}(?:[ \t\u00A0\-–—][0-9]{2,4}){1,3}$", RegexOptions.CultureInvariant)]
    private static partial Regex GroupedBareCodeRegex();

    [GeneratedRegex(
        @"(?<![A-Za-z])(?:verification\s+code|verify\s+code|security\s+code|login\s+code|sign-in\s+code|sign\s+in\s+code|one-time\s+code|one\s+time\s+code|authentication\s+code|confirmation\s+code|access\s+code|passcode|otp|code)(?![A-Za-z])|验证码|校验码|验证代码|校验代码|动态密码|动态码|安全码|确认码|登录码|登陆码|激活码|短信码|一次性密码",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeywordRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(
        @"(?:尾号|后四位|后4位|末四位|末4位|订单号?|运单号?|快递单号?|单号|流水号?|交易号?|商户号?|发票号?|工单号?|房号|座位号?|航班号?|车次|学号|工号|群号|车牌号?|金额|余额|积分|数量|电话|热线|客服|致电|拨打|手机号?|Tel|Phone)\s*[:：]?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PrefixBlacklistRegex();

    [GeneratedRegex(
        @"^\s*(?:万元|元|块|分钟|小时|天|秒|年|月|日|号|楼|室|路|折|%|次|个|件|人|公里|kg|g|MB|GB)(?![A-Za-z])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SuffixBlacklistRegex();

    [GeneratedRegex(@"[¥￥$€£]\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyPrefixRegex();

    [GeneratedRegex(@"^[0-9]{4}[-/.年][0-9]{1,2}[-/.月][0-9]{1,2}日?$", RegexOptions.CultureInvariant)]
    private static partial Regex FormattedDateRegex();

    [GeneratedRegex(
        @"(?<![0-9])(?:(?:\+?86[-\s]?)?1[3-9][0-9]{9}|0[0-9]{2,3}[-\s]?[0-9]{7,8}|(?:400|800)[-\s]?[0-9]{3}[-\s]?[0-9]{4})(?![0-9])",
        RegexOptions.CultureInvariant)]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(
        @"(?:https?://|www\.)[^\s，。；;]+|[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlOrEmailRegex();

    [GeneratedRegex(@"[【\[]([^】\]\r\n]{1,16})[】\]]", RegexOptions.CultureInvariant)]
    private static partial Regex ServiceNameRegex();
}
