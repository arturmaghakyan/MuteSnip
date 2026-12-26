using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;

namespace MuteSnip.Privacy;

public static partial class PiiDetector
{
    private static readonly Dictionary<string, string> SensitiveFieldLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        // Personal names (RU / EN / CIS)
        ["фамилия"] = "Name",
        ["имя"] = "Name",
        ["отчество"] = "Name",
        ["фио"] = "Name",
        ["ф.и.о"] = "Name",
        ["полное имя"] = "Name",
        ["клиент"] = "Name",
        ["получатель"] = "Name",
        ["отправитель"] = "Name",
        ["держатель карты"] = "Card",
        ["владелец карты"] = "Card",
        ["first name"] = "Name",
        ["last name"] = "Name",
        ["middle name"] = "Name",
        ["full name"] = "Name",
        ["surname"] = "Name",
        ["cardholder"] = "Card",
        ["card holder"] = "Card",
        ["customer name"] = "Name",
        ["account holder"] = "Name",

        // Birth & document issue dates
        ["дата рождения"] = "Birth Date",
        ["место рождения"] = "Birth Place",
        ["дата выдачи"] = "Document",
        ["дата выдачи документа"] = "Document",
        ["date of birth"] = "Birth Date",
        ["birth date"] = "Birth Date",
        ["birthplace"] = "Birth Place",
        ["place of birth"] = "Birth Place",
        ["dob"] = "Birth Date",

        // Government & identity documents (RU / CIS / US / EU / UK)
        ["инн"] = "INN",
        ["иин"] = "Document",
        ["бин"] = "Document",
        ["пнфл"] = "Document",
        ["пинфл"] = "Document",
        ["унп"] = "Document",
        ["рнокпп"] = "Document",
        ["личный номер"] = "Document",
        ["идентификационный номер"] = "Document",
        ["снилс"] = "SNILS",
        ["паспорт"] = "Document",
        ["серия документа"] = "Document",
        ["номер документа"] = "Document",
        ["серия паспорта"] = "Document",
        ["номер паспорта"] = "Document",
        ["серия и номер"] = "Document",
        ["орган выдачи"] = "Document",
        ["орган выдачи документа"] = "Document",
        ["кем выдан"] = "Document",
        ["код подразделения"] = "Document",
        ["водительское удостоверение"] = "Document",
        ["полис омс"] = "Document",
        ["полис дмс"] = "Document",
        ["номер полиса"] = "Document",
        ["ssn"] = "SSN",
        ["social security"] = "SSN",
        ["social security number"] = "SSN",
        ["nino"] = "Document",
        ["national insurance"] = "Document",
        ["passport"] = "Document",
        ["passport number"] = "Document",
        ["document number"] = "Document",
        ["national id"] = "Document",
        ["tax id"] = "Document",
        ["driver license"] = "Document",

        // Contact info & addresses
        ["телефон"] = "Phone",
        ["мобильный телефон"] = "Phone",
        ["номер телефона"] = "Phone",
        ["электронный адрес"] = "Email",
        ["электронная почта"] = "Email",
        ["e-mail"] = "Email",
        ["email"] = "Email",
        ["адрес"] = "Address",
        ["адрес регистрации"] = "Address",
        ["адрес проживания"] = "Address",
        ["фактический адрес"] = "Address",
        ["домашний адрес"] = "Address",
        ["почтовый адрес"] = "Address",
        ["phone"] = "Phone",
        ["mobile"] = "Phone",
        ["mobile phone"] = "Phone",
        ["phone number"] = "Phone",
        ["address"] = "Address",
        ["home address"] = "Address",
        ["street address"] = "Address",
        ["billing address"] = "Address",
        ["shipping address"] = "Address",

        // Payment cards & banking
        ["номер карты"] = "Card",
        ["карта"] = "Card",
        ["срок действия"] = "Card",
        ["действительна до"] = "Card",
        ["cvv"] = "Card",
        ["cvc"] = "Card",
        ["cvc2"] = "Card",
        ["cvv2"] = "Card",
        ["csc"] = "Card",
        ["csc2"] = "Card",
        ["pin"] = "Secret",
        ["пин"] = "Secret",
        ["расчетный счет"] = "Bank Account",
        ["расчётный счёт"] = "Bank Account",
        ["номер счета"] = "Bank Account",
        ["номер счёта"] = "Bank Account",
        ["card number"] = "Card",
        ["expire date"] = "Card",
        ["expiry date"] = "Card",
        ["expiration date"] = "Card",
        ["exp date"] = "Card",
        ["valid thru"] = "Card",
        ["security code"] = "Card",
        ["iban"] = "IBAN",
        ["account number"] = "Bank Account",
        ["routing number"] = "Bank Account",

