using System.Net.Http.Json;
using Ledger.Core.Abstractions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Ledger.Tests.Integration;

internal static class LedgerApi
{
    public static WebApplicationFactory<Program> With(IAdjustmentRepository repository) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton(repository)));

    public static async Task<HttpResponseMessage[]> PostConcurrentlyAsync(HttpClient client, object body, int count)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(0, count)
            .Select(_ => Task.Run(async () =>
            {
                await gate.Task;
                return await client.PostAsJsonAsync("/ledger/adjustments", body);
            }))
            .ToArray();

        gate.SetResult();
        return await Task.WhenAll(requests);
    }
}

public sealed class BeforeFixDemoFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "LEDGER_DEMO_BEFORE_FIX";

    public BeforeFixDemoFactAttribute()
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) != "1")
            Skip = $"Demonstrates the pre-fix bug and is expected to fail. Set {EnvironmentVariable}=1 to run it.";
    }
}
