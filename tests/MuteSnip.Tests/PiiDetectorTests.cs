using System.Drawing;
using MuteSnip.Annotations;
using MuteSnip.Privacy;
using Xunit;

namespace MuteSnip.Tests;

public class PiiDetectorTests
{
    private static OcrLineBox MakeLine(params string[] words) => MakeLineAt(10, 20, words);

    private static OcrLineBox MakeLineAt(int startX, int y, params string[] words)
    {
        var boxes = new List<OcrWordBox>(words.Length);
        int x = startX;
        foreach (string w in words)
        {
            int width = Math.Max(16, w.Length * 8);
            boxes.Add(new OcrWordBox(w, new Rectangle(x, y, width, 18)));
            x += width + 6;
        }

        return new OcrLineBox(string.Join(" ", words), boxes);
    }

    private static OcrLineBox MakeRowCells(int y, params (int X, string Text)[] cells)
    {
        var boxes = new List<OcrWordBox>();
        var allWords = new List<string>();

        foreach (var (cellX, text) in cells)
        {
            int x = cellX;
            foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                int width = Math.Max(14, word.Length * 8);
                boxes.Add(new OcrWordBox(word, new Rectangle(x, y, width, 18)));
                allWords.Add(word);
                x += width + 6;
            }
        }

        return new OcrLineBox(string.Join(" ", allWords), boxes);
    }

    [Fact]
    public void Detect_FindsEmailAndBoundsOnlyEmailWord()
    {
        var line = MakeLine("Contact:", "qa.engineer@example.com", "today");
        var matches = PiiDetector.Detect([line], new Size(600, 200));

        var match = Assert.Single(matches);
        Assert.Equal("Email", match.Category);
        Assert.Equal("qa.engineer@example.com", match.Sample);
        Assert.True(match.Bounds.Left <= line.Words[1].Bounds.Left);
        Assert.True(match.Bounds.Right >= line.Words[1].Bounds.Right);
        Assert.True(match.Bounds.Right < line.Words[2].Bounds.Right);
    }

    [Fact]
    public void Detect_FindsJwtAndPrefixedApiKeys()
    {
        const string jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.SflKxwRJSMeKKF2QT4fwpMeJf36POk6yJV_adQssw5c";
        const string key = "ghp_1234567890abcdefghij1234567890";

        var lines = new[]
        {
            MakeLine("Authorization:", "Bearer", jwt),
            MakeLine("Token:", key)
        };

        var matches = PiiDetector.Detect(lines, new Size(1200, 400));

        Assert.Contains(matches, m => m.Category == "JWT");
        Assert.Contains(matches, m => m.Category == "API Key" && m.Sample == key);
    }

    [Fact]
    public void Detect_FindsValidLuhnCardAcrossMultipleWordsAndIgnoresInvalidCard()
    {
        // Valid Visa test card (4111 1111 1111 1111 passes Luhn)
        var validCardLine = MakeLine("Card:", "4111", "1111", "1111", "1111");
        // Invalid checksum (4111 1111 1111 1112 fails Luhn)
        var invalidCardLine = MakeLine("Order:", "4111", "1111", "1111", "1112");

        var matches = PiiDetector.Detect([validCardLine, invalidCardLine], new Size(800, 300));

        var match = Assert.Single(matches);
        Assert.Equal("Card", match.Category);
        // Should span from first card word to last card word
        Assert.True(match.Bounds.Left <= validCardLine.Words[1].Bounds.Left);
        Assert.True(match.Bounds.Right >= validCardLine.Words[4].Bounds.Right);
    }

    [Fact]
    public void Detect_FindsIpv4AndIgnoresBrowserVersionNumbers()
    {
        var ipLine = MakeLine("Server:", "192.168.1.42");
        var versionLine = MakeLine("Chrome", "131.0.6778.86");

        var matches = PiiDetector.Detect([ipLine, versionLine], new Size(800, 300));

        var match = Assert.Single(matches);
        Assert.Equal("IP", match.Category);
        Assert.Equal("192.168.1.42", match.Sample);
    }

    [Fact]
    public void Detect_FindsPhoneNumbersAndIgnoresIsoDates()
    {
        var phoneLine = MakeLine("Phone:", "+1", "(555)", "123-4567");
        var dateLine = MakeLine("Date:", "2026-12-09");

        var matches = PiiDetector.Detect([phoneLine, dateLine], new Size(800, 300));

        var match = Assert.Single(matches);
        Assert.Equal("Phone", match.Category);
    }

    [Fact]
    public void Detect_FindsSecretValueInKeyValueAssignments()
    {
        var line = MakeLine("api_key=super_secret_value_123");
        var matches = PiiDetector.Detect([line], new Size(800, 200));

        var match = Assert.Single(matches);
        Assert.Equal("Secret", match.Category);
        Assert.Equal("super_secret_value_123", match.Sample);
    }

    [Fact]
    public void Detect_FindsOcrGarbledCardNumber()
    {
        var line = MakeLine("Card:", "4111I11111111111");
        var matches = PiiDetector.Detect([line], new Size(800, 200));

        var match = Assert.Single(matches);
        Assert.Equal("Card", match.Category);
    }

    [Fact]
    public void Detect_FindsCompactRussianAndInternationalPhones()
    {
        var lines = new[]
        {
            MakeLineAt(10, 20, "+79990001122"),
            MakeLineAt(10, 60, "Call", "89005550199", "now")
        };

        var matches = PiiDetector.Detect(lines, new Size(800, 200));

        Assert.Equal(2, matches.Count);
        Assert.All(matches, m => Assert.Equal("Phone", m.Category));
    }

    [Fact]
    public void Detect_FindsValidRussianInnAndRejectsInvalidChecksum()
    {
        var validLine = MakeLineAt(10, 20, "000000000184");
        var invalidLine = MakeLineAt(10, 60, "000000000185");

        var matches = PiiDetector.Detect([validLine, invalidLine], new Size(800, 200));

        var match = Assert.Single(matches);
        Assert.Equal("INN", match.Category);
        Assert.Equal("000000000184", match.Sample);
    }

    [Fact]
    public void Detect_FindsRussianDocumentsFinancialsAndFreeTextNames()
    {
        var lines = new[]
        {
            MakeLineAt(10, 20, "123-456-789", "01"),
            MakeLineAt(10, 60, "4512", "654321"),
            MakeLineAt(10, 100, "40817810099910004312"),
            MakeLineAt(10, 140, "77:01:0004012:1234"),
            MakeLineAt(10, 180, "А123ВС777"),
            MakeLineAt(10, 220, "Морозова", "А.В."),
            MakeLineAt(10, 260, "Перезвоните", "@qa_tester", "10.123456, 20.654321")
        };

        var matches = PiiDetector.Detect(lines, new Size(1000, 400));

        Assert.Contains(matches, m => m.Category == "SNILS");
        Assert.Contains(matches, m => m.Category == "Document" && m.Sample.Contains("4512"));
        Assert.Contains(matches, m => m.Category == "Bank Account");
        Assert.Contains(matches, m => m.Category == "Document" && m.Sample == "77:01:0004012:1234");
        Assert.Contains(matches, m => m.Category == "Vehicle");
        Assert.Contains(matches, m => m.Category == "Name" && m.Sample.Contains("Морозова"));
        Assert.Contains(matches, m => m.Category == "Handle" && m.Sample == "@qa_tester");
        Assert.Contains(matches, m => m.Category == "Location");
    }

    [Fact]
    public void Detect_FindsMultiColumnFormValuesBelowSensitiveLabels()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "Тип профиля*"), (260, "Фамилия*"), (500, "Имя*")),
            MakeRowCells(48, (20, "Базовый тариф"), (260, "Орлов"), (500, "Иван")),
            MakeRowCells(100, (20, "Дата рождения"), (260, "Серия документа*"), (500, "Номер документа*")),
            MakeRowCells(128, (20, "15.04.1991"), (260, "4501"), (500, "654321"))
        };

        var matches = PiiDetector.Detect(lines, new Size(900, 300));

        Assert.Contains(matches, m => m.Sample == "Орлов");
        Assert.Contains(matches, m => m.Sample == "Иван");
        Assert.Contains(matches, m => m.Sample == "15.04.1991");
        Assert.Contains(matches, m => m.Sample == "4501");
        Assert.Contains(matches, m => m.Sample == "654321");
        Assert.DoesNotContain(matches, m => m.Sample == "Базовый тариф");
    }

    [Fact]
    public void Detect_FindsSensitiveTableColumnsAndLeavesNonSensitiveColumns()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "Тип"), (140, "Номер карты"), (360, "Expire Date"), (520, "CSC2"), (640, "Результат")),
            MakeRowCells(56, (20, "VISA"), (140, "4111111111111111"), (360, "12/2030"), (520, "123"), (640, "Success")),
            MakeRowCells(92, (20, "JCB"), (140, "300000000000004"), (360, "12/2030"), (520, "123"), (640, "Success"))
        };

        var matches = PiiDetector.Detect(lines, new Size(900, 300));

        Assert.Contains(matches, m => m.Sample == "4111111111111111");
        Assert.Contains(matches, m => m.Sample == "300000000000004");
        Assert.Equal(2, matches.Count(m => m.Sample == "12/2030"));
        Assert.Equal(2, matches.Count(m => m.Sample == "123"));
        Assert.DoesNotContain(matches, m => m.Sample is "VISA" or "JCB" or "Success");
    }

    [Fact]
    public void SetAutoBlurRegionsEnabled_TogglesOnlyPiiLabeledRegions()
    {
        var doc = new AnnotationDocument();
        doc.AddBlurRegion(new Rectangle(0, 0, 50, 20), label: null);
        doc.AddBlurRegion(new Rectangle(60, 0, 50, 20), label: "Email");
        doc.AddBlurRegion(new Rectangle(120, 0, 50, 20), label: "Phone");

        Assert.Equal(2, doc.AutoBlurRegionCount);
        Assert.Equal(2, doc.EnabledAutoBlurRegionCount);
        Assert.Equal(3, doc.EnabledBlurRegionCount);

        bool changed = doc.SetAutoBlurRegionsEnabled(false);

        Assert.True(changed);
        Assert.Equal(0, doc.EnabledAutoBlurRegionCount);
        Assert.Equal(1, doc.EnabledBlurRegionCount);
    }

    [Fact]
    public void Detect_FindsGlobalPiiCompactSnilsAndExtendedSecrets()
    {
        var lines = new[]
        {
            MakeLineAt(10, 20, "001001001", "12"),
            MakeLineAt(10, 60, "SSN", "123-45-6789"),
            MakeLineAt(10, 100, "DE89", "3704", "0044", "0532", "0130", "00"),
            MakeLineAt(10, 140, "KZ86125KZT5004100100"),
            MakeLineAt(10, 180, "QQ", "12", "34", "56", "C"),
            MakeLineAt(10, 220, "DATABASE_URL=postgres://admin:SuperSecret99@db.local:5432/app"),
            MakeLineAt(10, 260, "BOT=123456789:AAHfiqksKZ8WmR2zSjiQ7_v4TMAKdiHm9T0")
        };

        var matches = PiiDetector.Detect(lines, new Size(1200, 400));

        Assert.Contains(matches, m => m.Category == "SNILS" && m.Sample == "001001001 12");
        Assert.Contains(matches, m => m.Category == "SSN" && m.Sample == "123-45-6789");
        Assert.Equal(2, matches.Count(m => m.Category == "IBAN"));
        Assert.Contains(matches, m => m.Category == "Document" && m.Sample == "QQ 12 34 56 C");
        Assert.Contains(matches, m => m.Category == "Secret" && m.Sample == "admin:SuperSecret99");
        Assert.Contains(matches, m => m.Category == "Token" && m.Sample.StartsWith("123456789:"));
    }

    [Fact]
    public void Detect_HandlesOcrAsteriskArtifactsHomoglyphsAndSkipsConsentCheckbox()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "Фамилия•"), (260, "Имя'"), (500, "Kлиент")),
            MakeRowCells(48, (20, "Орлов"), (260, "Иван"), (500, "Волкова")),
            MakeRowCells(110, (20, "Мобильный телефон"), (260, "Телефон"), (500, "Электронный адрес")),
            MakeRowCells(138, (20, "+79990001122"), (260, "+79990001122"), (500, "qa.user@example.com")),
            MakeRowCells(168, (20, "Согласие на рассылку"))
        };

        var matches = PiiDetector.Detect(lines, new Size(900, 300));

        Assert.Contains(matches, m => m.Sample == "Орлов");
        Assert.Contains(matches, m => m.Sample == "Иван");
        Assert.Contains(matches, m => m.Sample == "Волкова");
        Assert.DoesNotContain(matches, m => m.Sample.Contains("Согласие"));
    }

    [Fact]
    public void Detect_MatchesPartiallyOccludedExpireDateTableHeader()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "Тип"), (180, "Expire Da"), (360, "Результат")),
            MakeRowCells(56, (20, "VISA"), (180, "12/2030"), (360, "Success"))
        };

        var matches = PiiDetector.Detect(lines, new Size(700, 200));

        Assert.Contains(matches, m => m.Sample == "12/2030");
        Assert.DoesNotContain(matches, m => m.Sample is "VISA" or "Success");
    }

    [Fact]
    public void Detect_MergesTwoLineWrappedTableHeadersAndSkipsCheckboxGlyphConsent()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "Тип"), (180, "Держатель"), (360, "Expire"), (520, "Результат")),
            MakeRowCells(38, (180, "карты"), (360, "Date")),
            MakeRowCells(72, (20, "VISA"), (180, "JOHN DOE"), (360, "12/2030"), (520, "Success")),
            MakeRowCells(104, (20, "MasterCard"), (180, "JANE SMITH"), (360, "08/2029"), (520, "Success")),
            MakeRowCells(160, (20, "Номер докумеита*")),
            MakeRowCells(188, (20, "654321")),
            MakeRowCells(230, (20, "Мобильный телефон")),
            MakeRowCells(258, (20, "☑ Согласие на рассылку"))
        };

        var matches = PiiDetector.Detect(lines, new Size(800, 320));

        Assert.Contains(matches, m => m.Sample == "JOHN DOE");
        Assert.Contains(matches, m => m.Sample == "JANE SMITH");
        Assert.Contains(matches, m => m.Sample == "12/2030");
        Assert.Contains(matches, m => m.Sample == "08/2029");
        Assert.Contains(matches, m => m.Sample == "654321");
        Assert.DoesNotContain(matches, m => m.Sample is "Date" or "карты" or "VISA" or "Success");
        Assert.DoesNotContain(matches, m => m.Sample.Contains("Согласие"));
    }

    [Fact]
    public void Detect_FindsEnvVarPrefixedSecretsAndSpacedConnectionStrings()
    {
        var lines = new[]
        {
            MakeRowCells(10, (10, "OPENAI_API_KEY=sk-proj-AbCdEfGhIjKlMnOpQr1234")),
            MakeRowCells(40, (10, "AWS_ACCESS_KEY_ID=AKIAIOSFODNN7EXAMPLE")),
            MakeRowCells(70, (10, "GITHUB_TOKEN=ghp_1234567890abcdefghij1234")),
            MakeRowCells(100, (10, "TELEGRAM_BOT=123456789:AAHfiqksKZ8WmR2zSjiQ7_v4TMAKd1Hm9T0")),
            MakeRowCells(130, (10, "DATABASE_URL=postgres : / / app_admin:SuperSecretPass99@192.168.10.45:5432/prod_db"))
        };

        var matches = PiiDetector.Detect(lines, new Size(1000, 200));

        Assert.Contains(matches, m => m.Sample.Contains("sk-proj-"));
        Assert.Contains(matches, m => m.Sample.Contains("AKIAIOSFODNN7EXAMPLE"));
        Assert.Contains(matches, m => m.Sample.Contains("ghp_1234567890"));
        Assert.Contains(matches, m => m.Sample.Contains("123456789:AAHfiqks"));
        Assert.Contains(matches, m => m.Sample.Contains("SuperSecretPass99"));
    }

    [Fact]
    public void Detect_FindsFullPlusPhoneAndSkipsMixedScriptLabelsAndSiblingTableHeaders()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "Мобильный телефон")),
            MakeRowCells(48, (20, "+79990001122")),
            MakeRowCells(90, (20, "SSN"), (260, "IBAN")),
            MakeRowCells(116, (20, "123-45-6789"), (260, "DE89 3704 0044 0532 0130 00")),
            MakeRowCells(150, (20, "National lnsureace"), (260, "РНопе Number")),
            MakeRowCells(176, (20, "QQ 12 34 56 C"), (260, "+1 (202) 555-0142")),
            MakeRowCells(220, (20, "Type"), (120, "Cardholder"), (280, "CSC2"), (380, "Result")),
            MakeRowCells(252, (20, "VISA"), (120, "JOHN"), (280, "123"), (380, "Success")),
            // Simulate second OCR language pass returning wider "JOHN DOE" on the same cell
            new OcrLineBox("JOHN DOE", [
                new OcrWordBox("JOHN", new Rectangle(120, 252, 42, 18)),
                new OcrWordBox("DOE", new Rectangle(166, 252, 36, 18))
            ])
        };

        var matches = PiiDetector.Detect(lines, new Size(600, 320));

        Assert.Contains(matches, m => m.Sample == "+79990001122");
        Assert.Contains(matches, m => m.Sample == "QQ 12 34 56 C");
        Assert.Contains(matches, m => m.Sample == "123");
        var johnDoeMatch = Assert.Single(matches, m => m.Sample == "JOHN DOE");
        Assert.True(johnDoeMatch.Bounds.Right >= 200);
        Assert.DoesNotContain(matches, m => m.Sample.Contains("lnsureace", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(matches, m => m.Sample.Contains("Number", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(matches, m => m.Sample == "Result");
    }

    [Fact]
    public void Detect_DoesNotBlurAdjacentTableHeaderWhenColumnHasNoRows()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "Type"), (140, "Cardholder"), (280, "CSC2"), (380, "Result"))
        };

        var matches = PiiDetector.Detect(lines, new Size(500, 100));

        Assert.DoesNotContain(matches, m => m.Sample == "Result");
    }

    [Fact]
    public void Detect_FindsSpaceSeparatedSecretKeyNamesAndSpacedMacAddresses()
    {
        var lines = new[]
        {
            MakeRowCells(10, (10, "OPENAI API KEY=sk-proj-AbCdEfGhIjKlMnOpQr1234")),
            MakeRowCells(40, (10, "GITHUB TOKEN=ghp_1234567890abcdefghij1234")),
            MakeRowCells(70, (10, "TELEGRAM BOT=123456789:AAHfiqksKZ8WmR2zSjiQ7_v4TMAKd1Hm9T0")),
            MakeRowCells(100, (10, "DATABASE URL=postgres://app_admin:SuperSecretPass99@192.168.10.45:5432/prod_db")),
            MakeRowCells(130, (10, "X-Client-Mac: 00:1A:2B:3C:4D: 5E"))
        };

        var matches = PiiDetector.Detect(lines, new Size(1000, 200));

        Assert.Contains(matches, m => m.Sample.Contains("sk-proj-"));
        Assert.Contains(matches, m => m.Sample.Contains("ghp_1234567890"));
        Assert.Contains(matches, m => m.Sample.Contains("123456789:AAHfiqks"));
        Assert.Contains(matches, m => m.Sample.Contains("SuperSecretPass99"));
        Assert.Contains(matches, m => m.Category == "MAC");
    }

    [Fact]
    public void Detect_WhenOcrOnlyReadsGithubOrTelegramLabel_FailsClosedAndMasksLineTail()
    {
        var lines = new[]
        {
            new OcrLineBox("GITHUB", [new OcrWordBox("GITHUB", new Rectangle(202, 1171, 52, 12))]),
            new OcrLineBox("TELEGRAM", [new OcrWordBox("TELEGRAM", new Rectangle(203, 1197, 68, 10))])
        };

        var matches = PiiDetector.Detect(lines, new Size(1920, 2250));

        var github = Assert.Single(matches, m => m.Category == "API Key");
        Assert.True(github.Bounds.Left <= 202);
        Assert.True(github.Bounds.Right >= 600, $"GitHub token tail was not covered: {github.Bounds}");

        var telegram = Assert.Single(matches, m => m.Category == "Token");
        Assert.True(telegram.Bounds.Left <= 203);
        Assert.True(telegram.Bounds.Right >= 690, $"Telegram token tail was not covered: {telegram.Bounds}");
    }

    [Fact]
    public void Detect_WhenOcrGarblesMacValue_FailsClosedWithoutMaskingChromeVersion()
    {
        var macLine = new OcrLineBox(
            "X-C1ient-Mac: ØØ: IA: 5E I Handle: @qa_lead_user",
            [
                new OcrWordBox("X-C1ient-Mac:", new Rectangle(202, 1245, 110, 13)),
                new OcrWordBox("ØØ:", new Rectangle(322, 1246, 24, 12)),
                new OcrWordBox("IA:", new Rectangle(348, 1246, 24, 12)),
                new OcrWordBox("5E", new Rectangle(452, 1246, 16, 12)),
                new OcrWordBox("I", new Rectangle(497, 1243, 3, 18)),
                new OcrWordBox("Handle:", new Rectangle(528, 1245, 58, 13)),
                new OcrWordBox("@qa_lead_user", new Rectangle(596, 1245, 113, 16))
            ]);
        var chromeLine = new OcrLineBox(
            "App: Chrome 131.0.6778.86 (should NOT blur version)",
            [
                new OcrWordBox("App:", new Rectangle(768, 1246, 33, 15)),
                new OcrWordBox("Chrome", new Rectangle(812, 1245, 52, 13)),
                new OcrWordBox("131.0.6778.86", new Rectangle(872, 1246, 112, 12)),
                new OcrWordBox("(should", new Rectangle(993, 1244, 59, 17)),
                new OcrWordBox("NOT", new Rectangle(1061, 1246, 26, 12)),
                new OcrWordBox("blur", new Rectangle(1096, 1245, 34, 13)),
                new OcrWordBox("version)", new Rectangle(1138, 1244, 68, 17))
            ]);

        var matches = PiiDetector.Detect([macLine, chromeLine], new Size(1920, 2250));

        var mac = Assert.Single(matches, m => m.Category == "MAC");
        Assert.True(mac.Bounds.Left <= 322, $"MAC value start was not covered: {mac.Bounds}");
        Assert.True(mac.Bounds.Right >= 466, $"MAC value tail was not covered: {mac.Bounds}");
        Assert.True(mac.Bounds.Right < 497, $"MAC redaction crossed into the next field: {mac.Bounds}");

        var chromeVersion = new Rectangle(812, 1244, 173, 17);
        Assert.DoesNotContain(matches, m =>
        {
            var overlap = Rectangle.Intersect(m.Bounds, chromeVersion);
            return overlap.Width > 0 && overlap.Height > 0;
        });
    }

    [Fact]
    public void Detect_FindsCyrillicHomoglyphSecretKeyAndClippedConnectionString()
    {
        var lines = new[]
        {
            MakeRowCells(10, (10, "AWS ACCESS КЕУ ID=AKIAIOSFODNN7EXAMPLE")),
            MakeRowCells(40, (10, "tgres : / / app_admin : SuperSecretPass99@192.168.10.45"))
        };

        var matches = PiiDetector.Detect(lines, new Size(1000, 120));

        Assert.Contains(matches, m => m.Sample.Contains("AKIAIOSFODNN7EXAMPLE"));
        Assert.Contains(matches, m => m.Sample.Contains("SuperSecretPass99"));
    }

    [Theory]
    [InlineData("sk-9a8b............c4d2")]
    [InlineData("sk-proj-Ab12…9fXz")]
    [InlineData("sk-••••••••1234")]
    [InlineData("sk-........c4d2")]
    [InlineData("ghp_12ab****89ef")]
    [InlineData("sk-ant-api03-ab12........9f0e")]
    [InlineData("AKIAIOSF........")]
    public void Detect_FindsPartiallyMaskedPrefixedApiKeys(string key)
    {
        var line = MakeLineAt(10, 20, key);

        var matches = PiiDetector.Detect([line], new Size(1000, 120));

        var match = Assert.Single(matches);
        Assert.Equal("API Key", match.Category);
        Assert.Equal(key, match.Sample);
    }

    [Fact]
    public void Detect_MaskedApiKeyStopsBeforeFollowingWord()
    {
        const string key = "sk-9a8bc1........";
        var line = MakeLineAt(10, 20, key, "after");

        var matches = PiiDetector.Detect([line], new Size(1000, 120));

        var match = Assert.Single(matches);
        Assert.Equal("API Key", match.Category);
        Assert.Equal(key, match.Sample);
        Assert.True(match.Bounds.Right <= line.Words[1].Bounds.Left);
    }

    [Theory]
    [InlineData("Вставьте ваш ключ (sk-...)")]
    [InlineData("Format: sk-*** or ghp_...")]
    [InlineData("sk-proj-...")]
    [InlineData("sk-ant-api03-...")]
    public void Detect_IgnoresDocumentationPlaceholdersForPrefixedApiKeys(string text)
    {
        var line = MakeLineAt(10, 20, text.Split(' '));

        var matches = PiiDetector.Detect([line], new Size(1000, 120));

        Assert.DoesNotContain(matches, m => m.Category == "API Key");
    }

    [Theory]
    [InlineData("Ключ API (?)", "••••••••••••••••")]
    [InlineData("Ключ \u0410\u0420I ?", "hidden-value-two")]
    [InlineData("API-ключ*", "hidden-value-three")]
    public void Detect_FindsFormValueBelowHybridCredentialLabels(string label, string value)
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, label)),
            MakeRowCells(48, (20, value))
        };

        var matches = PiiDetector.Detect(lines, new Size(700, 160));

        var match = Assert.Single(matches);
        Assert.Equal("API Key", match.Category);
        Assert.Equal(value, match.Sample);
    }

    [Theory]
    [InlineData("Ключ API (i)")]
    [InlineData("Ключ API ?")]
    [InlineData("Ключ API ⓘ")]
    [InlineData("Ключ API ℹ")]
    [InlineData("Ключ API ❓")]
    public void Detect_StripsTrailingHelpIconsFromHybridCredentialLabels(string label)
    {
        const string maskedValue = "••••••••••••••••";
        var lines = new[]
        {
            MakeRowCells(20, (20, label)),
            MakeRowCells(48, (20, maskedValue))
        };

        var matches = PiiDetector.Detect(lines, new Size(700, 160));

        var match = Assert.Single(matches);
        Assert.Equal("API Key", match.Category);
        Assert.Equal(maskedValue, match.Sample);
    }

    [Theory]
    [InlineData("Ключ API", "API Key")]
    [InlineData("API ключ", "API Key")]
    [InlineData("API-ключ", "API Key")]
    [InlineData("Ключ доступа", "Secret")]
    [InlineData("Токен доступа", "Token")]
    [InlineData("Приватный ключ", "Secret")]
    [InlineData("Client Secret", "Secret")]
    [InlineData("Secret Key", "Secret")]
    [InlineData("Auth Token", "Token")]
    [InlineData("Bearer Token", "Token")]
    public void Detect_MatchesRussianAndEnglishCredentialLabels(string label, string expectedCategory)
    {
        const string value = "hidden-label-value";
        var lines = new[]
        {
            MakeRowCells(20, (20, label)),
            MakeRowCells(48, (20, value))
        };

        var matches = PiiDetector.Detect(lines, new Size(700, 160));

        var match = Assert.Single(matches);
        Assert.Equal(expectedCategory, match.Category);
        Assert.Equal(value, match.Sample);
    }

    [Theory]
    [InlineData("Ключ API: hidden-inline-value")]
    [InlineData("Ключ API (?): hidden-inline-value")]
    [InlineData("Ключ \u0410\u0420I: hidden-inline-value")]
    [InlineData("API-ключ*: hidden-inline-value")]
    public void Detect_FindsInlineValuesUnderHybridCredentialLabels(string text)
    {
        var line = MakeRowCells(20, (20, text));

        var matches = PiiDetector.Detect([line], new Size(700, 160));

        var match = Assert.Single(matches);
        Assert.Equal("API Key", match.Category);
        Assert.Equal("hidden-inline-value", match.Sample);
    }

    [Theory]
    [InlineData("sk-ant-api03-AbCdEfGhIjKlMnOpQr1234")]
    [InlineData("sk-ant-AbCdEfGhIjKlMnOpQr1234")]
    public void Detect_FindsFullAnthropicPrefixedApiKeys(string key)
    {
        var line = MakeLineAt(10, 20, key);

        var matches = PiiDetector.Detect([line], new Size(1000, 120));

        var match = Assert.Single(matches);
        Assert.Equal("API Key", match.Category);
        Assert.Equal(key, match.Sample);
    }

    [Theory]
    [InlineData("sk-proj-••••••••1234")]
    [InlineData("sk-live-****1234")]
    [InlineData("sk-test-…1234")]
    [InlineData("pk_live_••••••••1234")]
    [InlineData("pk_test_........1234")]
    [InlineData("gho_12ab****89ef")]
    [InlineData("github_pat_12ab****89ef")]
    [InlineData("AIzaSyAB12****89ef")]
    [InlineData("AKIA12ab****89ef")]
    [InlineData("xoxb-12ab****89ef")]
    [InlineData("glpat-12ab****89ef")]
    [InlineData("npm_12ab****89ef")]
    [InlineData("pypi-12ab****89ef")]
    [InlineData("hf_12ab****89ef")]
    [InlineData("shpat_12ab****89ef")]
    public void Detect_FindsPartiallyMaskedKeysForEverySupportedPrefix(string key)
    {
        var line = MakeLineAt(10, 20, key);

        var matches = PiiDetector.Detect([line], new Size(1000, 120));

        var match = Assert.Single(matches);
        Assert.Equal("API Key", match.Category);
        Assert.Equal(key, match.Sample);
    }

    [Fact]
    public void Detect_SuppressesFalsePositiveHandle_WhenEnglishOcrMisreadsCyrillicF()
    {
        var box = new Rectangle(24, 48, 108, 18);
        var ruLine = new OcrLineBox("Финансовый отдел", [new OcrWordBox("Финансовый", box), new OcrWordBox("отдел", new Rectangle(138, 48, 36, 18))]);
        var enLine = new OcrLineBox("@HHaHCOBblM oTAen", [new OcrWordBox("@HHaHCOBblM", box), new OcrWordBox("oTAen", new Rectangle(138, 48, 36, 18))]);

        var matches = PiiDetector.Detect([ruLine, enLine], new Size(400, 120));

        Assert.Empty(matches);
    }

    [Fact]
    public void Detect_PreservesRealHandle_WhenBothOcrPassesReadAtSign()
    {
        var box = new Rectangle(24, 48, 96, 18);
        var ruLine = new OcrLineBox("@alex_dev", [new OcrWordBox("@alex_dev", box)]);
        var enLine = new OcrLineBox("@alex_dev", [new OcrWordBox("@alex_dev", box)]);

        var matches = PiiDetector.Detect([ruLine, enLine], new Size(400, 120));

        var match = Assert.Single(matches);
        Assert.Equal("Handle", match.Category);
    }

    [Fact]
    public void Detect_IgnoresDbeaverVerticalColumnListSchemaMetadata()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "id")),
            MakeRowCells(48, (20, "phone")),
            MakeRowCells(76, (20, "avatar_url")),
            MakeRowCells(104, (20, "created_at"))
        };

        var matches = PiiDetector.Detect(lines, new Size(600, 200));

        Assert.DoesNotContain(matches, m => m.Sample == "avatar_url");
        Assert.Empty(matches);
    }

    [Fact]
    public void Detect_IgnoresDbeaverColumnMetadataTableTypesAndConstraints()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "phone"), (180, "varchar(50)"), (340, "NOT NULL")),
            MakeRowCells(56, (20, "email"), (180, "text"), (340, "NULL"))
        };

        var matches = PiiDetector.Detect(lines, new Size(700, 220));

        Assert.DoesNotContain(matches, m => m.Sample is "varchar(50)" or "text" or "NOT NULL" or "NULL");
        Assert.Empty(matches);
    }

    [Fact]
    public void Detect_StillFindsRealPhoneFormValuesWithDigitsOrMasks()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "Phone")),
            MakeRowCells(48, (20, "+7 (999) 123-45-67")),
            MakeRowCells(90, (20, "Phone")),
            MakeRowCells(118, (20, "•••• 4567"))
        };

        var matches = PiiDetector.Detect(lines, new Size(700, 240));

        Assert.Contains(matches, m => m.Category == "Phone" && m.Sample == "+7 (999) 123-45-67");
        Assert.Contains(matches, m => m.Category == "Phone" && m.Sample == "•••• 4567");
    }

    [Fact]
    public void Detect_StillFindsUnderscoredSecretValuesBelowSecretLabels()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "API Key")),
            MakeRowCells(48, (20, "sk_live_1234567890abcdef"))
        };

        var matches = PiiDetector.Detect(lines, new Size(700, 160));

        var match = Assert.Single(matches);
        Assert.Equal("API Key", match.Category);
        Assert.Equal("sk_live_1234567890abcdef", match.Sample);
    }

    [Fact]
    public void Detect_FindsCredentialValuesThatLookLikeSqlMetadataUnderSecretLabels()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "API Key")),
            MakeRowCells(48, (20, "my_api_key_value")),
            MakeRowCells(120, (20, "Password")),
            MakeRowCells(148, (20, "default")),
            MakeRowCells(220, (20, "phone")),
            MakeRowCells(248, (20, "avatar_url")),
            MakeRowCells(320, (20, "phone"), (200, "varchar(50)"))
        };

        var matches = PiiDetector.Detect(lines, new Size(900, 400));

        Assert.Contains(matches, m => m.Category == "API Key" && m.Sample == "my_api_key_value");
        Assert.Contains(matches, m => m.Category == "Secret" && m.Sample == "default");
        Assert.DoesNotContain(matches, m => m.Sample == "avatar_url");
        Assert.DoesNotContain(matches, m => m.Sample == "varchar(50)");
    }

    [Theory]
    [InlineData("A-Z first_name", "first name")]
    [InlineData("[A-Z] last_name", "last name")]
    [InlineData("ABC middle_name", "middle name")]
    [InlineData("123 phone_number", "phone number")]
    [InlineData("AZ email", "email")]
    [InlineData("A2 first_name", "first name")]
    [InlineData("# card_number", "card number")]
    [InlineData("ABC", "abc")]
    public void NormalizeLabel_StripsDbGridIconPrefixesAndReplacesUnderscores(string raw, string expected)
    {
        Assert.Equal(expected, PiiDetector.NormalizeLabel(raw));
    }

    [Fact]
    public void Detect_FindsDatabaseGridNameAndContactColumnsWithIconPrefixes()
    {
        var lines = new[]
        {
            MakeRowCells(
                20,
                (20, "id"),
                (90, "A-Z first_name"),
                (230, "A-Z last_name"),
                (370, "A-Z middle_name"),
                (520, "A-Z email"),
                (700, "123 phone"),
                (840, "status")),
            MakeRowCells(
                54,
                (20, "101"),
                (90, "Ivan"),
                (230, "Orlov"),
                (370, "Petrovich"),
                (520, "ivan@example.org"),
                (700, "+79990001122"),
                (840, "active")),
            MakeRowCells(
                88,
                (20, "102"),
                (90, "Anna"),
                (230, "Volkova"),
                (370, "Sergeevna"),
                (520, "anna@example.com"),
                (700, "+12025550142"),
                (840, "pending")),
            MakeRowCells(
                122,
                (20, "103"),
                (90, "Alex"),
                (230, "Morozov"),
                (370, "Ivanovich"),
                (520, "alex@example.net"),
                (700, "+79990001133"),
                (840, "active"))
        };

        var matches = PiiDetector.Detect(lines, new Size(980, 220));

        Assert.Contains(matches, m => m.Sample == "Ivan");
        Assert.Contains(matches, m => m.Sample == "Anna");
        Assert.Contains(matches, m => m.Sample == "Alex");
        Assert.Contains(matches, m => m.Sample == "Orlov");
        Assert.Contains(matches, m => m.Sample == "Volkova");
        Assert.Contains(matches, m => m.Sample == "Morozov");
        Assert.Contains(matches, m => m.Sample == "Petrovich");
        Assert.Contains(matches, m => m.Sample == "Sergeevna");
        Assert.Contains(matches, m => m.Sample == "Ivanovich");
        Assert.Contains(matches, m => m.Sample == "ivan@example.org");
        Assert.Contains(matches, m => m.Sample == "anna@example.com");
        Assert.Contains(matches, m => m.Sample == "alex@example.net");
        Assert.Contains(matches, m => m.Sample == "+79990001122");
        Assert.Contains(matches, m => m.Sample == "+12025550142");
        Assert.Contains(matches, m => m.Sample == "+79990001133");
        Assert.DoesNotContain(matches, m => m.Sample is "101" or "102" or "103" or "active" or "pending");
    }

    [Fact]
    public void Detect_IgnoresDbeaverColumnsTabWithNameColumnsAndSqlTypes()
    {
        var verticalList = new[]
        {
            MakeRowCells(20, (20, "id")),
            MakeRowCells(48, (20, "first_name")),
            MakeRowCells(76, (20, "last_name")),
            MakeRowCells(104, (20, "middle_name")),
            MakeRowCells(132, (20, "phone")),
            MakeRowCells(160, (20, "avatar_url"))
        };

        var metadataTable = new[]
        {
            MakeRowCells(20, (20, "first_name"), (180, "varchar(50)"), (340, "NOT NULL")),
            MakeRowCells(54, (20, "last_name"), (180, "varchar(50)"), (340, "NOT NULL")),
            MakeRowCells(88, (20, "middle_name"), (180, "varchar(50)"), (340, "NULL")),
            MakeRowCells(122, (20, "phone"), (180, "varchar(20)"), (340, "NULL")),
            MakeRowCells(156, (20, "avatar_url"), (180, "text"), (340, "NULL"))
        };

        Assert.Empty(PiiDetector.Detect(verticalList, new Size(600, 240)));
        Assert.Empty(PiiDetector.Detect(metadataTable, new Size(700, 240)));
    }

    [Fact]
    public void Detect_TableColumnScan_StopsAtSecondLanguageOcrGhostOverlappingNextRowLabel()
    {
        var lines = new[]
        {
            MakeRowCells(20, (20, "Тип профиля*"), (260, "Фамилия*"), (500, "Имя*")),
            MakeRowCells(48, (20, "Базовый тариф"), (260, "Иванов"), (500, "Алексей")),
            MakeRowCells(99, (260, "AaTa po>KAeHua")),
            MakeRowCells(100, (20, "Отчество"), (260, "Дата рождения"), (500, "ИНН")),
            MakeRowCells(128, (20, "Петрович"), (260, "01.02.1990"), (500, "000000000184"))
        };

        var matches = PiiDetector.Detect(lines, new Size(900, 260));

        Assert.Contains(matches, m => m.Sample == "Иванов");
        Assert.Contains(matches, m => m.Sample == "Алексей");
        Assert.Contains(matches, m => m.Sample == "Петрович");
        Assert.Contains(matches, m => m.Sample == "01.02.1990");
        Assert.Contains(matches, m => m.Sample == "000000000184");
        Assert.DoesNotContain(matches, m => m.Sample == "Дата рождения");
        Assert.DoesNotContain(matches, m => m.Sample == "AaTa po>KAeHua");
        Assert.DoesNotContain(matches, m => m.Sample == "Базовый тариф");
    }
}
