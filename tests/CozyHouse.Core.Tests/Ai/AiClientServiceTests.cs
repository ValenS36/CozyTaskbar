using System.Net;
using System.Text;
using System.Text.Json;
using CozyHouse.Core.Ai;
using CozyHouse.Core.Domain;
using Xunit;

namespace CozyHouse.Core.Tests.Ai;

public sealed class AiClientServiceTests
{
    private const string TestApiKey = "sk-super-secret-test-key-1234567890";
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 28, 14, 35, 0, TimeSpan.FromHours(7));

    [Theory]
    [InlineData("https://api.openai.com", "https://api.openai.com/v1/chat/completions")]
    [InlineData("https://api.openai.com/", "https://api.openai.com/v1/chat/completions")]
    [InlineData("https://api.openai.com/v1", "https://api.openai.com/v1/chat/completions")]
    [InlineData("https://api.openai.com/v1/", "https://api.openai.com/v1/chat/completions")]
    [InlineData("https://api.openai.com/v1/chat/completions", "https://api.openai.com/v1/chat/completions")]
    [InlineData("https://openrouter.ai/api/v1", "https://openrouter.ai/api/v1/chat/completions")]
    [InlineData("http://localhost:11434", "http://localhost:11434/v1/chat/completions")]
    [InlineData("http://127.0.0.1:8080/v1", "http://127.0.0.1:8080/v1/chat/completions")]
    [InlineData("http://[::1]:11434/v1", "http://[::1]:11434/v1/chat/completions")]
    public void BuildOpenAiRequestUrl_ResolvesExpectedEndpoint(string input, string expected)
    {
        Assert.Equal(expected, AiClientService.BuildOpenAiRequestUrl(input));
    }

    [Theory]
    [InlineData("http://remote.example.com")]
    [InlineData("ftp://api.openai.com/v1")]
    [InlineData("javascript:alert(1)")]
    [InlineData("")]
    public void BuildOpenAiRequestUrl_RejectsInvalidEndpoint(string input)
    {
        Assert.Throws<ArgumentException>(() => AiClientService.BuildOpenAiRequestUrl(input));
    }

    [Theory]
    [InlineData(
        "https://generativelanguage.googleapis.com",
        "gemini-2.5-flash",
        "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent")]
    [InlineData(
        "https://generativelanguage.googleapis.com/",
        "gemini-2.5-flash",
        "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent")]
    [InlineData(
        "https://generativelanguage.googleapis.com/v1beta",
        "gemini-2.5-flash",
        "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent")]
    [InlineData(
        "https://generativelanguage.googleapis.com/v1beta/",
        "models/gemini-2.5-flash",
        "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent")]
    [InlineData(
        "https://generativelanguage.googleapis.com/v1",
        "gemini-2.5-flash",
        "https://generativelanguage.googleapis.com/v1/models/gemini-2.5-flash:generateContent")]
    [InlineData(
        "https://generativelanguage.googleapis.com/v1beta/models",
        "gemini-2.5-flash",
        "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent")]
    [InlineData(
        "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent",
        "gemini-2.5-flash",
        "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent")]
    public void BuildGeminiRequestUrl_ResolvesWithoutKeyInUrl(string endpoint, string model, string expected)
    {
        string result = AiClientService.BuildGeminiRequestUrl(endpoint, model);

        Assert.Equal(expected, result);
        Assert.DoesNotContain("key=", result, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("http://remote.example.com", "gemini-2.5-flash")]
    [InlineData("https://generativelanguage.googleapis.com?key=secret", "gemini-2.5-flash")]
    [InlineData("https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent?foo=1&KEY=secret", "gemini-2.5-flash")]
    [InlineData("https://generativelanguage.googleapis.com", "")]
    public void BuildGeminiRequestUrl_RejectsInvalidOrKeyedUrlOrEmptyModel(string endpoint, string model)
    {
        Assert.Throws<ArgumentException>(() => AiClientService.BuildGeminiRequestUrl(endpoint, model));
    }

    [Fact]
    public async Task SendChatAsync_OpenAi_SendsBearerHeaderTrimsHistoryTo12AndParsesReply()
    {
        var handler = new FakeHttpMessageHandler((_, body) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"choices":[{"message":{"role":"assistant","content":"Hai, aku di Dapur sekarang!"}}]}""",
                    Encoding.UTF8,
                    "application/json")
            });
        using var httpClient = new HttpClient(handler);
        var store = new InMemorySecretStore($"  {TestApiKey}  ");
        var service = new AiClientService(httpClient, store);

        var settings = AiSettings.CreateDefault() with
        {
            Provider = AiProviderKind.OpenAiCompatible,
            EndpointUrl = "https://api.openai.com",
            ModelName = "gpt-4o-mini",
            CharacterDisplayName = "Miko",
            SystemPrompt = "Kamu adalah Miko yang ramah."
        };
        var context = new AiHouseContext(FixedNow, RoomId.Kitchen, CharacterFsmState.Cook, settings);
        List<ChatMessageRecord> history = BuildHistory(20);
        history.Insert(15, new ChatMessageRecord(999, "starter", "system", "INJECTED_SYSTEM", FixedNow));

        AiResult<string> result = await service.SendChatAsync(context, history, "Halo Miko!");

        Assert.True(result.IsSuccess);
        Assert.Equal("Hai, aku di Dapur sekarang!", result.Value);
        Assert.Null(result.ErrorMessage);
        Assert.Null(httpClient.DefaultRequestHeaders.Authorization);

        CapturedRequest captured = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, captured.Method);
        Assert.Equal("https://api.openai.com/v1/chat/completions", captured.Uri.AbsoluteUri);
        Assert.Equal("Bearer", captured.AuthorizationScheme);
        Assert.Equal(TestApiKey, captured.AuthorizationParameter);
        Assert.Null(captured.GoogApiKeyHeader);

        using JsonDocument doc = JsonDocument.Parse(captured.Body);
        Assert.Equal("gpt-4o-mini", doc.RootElement.GetProperty("model").GetString());
        JsonElement messages = doc.RootElement.GetProperty("messages");
        Assert.Equal(1 + AiClientService.MaxContextMessages + 1, messages.GetArrayLength());

        string systemText = messages[0].GetProperty("content").GetString()!;
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Contains("Kamu adalah Miko yang ramah.", systemText);
        Assert.Contains("Miko", systemText);
        Assert.Contains("Dapur", systemText);
        Assert.Contains("Cook", systemText);
        Assert.Contains("14:35", systemText);
        Assert.DoesNotContain("INJECTED_SYSTEM", captured.Body);

        // Messages 1..20 -> trimmed to last 12: pesan-9..pesan-20.
        for (int i = 0; i < 12; i++)
        {
            int expectedNumber = i + 9;
            JsonElement item = messages[i + 1];
            string expectedRole = expectedNumber % 2 == 1 ? "user" : "assistant";
            Assert.Equal(expectedRole, item.GetProperty("role").GetString());
            Assert.Equal($"pesan-{expectedNumber}", item.GetProperty("content").GetString());
        }

        Assert.Equal("user", messages[13].GetProperty("role").GetString());
        Assert.Equal("Halo Miko!", messages[13].GetProperty("content").GetString());
    }

    [Fact]
    public async Task SendChatAsync_Gemini_UsesHeaderNotQueryStringMapsRolesAndParsesReply()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {
                      "candidates": [
                        {
                          "content": {
                            "parts": [
                              { "thought": true, "text": "catatan internal" },
                              { "text": "Aku lagi merapikan taman nih!" }
                            ]
                          }
                        }
                      ]
                    }
                    """,
                    Encoding.UTF8,
                    "application/json")
            });
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));

        var settings = AiSettings.CreateDefault() with
        {
            Provider = AiProviderKind.Gemini,
            EndpointUrl = "https://generativelanguage.googleapis.com",
            ModelName = "gemini-2.5-flash",
            CharacterDisplayName = "Nana",
            SystemPrompt = "Kamu adalah Nana yang tenang."
        };
        var context = new AiHouseContext(FixedNow, RoomId.Garden, CharacterFsmState.TendGarden, settings);
        List<ChatMessageRecord> history = BuildHistory(20);

        AiResult<string> result = await service.SendChatAsync(context, history, "Lagi ngapain?");

        Assert.True(result.IsSuccess);
        Assert.Equal("Aku lagi merapikan taman nih!", result.Value);

        CapturedRequest captured = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, captured.Method);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent",
            captured.Uri.AbsoluteUri);
        Assert.Equal(TestApiKey, captured.GoogApiKeyHeader);
        Assert.Null(captured.AuthorizationScheme);
        Assert.DoesNotContain(TestApiKey, captured.Uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("key=", captured.Uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase);

        using JsonDocument doc = JsonDocument.Parse(captured.Body);
        string sysText = doc.RootElement
            .GetProperty("systemInstruction")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString()!;
        Assert.Contains("Kamu adalah Nana yang tenang.", sysText);
        Assert.Contains("Taman", sysText);
        Assert.Contains("TendGarden", sysText);
        Assert.Contains("14:35", sysText);

        JsonElement contents = doc.RootElement.GetProperty("contents");
        Assert.Equal(13, contents.GetArrayLength());
        for (int i = 0; i < 12; i++)
        {
            int expectedNumber = i + 9;
            string expectedRole = expectedNumber % 2 == 1 ? "user" : "model";
            Assert.Equal(expectedRole, contents[i].GetProperty("role").GetString());
            Assert.Equal($"pesan-{expectedNumber}", contents[i].GetProperty("parts")[0].GetProperty("text").GetString());
        }

        Assert.Equal("user", contents[12].GetProperty("role").GetString());
        Assert.Equal("Lagi ngapain?", contents[12].GetProperty("parts")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task SendChatAsync_Gemini_DropsLeadingModelTurnsAndMergesConsecutiveSameRoleTurns()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"candidates":[{"content":{"parts":[{"text":"Siap!"}]}}]}""",
                    Encoding.UTF8,
                    "application/json")
            });
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));

        var settings = AiSettings.CreateDefault() with
        {
            Provider = AiProviderKind.Gemini,
            EndpointUrl = "https://generativelanguage.googleapis.com",
            ModelName = "gemini-2.5-flash"
        };
        var context = new AiHouseContext(FixedNow, RoomId.Bedroom, CharacterFsmState.Study, settings);
        List<ChatMessageRecord> history =
        [
            new(1, "starter", "assistant", "pembuka-model-1", FixedNow.AddMinutes(-5)),
            new(2, "starter", "assistant", "pembuka-model-2", FixedNow.AddMinutes(-4)),
            new(3, "starter", "user", "halo-1", FixedNow.AddMinutes(-3)),
            new(4, "starter", "user", "halo-2", FixedNow.AddMinutes(-2)),
            new(5, "starter", "assistant", "jawab-1", FixedNow.AddMinutes(-1)),
            new(6, "starter", "assistant", "jawab-2", FixedNow.AddSeconds(-30)),
            new(7, "starter", "user", "pertanyaan-1", FixedNow.AddSeconds(-10))
        ];

        AiResult<string> result = await service.SendChatAsync(context, history, "pertanyaan-2");

        Assert.True(result.IsSuccess);
        Assert.Equal("Siap!", result.Value);

        CapturedRequest captured = Assert.Single(handler.Requests);
        using JsonDocument doc = JsonDocument.Parse(captured.Body);
        JsonElement contents = doc.RootElement.GetProperty("contents");

        Assert.Equal(3, contents.GetArrayLength());
        Assert.Equal("user", contents[0].GetProperty("role").GetString());
        Assert.Equal("halo-1\n\nhalo-2", contents[0].GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal("model", contents[1].GetProperty("role").GetString());
        Assert.Equal("jawab-1\n\njawab-2", contents[1].GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal("user", contents[2].GetProperty("role").GetString());
        Assert.Equal("pertanyaan-1\n\npertanyaan-2", contents[2].GetProperty("parts")[0].GetProperty("text").GetString());
    }

    [Theory]
    [InlineData(9999, 30)]
    [InlineData(-50, 10)]
    public async Task GenerateTaskAsync_StripsMarkdownFenceAndClampsEasyCoins(int suggested, int expectedCoins)
    {
        string fencedJson = $$"""
            Tentu, ini saran task untukmu:
            ```json
            {
              "title": "Rapikan meja belajar",
              "description": "Bersihkan buku dan botol minum",
              "category": "Rumah",
              "difficulty": "easy",
              "suggested_coins": {{suggested}}
            }
            ```
            Semangat ya!
            """;

        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            string payload = JsonSerializer.Serialize(new
            {
                choices = new[] { new { message = new { role = "assistant", content = fencedJson } } }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            };
        });
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));

        var settings = AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var context = new AiHouseContext(FixedNow, RoomId.Bedroom, CharacterFsmState.Study, settings);

        AiResult<AiTaskDraft> result = await service.GenerateTaskAsync(context, "Bantu aku merapikan kamar");

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("Rapikan meja belajar", result.Value!.Title);
        Assert.Equal("Bersihkan buku dan botol minum", result.Value.Description);
        Assert.Equal("Rumah", result.Value.Category);
        Assert.Equal(TaskDifficulty.Easy, result.Value.Difficulty);
        Assert.Equal(expectedCoins, result.Value.ClampedCoins);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void ParseTaskDraft_AppliesDefaultsCaseInsensitiveDifficultyAndSafeJsonExtraction()
    {
        string raw = """
            Ini hasilnya:
            ```
            {"title": "Tulis ringkasan {bab 3}", "difficulty": "MeDiUm", "suggested_coins": 9999}
            ```
            Catatan tambahan: {tidak perlu dibaca}
            """;

        AiResult<AiTaskDraft> result = AiClientService.ParseTaskDraft(raw);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("Tulis ringkasan {bab 3}", result.Value!.Title);
        Assert.Equal(string.Empty, result.Value.Description);
        Assert.Equal("Umum", result.Value.Category);
        Assert.Equal(TaskDifficulty.Medium, result.Value.Difficulty);
        Assert.Equal(60, result.Value.ClampedCoins);
    }

    [Fact]
    public void ParseTaskDraft_DefaultsCoinsTo20AndHandlesOverflowAndHardClamp()
    {
        AiResult<AiTaskDraft> defaultCoins = AiClientService.ParseTaskDraft("""{"title":"Cek email"}""");
        Assert.True(defaultCoins.IsSuccess);
        Assert.Equal(20, defaultCoins.Value!.ClampedCoins);
        Assert.Equal(TaskDifficulty.Easy, defaultCoins.Value.Difficulty);

        AiResult<AiTaskDraft> overflow = AiClientService.ParseTaskDraft(
            """{"title":"Rilis fitur","difficulty":"HARD","suggested_coins":999999999999}""");
        Assert.True(overflow.IsSuccess);
        Assert.Equal(TaskDifficulty.Hard, overflow.Value!.Difficulty);
        Assert.Equal(100, overflow.Value.ClampedCoins);

        AiResult<AiTaskDraft> underflow = AiClientService.ParseTaskDraft(
            """{"title":"Olahraga","difficulty":"hard","suggested_coins":-999999999999}""");
        Assert.True(underflow.IsSuccess);
        Assert.Equal(50, underflow.Value!.ClampedCoins);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Maaf, saya tidak bisa membuat JSON hari ini.")]
    [InlineData("""{"description":"tanpa judul","difficulty":"easy","suggested_coins":15}""")]
    [InlineData("""{"title":"   ","suggested_coins":15}""")]
    [InlineData("""[{"title":"bukan objek"}]""")]
    [InlineData("""{"title": "rusak""" )]
    public void ParseTaskDraft_RejectsMissingTitleOrNonJsonWithFriendlyMessage(string raw)
    {
        AiResult<AiTaskDraft> result = AiClientService.ParseTaskDraft(raw);

        Assert.False(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Fact]
    public async Task TestConnectionAsync_SucceedsForGeminiAndOpenAi()
    {
        var handler = new FakeHttpMessageHandler((req, _) =>
        {
            string body = req.RequestUri!.AbsoluteUri.Contains("googleapis.com", StringComparison.OrdinalIgnoreCase)
                ? """{"candidates":[{"content":{"parts":[{"text":"OK"}]}}]}"""
                : """{"choices":[{"message":{"content":"OK"}}]}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        });
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));

        var geminiSettings = AiSettings.CreateDefault() with
        {
            Provider = AiProviderKind.Gemini,
            EndpointUrl = "https://generativelanguage.googleapis.com",
            ModelName = "gemini-2.5-flash"
        };
        AiResult<string> geminiResult = await service.TestConnectionAsync(geminiSettings);
        Assert.True(geminiResult.IsSuccess);
        Assert.Equal("OK", geminiResult.Value);

        var openAiSettings = AiSettings.CreateDefault() with
        {
            Provider = AiProviderKind.OpenAiCompatible,
            EndpointUrl = "http://localhost:11434",
            ModelName = "llama3"
        };
        AiResult<string> openAiResult = await service.TestConnectionAsync(openAiSettings);
        Assert.True(openAiResult.IsSuccess);
        Assert.Equal("OK", openAiResult.Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SendChatAsync_WhenApiKeyMissing_FailsWithoutSendingHttp(string storedKey)
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("Should not call HTTP"));
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(storedKey));
        var settings = AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var context = new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, settings);

        AiResult<string> result = await service.SendChatAsync(context, [], "Halo");

        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SendChatAsync_WhenEndpointInvalid_FailsWithoutSendingHttp()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("Should not call HTTP"));
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));
        var settings = AiSettings.CreateDefault() with
        {
            EndpointUrl = "http://remote.example.com",
            ModelName = "gpt-4o-mini"
        };
        var context = new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, settings);

        AiResult<string> result = await service.SendChatAsync(context, [], "Halo");

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(TestApiKey, result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task SendChatAsync_WhenGeminiEndpointContainsQueryKey_FailsWithoutSendingHttpAndRedacts()
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("Should not call HTTP"));
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));
        var settings = AiSettings.CreateDefault() with
        {
            Provider = AiProviderKind.Gemini,
            EndpointUrl = $"https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent?key={TestApiKey}",
            ModelName = "gemini-2.5-flash"
        };
        var context = new AiHouseContext(FixedNow, RoomId.Bedroom, CharacterFsmState.Idle, settings);

        AiResult<string> result = await service.SendChatAsync(context, [], "Halo");

        Assert.False(result.IsSuccess);
        Assert.Contains("x-goog-api-key", result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(TestApiKey, result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task SendChatAsync_OnHttpErrors_ReturnsIndonesianErrorAndRedactsKeyEvenAcrossTruncation(HttpStatusCode statusCode)
    {
        // "invalid key " + key straddles the 240-char error detail truncation cut.
        string padding = new('x', 220);
        string bodyWithKeyAtBoundary = $"{{\"error\":{{\"message\":\"{padding} invalid key {TestApiKey}\"}}}}";

        var handler = new FakeHttpMessageHandler((_, _) =>
            new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(bodyWithKeyAtBoundary, Encoding.UTF8, "application/json")
            });
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));
        var settings = AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var context = new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, settings);

        AiResult<string> result = await service.SendChatAsync(context, [], "Halo");

        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.Contains(((int)statusCode).ToString(), result.ErrorMessage!);
        Assert.DoesNotContain(TestApiKey, result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(TestApiKey[..12], result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SendChatAsync_WhenModelNameMissingOrResponseMalformed_ReturnsFriendlyError()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("not-json", Encoding.UTF8, "application/json")
            });
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));

        var missingModel = AiSettings.CreateDefault() with { ModelName = "   " };
        var missingModelResult = await service.SendChatAsync(
            new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, missingModel),
            [],
            "Halo");
        Assert.False(missingModelResult.IsSuccess);
        Assert.Empty(handler.Requests);

        var validSettings = AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var malformedResult = await service.SendChatAsync(
            new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, validSettings),
            [],
            "Halo");
        Assert.False(malformedResult.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(malformedResult.ErrorMessage));
    }

    [Fact]
    public async Task SendChatAsync_OnOfflineHttpRequestException_RedactsRawApiKey()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            throw new HttpRequestException($"Connection refused while using key {TestApiKey}"));
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));
        var settings = AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var context = new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, settings);

        AiResult<string> result = await service.SendChatAsync(context, [], "Halo");

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(TestApiKey, result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", result.ErrorMessage!);
    }

    [Fact]
    public async Task SendChatAsync_WhenCancelledByCaller_ReturnsFailureResult()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            throw new OperationCanceledException("canceled"));
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));
        var settings = AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var context = new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, settings);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        AiResult<string> result = await service.SendChatAsync(context, [], "Halo", cts.Token);

        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
    }

    [Theory]
    [InlineData(AiProviderKind.OpenAiCompatible, "sk-bad key-123")]
    [InlineData(AiProviderKind.OpenAiCompatible, "sk-bad\r\nkey-123")]
    [InlineData(AiProviderKind.Gemini, "AIza-bad key-123")]
    [InlineData(AiProviderKind.Gemini, "AIza-bad\nkey-123")]
    [InlineData(AiProviderKind.OpenAiCompatible, "sk-nonascii-\u00e9")]
    public async Task SendChatAsync_WhenApiKeyHasInvalidHeaderChars_FailsWithoutHttpAndWithoutLeak(
        AiProviderKind provider,
        string malformedKey)
    {
        var handler = new FakeHttpMessageHandler((_, _) => throw new InvalidOperationException("Should not call HTTP"));
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(malformedKey));
        AiSettings settings = provider == AiProviderKind.Gemini
            ? AiSettings.CreateDefault() with
            {
                Provider = AiProviderKind.Gemini,
                EndpointUrl = "https://generativelanguage.googleapis.com",
                ModelName = "gemini-2.5-flash"
            }
            : AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var context = new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, settings);

        AiResult<string> result = await service.SendChatAsync(context, [], "Halo");

        Assert.False(result.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        Assert.DoesNotContain(malformedKey, result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bad", result.ErrorMessage!, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData(AiProviderKind.OpenAiCompatible, "[]")]
    [InlineData(AiProviderKind.OpenAiCompatible, "null")]
    [InlineData(AiProviderKind.OpenAiCompatible, """{"choices":[null]}""")]
    [InlineData(AiProviderKind.OpenAiCompatible, """{"choices":[{"message":null}]}""")]
    [InlineData(AiProviderKind.Gemini, "[]")]
    [InlineData(AiProviderKind.Gemini, "null")]
    [InlineData(AiProviderKind.Gemini, """{"promptFeedback":"bad"}""")]
    [InlineData(AiProviderKind.Gemini, """{"candidates":[null]}""")]
    [InlineData(AiProviderKind.Gemini, """{"candidates":[{"content":null}]}""")]
    [InlineData(AiProviderKind.Gemini, """{"candidates":[{"content":{"parts":[null,"text",{"text":"ok"}]}}]}""")]
    public async Task SendChatAsync_OnUnexpectedJsonShapes_DoesNotThrow(
        AiProviderKind provider,
        string responseJson)
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
            });
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));
        AiSettings settings = provider == AiProviderKind.Gemini
            ? AiSettings.CreateDefault() with
            {
                Provider = AiProviderKind.Gemini,
                EndpointUrl = "https://generativelanguage.googleapis.com",
                ModelName = "gemini-2.5-flash"
            }
            : AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var context = new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, settings);

        AiResult<string> result = await service.SendChatAsync(context, [], "Halo");

        if (responseJson.Contains("\"ok\"", StringComparison.Ordinal))
        {
            Assert.True(result.IsSuccess);
            Assert.Equal("ok", result.Value);
        }
        else
        {
            Assert.False(result.IsSuccess);
            Assert.False(string.IsNullOrWhiteSpace(result.ErrorMessage));
        }
    }

    [Fact]
    public async Task SendChatAsync_WhenSuccessResponseExceeds4Mb_FailsCleanly()
    {
        var handler = new FakeHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new OversizedResponseContent(AiClientService.MaxResponseBytes + 1024)
            });
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));
        var settings = AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var context = new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, settings);

        AiResult<string> result = await service.SendChatAsync(context, [], "Halo");

        Assert.False(result.IsSuccess);
        Assert.Contains("4 MB", result.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendChatAsync_WhenErrorResponseExceeds256Kb_TruncatesAndRedactsKey()
    {
        string body = $"Unauthorized {TestApiKey} " + new string('E', 300 * 1024);
        var handler = new FakeHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent(body, Encoding.UTF8, "text/plain")
            });
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));
        var settings = AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var context = new AiHouseContext(FixedNow, RoomId.Living, CharacterFsmState.Idle, settings);

        AiResult<string> result = await service.SendChatAsync(context, [], "Halo");

        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(TestApiKey, result.ErrorMessage ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[REDACTED]", result.ErrorMessage ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SendChatAsync_AndGenerateTaskAsync_IncludeRichHouseContextInSystemPrompts()
    {
        var handler = new FakeHttpMessageHandler((req, body) =>
        {
            string reply = body.Contains("objek JSON valid", StringComparison.Ordinal)
                ? """{"choices":[{"message":{"role":"assistant","content":"{\"title\":\"Baca bab 4\",\"description\":\"Fokus 25 menit\",\"category\":\"Belajar\",\"difficulty\":\"easy\",\"suggested_coins\":15}"}}]}"""
                : """{"choices":[{"message":{"role":"assistant","content":"Semangat belajarnya ya!"}}]}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(reply, Encoding.UTF8, "application/json")
            };
        });
        using var httpClient = new HttpClient(handler);
        var service = new AiClientService(httpClient, new InMemorySecretStore(TestApiKey));

        var settings = AiSettings.CreateDefault() with { ModelName = "gpt-4o-mini" };
        var context = new AiHouseContext(
            FixedNow,
            RoomId.Bedroom,
            CharacterFsmState.Study,
            settings,
            TodayFocusMinutes: 75,
            CoinBalance: 240,
            PendingTasksSummary: "Rapikan meja, Kirim laporan",
            BondLevel: 4,
            StreakDays: 6,
            RecentBooksSummary: "Atomic Habits");

        AiResult<string> chatResult = await service.SendChatAsync(context, [], "Halo!");
        Assert.True(chatResult.IsSuccess);

        AiResult<AiTaskDraft> taskResult = await service.GenerateTaskAsync(context, "Beri saran belajar");
        Assert.True(taskResult.IsSuccess);

        Assert.Equal(2, handler.Requests.Count);
        using JsonDocument chatDoc = JsonDocument.Parse(handler.Requests[0].Body);
        string chatSystem = chatDoc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
        Assert.Contains("75 menit", chatSystem);
        Assert.Contains("240", chatSystem);
        Assert.Contains("4", chatSystem);
        Assert.Contains("6 hari", chatSystem);
        Assert.Contains("Rapikan meja, Kirim laporan", chatSystem);
        Assert.Contains("Atomic Habits", chatSystem);

        using JsonDocument taskDoc = JsonDocument.Parse(handler.Requests[1].Body);
        string taskSystem = taskDoc.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
        Assert.Contains("Rapikan meja, Kirim laporan", taskSystem);
        Assert.Contains("duplikat", taskSystem, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class OversizedResponseContent(int totalBytes) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            byte[] chunk = new byte[64 * 1024];
            Array.Fill(chunk, (byte)'x');
            int remaining = totalBytes;
            while (remaining > 0)
            {
                int toWrite = Math.Min(chunk.Length, remaining);
                await stream.WriteAsync(chunk.AsMemory(0, toWrite));
                remaining -= toWrite;
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static List<ChatMessageRecord> BuildHistory(int count)
    {
        var list = new List<ChatMessageRecord>(count);
        for (int i = 1; i <= count; i++)
        {
            string role = i % 2 == 1 ? "user" : "assistant";
            list.Add(new ChatMessageRecord(i, "starter", role, $"pesan-{i}", FixedNow.AddMinutes(i - count)));
        }

        return list;
    }

    private sealed class InMemorySecretStore(string? secret) : ISecretStore
    {
        public bool HasSecret => !string.IsNullOrEmpty(secret);
        public string? Load() => secret;
        public void Save(string value) => secret = value;
        public void Delete() => secret = null;
    }

    private sealed record CapturedRequest(
        HttpMethod Method,
        Uri Uri,
        string? AuthorizationScheme,
        string? AuthorizationParameter,
        string? GoogApiKeyHeader,
        string Body);

    private sealed class FakeHttpMessageHandler(
        Func<HttpRequestMessage, string, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);

            string? googApiKey = request.Headers.TryGetValues("x-goog-api-key", out IEnumerable<string>? values)
                ? values.FirstOrDefault()
                : null;

            Requests.Add(new CapturedRequest(
                request.Method,
                request.RequestUri!,
                request.Headers.Authorization?.Scheme,
                request.Headers.Authorization?.Parameter,
                googApiKey,
                body));

            return responder(request, body);
        }
    }
}
