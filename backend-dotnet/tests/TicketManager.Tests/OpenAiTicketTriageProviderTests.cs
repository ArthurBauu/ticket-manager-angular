using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TicketManager.Domain.Tickets;
using TicketManager.Infrastructure.AI;

namespace TicketManager.Tests;

public sealed class OpenAiCompatibleTicketTriageProviderTests
{
    // Simule une réponse JSON valide et vérifie la clé envoyée ainsi que l'interprétation du classement.
    [Fact]
    public async Task ParsesStructuredProviderResponse()
    {
        var handler = new StubHandler((request, _) =>
        {
            Assert.Equal("test-key", request.Headers.Authorization?.Parameter);

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"choices":[{"message":{"content":"{\"suggestedPriority\":\"high\",\"urgency\":\"critical\",\"category\":\"availability\",\"rationale\":\"The service is down.\",\"confidence\":0.91}"}}]}""",
                    Encoding.UTF8,
                    "application/json"),
            });
        });
        var provider = CreateProvider(handler, "test-key");

        var result = await provider.ClassifyAsync("Service unavailable", "The application is down", CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(TicketPriority.High, result.SuggestedPriority);
        Assert.Equal(TicketUrgency.Critical, result.Urgency);
        Assert.Equal("availability", result.Category);
        Assert.Equal(0.91m, result.Confidence);
    }

    [Fact]
    public async Task SendsTicketTextAndConfidenceInstructions()
    {
        var handler = new StubHandler(async (request, cancellationToken) =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var messages = body.RootElement.GetProperty("messages");
            var prompt = messages[0].GetProperty("content").GetString();
            Assert.NotNull(prompt);
            Assert.Contains("ticket's title and description", prompt);
            Assert.Contains("information is missing, vague", prompt);
            Assert.Contains("do not infer", prompt);
            Assert.Contains("severity of the issue as confidence", prompt);
            Assert.Contains("understandable and informative", prompt);
            Assert.Contains("random characters or unintelligible", prompt);
            Assert.Contains("use very low confidence (0 to 0.2)", prompt);
            Assert.Contains("do not claim to verify whether the reported facts are true", prompt);

            using var ticket = JsonDocument.Parse(messages[1].GetProperty("content").GetString()!);
            Assert.Equal("Connexion impossible", ticket.RootElement.GetProperty("title").GetString());
            Assert.Equal("Un compte concerné", ticket.RootElement.GetProperty("description").GetString());

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"choices":[{"message":{"content":"{\"suggestedPriority\":\"medium\",\"urgency\":\"normal\",\"category\":\"Compte\",\"rationale\":\"Un compte est concerné.\",\"confidence\":0.72}"}}]}""",
                    Encoding.UTF8,
                    "application/json"),
            };
        });
        var provider = CreateProvider(handler, "test-key");

        var result = await provider.ClassifyAsync("Connexion impossible", "Un compte concerné", CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(0.72m, result.Confidence);
    }

    // Simule un JSON incomplet et vérifie que le tri est déclaré indisponible plutôt que de lever une erreur.
    [Fact]
    public async Task IncompleteJsonReturnsUnavailableInsteadOfThrowing()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"choices":[{"message":{"content":"{\"suggestedPriority\":\"high\"}"}}]}""",
                Encoding.UTF8,
                "application/json"),
        }));
        var provider = CreateProvider(handler, "test-key");

        var result = await provider.ClassifyAsync("Login issue", "Cannot log in", CancellationToken.None);

        Assert.Null(result);
    }

    // Vérifie que l'absence de clé rend le tri indisponible sans envoyer de requête HTTP.
    [Fact]
    public async Task MissingApiKeyDoesNotSendARequest()
    {
        var handler = new StubHandler((_, _) => throw new InvalidOperationException("The handler should not be called."));
        var provider = CreateProvider(handler, null);

        var result = await provider.ClassifyAsync("Login issue", "Cannot log in", CancellationToken.None);

        Assert.Null(result);
    }

    // Simule un délai dépassé du fournisseur et vérifie que le tri devient indisponible.
    [Fact]
    public async Task ProviderTimeoutReturnsUnavailableInsteadOfThrowing()
    {
        var handler = new StubHandler((_, _) => Task.FromException<HttpResponseMessage>(new TaskCanceledException("Provider timeout")));
        var provider = CreateProvider(handler, "test-key");

        var result = await provider.ClassifyAsync("Login issue", "Cannot log in", CancellationToken.None);

        Assert.Null(result);
    }

    // Simule une erreur temporaire puis une réponse valide pour vérifier la nouvelle tentative.
    [Fact]
    public async Task TransientProviderFailureRetriesAndCanSucceed()
    {
        var attempts = 0;
        var handler = new StubHandler((_, _) =>
        {
            attempts++;

            if (attempts == 1)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"choices":[{"message":{"content":"{\"suggestedPriority\":\"medium\",\"urgency\":\"normal\",\"category\":\"account\",\"rationale\":\"A single account is affected.\",\"confidence\":0.72}"}}]}""",
                    Encoding.UTF8,
                    "application/json"),
            });
        });
        var provider = CreateProvider(handler, "test-key");

        var result = await provider.ClassifyAsync("Account issue", "One user cannot sign in", CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(2, attempts);
        Assert.Equal(TicketUrgency.Normal, result.Urgency);
    }

    private static OpenAiCompatibleTicketTriageProvider CreateProvider(HttpMessageHandler handler, string? apiKey)
    {
        var values = new Dictionary<string, string?>
        {
            ["LLM_API_KEY"] = apiKey,
            ["LLM_MODEL"] = "test-model",
            ["LLM_BASE_URL"] = "https://llm.example.test/v1/chat/completions",
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new OpenAiCompatibleTicketTriageProvider(
            new HttpClient(handler),
            configuration,
            NullLogger<OpenAiCompatibleTicketTriageProvider>.Instance);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return send(request, cancellationToken);
        }
    }
}