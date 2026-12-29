using Dapr.AI.Conversation;
using Dapr.AI.Conversation.ConversationRoles;
using System.Text.Json;
using WorkerConsumer.Tracing;

namespace WorkerDaprTestConversation;

public class Worker(ILogger<Worker> logger, IConfiguration configuration,
#pragma warning disable DAPR_CONVERSATION // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.
    DaprConversationClient conversationClient) : BackgroundService
#pragma warning restore DAPR_CONVERSATION // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.
{
    private readonly string[] TECNOLOGIAS = { "C#", ".NET", "Dapr", "OpenTelemetry", "Grafana", "Grafana Tempo", "Grafana Loki", "Kubernetes", "Microsoft Azure", "Azure Kubernetes Service" };
    private readonly double TEMPERATURE = 1.0;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string conversationComponentId = configuration["Dapr:ConversationComponentId"]!;
        int waitingInSeconds = Convert.ToInt32(configuration["WaitingInSeconds"]);
        int contador = 0;
        var jsonSerializerOptions = new JsonSerializerOptions() { WriteIndented = true };
        while (!stoppingToken.IsCancellationRequested)
        {
            using var activityTest = OpenTelemetryExtensions.ActivitySource!
                .StartActivity("TestarConversationDapr")!;
            activityTest.SetTag("dapr.conversation.component.id", conversationComponentId);

            var question = $"Explique em poucas palavras o que e {TECNOLOGIAS[contador]}.";
            activityTest.SetTag("dapr.conversation.question", question);
            logger.LogInformation($"Pergunta que sera enviada para a IA: {question}");
            logger.LogInformation($"Enviando mensagem para o componente: {conversationComponentId}");
            var response = await conversationClient.ConverseAsync(
                [
                    new ConversationInput(
                        new List<IConversationMessage>
                        {
                            new UserMessage
                            {
                                Name = "Test User",
                                Content =
                                [
                                    new MessageContent(question)
                                ]
                            }
                        }
                    )
                ],
                new ConversationOptions(conversationComponentId) { Temperature = TEMPERATURE }
            );

            int responseNumber = 0;
            logger.LogInformation("Respostas geradas:");
            foreach (var resp in response.Outputs)
            {
                logger.LogInformation($"* {resp.GetType().FullName}.Outputs[{responseNumber++}]");

                using var activityOutput = OpenTelemetryExtensions.ActivitySource!
                    .StartActivity($"TestarConversationDapr-OutputAnalysis-{responseNumber:00}")!;
                activityOutput.SetTag("gen_ai.operation.name", "dapr-conversation-tests");
                activityOutput.SetTag("gen_ai.response.model", resp.Model);
                activityOutput.SetTag("gen_ai.request.temperature", TEMPERATURE);
                activityOutput.SetTag("gen_ai.provider.name", GenAIProviderName(conversationComponentId));
                activityOutput.SetTag(
                    "gen_ai.input.messages",
                    JsonSerializer.Serialize(new[]
                        {
                            new
                            {
                                role = "user",
                                parts = new[]
                                {
                                    new
                                    {
                                        type = "text",
                                        content = question
                                    }
                                }
                            }
                        }));

                logger.LogInformation($"Model: {resp.Model}");
                logger.LogInformation("Conteudo:");
                logger.LogInformation(JsonSerializer.Serialize(resp, jsonSerializerOptions));

                if (resp.Usage is not null)
                {
                    var usage = resp.Usage;
                    activityOutput.SetTag("gen_ai.usage.input_tokens",usage.PromptTokens);
                    activityOutput.SetTag("gen_ai.usage.output_tokens", usage.CompletionTokens);
                    logger.LogInformation(
                        "Token Usage: Input={InputTokens}, Output={OutputTokens}, Total={TotalTokens}",
                        usage.PromptTokens,
                        usage.CompletionTokens,
                        usage.TotalTokens);
                }
                else
                {
                    logger.LogWarning("O provedor não retornou informações de consumo de tokens.");
                }

                int choiceNumber = 0;
                foreach (var choice in resp.Choices)
                {
                    logger.LogInformation($"{resp.GetType().FullName}.Choices[{choiceNumber++}].Message:");
                    logger.LogInformation(choice.Message.Content);
                    activityOutput.SetTag(
                        "gen_ai.output.messages",
                        JsonSerializer.Serialize(new[]
                            {
                                new
                                {
                                    role = "assistant",
                                    parts = new[]
                                    {
                                        new
                                        {
                                            type = "text",
                                            content = choice.Message.Content
                                        }
                                    }
                                }
                            }));
                    if (choice.FinishReason is not null)
                    {
                        activityOutput.SetTag(
                            "gen_ai.response.finish_reasons",
                            JsonSerializer.Serialize(
                                new[] { choice.FinishReason }));
                    }
                }
                activityOutput.Stop();
            }

            contador++;
            if (contador == TECNOLOGIAS.Length)
                contador = 0;
            activityTest.Stop();

            logger.LogInformation(
                $"Execucao concluida em: {DateTime.UtcNow.AddHours(-3):yyyy-MM-dd HH:mm:ss}");
            await Task.Delay(1000 * waitingInSeconds, stoppingToken);
        }
    }

    private string? GenAIProviderName(string conversationComponentId)
    {
        switch (conversationComponentId)
        {
            case "foundry-llm":
                return "azure.ai.openai";
            case "anthropic-llm":
                return "anthropic";
            case "anthropic2-llm":
                return "anthropic";
            default:
                return null;
        }
    }
}