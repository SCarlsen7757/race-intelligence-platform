using System.Globalization;
using System.Net.Http.Json;
using Npgsql;
using RaceIntelligence.Identity.Client;

namespace RaceIntelligence.Ingest.Api.Tests.Support;

internal static class IngestTestRequests
{
    internal static async Task<HttpResponseMessage> PostAsync<T>(
        this AspireAppFixture fixture, string path, T body, string apiKey = AspireAppFixture.ApiKey) =>
        await fixture.SendAsync(HttpMethod.Post, path, body, apiKey);

    internal static async Task<HttpResponseMessage> SendAsync<T>(
        this AspireAppFixture fixture, HttpMethod method, string path, T body, string apiKey)
    {
        using var message = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
        message.Headers.Add(CollectorKeyFormat.HeaderName, apiKey);
        return await fixture.ApiClient.SendAsync(message, TestContext.Current.CancellationToken);
    }

    /// <summary>Adds a driver the way the admin portal does, and returns their collector key.</summary>
    internal static async Task<string> AddDriverAsync(this AspireAppFixture fixture, bool mayUpload = true, string? account = null)
    {
        var key = CollectorKeyFormat.Create();
        await using var identity = await fixture.OpenDatabaseAsync("identity");
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO person (id, display_name, created_at) VALUES (@id, 'Another driver', now());
            INSERT INTO collector_key (id, person_id, label, digest, created_at) VALUES (@id, @id, 'Test', @digest, now());
            INSERT INTO upload_permission (person_id, sim_key, created_at) SELECT @id, 'raceroom', now() WHERE @mayUpload;
            INSERT INTO person_sim_alias (id, person_id, sim_key, sim_driver_id, created_at)
                SELECT @id, @id, 'raceroom', @account, now() WHERE @account IS NOT NULL;
            """,
            identity);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("digest", CollectorKeyFormat.Digest(key));
        command.Parameters.AddWithValue("mayUpload", mayUpload);
        command.Parameters.Add(new NpgsqlParameter("account", NpgsqlTypes.NpgsqlDbType.Text) { Value = (object?)account ?? DBNull.Value });
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        return key;
    }

    /// <summary>Opens an Aspire database, for what the HTTP contract cannot show or set up.</summary>
    internal static async Task<NpgsqlConnection> OpenDatabaseAsync(this AspireAppFixture fixture, string name = "raceintel")
    {
        var connectionString = await fixture.GetConnectionStringAsync(name, TestContext.Current.CancellationToken)
            ?? throw new InvalidOperationException($"The '{name}' connection string could not be resolved from the AppHost.");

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
