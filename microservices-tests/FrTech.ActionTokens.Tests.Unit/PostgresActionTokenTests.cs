using ActionTokens.Application.Handlers;
using ActionTokens.Contracts;
using ActionTokens.Core.Configuration;
using ActionTokens.Infrastructure.DAL.Context;
using ActionTokens.Infrastructure.DAL.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;

namespace FrTech.ActionTokens.Tests.Unit;

/// <summary>
/// The stamp through Issue, Check and Consume on a real PostgreSQL: a scratch
/// database made from the real migration and dropped afterwards. Skipped when no server answers (start the local stack).
/// </summary>
public class PostgresActionTokenTests
{

    private static readonly string Server = Environment.GetEnvironmentVariable("FRTECH_TEST_POSTGRES")
        ?? "Host=127.0.0.1;Port=5432;Username=postgres;Password=postgres";

    private static readonly Lazy<bool> Available = new(() =>
    {
        try
        {
            using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Server) { Timeout = 3 }.ConnectionString);
            connection.Open();
            return true;
        }
        catch
        {
            return false;
        }
    });

    public sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (!Available.Value)
            {
                Skip = "No PostgreSQL at FRTECH_TEST_POSTGRES / 127.0.0.1:5432; start the local stack.";
            }
        }
    }

    static PostgresActionTokenTests() => AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

    private static async Task<T> WithDatabaseAsync<T>(Func<ActionTokensDbContext, Task<T>> body)
    {
        var name = $"actiontokens_proof_{Guid.NewGuid():N}";
        await using (var admin = new NpgsqlConnection(Server))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        try
        {
            var connection = new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
            await using var db = new ActionTokensDbContext(new DbContextOptionsBuilder<ActionTokensDbContext>().UseNpgsql(connection).Options);
            return await body(db);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var admin = new NpgsqlConnection(Server);
            await admin.OpenAsync();
            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
    }

    [PostgresFact]
    public async Task Issue_check_and_consume_carry_the_stamp_on_postgres_with_and_without_one() =>
        await WithDatabaseAsync(async db =>
        {
            await db.Database.MigrateAsync();
            var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
            var configuration = new ActionTokensConfiguration
            {
                Purposes =
                {
                    [ActionTokenPurpose.PasswordReset] = new PurposeSettings
                    {
                        Lifetime = TimeSpan.FromHours(1), MaxLifetime = TimeSpan.FromHours(2), Cooldown = TimeSpan.FromMinutes(1),
                    },
                },
            };
            var repository = new PostgresActionTokenRepository(db);
            var issuer = new IssueActionTokenHandler(repository, Options.Create(configuration), time);
            var checker = new CheckActionTokenHandler(repository, time);
            var consumer = new ConsumeActionTokenHandler(repository, time);

            var stamp = Guid.NewGuid();
            var withStamp = await issuer.HandleAsync(new IssueActionToken(ActionTokenPurpose.PasswordReset, Guid.NewGuid(), SubjectStamp: stamp), default);
            Assert.Equal(stamp, (await checker.HandleAsync(new CheckActionToken(ActionTokenPurpose.PasswordReset, withStamp!.Token), default)).SubjectStamp);
            var consumed = await consumer.HandleAsync(new ConsumeActionToken(ActionTokenPurpose.PasswordReset, withStamp.Token), default);
            Assert.Equal(stamp, consumed.SubjectStamp);
            await Assert.ThrowsAnyAsync<Exception>(() =>
                consumer.HandleAsync(new ConsumeActionToken(ActionTokenPurpose.PasswordReset, withStamp.Token), default));

            var withoutStamp = await issuer.HandleAsync(new IssueActionToken(ActionTokenPurpose.PasswordReset, Guid.NewGuid()), default);
            Assert.Null((await checker.HandleAsync(new CheckActionToken(ActionTokenPurpose.PasswordReset, withoutStamp!.Token), default)).SubjectStamp);
            Assert.Null((await consumer.HandleAsync(new ConsumeActionToken(ActionTokenPurpose.PasswordReset, withoutStamp.Token), default)).SubjectStamp);
            return 0;
        });
}
