using System.Net;
using System.Text.Json;
using CitaMed.Infrastructure.Assistant;
using FluentAssertions;
using Microsoft.Extensions.Configuration;

namespace CitaMed.Tests;

public sealed class ReminderComposerTests
{
    [Theory]
    [InlineData("Gemini", "generativelanguage.googleapis.com",
        """{"candidates":[{"content":{"parts":[{"text":"Por favor, confirma tu asistencia."}]}}]}""")]
    [InlineData("OpenAI", "api.openai.com",
        """{"choices":[{"message":{"content":"Por favor, confirma tu asistencia."}}]}""")]
    public async Task OptionalProviderReceivesOnlyTheFixedCourtesyPrompt(string provider, string host, string payload)
    {
        using var handler = new FakeProvider(payload);
        using var client = new HttpClient(handler);
        var composer = new ReminderComposer(client, Configuration(provider, "test-key"));

        (await composer.CourtesyLineAsync(CancellationToken.None)).Should().Be("Por favor, confirma tu asistencia.");
        handler.Host.Should().Be(host);
        using var body = JsonDocument.Parse(handler.Body!);
        var prompt = provider == "Gemini"
            ? body.RootElement.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()
            : body.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
        prompt.Should().StartWith("Redacta una sola frase cortés").And.NotContain("Clínica Médica Lomas SLP");
    }

    [Fact]
    public async Task MissingKeyKeepsTheLocalModeWithoutANetworkRequest()
    {
        using var handler = new FakeProvider("{}");
        using var client = new HttpClient(handler);
        var composer = new ReminderComposer(client, Configuration("OpenAI", null));

        (await composer.CourtesyLineAsync(CancellationToken.None)).Should().BeNull();
        handler.Host.Should().BeNull();
    }

    private static IConfiguration Configuration(string provider, string? key) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Assistant:Provider"] = provider,
            ["Assistant:ApiKey"] = key,
            ["Assistant:Model"] = "test-model"
        }).Build();

    private sealed class FakeProvider(string payload) : HttpMessageHandler
    {
        public string? Host { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Host = request.RequestUri?.Host;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) };
        }
    }
}
