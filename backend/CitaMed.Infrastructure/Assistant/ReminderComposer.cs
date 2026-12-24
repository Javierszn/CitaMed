using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CitaMed.Application;
using Microsoft.Extensions.Configuration;

namespace CitaMed.Infrastructure.Assistant;

public sealed class ReminderComposer(HttpClient client, IConfiguration configuration) : IReminderComposer
{
    // The provider receives this fixed prompt only. No user message, contact or clinic data is sent.
    private const string Prompt = "Redacta una sola frase cortés en español de México pidiendo confirmar la asistencia " +
        "a una cita. Máximo 20 palabras, sin nombres, datos, recomendaciones médicas, enlaces ni formato.";

    public async Task<string?> CourtesyLineAsync(CancellationToken ct)
    {
        var provider = configuration["Assistant:Provider"]?.ToLowerInvariant();
        var key = configuration["Assistant:ApiKey"];
        var model = configuration["Assistant:Model"];
        if (provider is not ("gemini" or "openai") || string.IsNullOrWhiteSpace(key) ||
            string.IsNullOrWhiteSpace(model) || !model.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            return null;

        using var request = provider == "gemini"
            ? new HttpRequestMessage(HttpMethod.Post, $"https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent")
            : new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions");
        if (provider == "gemini")
        {
            request.Headers.Add("x-goog-api-key", key);
            request.Content = JsonContent.Create(new { contents = new[] { new { parts = new[] { new { text = Prompt } } } },
                generationConfig = new { maxOutputTokens = 128 } });
        }
        else
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            request.Content = JsonContent.Create(new { model, messages = new[] { new { role = "user", content = Prompt } },
                store = false, max_completion_tokens = 128 });
        }

        try
        {
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                return null;
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            var text = provider == "gemini"
                ? json.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString()
                : json.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            var line = text?.Trim();
            return line is { Length: > 0 and <= 180 } && line.All(c => char.IsLetter(c) || c is ' ' or ',' or '.' or '¡' or '!' or '¿' or '?')
                ? line : null;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            (ex is HttpRequestException or JsonException or TaskCanceledException or KeyNotFoundException
                or InvalidOperationException or IndexOutOfRangeException))
        {
            return null;
        }
    }
}