        // Credentials
        ["пароль"] = "Secret",
        ["логин"] = "Secret",
        ["секретный ключ"] = "Secret",
        ["токен"] = "Secret",
        ["password"] = "Secret",
        ["passphrase"] = "Secret",
        ["secret"] = "Secret",
        ["api key"] = "API Key",
        ["access token"] = "Token",
        ["private key"] = "Secret",
        ["ключ api"] = "API Key",
        ["api ключ"] = "API Key",
        ["api-ключ"] = "API Key",
        ["ключ доступа"] = "Secret",
        ["токен доступа"] = "Token",
        ["приватный ключ"] = "Secret",
        ["client secret"] = "Secret",
        ["secret key"] = "Secret",
        ["auth token"] = "Token",
        ["bearer token"] = "Token"
    };

    // Column headers that legitimately span multiple stacked rows in tables.
    private static readonly HashSet<string> TableColumnLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "номер карты", "держатель карты", "владелец карты", "срок действия", "действительна до",
        "card number", "cardholder", "card holder", "expire date", "expiry date", "expiration date",
        "exp date", "valid thru", "cvv", "cvc", "cvv2", "cvc2", "csc", "csc2", "security code",
        "email", "e-mail", "phone", "phone number", "ssn", "iban", "account number", "password",
        "first name", "last name", "middle name", "full name", "surname",
        "фамилия", "имя", "отчество", "фио", "телефон", "мобильный телефон"
    };

    public static IReadOnlyList<PiiMatch> Detect(
        IReadOnlyList<OcrLineBox> lines,
        Size? imageBounds = null,
        int padding = 4,
        CompiledCustomPiiRules? customRules = null)
    {
        var matches = new List<PiiMatch>();
        var segments = ExtractSegments(lines);

        foreach (var segment in segments)
        {
            if (segment.Words.Count == 0)
            {
                continue;
            }

            var (segmentText, wordSpans) = BuildLineMap(segment.Words);
            if (string.IsNullOrWhiteSpace(segmentText))
            {
                continue;
            }

            var lineHits = FindLineHits(segmentText, customRules);
            foreach (var hit in lineHits)
            {
                var bounds = MapSpanToBounds(hit.Start, hit.Length, segment.Words, wordSpans);
                if (bounds is null)
                {
                    continue;
                }

                // English OCR frequently misreads Cyrillic 'Ф' as '@' (e.g. "Финансовый" -> "@HHaHCOBblM").
                // Suppress false-positive Handle hits when another OCR pass read a Cyrillic word at the same box.
                if (hit.Category.Equals("Handle", StringComparison.Ordinal)
                    && OverlapsCyrillicWordWithoutAt(lines, bounds.Value))
                {
                    continue;
                }

                AddMatchIfDistinct(matches, hit.Category, segmentText.Substring(hit.Start, hit.Length), bounds.Value, padding, imageBounds, customRules);
            }
        }

        // 2D spatial detection for labeled form fields and sensitive table columns
        DetectSpatialFormAndTableFields(segments, matches, padding, imageBounds, customRules);

        // OCR sometimes returns only the start of a code-block label (for example
        // "GITHUB", "TELEGRAM", or a garbled MAC value). Fail closed and cover the
        // unread tail of those lines instead of leaving the secret visible.
        DetectUnparsedSecretLabels(lines, matches, padding, imageBounds, customRules);

        return matches;
    }

    private static bool OverlapsCyrillicWordWithoutAt(IReadOnlyList<OcrLineBox> lines, Rectangle target)
    {
        int targetArea = Math.Max(1, target.Width * target.Height);

        foreach (var line in lines)
        {
            foreach (var word in line.Words)
            {
                if (word.Text.Length < 3 || word.Text.Contains('@'))
                {
                    continue;
                }

                int cyrillicCount = 0;
                int letterCount = 0;
                foreach (char c in word.Text)
                {
                    if (!char.IsLetter(c))
                    {
                        continue;
                    }

                    letterCount++;
                    if (c is >= '\u0400' and <= '\u04FF')
                    {
                        cyrillicCount++;
                    }
                }

                if (cyrillicCount < 3 || cyrillicCount * 2 < letterCount)
                {
                    continue;
                }

                var inter = Rectangle.Intersect(target, word.Bounds);
                if (inter.Width <= 0 || inter.Height <= 0)
                {
                    continue;
                }

                int wordArea = Math.Max(1, word.Bounds.Width * word.Bounds.Height);
                double overlapRatio = (double)(inter.Width * inter.Height) / Math.Min(targetArea, wordArea);
                if (overlapRatio >= 0.45)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void DetectUnparsedSecretLabels(
        IReadOnlyList<OcrLineBox> lines,
        List<PiiMatch> matches,
        int padding,
        Size? imageBounds,
        CompiledCustomPiiRules? customRules = null)
    {
        foreach (var line in lines)
        {
            if (line.Words.Count == 0)
            {
                continue;
            }

            var words = line.Words.OrderBy(w => w.Bounds.Left).ThenBy(w => w.Bounds.Top).ToArray();
            var label = words[0];
            string labelText = label.Text.ToLowerInvariant();
            string compactLabel = new(labelText.Where(char.IsLetterOrDigit).ToArray());

            if (compactLabel.Replace('1', 'l') == "xclientmac")
            {
                DetectUnparsedMacValue(words, label, matches, padding, imageBounds, customRules);
                continue;
            }

            // Restrict label-only fail-closed fallback to compact code/log font heights
            // so large ALL-CAPS UI headings/buttons ("GITHUB", "TELEGRAM") are not over-redacted.
            if (label.Bounds.Height > 24)
            {
                continue;
            }

            string rawText = string.Join(" ", words.Select(w => w.Text));
            bool looksLikeCodeConstant = !rawText.Any(char.IsAsciiLetterLower);
            if (!looksLikeCodeConstant)
            {
                continue;
            }

            string constant = new(rawText.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
            string? category = null;
            int maximumCharacters = 0;
            if (constant.StartsWith("GITHUB", StringComparison.Ordinal) && constant.Length <= 18)
            {
                category = "API Key";
                maximumCharacters = 112;
            }
            else if (constant.StartsWith("TELEGRAM", StringComparison.Ordinal) && constant.Length <= 18)
            {
                category = "Token";
                maximumCharacters = 96;
            }

            if (category is null)
            {
                continue;
            }

            var lineBounds = words[0].Bounds;
            foreach (var word in words.Skip(1))
            {
                lineBounds = Rectangle.Union(lineBounds, word.Bounds);
            }

            // If a normal detector already covered any part of this OCR line, do not add
            // a broad label-only redaction on top of a precise token match.
            if (matches.Any(m => Rectangle.Intersect(m.Bounds, lineBounds).Width > 0
                                 && Rectangle.Intersect(m.Bounds, lineBounds).Height > 0))
            {
                continue;
            }

            int visibleCharacters = Math.Max(1, rawText.Count(c => !char.IsWhiteSpace(c)));
            double characterWidth = Math.Max(6.0, (double)lineBounds.Width / visibleCharacters);
            int estimatedWidth = Math.Max(lineBounds.Width, (int)Math.Ceiling(maximumCharacters * characterWidth));
            var fallbackBounds = new Rectangle(lineBounds.X, lineBounds.Y, estimatedWidth, lineBounds.Height);
            AddMatchIfDistinct(matches, category, $"{rawText} [OCR value unread]", fallbackBounds, padding, imageBounds, customRules);
        }
    }

    private static void DetectUnparsedMacValue(
        OcrWordBox[] words,
        OcrWordBox label,
        List<PiiMatch> matches,
        int padding,
        Size? imageBounds,
        CompiledCustomPiiRules? customRules = null)
    {
        if (matches.Any(m => m.Category.Equals("MAC", StringComparison.OrdinalIgnoreCase)
                             && m.Bounds.Top < label.Bounds.Bottom
                             && m.Bounds.Bottom > label.Bounds.Top))
        {
            return;
        }

        var trailing = new List<OcrWordBox>();
        foreach (var word in words.Skip(1))
        {
            string token = new(word.Text.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
            token = token.Replace('1', 'l');
            if (word.Text.Contains('|')
                || token is "i" or "l" or "app"
                || token.StartsWith("handle", StringComparison.Ordinal))
            {
                break;
            }

            trailing.Add(word);
        }

        double characterWidth = Math.Max(6.0, (double)label.Bounds.Width / Math.Max(1, label.Text.Length));
        int left = trailing.Count > 0
            ? trailing.Min(w => w.Bounds.Left)
            : label.Bounds.Right + (int)Math.Round(characterWidth * 0.5);
        int right = trailing.Count > 0 ? trailing.Max(w => w.Bounds.Right) : left;
        right = Math.Max(right, left + (int)Math.Ceiling(17 * characterWidth));

        int top = label.Bounds.Top;
        int bottom = label.Bounds.Bottom;
        foreach (var word in trailing)
        {
            top = Math.Min(top, word.Bounds.Top);
            bottom = Math.Max(bottom, word.Bounds.Bottom);
        }

        var fallbackBounds = Rectangle.FromLTRB(left, top, right, bottom);
        AddMatchIfDistinct(matches, "MAC", "MAC [OCR value unread]", fallbackBounds, padding, imageBounds, customRules);
    }

    public static bool PassesLuhnCheck(string candidate)
    {
        int sum = 0;
        int digitCount = 0;
        bool doubleNext = false;
        bool anyNonZero = false;

        for (int i = candidate.Length - 1; i >= 0; i--)
        {
            char c = candidate[i];
            if (!char.IsAsciiDigit(c))
            {
                continue;
            }

            int digit = c - '0';
            if (digit != 0)
            {
                anyNonZero = true;
            }

            if (doubleNext)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
            digitCount++;
            doubleNext = !doubleNext;
        }

        return anyNonZero && digitCount is >= 13 and <= 19 && sum % 10 == 0;
    }

    public static bool IsValidRussianInn(string digits)
    {
        if (digits.Length is not (10 or 12))
        {
            return false;
        }

        Span<int> d = stackalloc int[12];
        bool anyNonZero = false;
        for (int i = 0; i < digits.Length; i++)
        {
            if (!char.IsAsciiDigit(digits[i]))
            {
                return false;
            }

            d[i] = digits[i] - '0';
            if (d[i] != 0)
            {
                anyNonZero = true;
            }
        }

        if (!anyNonZero)
        {
            return false;
        }

        if (digits.Length == 10)
        {
            ReadOnlySpan<int> w10 = [2, 4, 10, 3, 5, 9, 4, 6, 8];
            int sum = 0;
            for (int i = 0; i < 9; i++)
            {
                sum += d[i] * w10[i];
            }

            return (sum % 11) % 10 == d[9];
        }

        ReadOnlySpan<int> w11 = [7, 2, 4, 10, 3, 5, 9, 4, 6, 8];
        ReadOnlySpan<int> w12 = [3, 7, 2, 4, 10, 3, 5, 9, 4, 6, 8];

        int sum11 = 0;
        for (int i = 0; i < 10; i++)
        {
            sum11 += d[i] * w11[i];
        }

        if ((sum11 % 11) % 10 != d[10])
        {
            return false;
        }

        int sum12 = 0;
        for (int i = 0; i < 11; i++)
        {
            sum12 += d[i] * w12[i];
        }

        return (sum12 % 11) % 10 == d[11];
    }

    public static bool IsValidIban(string candidate)
    {
        var compact = new StringBuilder(candidate.Length);
        foreach (char c in candidate)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                compact.Append(char.ToUpperInvariant(c));
            }
            else if (c is not (' ' or '-'))
            {
                return false;
            }
        }

        if (compact.Length is < 15 or > 34)
        {
            return false;
        }

        if (!char.IsAsciiLetter(compact[0]) || !char.IsAsciiLetter(compact[1])
            || !char.IsAsciiDigit(compact[2]) || !char.IsAsciiDigit(compact[3]))
        {
            return false;
        }

        // ISO 7064 Mod 97-10: move first 4 chars to the end, expand letters A=10..Z=35, remainder must be 1.
        int remainder = 0;
        for (int offset = 0; offset < compact.Length; offset++)
        {
            char c = compact[(offset + 4) % compact.Length];
            if (char.IsAsciiDigit(c))
            {
                remainder = (remainder * 10 + (c - '0')) % 97;
            }
            else
            {
                int val = c - 'A' + 10;
                remainder = (remainder * 100 + val) % 97;
            }
        }

        return remainder == 1;
    }

    private static readonly HashSet<string> SqlSchemaTypeKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "varchar", "nvarchar", "char", "nchar", "character", "character varying",
        "text", "clob", "blob", "bytea", "int", "int2", "int4", "int8", "integer", "bigint",
        "smallint", "tinyint", "serial", "bigserial", "numeric", "decimal", "float", "float4",
        "float8", "double", "double precision", "real", "boolean", "bool", "bit", "uuid",
        "guid", "date", "time", "datetime", "datetime2", "timestamp", "timestamptz",
        "timestamp with time zone", "timestamp without time zone", "json", "jsonb", "xml",
        "null", "not null", "primary key", "foreign key", "unique", "default"
    };

    private static readonly HashSet<string> ParameterizedSqlTypeKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "varchar", "nvarchar", "char", "nchar", "character", "character varying", "numeric", "decimal", "float"
    };

    private static readonly string[] SecretTokenIdentifierPrefixes =
    [
        "sk_", "pk_", "rk_", "whsec_", "ghp_", "gho_", "xox", "pat_", "api_key_"
    ];

    internal static bool IsSchemaMetadataValue(string category, string candidateText)
    {
        if (string.IsNullOrWhiteSpace(candidateText))
        {
            return false;
        }

        // Credential-bearing labels expect free-form values that can legitimately look like
        // SQL metadata: a literal password may be "default" and an unprefixed API key may be
        // snake_case ("my_api_key_value"). Only structural SQL metadata (multi-word constraints
        // or parameterized types) is still suppressed for these labels.
        bool secretBearingCategory = category.Equals("Secret", StringComparison.OrdinalIgnoreCase)
            || category.Equals("Token", StringComparison.OrdinalIgnoreCase)
            || category.Equals("Password", StringComparison.OrdinalIgnoreCase)
            || category.Equals("API Key", StringComparison.OrdinalIgnoreCase)
            || category.Equals("Username", StringComparison.OrdinalIgnoreCase)
            || category.Equals("Handle", StringComparison.OrdinalIgnoreCase)
            || category.Equals("Custom PII", StringComparison.OrdinalIgnoreCase);

        // SQL data types and constraints are schema metadata, never PII cell values.
        if (IsSqlTypeOrSchemaKeyword(candidateText))
        {
            if (!secretBearingCategory || IsStructuralSqlSchemaValue(candidateText))
            {
                return true;
            }
        }

        // Lowercase snake_case tokens (e.g. "avatar_url", "created_at") are database column
        // identifiers unless a secret-bearing label expects an underscored credential value.
        if (IsSnakeCaseIdentifier(candidateText) && !secretBearingCategory)
        {
            return true;
        }

        // A phone cell without any digit or masking character cannot be a phone number.
        if (category.Equals("Phone", StringComparison.OrdinalIgnoreCase)
            && !candidateText.Any(char.IsAsciiDigit)
            && !candidateText.Any(c => c is '•' or '*' or '●' or '✕' or '×'))
        {
            return true;
        }

        return false;
    }

    private static bool IsStructuralSqlSchemaValue(string text)
    {
        string normalized = MultipleSpacesRegex().Replace(text.Trim().TrimEnd(',', ';'), " ").ToLowerInvariant();

        // Multi-word constraints ("not null", "primary key", "character varying") and
        // parameterized types ("varchar(50)", "numeric(18, 2)") are unambiguous schema
        // metadata even under credential labels; bare single-word keywords ("default",
        // "text", "null") may be literal credential values and are not treated as structural.
        return normalized.Contains(' ') || normalized.Contains('(');
    }

    internal static bool IsSqlTypeOrSchemaKeyword(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string normalized = MultipleSpacesRegex().Replace(text.Trim().TrimEnd(',', ';'), " ").ToLowerInvariant();
        if (normalized.Length == 0)
        {
            return false;
        }

        if (SqlSchemaTypeKeywords.Contains(normalized))
        {
            return true;
        }

        // Parameterized types such as "varchar(50)", "numeric(18, 2)" or "character varying(255)".
        int openIndex = normalized.IndexOf('(');
        if (openIndex > 0 && normalized.EndsWith(')'))
        {
            string baseType = normalized[..openIndex].Trim();
            if (ParameterizedSqlTypeKeywords.Contains(baseType))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool IsSnakeCaseIdentifier(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        if (!SnakeCaseIdentifierRegex().IsMatch(trimmed))
        {
            return false;
        }

        foreach (string prefix in SecretTokenIdentifierPrefixes)
        {
            if (trimmed.StartsWith(prefix, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct SpanHit(string Category, int Start, int Length);
    private readonly record struct WordSpan(int Start, int End);
    private sealed record TextSegment(string Text, Rectangle Bounds, IReadOnlyList<OcrWordBox> Words);

    private static void AddMatchIfDistinct(
        List<PiiMatch> matches,
        string category,
        string sample,
        Rectangle rawBounds,
        int padding,
        Size? imageBounds,
        CompiledCustomPiiRules? customRules = null)
    {
        if (customRules is not null && customRules.IsAllowlisted(sample))
        {
            return;
        }

        var padded = PadAndClamp(rawBounds, padding, imageBounds);
        if (padded.Width <= 0 || padded.Height <= 0)
        {
            return;
        }

        if (!OverlapsExisting(matches, padded))
        {
            matches.Add(new PiiMatch(category, sample, padded));
        }
    }

    private static (string LineText, List<WordSpan> Spans) BuildLineMap(IReadOnlyList<OcrWordBox> words)
    {
        var sb = new StringBuilder();
        var spans = new List<WordSpan>(words.Count);

        for (int i = 0; i < words.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            int start = sb.Length;
            sb.Append(words[i].Text);
            spans.Add(new WordSpan(start, sb.Length));
        }

        return (sb.ToString(), spans);
    }

    private static List<SpanHit> FindLineHits(string text, CompiledCustomPiiRules? customRules = null)
    {
        var hits = new List<SpanHit>();

        // 1. JWT tokens
        foreach (Match m in JwtRegex().Matches(text))
        {
            hits.Add(new SpanHit("JWT", m.Index, m.Length));
        }

        // 2. Known prefixed API keys & access tokens
        foreach (Match m in PrefixedApiKeyRegex().Matches(text))
        {
            hits.Add(new SpanHit("API Key", m.Index, m.Length));
        }

        foreach (Match m in MaskedPrefixedApiKeyRegex().Matches(text))
        {
            hits.Add(new SpanHit("API Key", m.Index, m.Length));
        }

        // 3. Telegram bot tokens
        foreach (Match m in TelegramBotTokenRegex().Matches(text))
        {
            hits.Add(new SpanHit("Token", m.Index, m.Length));
        }

        // 4. Bearer & Basic auth tokens
        foreach (Match m in BearerTokenRegex().Matches(text))
        {
            var tokenGroup = m.Groups["token"];
            if (tokenGroup.Success && tokenGroup.Length >= 8)
            {
                hits.Add(new SpanHit("Token", tokenGroup.Index, tokenGroup.Length));
            }
        }

        // 5. Connection strings with embedded credentials (postgres://user:pass@host)
        foreach (Match m in ConnectionStringSecretRegex().Matches(text))
        {
            var credsGroup = m.Groups["creds"];
            if (credsGroup.Success && credsGroup.Length >= 3)
            {
                hits.Add(new SpanHit("Secret", credsGroup.Index, credsGroup.Length));
            }
        }

        // 6. Private key PEM headers
        foreach (Match m in PrivateKeyHeaderRegex().Matches(text))
        {
            hits.Add(new SpanHit("Secret", m.Index, m.Length));
        }

        // 7. Key-value secrets (api_key=..., password: ..., secret=...)
        // Run on a 1:1 Latin-homoglyph-normalized copy so Russian OCR characters like "КЕУ" still match with exact indices.
        string latinLineText = NormalizeLatinHomoglyphsSameLength(text);
        foreach (Match m in SecretAssignmentRegex().Matches(latinLineText))
        {
            var valueGroup = m.Groups["val"];
            if (valueGroup.Success && valueGroup.Length >= 6)
            {
                hits.Add(new SpanHit("Secret", valueGroup.Index, valueGroup.Length));
            }
        }

        // 8. Email addresses
        foreach (Match m in EmailRegex().Matches(text))
        {
            hits.Add(new SpanHit("Email", m.Index, m.Length));
        }

        // 9. Credit / debit cards (Luhn-validated with OCR digit normalization)
        foreach (Match m in CreditCardCandidateRegex().Matches(text))
        {
            if (TryNormalizeOcrCardDigits(m.Value, out string normalized) && PassesLuhnCheck(normalized))
            {
                hits.Add(new SpanHit("Card", m.Index, m.Length));
            }
        }

        // 10. EU & CIS IBAN (ISO 7064 Mod 97-10 validated)
        foreach (Match m in IbanCandidateRegex().Matches(text))
        {
            if (IsValidIban(m.Value))
            {
                hits.Add(new SpanHit("IBAN", m.Index, m.Length));
            }
        }

        // 11. Russian bank account numbers (20 digits with standard RF prefixes)
        foreach (Match m in RussianBankAccountRegex().Matches(text))
        {
            hits.Add(new SpanHit("Bank Account", m.Index, m.Length));
        }

        // 12. US Social Security Number (XXX-XX-XXXX)
        foreach (Match m in UsSsnRegex().Matches(text))
        {
            hits.Add(new SpanHit("SSN", m.Index, m.Length));
        }

        // 13. UK National Insurance Number (NINO)
        foreach (Match m in UkNinoRegex().Matches(text))
        {
            hits.Add(new SpanHit("Document", m.Index, m.Length));
        }

        // 14. Russian SNILS (both hyphenated "XXX-XXX-XXX XX" and compact "XXXXXXXXX XX")
        foreach (Match m in SnilsRegex().Matches(text))
        {
            hits.Add(new SpanHit("SNILS", m.Index, m.Length));
        }

        foreach (Match m in CompactSnilsRegex().Matches(text))
        {
            hits.Add(new SpanHit("SNILS", m.Index, m.Length));
        }

        // 15. Russian INN (10 or 12 digits with FNS checksum)
        foreach (Match m in InnCandidateRegex().Matches(text))
        {
            if (IsValidRussianInn(m.Value))
            {
                hits.Add(new SpanHit("INN", m.Index, m.Length));
            }
        }

        // 16. Russian passport series + number (XXXX XXXXXX / XX XX XXXXXX)
        foreach (Match m in RussianPassportRegex().Matches(text))
        {
            hits.Add(new SpanHit("Document", m.Index, m.Length));
        }

        // 17. Cadastral numbers (XX:XX:XXXXXXX:XXX)
        foreach (Match m in CadastralRegex().Matches(text))
        {
            hits.Add(new SpanHit("Document", m.Index, m.Length));
        }

        // 18. Russian vehicle license plates (GRZ)
        foreach (Match m in RussianLicensePlateRegex().Matches(text))
        {
            hits.Add(new SpanHit("Vehicle", m.Index, m.Length));
        }

        // 19. Vehicle Identification Numbers (VIN)
        foreach (Match m in VinRegex().Matches(text))
        {
            hits.Add(new SpanHit("Vehicle", m.Index, m.Length));
        }

        // 20. IPv4 addresses
        foreach (Match m in Ipv4Regex().Matches(text))
        {
            if (IsValidIpv4(m.Value))
            {
                hits.Add(new SpanHit("IP", m.Index, m.Length));
            }
        }

        // 21. MAC addresses
        foreach (Match m in MacAddressRegex().Matches(text))
        {
            hits.Add(new SpanHit("MAC", m.Index, m.Length));
        }

        // 22. Phone numbers (formatted & compact E.164 / Russian)
        foreach (Match m in PhoneRegex().Matches(text))
        {
            if (IsLikelyPhoneNumber(m.Value))
            {
                hits.Add(new SpanHit("Phone", m.Index, m.Length));
            }
        }

        foreach (Match m in CompactPhoneRegex().Matches(text))
        {
            hits.Add(new SpanHit("Phone", m.Index, m.Length));
        }

        // 23. Social/messenger handles (@username)
        foreach (Match m in HandleRegex().Matches(text))
        {
            hits.Add(new SpanHit("Handle", m.Index, m.Length));
        }

        // 24. GPS coordinates
        foreach (Match m in GpsCoordinatesRegex().Matches(text))
        {
            hits.Add(new SpanHit("Location", m.Index, m.Length));
        }

        // 25. Russian names in free text ("Фамилия И.О.", "И.О. Фамилия", and patronymic-anchored FIO)
        foreach (Match m in RussianSurnameInitialsRegex().Matches(text))
        {
            hits.Add(new SpanHit("Name", m.Index, m.Length));
        }

        foreach (Match m in RussianInitialsSurnameRegex().Matches(text))
        {
            hits.Add(new SpanHit("Name", m.Index, m.Length));
        }

        foreach (Match m in RussianFullNamePatronymicRegex().Matches(text))
        {
            hits.Add(new SpanHit("Name", m.Index, m.Length));
        }

        // 26. Custom company regex rules from settings.json
        if (customRules is not null && customRules.RegexRules.Count > 0)
        {
            string input = text.Length > CompiledCustomPiiRules.MaxInputLength
                ? text[..CompiledCustomPiiRules.MaxInputLength]
                : text;

            foreach (var rule in customRules.RegexRules)
            {
                try
                {
                    foreach (Match m in rule.Regex.Matches(input))
                    {
                        if (!m.Success)
                        {
                            continue;
                        }

                        if (!string.IsNullOrEmpty(rule.GroupName))
                        {
                            var group = m.Groups[rule.GroupName];
                            if (group.Success && group.Length > 0)
                            {
                                hits.Add(new SpanHit(rule.Category, group.Index, group.Length));
                            }
                        }
                        else if (m.Length > 0)
                        {
                            hits.Add(new SpanHit(rule.Category, m.Index, m.Length));
                        }
                    }
                }
                catch (RegexMatchTimeoutException)
                {
                    // Skip timed-out custom rule on this line without disrupting built-in detection.
                }
            }
        }

        return hits;
    }

    private static List<TextSegment> ExtractSegments(IReadOnlyList<OcrLineBox> lines)
    {
        var segments = new List<TextSegment>();

        foreach (var line in lines)
        {
            if (line.Words.Count == 0)
            {
                continue;
            }

            var currentWords = new List<OcrWordBox> { line.Words[0] };
            var currentBounds = line.Words[0].Bounds;

            for (int i = 1; i < line.Words.Count; i++)
            {
                var prev = line.Words[i - 1];
                var next = line.Words[i];

                int gap = next.Bounds.Left - prev.Bounds.Right;
                double avgHeight = (prev.Bounds.Height + next.Bounds.Height) * 0.5;
                double columnSplitThreshold = Math.Max(avgHeight * 1.4, 24.0);

                if (gap > columnSplitThreshold || gap < -Math.Max(8, prev.Bounds.Width))
                {
                    segments.Add(CreateSegment(currentWords, currentBounds));
                    currentWords = [next];
                    currentBounds = next.Bounds;
                }
                else
                {
                    currentWords.Add(next);
                    currentBounds = Rectangle.Union(currentBounds, next.Bounds);
                }
            }

            segments.Add(CreateSegment(currentWords, currentBounds));
        }

        return segments;
    }

    private static TextSegment CreateSegment(List<OcrWordBox> words, Rectangle bounds)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < words.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.Append(words[i].Text);
        }

        return new TextSegment(sb.ToString(), bounds, words.ToArray());
    }

    private static void DetectSpatialFormAndTableFields(
        List<TextSegment> segments,
        List<PiiMatch> matches,
        int padding,
        Size? imageBounds,
        CompiledCustomPiiRules? customRules = null)
    {
        if (segments.Count == 0)
        {
            return;
        }

        // Merge narrow 2-line wrapped headers/labels (e.g. "Держатель\nкарты", "Expire\nDate", "Card\nNumber")
        var spatialSegments = MergeTwoLineLabels(segments, customRules);

        var labelIndices = new Dictionary<int, (string NormalizedLabel, string Category)>();
        for (int i = 0; i < spatialSegments.Count; i++)
        {
            var seg = spatialSegments[i];

            if (TryDetectInlineLabelValue(seg, customRules, out string inlineCategory, out string inlineSample, out Rectangle inlineBounds))
            {
                AddMatchIfDistinct(matches, inlineCategory, inlineSample, inlineBounds, padding, imageBounds, customRules);
                continue;
            }

            if (TryMatchSensitiveLabel(seg.Text, customRules, out string normalized, out string category))
            {
                labelIndices[i] = (normalized, category);
            }
        }

        foreach (var (index, info) in labelIndices)
        {
            bool isTableHeader = (TableColumnLabels.Contains(info.NormalizedLabel)
                                  || (customRules is not null && customRules.IsTableColumnLabel(info.NormalizedLabel)))
                                 && HasSiblingHeaderOnSameRow(spatialSegments, index);

            if (isTableHeader)
            {
                var columnCells = FindTableColumnCells(spatialSegments, index, labelIndices);
                if (columnCells.Count > 0)
                {
                    foreach (var cell in columnCells)
                    {
                        if (IsSchemaMetadataValue(info.Category, cell.Text))
                        {
                            continue;
                        }

                        AddMatchIfDistinct(matches, info.Category, cell.Text, cell.Bounds, padding, imageBounds, customRules);
                    }
                }

                // Never treat neighboring table headers to the right as an inline form value
                continue;
            }

            // Form layout 1: value directly below the label
            var below = FindFormValueBelow(spatialSegments, index, labelIndices);
            if (below is not null)
            {
                if (IsSchemaMetadataValue(info.Category, below.Text))
                {
                    // The token below the label is schema metadata (e.g. a DBeaver column name or
                    // SQL type), so this is database metadata rather than a form value. Do not fall
                    // through to blur a sibling metadata token to the right either.
                    var siblingRight = FindFormValueToRight(spatialSegments, index, labelIndices);
                    if (siblingRight is null
                        || IsSchemaMetadataValue(info.Category, siblingRight.Text)
                        || HasSiblingHeaderOnSameRow(spatialSegments, index))
                    {
                        continue;
                    }

                    AddMatchIfDistinct(matches, info.Category, siblingRight.Text, siblingRight.Bounds, padding, imageBounds, customRules);
                    continue;
                }

                AddMatchIfDistinct(matches, info.Category, below.Text, below.Bounds, padding, imageBounds, customRules);
                continue;
            }

            // If a label sits on a multi-column header row (even without detected cells below),
            // do not match an adjacent sibling header to the right as its value.
            if (HasSiblingHeaderOnSameRow(spatialSegments, index))
            {
                continue;
            }

            // Form layout 2: value directly to the right of the label on the same row
            var right = FindFormValueToRight(spatialSegments, index, labelIndices);
            if (right is not null && !IsSchemaMetadataValue(info.Category, right.Text))
            {
                AddMatchIfDistinct(matches, info.Category, right.Text, right.Bounds, padding, imageBounds, customRules);
            }
        }
    }

    private static List<TextSegment> MergeTwoLineLabels(List<TextSegment> segments, CompiledCustomPiiRules? customRules = null)
    {
        var merged = new List<TextSegment>(segments.Count);
        var consumed = new HashSet<int>();

        for (int i = 0; i < segments.Count; i++)
        {
            if (consumed.Contains(i))
            {
                continue;
            }

            var top = segments[i];
            int bestSecondIdx = -1;
            int bestGap = int.MaxValue;
            int maxGap = Math.Max(14, (int)Math.Round(top.Bounds.Height * 1.1));

            for (int j = 0; j < segments.Count; j++)
            {
                if (j == i || consumed.Contains(j))
                {
                    continue;
                }

                var bottom = segments[j];
                if (OverlapsBounds(top.Bounds, bottom.Bounds))
                {
                    continue;
                }

                int gap = bottom.Bounds.Top - top.Bounds.Bottom;
                if (gap < -4 || gap > maxGap)
                {
                    continue;
                }

                if (!IsColumnAligned(top.Bounds, bottom.Bounds))
                {
                    continue;
                }

                // Do not swallow a second independent sensitive label
                if (TryMatchSensitiveLabel(bottom.Text, customRules, out _, out _))
                {
                    continue;
                }

                // Do not merge a label with a fully masked field value below it (e.g. "Ключ API (?)" + "••••••••").
                if (!bottom.Text.Any(char.IsLetterOrDigit))
                {
                    continue;
                }

                // Only merge when the combined 2-line text is an exact known label (e.g. "Держатель" + "карты", "Expire" + "Date")
                string combinedNormalized = NormalizeLabel($"{top.Text} {bottom.Text}");
                bool isKnownCombined = (SensitiveFieldLabels.ContainsKey(combinedNormalized)
                                        || (customRules is not null && customRules.ContainsFieldLabel(combinedNormalized)))
                                       && (customRules is null || !customRules.IsIgnoredLabel(combinedNormalized));
                if (isKnownCombined && gap < bestGap)
                {
                    bestGap = gap;
                    bestSecondIdx = j;
                }
            }

            if (bestSecondIdx >= 0)
            {
                var second = segments[bestSecondIdx];
                var combinedWords = new OcrWordBox[top.Words.Count + second.Words.Count];
                for (int w = 0; w < top.Words.Count; w++)
                {
                    combinedWords[w] = top.Words[w];
                }

                for (int w = 0; w < second.Words.Count; w++)
                {
                    combinedWords[top.Words.Count + w] = second.Words[w];
                }

                merged.Add(new TextSegment(
                    $"{top.Text} {second.Text}",
                    Rectangle.Union(top.Bounds, second.Bounds),
                    combinedWords));
                consumed.Add(i);
                consumed.Add(bestSecondIdx);
            }
            else
            {
                merged.Add(top);
            }
        }

        return merged;
    }

    private static bool TryMatchSensitiveLabel(
        string rawText,
        CompiledCustomPiiRules? customRules,
        out string normalizedLabel,
        out string category)
    {
        normalizedLabel = NormalizeLabel(rawText);
        string latinNormalized = NormalizeLatinHomoglyphs(normalizedLabel);

        if (customRules is not null
            && (customRules.IsIgnoredLabel(normalizedLabel) || customRules.IsIgnoredLabel(latinNormalized)))
        {
            category = string.Empty;
            return false;
        }

        if (customRules is not null)
        {
            if (customRules.TryGetFieldLabelCategory(normalizedLabel, out string customCategory))
            {
                category = customCategory;
                return true;
            }

            if (!string.Equals(latinNormalized, normalizedLabel, StringComparison.Ordinal)
                && customRules.TryGetFieldLabelCategory(latinNormalized, out string latinCustomCategory))
            {
                normalizedLabel = latinNormalized;
                category = latinCustomCategory;
                return true;
            }
        }

        if (SensitiveFieldLabels.TryGetValue(normalizedLabel, out string? exactCategory))
        {
            category = exactCategory;
            return true;
        }

        // Handle mixed Cyrillic/Latin OCR homoglyphs on English labels (e.g., Russian OCR reading "РНопе Number")
        if (!string.Equals(latinNormalized, normalizedLabel, StringComparison.Ordinal)
            && SensitiveFieldLabels.TryGetValue(latinNormalized, out string? latinExactCategory))
        {
            normalizedLabel = latinNormalized;
            category = latinExactCategory;
            return true;
        }

        // Handle partially occluded or red-asterisk-corrupted labels (e.g. "Expire Da", "Номер докумеита*")
        if (latinNormalized.StartsWith("expire", StringComparison.OrdinalIgnoreCase)
            || latinNormalized.StartsWith("expiry", StringComparison.OrdinalIgnoreCase)
            || latinNormalized.StartsWith("expiration", StringComparison.OrdinalIgnoreCase))
        {
            normalizedLabel = "expire date";
            category = "Card";
            return true;
        }

        if (latinNormalized.StartsWith("national insur", StringComparison.OrdinalIgnoreCase))
        {
            normalizedLabel = "national insurance";
            category = "Document";
            return true;
        }

        if (latinNormalized.StartsWith("phone numb", StringComparison.OrdinalIgnoreCase))
        {
            normalizedLabel = "phone number";
            category = "Phone";
            return true;
        }

        if (latinNormalized is "csc2" or "csc 2")
        {
            normalizedLabel = "csc2";
            category = "Card";
            return true;
        }

        if (normalizedLabel.StartsWith("номер докум", StringComparison.OrdinalIgnoreCase)
            || normalizedLabel.StartsWith("серия докум", StringComparison.OrdinalIgnoreCase)
            || normalizedLabel.StartsWith("номер пасп", StringComparison.OrdinalIgnoreCase)
            || normalizedLabel.StartsWith("серия пасп", StringComparison.OrdinalIgnoreCase))
        {
            category = "Document";
            return true;
        }

        if (normalizedLabel.StartsWith("держатель карт", StringComparison.OrdinalIgnoreCase)
            || normalizedLabel.StartsWith("владелец карт", StringComparison.OrdinalIgnoreCase))
        {
            normalizedLabel = "держатель карты";
            category = "Card";
            return true;
        }

        if (normalizedLabel.StartsWith("номер карт", StringComparison.OrdinalIgnoreCase))
        {
            normalizedLabel = "номер карты";
            category = "Card";
            return true;
        }

        if (normalizedLabel.StartsWith("срок действ", StringComparison.OrdinalIgnoreCase))
        {
            normalizedLabel = "срок действия";
            category = "Card";
            return true;
        }

        category = string.Empty;
        return false;
    }

    private static bool TryDetectInlineLabelValue(
        TextSegment seg,
        CompiledCustomPiiRules? customRules,
        out string category,
        out string sample,
        out Rectangle valueBounds)
    {
        category = string.Empty;
        sample = string.Empty;
        valueBounds = Rectangle.Empty;

        int colonIndex = seg.Text.IndexOf(':');
        if (colonIndex <= 0 || colonIndex >= seg.Text.Length - 1)
        {
            return false;
        }

        if (!TryMatchSensitiveLabel(seg.Text[..colonIndex], customRules, out _, out string mappedCategory))
        {
            return false;
        }

        string valuePart = seg.Text[(colonIndex + 1)..].Trim();
        if (string.IsNullOrWhiteSpace(valuePart) || IsIgnorableUiText(valuePart))
        {
            return false;
        }

        var (_, spans) = BuildLineMap(seg.Words);
        int valueStart = seg.Text.IndexOf(valuePart, colonIndex + 1, StringComparison.Ordinal);
        if (valueStart < 0)
        {
            return false;
        }

        var bounds = MapSpanToBounds(valueStart, valuePart.Length, seg.Words, spans);
        if (bounds is null)
        {
            return false;
        }

        category = mappedCategory;
        sample = valuePart;
        valueBounds = bounds.Value;
        return true;
    }

    private static bool HasSiblingHeaderOnSameRow(List<TextSegment> segments, int index)
    {
        var label = segments[index].Bounds;
        double labelCenterY = label.Top + label.Height * 0.5;
        double tolerance = Math.Max(10.0, label.Height * 0.8);
        int maxHorizontalGap = Math.Max(180, label.Height * 12);

        var rowSegments = new List<Rectangle> { label };

        for (int i = 0; i < segments.Count; i++)
        {
            if (i == index)
            {
                continue;
            }

            var other = segments[i].Bounds;
            if (OverlapsBounds(label, other))
            {
                continue;
            }

            double otherCenterY = other.Top + other.Height * 0.5;
            if (Math.Abs(otherCenterY - labelCenterY) <= tolerance)
            {
                rowSegments.Add(other);
            }
        }

        rowSegments.Sort((a, b) => a.Left.CompareTo(b.Left));

        // Deduplicate overlapping multi-pass OCR boxes at the same column
        var distinctColumns = new List<Rectangle>(rowSegments.Count);
        foreach (var rect in rowSegments)
        {
            if (distinctColumns.Count > 0 && Math.Abs((rect.Left + rect.Width / 2) - (distinctColumns[^1].Left + distinctColumns[^1].Width / 2)) <= 30)
            {
                continue;
            }

            distinctColumns.Add(rect);
        }

        int targetPos = distinctColumns.FindIndex(r => OverlapsBounds(r, label) || r == label);
        if (targetPos < 0)
        {
            return false;
        }

        int contiguousCount = 1;
        for (int i = targetPos - 1; i >= 0; i--)
        {
            int gap = distinctColumns[i + 1].Left - distinctColumns[i].Right;
            if (gap > maxHorizontalGap)
            {
                break;
            }

            contiguousCount++;
        }

        for (int i = targetPos + 1; i < distinctColumns.Count; i++)
        {
            int gap = distinctColumns[i].Left - distinctColumns[i - 1].Right;
            if (gap > maxHorizontalGap)
            {
                break;
            }

            contiguousCount++;
        }

        return contiguousCount >= 3;
    }

    private static List<TextSegment> FindTableColumnCells(
        List<TextSegment> segments,
        int labelIndex,
        Dictionary<int, (string NormalizedLabel, string Category)> labelIndices)
    {
        var label = segments[labelIndex].Bounds;
        var candidates = new List<(int Index, TextSegment Segment)>();

        for (int i = 0; i < segments.Count; i++)
        {
            if (i == labelIndex)
            {
                continue;
            }

            var cand = segments[i];
            if (OverlapsBounds(label, cand.Bounds))
            {
                continue;
            }

            if (cand.Bounds.Top < label.Bottom - 2)
            {
                continue;
            }

            if (!IsColumnAligned(label, cand.Bounds))
            {
                continue;
            }

            candidates.Add((i, cand));
        }

        candidates.Sort((a, b) => a.Segment.Bounds.Top.CompareTo(b.Segment.Bounds.Top));

        var result = new List<TextSegment>();
        int previousBottom = label.Bottom;
        int maxGap = Math.Max(label.Height * 4, 60);

        foreach (var (idx, seg) in candidates)
        {
            if (labelIndices.ContainsKey(idx)
                || OverlapsAnyOtherLabel(segments, labelIndices, seg.Bounds, labelIndex))
            {
                break;
            }

            // Merge overlapping segments from a second OCR language pass on the same row (e.g. "JOHN" + "JOHN DOE")
            if (result.Count > 0 && OverlapsBounds(result[^1].Bounds, seg.Bounds))
            {
                var prev = result[^1];
                if (Math.Abs(seg.Bounds.Top - prev.Bounds.Top) <= Math.Max(10, prev.Bounds.Height / 2))
                {
                    string mergedText = seg.Text.Length > prev.Text.Length ? seg.Text : prev.Text;
                    var mergedBounds = Rectangle.Union(prev.Bounds, seg.Bounds);
                    var mergedWords = seg.Words.Count >= prev.Words.Count ? seg.Words : prev.Words;
                    result[^1] = new TextSegment(mergedText, mergedBounds, mergedWords);
                    previousBottom = Math.Max(previousBottom, mergedBounds.Bottom);
                }

                continue;
            }

            int gap = seg.Bounds.Top - previousBottom;
            if (gap > maxGap)
            {
                break;
            }

            if (IsIgnorableUiText(seg.Text))
            {
                break;
            }

            result.Add(seg);
            previousBottom = seg.Bounds.Bottom;
        }

        return result;
    }

    private static bool OverlapsAnyOtherLabel(
        List<TextSegment> segments,
        Dictionary<int, (string NormalizedLabel, string Category)> labelIndices,
        Rectangle candidateBounds,
        int excludeLabelIndex)
    {
        foreach (int otherLabelIndex in labelIndices.Keys)
        {
            if (otherLabelIndex == excludeLabelIndex)
            {
                continue;
            }

            if (OverlapsBounds(segments[otherLabelIndex].Bounds, candidateBounds))
            {
                return true;
            }
        }

        return false;
    }

    private static TextSegment? FindFormValueBelow(
        List<TextSegment> segments,
        int labelIndex,
        Dictionary<int, (string NormalizedLabel, string Category)> labelIndices)
    {
        var label = segments[labelIndex].Bounds;
        int maxVerticalGap = Math.Max((int)Math.Round(label.Height * 3.5), 48);

        TextSegment? best = null;
        double bestScore = double.MaxValue;

        for (int i = 0; i < segments.Count; i++)
        {
            if (i == labelIndex || labelIndices.ContainsKey(i))
            {
                continue;
            }

            var cand = segments[i];
            if (OverlapsBounds(label, cand.Bounds)
                || OverlapsAnyOtherLabel(segments, labelIndices, cand.Bounds, labelIndex)
                || IsIgnorableUiText(cand.Text))
            {
                continue;
            }

            int verticalGap = cand.Bounds.Top - label.Bottom;
            if (verticalGap < -2 || verticalGap > maxVerticalGap)
            {
                continue;
            }

            if (!IsColumnAligned(label, cand.Bounds))
            {
                continue;
            }

            double leftDelta = Math.Abs(cand.Bounds.Left - label.Left);
            double score = verticalGap * 2.0 + leftDelta;
            if (score < bestScore)
            {
                bestScore = score;
                best = cand;
            }
        }

        if (best is not null)
        {
            for (int i = 0; i < segments.Count; i++)
            {
                if (i == labelIndex || labelIndices.ContainsKey(i))
                {
                    continue;
                }

                var cand = segments[i];
                if (IsIgnorableUiText(cand.Text)
                    || !OverlapsBounds(best.Bounds, cand.Bounds)
                    || OverlapsAnyOtherLabel(segments, labelIndices, cand.Bounds, labelIndex))
                {
                    continue;
                }

                if (Math.Abs(cand.Bounds.Top - best.Bounds.Top) <= Math.Max(10, best.Bounds.Height / 2))
                {
                    string mergedText = cand.Text.Length > best.Text.Length ? cand.Text : best.Text;
                    var mergedBounds = Rectangle.Union(best.Bounds, cand.Bounds);
                    var mergedWords = cand.Words.Count >= best.Words.Count ? cand.Words : best.Words;
                    best = new TextSegment(mergedText, mergedBounds, mergedWords);
                }
            }
        }

        return best;
    }

    private static TextSegment? FindFormValueToRight(
        List<TextSegment> segments,
        int labelIndex,
        Dictionary<int, (string NormalizedLabel, string Category)> labelIndices)
    {
        var label = segments[labelIndex].Bounds;
        double labelCenterY = label.Top + label.Height * 0.5;
        double maxVerticalOffset = Math.Max(10.0, label.Height * 0.8);
        int maxHorizontalGap = Math.Max(label.Height * 12, 220);

        TextSegment? best = null;
        int bestGap = int.MaxValue;

        for (int i = 0; i < segments.Count; i++)
        {
            if (i == labelIndex || labelIndices.ContainsKey(i))
            {
                continue;
            }

            var cand = segments[i];
            if (OverlapsBounds(label, cand.Bounds)
                || OverlapsAnyOtherLabel(segments, labelIndices, cand.Bounds, labelIndex)
                || IsIgnorableUiText(cand.Text))
            {
                continue;
            }

            int horizontalGap = cand.Bounds.Left - label.Right;
            if (horizontalGap < 4 || horizontalGap > maxHorizontalGap)
            {
                continue;
            }

            double candCenterY = cand.Bounds.Top + cand.Bounds.Height * 0.5;
            if (Math.Abs(candCenterY - labelCenterY) > maxVerticalOffset)
            {
                continue;
            }

            if (horizontalGap < bestGap)
            {
                bestGap = horizontalGap;
                best = cand;
            }
        }

        if (best is not null)
        {
            for (int i = 0; i < segments.Count; i++)
            {
                if (i == labelIndex || labelIndices.ContainsKey(i))
                {
                    continue;
                }

                var cand = segments[i];
                if (IsIgnorableUiText(cand.Text)
                    || !OverlapsBounds(best.Bounds, cand.Bounds)
                    || OverlapsAnyOtherLabel(segments, labelIndices, cand.Bounds, labelIndex))
                {
                    continue;
                }

                if (Math.Abs(cand.Bounds.Top - best.Bounds.Top) <= Math.Max(10, best.Bounds.Height / 2))
                {
                    string mergedText = cand.Text.Length > best.Text.Length ? cand.Text : best.Text;
                    var mergedBounds = Rectangle.Union(best.Bounds, cand.Bounds);
                    var mergedWords = cand.Words.Count >= best.Words.Count ? cand.Words : best.Words;
                    best = new TextSegment(mergedText, mergedBounds, mergedWords);
                }
            }
        }

        return best;
    }

    private static bool IsColumnAligned(Rectangle label, Rectangle candidate)
    {
        int leftTolerance = Math.Max(28, label.Height * 2);
        if (Math.Abs(candidate.Left - label.Left) <= leftTolerance)
        {
            return true;
        }

        int overlapLeft = Math.Max(label.Left, candidate.Left);
        int overlapRight = Math.Min(label.Right, candidate.Right);
        if (overlapRight > overlapLeft)
        {
            int overlapWidth = overlapRight - overlapLeft;
            int minWidth = Math.Max(1, Math.Min(label.Width, candidate.Width));
            if (overlapWidth >= minWidth * 0.35)
            {
                return true;
            }
        }

        return false;
    }

    private static bool OverlapsBounds(Rectangle a, Rectangle b)
    {
        var intersection = Rectangle.Intersect(a, b);
        if (intersection.IsEmpty)
        {
            return false;
        }

        double intersectionArea = (double)intersection.Width * intersection.Height;
        double minArea = Math.Max(1.0, Math.Min((double)a.Width * a.Height, (double)b.Width * b.Height));
        return intersectionArea / minArea >= 0.4;
    }

    internal static string NormalizeLabel(string raw)
    {
        string trimmed = raw.Trim();

        // Strip leading database-grid column type icon prefixes (e.g. "A-Z ", "[A-Z] ", "ABC ", "123 ", "# ")
        // only when followed by a letter so standalone values like "ABC" or "123" stay intact.
        for (int i = 0; i < 2; i++)
        {
            string stripped = DbGridIconPrefixRegex().Replace(trimmed, string.Empty);
            if (stripped.Length == trimmed.Length)
            {
                break;
            }

            trimmed = stripped;
        }

        while (true)
        {
            string previous = trimmed;
            trimmed = trimmed.TrimEnd();

            // Strip help icons at the end of UI labels, including surrounding punctuation.
            if (trimmed.EndsWith("(?)", StringComparison.OrdinalIgnoreCase)
                || trimmed.EndsWith("(i)", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed[..^3];
            }
            else if (trimmed.EndsWith('ⓘ') || trimmed.EndsWith('ℹ') || trimmed.EndsWith('❓'))
            {
                trimmed = trimmed[..^1];
            }
            else
            {
                trimmed = trimmed.TrimEnd('*', '•', '·', '\'', '"', '°', '∗', '★', ':', '.', '?', ',', ';', '«', '»', '-', '—', '–', '+', '_', '~', '`', '^', '!', '=', '×', '✕', '✱', '⁎', '¤', ' ', '\uFE0F');
            }

            if (trimmed.Length == previous.Length)
            {
                break;
            }
        }

        trimmed = trimmed.Replace('_', ' ');
        trimmed = MultipleSpacesRegex().Replace(trimmed, " ").Trim();

        // Normalize homoglyphs per space/hyphen-delimited sub-token. A token containing a
        // Latin-only letter (e.g. the "I" in "API") is Latin; otherwise a Cyrillic token may
        // contain Latin homoglyphs that OCR mixed into it.
        var normalized = new StringBuilder(trimmed.Length);
        var token = new StringBuilder();
        for (int i = 0; i <= trimmed.Length; i++)
        {
            if (i < trimmed.Length && trimmed[i] is not (' ' or '-'))
            {
                token.Append(trimmed[i]);
                continue;
            }

            if (token.Length > 0)
            {
                normalized.Append(NormalizeLabelToken(token.ToString()));
                token.Clear();
            }

            if (i < trimmed.Length)
            {
                normalized.Append(trimmed[i]);
            }
        }

        return normalized.ToString().ToLowerInvariant();
    }

    private static string NormalizeLabelToken(string token)
    {
        bool hasCyrillic = false;
        bool hasLatinOnlyLetter = false;

        foreach (char c in token)
        {
            if (c is >= '\u0400' and <= '\u04FF')
            {
                hasCyrillic = true;
            }
            else if (IsLatinOnlyLabelLetter(c))
            {
                hasLatinOnlyLetter = true;
            }
        }

        if (hasLatinOnlyLetter)
        {
            return NormalizeLatinHomoglyphs(token);
        }

        if (!hasCyrillic)
        {
            return token.ToLowerInvariant();
        }

        var sb = new StringBuilder(token.Length);
        foreach (char c in token)
        {
            sb.Append(c switch
            {
                'A' => 'А',
                'a' => 'а',
                'B' => 'В',
                'C' => 'С',
                'c' => 'с',
                'E' => 'Е',
                'e' => 'е',
                'H' => 'Н',
                'K' => 'К',
                'k' => 'к',
                'M' => 'М',
                'O' => 'О',
                'o' => 'о',
                'P' => 'Р',
                'p' => 'р',
                'T' => 'Т',
                'X' => 'Х',
                'x' => 'х',
                'y' => 'у',
                _ => c
            });
        }

        return sb.ToString();
    }

    private static bool IsLatinOnlyLabelLetter(char c)
    {
        if (!char.IsAsciiLetter(c))
        {
            return false;
        }

        return char.ToLowerInvariant(c) is 'd' or 'f' or 'g' or 'i' or 'j' or 'l' or 'n'
            or 'q' or 'r' or 's' or 'u' or 'v' or 'w' or 'z';
    }

    private static string NormalizeLatinHomoglyphs(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (char c in input)
        {
            sb.Append(c switch
            {
                'А' or 'а' => 'a',
                'В' or 'в' => 'b',
                'Е' or 'е' => 'e',
                'К' or 'к' => 'k',
                'М' or 'м' => 'm',
                'Н' or 'н' => 'h',
                'О' or 'о' => 'o',
                'Р' or 'р' => 'p',
                'С' or 'с' => 'c',
                'Т' or 'т' => 't',
                'Х' or 'х' => 'x',
                'У' or 'у' => 'y',
                'п' => 'n',
                _ => char.ToLowerInvariant(c)
            });
        }

        return sb.ToString();
    }

    private static string NormalizeLatinHomoglyphsSameLength(string input)
    {
        var chars = input.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            chars[i] = chars[i] switch
            {
                'А' => 'A',
                'а' => 'a',
                'В' => 'B',
                'Е' => 'E',
                'е' => 'e',
                'К' => 'K',
                'к' => 'k',
                'М' => 'M',
                'Н' => 'H',
                'О' => 'O',
                'о' => 'o',
                'Р' => 'P',
                'р' => 'p',
                'С' => 'C',
                'с' => 'c',
                'Т' => 'T',
                'У' => 'Y',
                'у' => 'y',
                'Х' => 'X',
                'х' => 'x',
                _ => chars[i]
            };
        }

        return new string(chars);
    }

    private static bool IsIgnorableUiText(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return true;
        }

        // Ignore UI "+ Add" / close buttons, but never ignore international phone numbers starting with '+' + digit
        if ((trimmed.StartsWith('+') && (trimmed.Length == 1 || !char.IsAsciiDigit(trimmed[1])))
            || trimmed.StartsWith('×')
            || trimmed.StartsWith('✕'))
        {
            return true;
        }

        string lower = trimmed.ToLowerInvariant();
        if (lower.StartsWith("согласие ") || lower.Contains("согласие на")
            || lower.StartsWith("я соглас") || lower.Contains("я соглас")
            || lower.StartsWith("подтверждаю") || lower.Contains("подтверждаю")
            || lower.StartsWith("i agree") || lower.Contains("i agree")
            || lower.StartsWith("accept ") || lower.StartsWith("subscribe")
            || lower.StartsWith("remember ")
            || lower.Contains("privacy policy") || lower.Contains("terms of service"))
        {
            return true;
        }

        return lower is "добавить" or "удалить" or "сохранить" or "отмена" or "выбрать"
            or "add" or "delete" or "remove" or "save" or "cancel" or "select" or "edit"
            or "не указано" or "нет данных" or "n/a" or "none" or "-";
    }

    private static bool TryNormalizeOcrCardDigits(string candidate, out string normalized)
    {
        var sb = new StringBuilder(candidate.Length);
        int actualDigits = 0;
        int totalTokenChars = 0;

        foreach (char c in candidate)
        {
            if (c is ' ' or '-')
            {
                continue;
            }

            totalTokenChars++;
            if (char.IsAsciiDigit(c))
            {
                actualDigits++;
                sb.Append(c);
            }
            else if (c is 'I' or 'l' or '|')
            {
                sb.Append('1');
            }
            else if (c is 'O' or 'o')
            {
                sb.Append('0');
            }
            else
            {
                normalized = string.Empty;
                return false;
            }
        }

        if (totalTokenChars is < 13 or > 19 || actualDigits * 10 < totalTokenChars * 6)
        {
            normalized = string.Empty;
            return false;
        }

        normalized = sb.ToString();
        return true;
    }

    private static bool IsValidIpv4(string value)
    {
        string[] parts = value.Split('.');
        if (parts.Length != 4)
        {
            return false;
        }

        foreach (string part in parts)
        {
            if (!int.TryParse(part, out int octet) || octet < 0 || octet > 255)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsLikelyPhoneNumber(string value)
    {
        if (IsoDateRegex().IsMatch(value))
        {
            return false;
        }

        int digits = 0;
        foreach (char c in value)
        {
            if (char.IsAsciiDigit(c))
            {
                digits++;
            }
        }

        return digits is >= 10 and <= 15;
    }

    private static Rectangle? MapSpanToBounds(
        int start,
        int length,
        IReadOnlyList<OcrWordBox> words,
        List<WordSpan> spans)
    {
        int end = start + length;
        Rectangle? union = null;

        for (int i = 0; i < spans.Count; i++)
        {
            var span = spans[i];
            bool overlaps = span.Start < end && span.End > start;
            if (!overlaps)
            {
                continue;
            }

            union = union is null
                ? words[i].Bounds
                : Rectangle.Union(union.Value, words[i].Bounds);
        }

        return union;
    }

    private static Rectangle PadAndClamp(Rectangle rect, int padding, Size? imageBounds)
    {
        int x = rect.X - padding;
        int y = rect.Y - padding;
        int width = rect.Width + padding * 2;
        int height = rect.Height + padding * 2;

        if (imageBounds is not { Width: > 0, Height: > 0 } bounds)
        {
            return new Rectangle(Math.Max(0, x), Math.Max(0, y), Math.Max(1, width), Math.Max(1, height));
        }

        int clampedX = Math.Clamp(x, 0, bounds.Width - 1);
        int clampedY = Math.Clamp(y, 0, bounds.Height - 1);
        int clampedRight = Math.Clamp(x + width, clampedX + 1, bounds.Width);
        int clampedBottom = Math.Clamp(y + height, clampedY + 1, bounds.Height);

        return Rectangle.FromLTRB(clampedX, clampedY, clampedRight, clampedBottom);
    }

    private static bool OverlapsExisting(List<PiiMatch> existing, Rectangle candidate)
    {
        foreach (var item in existing)
        {
            var intersection = Rectangle.Intersect(item.Bounds, candidate);
            if (intersection.IsEmpty)
            {
                continue;
            }

            double intersectionArea = (double)intersection.Width * intersection.Height;
            double candidateArea = Math.Max(1.0, (double)candidate.Width * candidate.Height);
            if (intersectionArea / candidateArea >= 0.7)
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"\s{2,}", RegexOptions.None, 250)]
    private static partial Regex MultipleSpacesRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b", RegexOptions.None, 250)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"\b(?:sk-(?:proj-|live-|test-|ant-(?:api\d{2}-)?)?[A-Za-z0-9_-]{16,}|pk_(?:live|test)_[A-Za-z0-9_-]{16,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|AIza[0-9A-Za-z_-]{25,}|AKIA[0-9A-Z]{16}|xox[baprs]-[0-9A-Za-z-]{10,}|glpat-[A-Za-z0-9_-]{16,}|npm_[A-Za-z0-9]{20,}|pypi-[A-Za-z0-9_-]{20,}|hf_[A-Za-z0-9]{20,}|ya29\.[0-9A-Za-z_-]{20,}|SG\.[A-Za-z0-9_-]{16,}\.[A-Za-z0-9_-]{16,}|shpat_[a-fA-F0-9]{24,}|EAAG[A-Za-z0-9]{20,})\b", RegexOptions.None, 250)]
    private static partial Regex PrefixedApiKeyRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_-])(?>sk-(?:proj-|ant-(?:api\d{2}-)?|live-|test-)?|pk_(?:live|test)_|gh[pousr]_|github_pat_|AIza|AKIA|xox[baprs]-|glpat-|npm_|pypi-|hf_|shpat_)(?:[A-Za-z0-9_-]{2,}(?:\u2026+|[.*•·∗●◦]{3,})[A-Za-z0-9_-]{2,}|(?:\u2026+|[.*•·∗●◦]{3,})[A-Za-z0-9_-]{2,}|[A-Za-z0-9_-]{3,}(?:\u2026+|[.*•·∗●◦]{3,}))(?![A-Za-z0-9.*•·∗●◦\u2026_-])", RegexOptions.None, 250)]
    private static partial Regex MaskedPrefixedApiKeyRegex();

    [GeneratedRegex(@"\b\d{8,10}:[A-Za-z0-9_-]{35}\b", RegexOptions.None, 250)]
    private static partial Regex TelegramBotTokenRegex();

    [GeneratedRegex(@"\b(?:Bearer|Basic)\s+(?<token>[A-Za-z0-9._~+/=-]{8,})", RegexOptions.IgnoreCase, 250)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@":\s*/\s*/\s*(?<creds>[A-Za-z0-9._-]+\s*:\s*[^\s@""',;]{3,})@", RegexOptions.IgnoreCase, 250)]
    private static partial Regex ConnectionStringSecretRegex();

    [GeneratedRegex(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.None, 250)]
    private static partial Regex PrivateKeyHeaderRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:[A-Za-z0-9_-]*[\s_-])?(?:api[\s_-]?key|access[\s_-]?key(?:[\s_-]?id)?|access[\s_-]?token|auth[\s_-]?token|github[\s_-]?token|bearer[\s_-]?token|client[\s_-]?secret|secret[\s_-]?key|telegram[\s_-]?bot|bot[\s_-]?token|database[\s_-]?url|db[\s_-]?url|password|passwd|pwd)\s*[:=]\s*[""']?(?<val>[^\s""',;]{6,})[""']?", RegexOptions.IgnoreCase, 250)]
    private static partial Regex SecretAssignmentRegex();

    [GeneratedRegex(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", RegexOptions.None, 250)]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:[0-9Il|Oo][ -]?){13,19}(?![A-Za-z0-9])", RegexOptions.None, 250)]
    private static partial Regex CreditCardCandidateRegex();

    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?:[ -]?[A-Z0-9]){11,30}\b", RegexOptions.None, 250)]
    private static partial Regex IbanCandidateRegex();

    [GeneratedRegex(@"(?<!\d)(?:407|408|301|302|423|426)\d{17}(?!\d)", RegexOptions.None, 250)]
    private static partial Regex RussianBankAccountRegex();

    [GeneratedRegex(@"(?<!\d)(?!000|666|9\d{2})\d{3}-(?!00)\d{2}-(?!0000)\d{4}(?!\d)", RegexOptions.None, 250)]
    private static partial Regex UsSsnRegex();

    [GeneratedRegex(@"\b[A-CEGHJ-PR-TW-ZQ][A-CEGHJ-NPR-TW-ZQ]\s?\d{2}\s?\d{2}\s?\d{2}\s?[A-D]\b", RegexOptions.None, 250)]
    private static partial Regex UkNinoRegex();

    [GeneratedRegex(@"(?<!\d)\d{3}[-\s]\d{3}[-\s]\d{3}[-\s]\d{2}(?!\d)", RegexOptions.None, 250)]
    private static partial Regex SnilsRegex();

    [GeneratedRegex(@"(?<!\d)\d{9}\s\d{2}(?!\d)", RegexOptions.None, 250)]
    private static partial Regex CompactSnilsRegex();

    [GeneratedRegex(@"(?<!\d)\d{10}(?:\d{2})?(?!\d)", RegexOptions.None, 250)]
    private static partial Regex InnCandidateRegex();

    [GeneratedRegex(@"(?<!\d)\d{2}\s?\d{2}\s+(?:№\s*)?\d{6}(?!\d)", RegexOptions.None, 250)]
    private static partial Regex RussianPassportRegex();

    [GeneratedRegex(@"(?<!\d)\d{2}:\d{2}:\d{6,7}:\d{1,6}(?!\d)", RegexOptions.None, 250)]
    private static partial Regex CadastralRegex();

    [GeneratedRegex(@"(?<![А-ЯЁа-яёA-Za-z0-9])[АВЕКМНОРСТУХABEKMHOPCTYX]\s?\d{3}\s?[АВЕКМНОРСТУХABEKMHOPCTYX]{2}\s?\d{2,3}(?![А-ЯЁа-яёA-Za-z0-9])", RegexOptions.None, 250)]
    private static partial Regex RussianLicensePlateRegex();

    [GeneratedRegex(@"\b(?=[A-HJ-NPR-Z0-9]{17}\b)(?=[A-HJ-NPR-Z0-9]*[A-HJ-NPR-Z])(?=[A-HJ-NPR-Z0-9]*\d)[A-HJ-NPR-Z0-9]{17}\b", RegexOptions.None, 250)]
    private static partial Regex VinRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9.])\d{1,3}(?:\.\d{1,3}){3}(?![0-9.])", RegexOptions.None, 250)]
    private static partial Regex Ipv4Regex();

    [GeneratedRegex(@"\b(?:[0-9A-Fa-f]{2}\s*[:-]\s*){5}[0-9A-Fa-f]{2}\b", RegexOptions.None, 250)]
    private static partial Regex MacAddressRegex();

    [GeneratedRegex(@"(?<!\d)(?:\+\d{1,3}[\s.-]?)?(?:\(\d{2,4}\)[\s.-]?|\d{2,4}[\s.-])\d{3}[\s.-]?\d{2,4}(?:[\s.-]?\d{2,4})?(?!\d)", RegexOptions.None, 250)]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"(?<!\d)(?:\+\d{10,15}|(?:7|8)9\d{9})(?!\d)", RegexOptions.None, 250)]
    private static partial Regex CompactPhoneRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9._%+-])@[A-Za-z][A-Za-z0-9_]{3,31}\b", RegexOptions.None, 250)]
    private static partial Regex HandleRegex();

    [GeneratedRegex(@"(?<!\d)-?(?:[1-8]?\d\.\d{4,7}|90\.0{4,7})\s*,\s*-?(?:1[0-7]\d\.\d{4,7}|[1-9]?\d\.\d{4,7}|180\.0{4,7})(?!\d)", RegexOptions.None, 250)]
    private static partial Regex GpsCoordinatesRegex();

    [GeneratedRegex(@"(?<![А-ЯЁа-яё])[А-ЯЁ][а-яё]{2,24}\s+[А-ЯЁ]\.\s?[А-ЯЁ]\.", RegexOptions.None, 250)]
    private static partial Regex RussianSurnameInitialsRegex();

    [GeneratedRegex(@"(?<![А-ЯЁа-яё])[А-ЯЁ]\.\s?[А-ЯЁ]\.\s+[А-ЯЁ][а-яё]{2,24}(?![А-ЯЁа-яё])", RegexOptions.None, 250)]
    private static partial Regex RussianInitialsSurnameRegex();

    [GeneratedRegex(@"(?<![А-ЯЁа-яё])[А-ЯЁ][а-яё]{1,24}\s+[А-ЯЁ][а-яё]{1,24}\s+[А-ЯЁ][а-яё]{3,24}(?:ович|евич|овна|евна|ична|инична)(?![А-ЯЁа-яё])", RegexOptions.None, 250)]
    private static partial Regex RussianFullNamePatronymicRegex();

    [GeneratedRegex(@"^\d{4}[-./]\d{2}[-./]\d{2}$", RegexOptions.None, 250)]
    private static partial Regex IsoDateRegex();

    [GeneratedRegex(@"^[a-z][a-z0-9]*(?:_[a-z0-9]+)+$", RegexOptions.None, 250)]
    private static partial Regex SnakeCaseIdentifierRegex();

    [GeneratedRegex(@"^\s*(?:[\[\(]?(?:a[-–—]?z|a2|abc|123|#)[\]\)]?)(?:\s*[|:]\s*|\s+)(?=[\p{L}])", RegexOptions.IgnoreCase, 250)]
    private static partial Regex DbGridIconPrefixRegex();
}
