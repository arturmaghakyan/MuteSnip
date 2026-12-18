using System.Text.RegularExpressions;

namespace MuteSnip.Privacy;

public static partial class UrlSanitizer
{
    private const string RedactedToken = "[REDACTED]";

    private static readonly string[] SensitiveParamSubstrings =
    [
        "token",
        "secret",
        "password",
        "passwd",
        "pwd",
        "apikey",
        "api_key",
        "api-key",
        "auth",
        "signature",
        "session",
        "credential",
        "bearer",
        "jwt",
        "email",
        "phone",
        "ssn",
        "cvv",
        "otp"
    ];

    private static readonly HashSet<string> SensitiveExactParamNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "key",
        "sig",
        "sid",
        "code",
        "mail",
        "tel",
        "pin",
        "card",
        "pass",
        "state"
    };

    [GeneratedRegex(@"^eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}$", RegexOptions.Compiled, 250)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[A-Za-z]{2,}$", RegexOptions.Compiled, 250)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"^(sk-|pk_live_|sk_live_|ghp_|gho_|ghu_|ghs_|github_pat_|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{20,}|glpat-|xox[baprs]-|npm_|pypi-|hf_|SG\.)", RegexOptions.Compiled, 250)]
    private static partial Regex PrefixedSecretRegex();

    public static string? Sanitize(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return rawUrl;
        }

        string trimmed = rawUrl.Trim();
        bool addedSyntheticScheme = false;
        string parseCandidate = trimmed;

        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            parseCandidate = "https://" + trimmed;
            addedSyntheticScheme = true;
        }

        if (!Uri.TryCreate(parseCandidate, UriKind.Absolute, out var uri))
        {
            return rawUrl;
        }

        string schemePrefix = addedSyntheticScheme ? string.Empty : $"{uri.Scheme}://";
        string userInfoPart = string.IsNullOrEmpty(uri.UserInfo) ? string.Empty : $"{RedactedToken}@";
        string hostPort = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";

        string sanitizedPath = SanitizePath(uri.AbsolutePath);
        if (hostPort.Length == 0 && sanitizedPath.Length > 0 && sanitizedPath[0] != '/')
        {
            // file:///D:/dir — System.Uri drops the leading slash before the drive letter.
            sanitizedPath = "/" + sanitizedPath;
        }
        if (addedSyntheticScheme && sanitizedPath == "/" && !trimmed.Contains('/'))
        {
            sanitizedPath = string.Empty;
        }

        string sanitizedQuery = string.IsNullOrEmpty(uri.Query)
            ? string.Empty
            : "?" + SanitizeKeyValueList(uri.Query[1..]);

        string sanitizedFragment = string.IsNullOrEmpty(uri.Fragment)
            ? string.Empty
            : "#" + SanitizeFragment(uri.Fragment[1..]);

        return $"{schemePrefix}{userInfoPart}{hostPort}{sanitizedPath}{sanitizedQuery}{sanitizedFragment}";
    }

    private static string SanitizePath(string absolutePath)
    {
        if (string.IsNullOrEmpty(absolutePath) || absolutePath == "/")
        {
            return absolutePath;
        }

        string[] segments = absolutePath.Split('/');
        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (string.IsNullOrEmpty(segment))
            {
                continue;
            }

            string decoded = SafeUnescape(segment);
            if (LooksLikeSecretValue(decoded))
            {
                segments[i] = RedactedToken;
            }
        }

        return string.Join('/', segments);
    }

    private static string SanitizeFragment(string fragment)
    {
        if (fragment.Contains('='))
        {
            return SanitizeKeyValueList(fragment);
        }

        string decoded = SafeUnescape(fragment);
        return LooksLikeSecretValue(decoded) ? RedactedToken : fragment;
    }

    private static string SanitizeKeyValueList(string query)
    {
        string[] pairs = query.Split('&');
        for (int i = 0; i < pairs.Length; i++)
        {
            string pair = pairs[i];
            if (string.IsNullOrEmpty(pair))
            {
                continue;
            }

            int eq = pair.IndexOf('=');
            if (eq < 0)
            {
                string decodedSolo = SafeUnescape(pair);
                if (LooksLikeSecretValue(decodedSolo))
                {
                    pairs[i] = RedactedToken;
                }
                continue;
            }

            string rawKey = pair[..eq];
            string rawValue = pair[(eq + 1)..];
            string decodedKey = SafeUnescape(rawKey);
            string decodedValue = SafeUnescape(rawValue);

            if (IsSensitiveParamName(decodedKey) || LooksLikeSecretValue(decodedValue))
            {
                pairs[i] = $"{rawKey}={RedactedToken}";
            }
        }

        return string.Join('&', pairs);
    }

    private static bool IsSensitiveParamName(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        string normalized = key.Trim();
        if (SensitiveExactParamNames.Contains(normalized))
        {
            return true;
        }

        foreach (string sub in SensitiveParamSubstrings)
        {
            if (normalized.Contains(sub, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool LooksLikeSecretValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        string v = value.Trim();
        return JwtRegex().IsMatch(v)
            || EmailRegex().IsMatch(v)
            || PrefixedSecretRegex().IsMatch(v);
    }

    private static string SafeUnescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch
        {
            return value;
        }
    }
}
