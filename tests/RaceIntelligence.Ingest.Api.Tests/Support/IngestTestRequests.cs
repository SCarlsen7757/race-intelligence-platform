using System.Globalization;
using System.Net.Http.Json;
using Npgsql;

namespace RaceIntelligence.Ingest.Api.Tests.Support;

internal static class IngestTestRequests
{
    internal static async Task<HttpResponseMessage> PostAsync<T>(this AspireAppFixture fixture, string path, T body)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        message.Headers.Add("X-Api-Key", AspireAppFixture.ApiKey);
        return await fixture.ApiClient.SendAsync(message, TestContext.Current.CancellationToken);
    }

    /// <summary>Opens the Aspire database for storage assertions outside the HTTP contract.</summary>
    internal static async Task<NpgsqlConnection> OpenDatabaseAsync(this AspireAppFixture fixture)
    {
        var connectionString = await fixture.GetConnectionStringAsync("raceintel", TestContext.Current.CancellationToken)
            ?? throw new InvalidOperationException("The 'raceintel' connection string could not be resolved from the AppHost.");

        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        return connection;
    }

    /// <summary>
    /// Runs a single-value query that is expected to match a row, and fails loudly if it does not.
    /// </summary>
    /// <remarks>
    /// <see cref="NpgsqlCommand.ExecuteScalarAsync(CancellationToken)"/> returns <see langword="null"/>
    /// when no row matched but <see cref="DBNull"/> when a row matched and the column was null —
    /// two very different outcomes that <c>Convert.ToInt32</c> flattens to the same <c>0</c>. Without
    /// this guard an assertion like <c>ShouldBe(0)</c> passes just as happily when the session was
    /// never inserted at all, which is precisely the failure these tests exist to catch.
    /// </remarks>
    internal static async Task<object> ScalarAsync(NpgsqlConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken)
            ?? throw new InvalidOperationException($"Expected a row, but no row matched: {sql}");
    }

    internal static async Task<long> CountAsync(NpgsqlConnection connection, string sql, params (string Name, object? Value)[] parameters) =>
        Convert.ToInt64(await ScalarAsync(connection, sql, parameters), CultureInfo.InvariantCulture);
}
