using Azure.Data.Tables;
using Azure.Storage.Queues;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OrdersApp.Risk;
using OrdersApp.Services;

var storage = Environment.GetEnvironmentVariable("AzureWebJobsStorage")
    ?? throw new InvalidOperationException("AzureWebJobsStorage is not configured.");

var host = new HostBuilder()
    .ConfigureFunctionsWebApplication()
    .ConfigureServices(services =>
{
services.AddApplicationInsightsTelemetryWorkerService().ConfigureFunctionsApplicationInsights();
services.AddSingleton(_ => new TableServiceClient(storage));
services.AddSingleton(RiskOptions.FromEnvironment());
services.AddSingleton<IRiskScorer, RuleBasedRiskScorer>();
services.AddSingleton<ICustomerHistory, TableCustomerHistory>();
services.AddSingleton(_ =>
{
    // The Functions queue trigger expects Base64-encoded messages.
    var client = new QueueClient(storage, StorageNames.OrdersQueue,
        new QueueClientOptions { MessageEncoding = QueueMessageEncoding.Base64 });
    client.CreateIfNotExists();
    return client;
});
})
    .Build();

host.Run();
